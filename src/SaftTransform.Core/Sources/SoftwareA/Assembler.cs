using System.Text.Json;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

public sealed class AssembleResult
{
    public required AuditFile File { get; init; }
    public required int Year { get; init; }
    public required int Month { get; init; }
    /// <summary>Findings of the assembly (codes SA-B-…), decisions already applied.</summary>
    public IssueList Issues { get; } = new();
    /// <summary>Journal folders that got a journal ID now: store them in the client options so the IDs stay the same.</summary>
    public Dictionary<string, string> NewJournalIds { get; } = new(StringComparer.Ordinal);
    public int Transactions { get; set; }
    public int Lines { get; set; }
    public int SkippedZeroLines { get; set; }
    public int SalesInvoices { get; set; }
    public int PurchaseInvoices { get; set; }
    public int Payments { get; set; }
    public int Customers { get; set; }
    public int Suppliers { get; set; }
    public int Accounts { get; set; }
    public int Products { get; set; }
    /// <summary>The invoice lines as reported, for the invoice lines workbook (quantity, unit, price to be added).</summary>
    public List<InvoiceLineExport> InvoiceLines { get; } = new();
    /// <summary>Accounts whose invoice lines have no product (and may not use "0"), with the number of lines.</summary>
    public Dictionary<string, int> MissingProducts { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// Product codes named by imported invoice lines that the client's products lack, with the account ("account/sub")
    /// and the description of the first line that names each.
    /// </summary>
    public Dictionary<string, (string Account, string Description)> UnknownProducts { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The parties of the file without a city or country (stored ones have an ID; parties not stored have Id 0).</summary>
    public List<PartyRecord> MissingAddress { get; } = new();
    /// <summary>Parties of the month with a country or city put in by the red test buttons (see <see cref="TestValues"/>).</summary>
    public List<PartyRecord> TestAddress { get; } = new();
}

/// <summary>
/// Builds the monthly SAF-T file of a client from the reports of software A and the client's stored data:
/// <list type="bullet">
/// <item>Header: the client's header data, period = the month.</item>
/// <item>General ledger: every journal article posted in the month (one transaction per document ID + "СС"); zero lines are left out.</item>
/// <item>Accounts: balances from the trial balance of the month, or the opening of an earlier trial balance plus the journal.</item>
/// <item>Customers / suppliers: the sub-accounts of the settlement accounts, linked to the stored parties.</item>
/// <item>Invoices: the rows of the VAT ledgers of the month, with lines from the journal article (or the imported invoice lines) and tax codes from the ledger columns.</item>
/// <item>Payments: articles with a cash or bank account and a customer / supplier account; offsets between a customer and a supplier.</item>
/// </list>
/// The result still goes through <see cref="Building.ReportBuilder.Build"/> (preparation, validation, XML).
/// </summary>
public static class Assembler
{
    /// <summary>How a party is named in the findings of the monthly file: the location of its customer or supplier record.</summary>
    public static string PartyRef(PartyRecord p) => p.Name.Replace('!', ' ').Trim();

    public static AssembleResult Assemble(SourceSet set, ClientData data, int year, int month, ReferenceData? reference = null) =>
        new Run(set, data, year, month, reference ?? ReferenceData.Current).Execute();

    /// <summary>The key of the decision that sets the tax code of one VAT ledger document.</summary>
    public static string TaxDecisionKey(bool sales, string? docNumber, DateOnly? date) =>
        $"SA-B-TAX|{(sales ? "S" : "P")}|{SourceChecks.DocNumberKey(docNumber)}|{date:yyyyMMdd}";

    private sealed class Run
    {
        private readonly SourceSet _set;
        private readonly ClientData _data;
        private readonly ClientMaps _maps;
        private readonly ReferenceData _r;
        private readonly int _year;
        private readonly int _month;
        private readonly DateOnly _start;
        private readonly DateOnly _end;
        private readonly AuditFile _f = new() { ReportType = ReportType.Monthly };
        private readonly AssembleResult _result;
        private readonly Dictionary<string, AccountMap> _auto;
        private readonly MappingSuggester.Usage _usage;
        private readonly List<JournalArticle> _monthArticles;
        private readonly HashSet<string> _glTransactions = new(StringComparer.Ordinal);
        /// <summary>Articles a VAT ledger document of the month points to: kept in the ledger even when all their lines are zero.</summary>
        private readonly HashSet<string> _referenced = new(StringComparer.Ordinal);

        private readonly Dictionary<string, (decimal Open, decimal Close)> _balances = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (decimal Open, decimal Close)> _partyBalances = new(StringComparer.Ordinal);
        private readonly HashSet<string> _monthKeys = new(StringComparer.Ordinal);
        private readonly HashSet<string> _monthPartySubs = new(StringComparer.Ordinal);

        private readonly Dictionary<(string Id, string Account), Customer> _customers = new();
        private readonly Dictionary<(string Id, string Account), Supplier> _suppliers = new();
        private readonly Dictionary<string, PartyRecord> _adhoc = new(StringComparer.Ordinal);
        private readonly SortedSet<string> _unmapped = new(AccountComparer.Instance);
        private readonly SortedSet<string> _autoUsed = new(AccountComparer.Instance);
        private readonly SortedSet<string> _unconfirmed = new(AccountComparer.Instance);
        private readonly Dictionary<string, int> _missingProduct = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ProductMap> _products = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _noCurrency = new(StringComparer.Ordinal);
        private readonly HashSet<string> _internalIds = new(StringComparer.Ordinal);

        /// <summary>Rules still in question (<see cref="OpenQuestions"/>) and what each one decided in this file.</summary>
        private readonly Dictionary<string, List<string>> _open = new(StringComparer.Ordinal);
        private readonly HashSet<string> _noAddress = new(StringComparer.Ordinal);
        private readonly HashSet<string> _testAddress = new(StringComparer.Ordinal);
        private readonly SortedSet<string> _unknownProducts = new(StringComparer.OrdinalIgnoreCase);
        private int _missingQuantity;
        private readonly Dictionary<string, List<JournalArticle>> _lots;

        public Run(SourceSet set, ClientData data, int year, int month, ReferenceData r)
        {
            _set = set;
            _data = data;
            _maps = new ClientMaps(data);
            _r = r;
            _year = year;
            _month = month;
            _start = new DateOnly(year, month, 1);
            _end = _start.AddMonths(1).AddDays(-1);
            _result = new AssembleResult { File = _f, Year = year, Month = month };
            _auto = MappingSuggester.SuggestAccounts(set, data, r).ToDictionary(a => a.Account, StringComparer.Ordinal);
            _usage = MappingSuggester.UsageOf(set);
            _monthArticles = set.Articles.Where(a => a.Posted is { } p && p.Year == year && p.Month == month).ToList();
            _lots = set.Articles.SelectMany(a => a.Lines.Where(l => l.LotKey is not null).Select(l => (Lot: l.LotKey!, Article: a)))
                .GroupBy(x => x.Lot).ToDictionary(g => g.Key, g => g.Select(x => x.Article).Distinct().ToList(), StringComparer.Ordinal);
        }

        private IssueList Issues => _result.Issues;

        public AssembleResult Execute()
        {
            Header();
            if (_monthArticles.Count == 0)
                Issues.Error("SA-B-NOJ", $"Хронологията няма записвания за {_month:00}.{_year}.", $"The journal has no postings in {_month:00}.{_year}.");
            Balances();
            ReferencedArticles();
            GeneralLedger();
            Accounts();
            Invoices(sales: true);
            Invoices(sales: false);
            Payments();
            PartyMasters();
            Products();
            Summary();
            var applied = Resolutions.Apply(Issues, _maps);
            Issues.Clear();
            Issues.AddRange(applied);
            return _result;
        }

        // ------------------------------------------------------------------ helpers

        private static string? Short(string? s, int max) =>
            string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= max ? s.Trim() : s.Trim()[..max];

        private static string? Null(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static decimal Round2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        /// <summary>Notes that an unconfirmed rule (Q1 …) decided something about <paramref name="item"/>.</summary>
        private void Open(string question, string item)
        {
            if (!_open.TryGetValue(question, out var items)) _open[question] = items = new List<string>();
            if (!items.Contains(item)) items.Add(item);
        }

        private static string F(decimal v) => ReportReader.F(v);

        private string TaxKey(JournalLine l) => _maps.TaxpayerAccount(l.Account, l.SubCode);

        /// <summary>The map of a SAF-T account: stored row, else a suggestion; a split sub-account falls back to its account.</summary>
        private AccountMap? Map(string taxpayer)
        {
            if (_maps.Account(taxpayer) is { } stored)
            {
                if (!stored.Confirmed) _unconfirmed.Add(taxpayer);
                return stored;
            }
            if (_auto.TryGetValue(taxpayer, out var suggestion))
            {
                _autoUsed.Add(taxpayer);
                return suggestion;
            }
            var slash = taxpayer.IndexOf('/');
            if (slash < 0) return null;
            var parent = taxpayer[..slash];
            if (_maps.Account(parent) is { } p)
            {
                if (!p.Confirmed) _unconfirmed.Add(parent);
                return p;
            }
            if (_auto.TryGetValue(parent, out var ps)) _autoUsed.Add(parent);
            return ps;
        }

        private string? Nra(string taxpayer)
        {
            if (Map(taxpayer) is { NraAccount.Length: > 0 } m) return m.NraAccount;
            _unmapped.Add(taxpayer);
            return null;
        }

        private string NameOf(string taxpayer)
        {
            var m = Map(taxpayer);
            if (m is not null && m.Account == taxpayer && m.Name.Length > 0) return m.Name;
            var n = _usage.NameOf(taxpayer);
            return n.Length > 0 ? n : m?.Name is { Length: > 0 } mn ? mn : taxpayer;
        }

        /// <summary>
        /// The amount of a line in euro, with the foreign currency amount when "Колич." holds one: the line's "Мярка"
        /// names the currency, else the account's currency; "Колич." equal to the amount means a euro line.
        /// </summary>
        private Amount Money(decimal eur, JournalLine l, AccountMap? map)
        {
            if (map is { QuantityMeaning: "currency" } && l.Quantity is { } q && q != 0 && eur != 0)
            {
                var unit = MappingSuggester.UnitCurrency(l.Unit, _r);
                var currency = unit ?? map.Currency.Trim().ToUpperInvariant();
                var euroLine = unit == "EUR" || (unit is null && Math.Abs(Math.Abs(q) - Math.Abs(eur)) < 0.005m);
                if (!euroLine && currency.Length == 3 && currency != "EUR")
                {
                    if (!map.Confirmed) Open("Q6", map.Account);
                    var foreign = eur < 0 ? -Math.Abs(q) : Math.Abs(q);
                    return new Amount(eur, currency, foreign, Math.Round(Math.Abs(eur / q), 4, MidpointRounding.AwayFromZero));
                }
                if (!euroLine) _noCurrency.Add(map.Account);
            }
            return new Amount(eur, "EUR", eur, 1m);
        }

        private static string Describe(JournalArticle a)
        {
            var text = a.DocName ?? "Документ";
            if (!string.IsNullOrWhiteSpace(a.DocNumber)) text += " № " + a.DocNumber!.Trim();
            if (!string.IsNullOrWhiteSpace(a.PartyName)) text += " — " + a.PartyName!.Trim();
            if (!string.IsNullOrWhiteSpace(a.Comment) && !text.Contains(a.Comment!.Trim(), StringComparison.OrdinalIgnoreCase)) text += "; " + a.Comment!.Trim();
            return Short(text, 256)!;
        }

        private static (decimal? Debit, decimal? Credit) Sides(decimal net) => net >= 0 ? (net, null) : (null, -net);

        // ------------------------------------------------------------------ header

        private void Header()
        {
            var client = _data.Client;
            var h = JsonSerializer.Deserialize<Header>(JsonSerializer.Serialize(client.Header)) ?? new Header();
            var co = h.Company;
            if (string.IsNullOrWhiteSpace(co.RegistrationNumber)) co.RegistrationNumber = Null(client.Eik);
            if (string.IsNullOrWhiteSpace(co.Name)) co.Name = Null(client.Name);
            h.SelectionCriteria = new SelectionCriteria { SelectionStartDate = _start, SelectionEndDate = _end };
            h.AuditFileDateCreated = null;
            h.HeaderComment = null;
            _f.Header = h;

            if (co.Addresses.Count == 0 || co.BankAccounts.Count == 0 || string.IsNullOrWhiteSpace(h.Ownership.IsPartOfGroup))
                Issues.Warning("SA-B-HDR",
                    $"Данните на клиента „{client.Name}“ са непълни (адрес, банкова сметка или „част от група“) — попълнете ги в „Клиенти“.",
                    $"The data of client '{client.Name}' is incomplete (address, bank account or 'part of a group') — fill it in under 'Clients'.");
            if (_set.CompanyEik is { Length: > 0 } eik && client.Eik.Length > 0 && eik != client.Eik.Trim())
                Issues.Error("SA-B-EIK", $"Сметкопланът е на ЕИК {eik}, а клиентът е с ЕИК {client.Eik} — отчетите са на друга фирма?",
                    $"The chart of accounts belongs to EIK {eik}, but the client's EIK is {client.Eik} — are the reports of another company?", key: $"SA-B-EIK|{eik}");
            var clientKey = SourceText.NameKey(client.Name);
            var names = _set.CompanyNames.ToList();
            // A name the client's reports were imported with before (confirmed then) is the client's too.
            if (clientKey.Length > 0 && names.Count > 0 &&
                !names.Any(n => SourceText.NameKey(n) is var k && (k.Contains(clientKey) || clientKey.Contains(k)) || SourceWorkflow.IsClientName(client, n)))
                Issues.Warning("SA-B-CLIENT", $"Отчетите са на „{names[0]}“, а избраният клиент е „{client.Name}“.",
                    $"The reports belong to '{names[0]}', but the selected client is '{client.Name}'.", key: $"SA-B-CLIENT|{SourceText.NameKey(names[0])}");

            // An IBAN in a bank account's name that the company's bank accounts lack is asked about once per IBAN
            // (acknowledged, it stays out: a closed account, say). Open accounts: For_Confirmation.md Q11.
            var own = co.BankAccounts.Select(b => Iban.Normalize(b.IBANNumber ?? "")).Where(i => i.Length > 0).ToHashSet(StringComparer.Ordinal);
            foreach (var g in MappingSuggester.IbansInNames(_set, _r).Where(x => x.Iban.IsValid && !own.Contains(x.Iban.Value)).GroupBy(x => x.Iban.Value, StringComparer.Ordinal))
            {
                var x = g.First();
                Issues.Warning("SA-B-IBAN",
                    $"IBAN {x.Iban.Value} (сметка {x.Account} „{x.Name}“) не е сред банковите сметки на фирмата. Ако сметката е открита, добавете я в „Клиенти“ › „Банкови сметки“; ако е закрита, приемете бележката.",
                    $"IBAN {x.Iban.Value} (account {x.Account} '{x.Name}') is not one of the company's bank accounts. If the account is open, add it under 'Clients' › 'Bank accounts'; if it is closed, acknowledge this finding.",
                    x.SourceRef, null, x.Iban.Value, key: $"SA-B-IBAN|{x.Iban.Value}");
            }
        }

        // ------------------------------------------------------------------ balances

        private static void Add(Dictionary<string, (decimal Open, decimal Close)> d, string key, decimal open, decimal close)
        {
            var v = d.GetValueOrDefault(key);
            d[key] = (v.Open + open, v.Close + close);
        }

        /// <summary>Net (debit − credit) postings in [from, to) per SAF-T account and per party sub-account.</summary>
        private (Dictionary<string, decimal> ByKey, Dictionary<string, decimal> BySub) Net(DateOnly from, DateOnly toExclusive)
        {
            var byKey = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var bySub = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var a in _set.Articles)
            {
                if (a.Posted is not { } p) continue;
                var d = DateOnly.FromDateTime(p);
                if (d < from || d >= toExclusive) continue;
                foreach (var l in a.Lines)
                {
                    var signed = l.IsDebit ? l.Amount : -l.Amount;
                    var key = TaxKey(l);
                    byKey[key] = byKey.GetValueOrDefault(key) + signed;
                    if (l.SubCode is not null && _maps.IsPartyAccount(l.Account))
                    {
                        var sub = $"{l.Account}/{l.SubCode}";
                        bySub[sub] = bySub.GetValueOrDefault(sub) + signed;
                    }
                }
            }
            return (byKey, bySub);
        }

        private void FromTrialBalance(TrialBalanceReport tb, bool closing)
        {
            var subs = tb.SubAccountRows.Where(r => !r.SubCode!.Contains('/')).ToLookup(r => r.Account);
            foreach (var row in tb.AccountRows)
            {
                var analytics = _maps.AnalyticsOf(row.Account);
                var own = subs[row.Account].ToList();
                decimal Close(TrialBalanceRow r) => closing ? r.ClosingNet : 0m;
                if (analytics == Analytics.Split && own.Count > 0)
                {
                    decimal so = 0, sc = 0;
                    foreach (var s in own)
                    {
                        Add(_balances, $"{row.Account}/{s.SubCode}", s.OpeningNet, Close(s));
                        so += s.OpeningNet;
                        sc += Close(s);
                    }
                    if (row.OpeningNet != so || Close(row) != sc) Add(_balances, row.Account, row.OpeningNet - so, Close(row) - sc);
                }
                else Add(_balances, row.Account, row.OpeningNet, Close(row));
                if (Analytics.IsParty(analytics))
                    foreach (var s in own) Add(_partyBalances, $"{row.Account}/{s.SubCode}", s.OpeningNet, Close(s));
            }
        }

        private void Balances()
        {
            var monthEnd = _end.AddDays(1);
            var (monthByKey, monthBySub) = Net(_start, monthEnd);
            foreach (var a in _monthArticles)
                foreach (var l in a.Lines.Where(l => l.Amount != 0))
                {
                    _monthKeys.Add(TaxKey(l));
                    if (l.SubCode is not null && _maps.IsPartyAccount(l.Account)) _monthPartySubs.Add($"{l.Account}/{l.SubCode}");
                }

            var exact = _set.TrialBalanceFor(_year, _month);
            if (exact is not null)
            {
                FromTrialBalance(exact, closing: true);
                Issues.Info("SA-B-TB", $"Салдата са от оборотната ведомост „{exact.FileName}“ за {_month:00}.{_year}.",
                    $"The balances come from the trial balance '{exact.FileName}' for {_month:00}.{_year}.", exact.FileName);
                // The journal turnover of the month must lead from the opening to the closing balance.
                var diffs = new List<string>();
                foreach (var key in _balances.Keys.Union(monthByKey.Keys).ToList())
                {
                    var b = _balances.GetValueOrDefault(key);
                    var calc = b.Open + monthByKey.GetValueOrDefault(key);
                    if (Math.Abs(calc - b.Close) > 0.01m) diffs.Add($"{key} ({F(calc)} ≠ {F(b.Close)})");
                }
                if (diffs.Count > 0)
                    Issues.Warning("SA-B-TBDIFF",
                        $"При {diffs.Count} сметки началното салдо + оборотите от хронологията не дават крайното салдо от оборотната ведомост: {ReportReader.Examples(diffs, 8)}.",
                        $"For {diffs.Count} accounts the opening balance + the journal turnover does not give the closing balance of the trial balance: {ReportReader.Examples(diffs, 8)}.",
                        exact.FileName, key: $"SA-B-TBDIFF|{_year}{_month:00}");
                return;
            }

            var basis = _set.TrialBalanceBefore(_year, _month);
            Dictionary<string, decimal> beforeByKey, beforeBySub;
            if (basis is { From: { } from })
            {
                FromTrialBalance(basis, closing: false);
                (beforeByKey, beforeBySub) = Net(from, _start);
                Issues.Info("SA-B-TBJ",
                    $"Началните салда са от оборотната ведомост „{basis.FileName}“ към {from:dd.MM.yyyy} плюс записванията в хронологията до {_start.AddDays(-1):dd.MM.yyyy}.",
                    $"The opening balances are the trial balance '{basis.FileName}' as of {from:dd.MM.yyyy} plus the journal postings until {_start.AddDays(-1):dd.MM.yyyy}.", basis.FileName);
            }
            else
            {
                var first = _set.Articles.Where(a => a.Posted is not null).Select(a => DateOnly.FromDateTime(a.Posted!.Value)).DefaultIfEmpty(_start).Min();
                (beforeByKey, beforeBySub) = Net(first, _start);
                Issues.Warning("SA-B-NOTB",
                    $"Няма оборотна ведомост към началото на {_month:00}.{_year} — началните салда са сумата от записванията в хронологията от {first:dd.MM.yyyy}. Вярно е само ако хронологията започва от откриването на сметките. Импортирайте оборотна ведомост.",
                    $"There is no trial balance up to the start of {_month:00}.{_year} — the opening balances are the sum of the journal postings from {first:dd.MM.yyyy}. That is right only if the journal starts with the opening entries. Import a trial balance.",
                    key: $"SA-B-NOTB|{_year}{_month:00}");
            }
            foreach (var (k, v) in beforeByKey) Add(_balances, k, v, 0m);
            foreach (var (k, v) in beforeBySub) Add(_partyBalances, k, v, 0m);
            foreach (var k in _balances.Keys.ToList()) _balances[k] = (_balances[k].Open, _balances[k].Open + monthByKey.GetValueOrDefault(k));
            foreach (var (k, v) in monthByKey.Where(m => !_balances.ContainsKey(m.Key))) _balances[k] = (0m, v);
            foreach (var k in _partyBalances.Keys.ToList()) _partyBalances[k] = (_partyBalances[k].Open, _partyBalances[k].Open + monthBySub.GetValueOrDefault(k));
            foreach (var (k, v) in monthBySub.Where(m => !_partyBalances.ContainsKey(m.Key))) _partyBalances[k] = (0m, v);
        }

        // ------------------------------------------------------------------ parties

        private PartyRecord PartyForSub(string account, string sub)
        {
            var key = $"{account}/{sub}";
            if (_maps.Party(PartyKinds.Sub, key) is { } p) return p;
            if (_adhoc.TryGetValue("sub:" + key, out var a)) return a;
            var name = _usage.NameOf(key);
            a = new PartyRecord { Name = name.Length > 0 ? name : key, InternalCode = key.Replace('/', '-') };
            _adhoc["sub:" + key] = a;
            return a;
        }

        private string SaftId(PartyRecord p)
        {
            if (ClientMaps.SaftId(p) is { } id) return id;
            _internalIds.Add(p.Name);
            return ClientMaps.InternalId(p);
        }

        private static Address AddressOf(PartyRecord p) => new()
        {
            StreetName = Null(p.Street), City = Null(p.City), PostalCode = Null(p.PostalCode), Country = Null(p.Country),
        };

        private CompanyInfo CompanyOf(PartyRecord p, string id)
        {
            if ((string.IsNullOrWhiteSpace(p.City) || string.IsNullOrWhiteSpace(p.Country)) && _noAddress.Add(p.Name)) _result.MissingAddress.Add(p);
            if (TestValues.Has(p) && _testAddress.Add(p.Name)) _result.TestAddress.Add(p);
            var code = id.Length > 4 && id.StartsWith("14", StringComparison.Ordinal) ? id[4..] : id.Length > 2 ? id[2..] : id;
            var c = new CompanyInfo
            {
                RegistrationNumber = Null(p.Registration) ?? Null(p.Vat) ?? code,
                Name = Short(p.Name, 256),
                RelatedParty = p.Related?.Trim().ToUpperInvariant() == "Y" ? "Y" : "N",
            };
            c.Addresses.Add(AddressOf(p));
            if (p.Vat.Length > 0) c.TaxRegistrations.Add(new TaxRegistration { TaxRegistrationNumber = p.Vat.Trim().ToUpperInvariant(), TaxType = "100010" });
            return c;
        }

        /// <summary>
        /// Where the validator's findings on a party point: its name (the party comes from the client's data, not from
        /// a sheet row), so "Fill in 'City'" says whose city is missing. "!" would be read as a sheet!row separator.
        /// </summary>

        private string CustomerId(PartyRecord p, string? nra)
        {
            var id = SaftId(p);
            var key = (id, nra ?? "");
            if (!_customers.ContainsKey(key))
                _customers[key] = new Customer { CustomerID = id, Company = CompanyOf(p, id), AccountID = nra, SelfBillingIndicator = "N", SourceRef = PartyRef(p) };
            return id;
        }

        private string SupplierId(PartyRecord p, string? nra)
        {
            var id = SaftId(p);
            var key = (id, nra ?? "");
            if (!_suppliers.ContainsKey(key))
                _suppliers[key] = new Supplier { SupplierID = id, Company = CompanyOf(p, id), AccountID = nra, SelfBillingIndicator = "N", SourceRef = PartyRef(p) };
            return id;
        }

        /// <summary>Customer / supplier of a journal line on a settlement account: its sub-account, else the article's party.</summary>
        private (string? Customer, string? Supplier) LineParty(JournalLine l, JournalArticle a, string? nra)
        {
            var customer = _maps.IsCustomerAccount(l.Account);
            var supplier = _maps.IsSupplierAccount(l.Account);
            if (!customer && !supplier) return (null, null);
            var party = l.SubCode is not null ? PartyForSub(l.Account, l.SubCode) : _maps.PartyOfArticle(a);
            if (party is null) return (null, null);
            return customer ? (CustomerId(party, nra), null) : (null, SupplierId(party, nra));
        }

        private void PartyMasters()
        {
            // Balances of the customer / supplier sub-accounts.
            foreach (var key in _partyBalances.Keys.Union(_monthPartySubs).OrderBy(k => k, AccountComparer.Instance))
            {
                var (open, close) = _partyBalances.GetValueOrDefault(key);
                if (open == 0 && close == 0 && !_monthPartySubs.Contains(key)) continue;
                var slash = key.IndexOf('/');
                var account = key[..slash];
                var party = PartyForSub(account, key[(slash + 1)..]);
                var nra = Nra(account);
                if (_maps.IsCustomerAccount(account))
                {
                    var c = _customers[(CustomerId(party, nra), nra ?? "")];
                    c.OpeningDebitBalance = (c.OpeningDebitBalance ?? 0) + open;
                    c.ClosingDebitBalance = (c.ClosingDebitBalance ?? 0) + close;
                }
                else
                {
                    var s = _suppliers[(SupplierId(party, nra), nra ?? "")];
                    s.OpeningDebitBalance = (s.OpeningDebitBalance ?? 0) + open;
                    s.ClosingDebitBalance = (s.ClosingDebitBalance ?? 0) + close;
                }
            }
            // The sums above are net (debit − credit): one side each.
            foreach (var c in _customers.Values)
            {
                (c.OpeningDebitBalance, c.OpeningCreditBalance) = Sides(c.OpeningDebitBalance ?? 0);
                (c.ClosingDebitBalance, c.ClosingCreditBalance) = Sides(c.ClosingDebitBalance ?? 0);
                _f.MasterFiles.Customers.Add(c);
            }
            foreach (var s in _suppliers.Values)
            {
                (s.OpeningDebitBalance, s.OpeningCreditBalance) = Sides(s.OpeningDebitBalance ?? 0);
                (s.ClosingDebitBalance, s.ClosingCreditBalance) = Sides(s.ClosingDebitBalance ?? 0);
                _f.MasterFiles.Suppliers.Add(s);
            }
            _result.Customers = _customers.Count;
            _result.Suppliers = _suppliers.Count;
        }

        // ------------------------------------------------------------------ general ledger

        private string JournalId(string folder)
        {
            var ids = _data.Client.Options.JournalIds;
            if (ids.TryGetValue(folder, out var id) && id.Length > 0) return id;
            if (_result.NewJournalIds.TryGetValue(folder, out id)) return id;
            var used = ids.Values.Concat(_result.NewJournalIds.Values).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var candidate = folder.Trim();
            if (candidate.Length == 0 || candidate.Length > 18 || used.Contains(candidate))
            {
                var n = used.Count + 1;
                do candidate = $"J{n++}"; while (used.Contains(candidate));
            }
            _result.NewJournalIds[folder] = candidate;
            return candidate;
        }

        private void ReferencedArticles()
        {
            var index = _set.Articles.Where(a => a.DocNumber is not null).ToLookup(a => (SourceChecks.DocNumberKey(a.DocNumber), a.DocDate));
            foreach (var (ledger, sales) in new[] { (_set.SalesLedgerFor(_year, _month), true), (_set.PurchaseLedgerFor(_year, _month), false) })
                if (ledger is not null)
                    foreach (var row in ledger.Rows)
                        if (PickArticle(index[(SourceChecks.DocNumberKey(row.DocNumber), row.DocDate)], sales) is { } a)
                            _referenced.Add(a.Key);
        }

        private void GeneralLedger()
        {
            var skippedArticles = 0;
            var keptZero = 0;
            foreach (var group in _monthArticles.GroupBy(a => a.Folder ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var journal = new Journal
                {
                    JournalID = JournalId(group.Key),
                    Description = Short(group.Key.Length > 0 ? group.Key : "Общ дневник", 256),
                    Type = "GJ",
                };
                foreach (var a in group.OrderBy(a => a.Posted).ThenBy(a => a.DocId).ThenBy(a => a.Article))
                {
                    var lines = a.Lines.Where(l => l.Amount != 0).ToList();
                    if (lines.Count == 0 && _referenced.Contains(a.Key))
                    {
                        // A VAT ledger document points to this entry (e.g. a protocol with zero VAT): it must exist.
                        lines = a.Lines.ToList();
                        keptZero++;
                    }
                    _result.SkippedZeroLines += a.Lines.Count - lines.Count;
                    if (lines.Count == 0)
                    {
                        skippedArticles++;
                        continue;
                    }
                    var posted = DateOnly.FromDateTime(a.Posted!.Value);
                    var t = new GlTransaction
                    {
                        TransactionID = a.Key,
                        Period = _month,
                        PeriodYear = _year,
                        TransactionDate = a.DocDate ?? posted,
                        Description = Describe(a),
                        SystemEntryDate = posted,
                        GLPostingDate = posted,
                        SystemID = Short(a.DocId.ToString(System.Globalization.CultureInfo.InvariantCulture), 18),
                        SourceRef = a.SourceRef,
                    };
                    var n = 1;
                    foreach (var l in lines)
                    {
                        var key = TaxKey(l);
                        var map = Map(key);
                        var nra = Nra(key);
                        var line = new GlTransactionLine
                        {
                            RecordID = (n++).ToString(System.Globalization.CultureInfo.InvariantCulture),
                            AccountID = nra,
                            TaxpayerAccountID = key,
                            SourceDocumentID = Short(a.DocNumber, 35),
                            Description = Short(l.Comment ?? l.Operation, 256) ?? t.Description,
                            SourceRef = l.SourceRef,
                        };
                        var amount = Money(l.Amount, l, map);
                        if (l.IsDebit) line.DebitAmount = amount;
                        else line.CreditAmount = amount;
                        (line.CustomerID, line.SupplierID) = LineParty(l, a, Nra(l.Account));
                        t.Lines.Add(line);
                        _result.Lines++;
                    }
                    journal.Transactions.Add(t);
                    _glTransactions.Add(a.Key);
                    _result.Transactions++;
                }
                if (journal.Transactions.Count > 0) _f.GeneralLedgerEntries.Journals.Add(journal);
            }
            if (_result.SkippedZeroLines > 0)
                Issues.Info("SA-B-ZERO", $"{_result.SkippedZeroLines} реда с нулева сума не се подават{(skippedArticles > 0 ? $" ({skippedArticles} статии са изцяло нулеви)" : "")}.",
                    $"{_result.SkippedZeroLines} lines with a zero amount are left out{(skippedArticles > 0 ? $" ({skippedArticles} articles are all zero)" : "")}.");
            if (keptZero > 0)
                Issues.Info("SA-B-ZERO-KEPT", $"{keptZero} статии са изцяло с нулеви суми, но се подават, защото документ от дневниците по ДДС сочи към тях.",
                    $"{keptZero} articles have only zero amounts but are reported, because a VAT ledger document points to them.");
        }

        // ------------------------------------------------------------------ chart of accounts

        private void Accounts()
        {
            foreach (var key in _balances.Keys.Union(_monthKeys).OrderBy(k => k, AccountComparer.Instance))
            {
                var (open, close) = _balances.GetValueOrDefault(key);
                if (open == 0 && close == 0 && !_monthKeys.Contains(key)) continue;
                var map = Map(key);
                var account = key.Contains('/') ? key[..key.IndexOf('/')] : key;
                var (od, oc) = Sides(open);
                var (cd, cc) = Sides(close);
                var type = map?.AccountType is { Length: > 0 } t ? t : MappingSuggester.AccountType(account, _usage.Definitions.GetValueOrDefault(account));
                _f.MasterFiles.GeneralLedgerAccounts.Add(new GeneralLedgerAccount
                {
                    AccountID = Nra(key),
                    AccountDescription = Short(NameOf(key), 256),
                    TaxpayerAccountID = key,
                    // The account in the findings: the program opens its row in the mapping.
                    SourceRef = key,
                    AccountType = type,
                    OpeningDebitBalance = od,
                    OpeningCreditBalance = oc,
                    ClosingDebitBalance = cd,
                    ClosingCreditBalance = cc,
                });
                if (map is not null) Doubts(key, map, type, open, close);
            }
            _result.Accounts = _f.MasterFiles.GeneralLedgerAccounts.Count;
        }

        /// <summary>The rows of the mapping already warned about, by kind ("class|602").</summary>
        private readonly HashSet<string> _doubted = new(StringComparer.Ordinal);

        /// <summary>
        /// Warnings on a mapping that looks wrong (<see cref="AccountAdvice"/>), once per stored row of the mapping: an NRA
        /// account of another class, customers or suppliers on an NRA account that is not for them, a balance on the side
        /// the type does not allow. Each names the row (its account) and the field to check, and is acknowledged for
        /// that row and value, in every month.
        /// </summary>
        private void Doubts(string key, AccountMap map, string type, decimal open, decimal close)
        {
            var at = map.Account;
            // A proposal of this build only (not stored): SA-B-ACC-AUTO asks for the import that stores it first.
            if (_maps.Account(at) is null) return;
            if (AccountAdvice.ClassMismatch(map, _r) is { } c && _doubted.Add("class|" + at))
            {
                var (abg, aen) = AccountAdvice.ClassName(c.Account);
                var (nbg, nen) = AccountAdvice.ClassName(c.Nra);
                Issues.Warning("SA-B-ACC-CLASS",
                    $"Сметка {at} е от раздел {c.Account} ({abg}), а сметката ѝ по НАП {map.NraAccount} — от раздел {c.Nra} ({nbg}). Проверете сметката по НАП в „Съпоставяне“ › „Сметки“; ако е вярна, приемете бележката.",
                    $"Account {at} is in class {c.Account} ({aen}), but its NRA account {map.NraAccount} is in class {c.Nra} ({nen}). Check the NRA account under 'Mapping' › 'Accounts'; if it is right, acknowledge the finding.",
                    at, "NraAccount", map.NraAccount, key: $"SA-B-ACC-CLASS|{at}|{map.NraAccount}");
            }
            if (AccountAdvice.PartyMismatch(map) is { } p && _doubted.Add("party|" + at))
            {
                var (wbg, wen) = map.Analytics == Analytics.Customers ? ("клиенти", "customers") : ("доставчици", "suppliers");
                var (pbg, pen) = p switch
                {
                    PartyDoubt.CustomersOnSuppliers => ($"сметка {map.NraAccount} при НАП е за доставчици (група 40)", $"NRA account {map.NraAccount} is for suppliers (group 40)"),
                    PartyDoubt.SuppliersOnCustomers => ($"сметка {map.NraAccount} при НАП е за клиенти (група 41)", $"NRA account {map.NraAccount} is for customers (group 41)"),
                    _ => ($"сметка {map.NraAccount} при НАП не е сметка за разчети (раздел 4)", $"NRA account {map.NraAccount} is not a settlement account (class 4)"),
                };
                Issues.Warning("SA-B-ACC-PARTY",
                    $"Подсметките на {at} се подават като {wbg}, а {pbg}. Проверете сметката по НАП и колоната „Подсметки“ в „Съпоставяне“ › „Сметки“; ако е вярно, приемете бележката.",
                    $"The sub-accounts of {at} are reported as {wen}, but {pen}. Check the NRA account and the 'Sub-accounts' column under 'Mapping' › 'Accounts'; if it is right, acknowledge the finding.",
                    at, "NraAccount", map.NraAccount, key: $"SA-B-ACC-PARTY|{at}|{map.NraAccount}|{map.Analytics}");
            }
            if (AccountAdvice.WrongSide(type, open, close) is { } s && _doubted.Add("side|" + at))
            {
                var (tbg, ten) = AccountAdvice.TypeName(type);
                var (sbg, sen) = s.Balance < 0 ? ("кредитно", "a credit") : ("дебитно", "a debit");
                var (when, whenEn) = s.Closing ? ("в края на месеца", "closing") : ("в началото на месеца", "opening");
                Issues.Warning("SA-B-ACC-SIDE",
                    $"Сметка {key} е {tbg}, а салдото ѝ {when} е {sbg} ({F(Math.Abs(s.Balance))}). Ако салдото ѝ може да е и дебитно, и кредитно, видът ѝ е „активно-пасивна“ — сменете го в „Съпоставяне“ › „Сметки“; иначе проверете сметката по НАП или приемете бележката.",
                    $"Account {key} is {ten}, but its {whenEn} balance is {sen} ({F(Math.Abs(s.Balance))}). If its balance can be either, its type is 'Bifunctional' — change it under 'Mapping' › 'Accounts'; otherwise check the NRA account or acknowledge the finding.",
                    at, "AccountType", type, key: $"SA-B-ACC-SIDE|{at}|{type}");
            }
        }

        // ------------------------------------------------------------------ invoices

        private sealed record Part(VatColumn Column, string? TaxCode, decimal? Rate, decimal Base, decimal Vat);

        private sealed record DraftLine(string Account, string? Sub, decimal Amount, JournalLine? Source, InvoiceLineData? Imported, Part? Part)
        {
            public decimal Vat { get; set; }
            public Part? Part { get; set; } = Part;
        }

        private JournalArticle? PickArticle(IEnumerable<JournalArticle> candidates, bool sales)
        {
            var list = candidates.ToList();
            if (list.Count <= 1) return list.FirstOrDefault();
            var vat = sales ? "4532" : "4531";
            return list.OrderByDescending(a => a.Posted is { } p && p.Year == _year && p.Month == _month)
                .ThenByDescending(a => a.Lines.Any(l => l.Account.StartsWith(vat, StringComparison.Ordinal)))
                .ThenByDescending(a => a.Lines.Any(l => sales ? _maps.IsCustomerAccount(l.Account) : _maps.IsSupplierAccount(l.Account)))
                .First();
        }

        /// <summary>The settlement lines (customer / supplier account, else cash, else the other side) and the base lines (the rest, without VAT accounts).</summary>
        private (List<JournalLine> Settlement, List<JournalLine> Base) SplitArticle(JournalArticle a, bool sales)
        {
            var nonVat = a.Lines.Where(l => l.Amount != 0 && !l.Account.StartsWith("453", StringComparison.Ordinal)).ToList();
            var settlement = nonVat.Where(l => sales ? _maps.IsCustomerAccount(l.Account) : _maps.IsSupplierAccount(l.Account)).ToList();
            if (settlement.Count == 0) settlement = nonVat.Where(l => l.Account.StartsWith("50", StringComparison.Ordinal)).ToList();
            if (settlement.Count == 0) settlement = nonVat.Where(l => sales ? l.IsDebit : !l.IsDebit).ToList();
            return (settlement, nonVat.Except(settlement).ToList());
        }

        private decimal? RateOf(string? taxCode, decimal? fallback)
        {
            if (taxCode is null) return fallback;
            var item = _r.Find(ListNames.TaxCodes, taxCode);
            return item?.Rate ?? fallback;
        }

        private List<Part> Parts(VatLedgerRow row, bool sales, string? overrideCode)
        {
            var parts = new List<Part>();
            var columns = _maps.Columns(sales).ToList();
            foreach (var c in columns)
            {
                var amount = row.Amount(c.Column);
                if (amount == 0) continue;
                var code = overrideCode ?? c.TaxCode;
                var rate = overrideCode is not null ? RateOf(overrideCode, c.Rate) : c.Rate;
                switch (c.Role)
                {
                    case VatColumnRole.Base:
                    case VatColumnRole.BaseWithVat:
                        parts.Add(new Part(c, code, rate, amount, 0m));
                        break;
                    case VatColumnRole.VatOnly:
                        parts.Add(new Part(c, code, rate, rate is > 0 ? Round2(amount / rate.Value) : 0m, amount));
                        break;
                }
            }
            // The VAT of a column shared by several bases (13 and 14 → 15) is split by base × rate.
            foreach (var g in parts.Where(p => p.Column.Role == VatColumnRole.Base && p.Column.VatColumnRef is not null).GroupBy(p => p.Column.VatColumnRef!).ToList())
            {
                var total = row.Amount(g.Key);
                var items = g.ToList();
                var weights = items.Select(p => p.Base * (p.Rate ?? 0m)).ToList();
                var sum = weights.Sum();
                decimal given = 0;
                for (var i = 0; i < items.Count; i++)
                {
                    var vat = i == items.Count - 1 ? total - given : sum == 0 ? 0 : Round2(total * weights[i] / sum);
                    given += vat;
                    parts[parts.IndexOf(items[i])] = items[i] with { Vat = vat };
                }
            }
            return parts;
        }

        /// <summary>Splits <paramref name="total"/> over the lines in proportion to their amounts; the rounding difference goes to the largest line.</summary>
        private static void Spread(IReadOnlyList<DraftLine> lines, decimal total)
        {
            if (lines.Count == 0) return;
            var sum = lines.Sum(l => l.Amount);
            decimal given = 0;
            foreach (var l in lines)
            {
                l.Vat = sum == 0 ? 0 : Round2(total * l.Amount / sum);
                given += l.Vat;
            }
            var largest = lines.OrderByDescending(l => Math.Abs(l.Amount)).First();
            largest.Vat += total - given;
        }

        private Dictionary<string, List<JournalArticle>>? _articlesBySub;

        /// <summary>
        /// Accounts for a document with only VAT postings: header = the party's supplier (or customer) settlement account;
        /// line = the base account of the party's invoice with the same base, else the base account the party's documents
        /// use most, else the VAT account of the side.
        /// </summary>
        private (string? Header, string Line, string? LineSub, string How) ProtocolAccounts(PartyRecord party, bool sales, decimal ledgerBase, DateOnly? date)
        {
            _articlesBySub ??= _set.Articles
                .SelectMany(a => a.Lines.Where(l => l.SubCode is not null && _maps.IsPartyAccount(l.Account)).Select(l => (Key: $"{l.Account}/{l.SubCode}", Article: a)))
                .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Select(x => x.Article).Distinct().ToList(), StringComparer.Ordinal);
            var vatAccount = sales ? "4532" : "4531";
            var subs = _maps.SubKeysOf(party).ToList();
            var settlementSubs = subs.Where(k => _maps.IsSupplierAccount(k[..k.IndexOf('/')])).ToList();
            if (settlementSubs.Count == 0) settlementSubs = subs;
            var header = settlementSubs.Select(k => k[..k.IndexOf('/')]).GroupBy(a => a).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            var articles = settlementSubs.SelectMany(k => _articlesBySub.GetValueOrDefault(k) ?? new List<JournalArticle>()).Distinct().ToList();
            var candidates = new List<(JournalArticle Article, List<JournalLine> Base)>();
            // Only the party's invoices and notes (payments would bring the bank account).
            foreach (var a in articles.Where(a => a.DocCode is 1 or 2 or 3))
            {
                var (settlement, baseLines) = SplitArticle(a, sales: false);
                baseLines = baseLines.Where(l => !l.Account.StartsWith("50", StringComparison.Ordinal)).ToList();
                if (settlement.Count > 0 && baseLines.Count > 0) candidates.Add((a, baseLines));
            }
            var same = candidates.Where(c => Math.Abs(c.Base.Sum(l => l.IsDebit ? l.Amount : -l.Amount) - ledgerBase) <= 0.01m)
                .OrderBy(c => date is { } d && c.Article.DocDate is { } ad ? Math.Abs(ad.DayNumber - d.DayNumber) : int.MaxValue).FirstOrDefault();
            if (same.Article is not null)
            {
                var line = same.Base.OrderByDescending(l => Math.Abs(l.Amount)).First();
                return (header, line.Account, line.SubCode, $"{same.Article.DocName} {same.Article.DocNumber}");
            }
            var most = candidates.SelectMany(c => c.Base).GroupBy(l => (l.Account, l.SubCode)).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (most is not null) return (header, most.Key.Account, most.Key.SubCode, $"{most.Key.Account}{(most.Key.SubCode is null ? "" : "/" + most.Key.SubCode)}");
            return (header ?? vatAccount, vatAccount, null, vatAccount);
        }

        private bool ZeroProductAllowed(string account, bool sales, string? invoiceType)
        {
            if (sales) return invoiceType is "81" or "82" or "09";
            // Purchases: expenses and fixed assets that are not stock (the NRA guidance).
            return account.StartsWith('6') || account.StartsWith('2') || account.StartsWith("4", StringComparison.Ordinal) || invoiceType == "09";
        }

        private void Invoices(bool sales)
        {
            var ledger = sales ? _set.SalesLedgerFor(_year, _month) : _set.PurchaseLedgerFor(_year, _month);
            var title = sales ? "дневника за продажби" : "дневника за покупки";
            var titleEn = sales ? "sales ledger" : "purchase ledger";
            if (ledger is null)
            {
                Issues.Warning("SA-B-NOLEDGER", $"Няма {title} за {_month:00}.{_year} — фактурите {(sales ? "за продажби" : "за покупки")} няма да бъдат подадени. Импортирайте дневника.",
                    $"There is no {titleEn} for {_month:00}.{_year} — the {(sales ? "sales" : "purchase")} invoices will not be reported. Import the ledger.",
                    key: $"SA-B-NOLEDGER|{(sales ? "S" : "P")}|{_year}{_month:00}");
                return;
            }
            var section = sales ? _f.SourceDocuments.SalesInvoices : _f.SourceDocuments.PurchaseInvoices;
            var index = _set.Articles.Where(a => a.DocNumber is not null).ToLookup(a => (SourceChecks.DocNumberKey(a.DocNumber), a.DocDate));
            var imported = _data.InvoiceLines.Where(l => l.Side == (sales ? "S" : "P")).ToLookup(l => (SourceChecks.DocNumberKey(l.DocNumber), (DateOnly?)l.DocDate));
            var side = sales ? "S" : "P";
            var fromColumns = new List<string>();
            var protocols = new List<string>();
            var noGl = new List<string>();
            var otherMonth = new List<string>();
            var importedDiff = new List<string>();
            var codeReplaced = new List<string>();
            var importedUnused = new List<string>();
            foreach (var row in ledger.Rows)
            {
                var docKey = SourceChecks.DocNumberKey(row.DocNumber);
                var decisionKey = TaxDecisionKey(sales, row.DocNumber, row.DocDate);
                var decision = _maps.Resolution(decisionKey);
                var overrideCode = decision is { Action: "value" } && decision.Value.Trim().Length > 0 ? decision.Value.Trim() : null;
                var parts = Parts(row, sales, overrideCode);
                if (overrideCode is null && parts.Any(p => OpenQuestions.UnconfirmedColumns.Contains($"{(sales ? "sales" : "purchases")}:{p.Column.Column}") &&
                                                           !_maps.HasColumnOverride($"{(sales ? "sales" : "purchases")}:{p.Column.Column}")))
                    Open("Q1", row.DocNumber ?? docKey);
                if (parts.Count == 0)
                {
                    Issues.Info("SA-B-INV-EMPTY", $"{row.DocTypeName} № {row.DocNumber} от {row.DocDate:dd.MM.yyyy}: няма суми в колоните с данъчна основа — не се подава като фактура.",
                        $"{row.DocTypeName} no. {row.DocNumber} of {row.DocDate:dd.MM.yyyy}: no amounts in the tax base columns — not reported as an invoice.", row.SourceRef, null, row.DocNumber);
                    continue;
                }
                foreach (var p in parts.Where(p => p.Column.Role == VatColumnRole.Base && p.Column.VatColumnRef is not null && p.Vat == 0 && p.Base != 0 && overrideCode is null))
                    Issues.Warning("SA-B-NOVAT",
                        $"{title}: {row.DocTypeName} № {row.DocNumber} ({row.PartyName}): основа {F(p.Base)} в колона {p.Column.Column} (код {p.TaxCode}), но без ДДС в колона {p.Column.VatColumnRef}. Изберете точния данъчен код като решение по тази бележка.",
                        $"{titleEn}: {row.DocTypeName} no. {row.DocNumber} ({row.PartyName}): base {F(p.Base)} in column {p.Column.Column} (code {p.TaxCode}) but no VAT in column {p.Column.VatColumnRef}. Choose the right tax code as the decision on this finding.",
                        row.SourceRef, p.Column.Column, F(p.Base), key: decisionKey);
                foreach (var p in parts.Where(p => p.TaxCode is null))
                    Issues.Error("SA-B-NOCODE", $"Колона {p.Column.Column} на {title} няма данъчен код — задайте го в „Съпоставяне“ › „Колони на дневниците“.",
                        $"Column {p.Column.Column} of the {titleEn} has no tax code — set it under 'Mapping' › 'Ledger columns'.", row.SourceRef, p.Column.Column, key: $"SA-B-NOCODE|{side}|{p.Column.Column}");

                var article = PickArticle(index[(docKey, row.DocDate)], sales);
                var (settlement, baseLines) = article is null ? (new List<JournalLine>(), new List<JournalLine>()) : SplitArticle(article, sales);
                var headerAccount = settlement.FirstOrDefault()?.Account;
                var headerKey = headerAccount is null ? null : _maps.TaxpayerAccount(headerAccount, null);

                // Party.
                PartyRecord? party = null;
                var facts = MappingSuggester.ReadId(row.PartyId, _r);
                if (facts is not { IsPlaceholder: true, InternalCode.Length: 0 }) party = _maps.Party(PartyKinds.Id, row.PartyId);
                party ??= _maps.Party(PartyKinds.Name, SourceText.NameKey(row.PartyName));
                var partySub = settlement.FirstOrDefault(l => l.SubCode is not null && _maps.IsPartyAccount(l.Account));
                if (party is null && partySub is not null) party = PartyForSub(partySub.Account, partySub.SubCode!);
                if (party is null)
                {
                    var adhocKey = "ledger:" + (PartyKinds.IdKey(row.PartyId) ?? SourceText.NameKey(row.PartyName));
                    if (!_adhoc.TryGetValue(adhocKey, out party))
                    {
                        party = new PartyRecord { Name = row.PartyName ?? row.PartyId ?? "?" };
                        if (facts is not null) MappingSuggester.Apply(party, facts);
                        if (party.InternalCode.Length == 0 && party.Registration.Length == 0 && party.Vat.Length == 0) party.InternalCode = $"{side}{row.Seq}";
                        _adhoc[adhocKey] = party;
                    }
                }

                // Only VAT postings (protocols, customs declarations): the accounts come from the party's own invoices.
                string? protocolLineAccount = null, protocolLineSub = null;
                if (article is not null && settlement.Count == 0 && baseLines.Count == 0 || article is null)
                {
                    var ledgerBase = parts.Where(p => p.Column.Role != VatColumnRole.VatOnly).Sum(p => p.Base);
                    var (header, lineAccount, lineSub, how) = ProtocolAccounts(party, sales, ledgerBase, row.DocDate);
                    headerAccount = header;
                    headerKey = header is null ? null : _maps.TaxpayerAccount(header, null);
                    protocolLineAccount = lineAccount;
                    protocolLineSub = lineSub;
                    protocols.Add($"{row.DocNumber} ({how})");
                    Open("Q2", $"{side} {row.DocNumber}");
                }

                // Lines: the imported invoice lines, else the journal lines, else one line per ledger column.
                var drafts = new List<DraftLine>();
                var importedLines = imported[(docKey, row.DocDate)].OrderBy(l => l.LineNo).ToList();
                var signFor = (JournalLine l) => sales ? (l.IsDebit ? -l.Amount : l.Amount) : (l.IsDebit ? l.Amount : -l.Amount);
                var importedRejected = false;
                if (importedLines.Count > 0)
                {
                    // Each line goes to one of the document's ledger columns — the one with its tax code, or the only
                    // one — and the ledger's VAT is spread over the lines of its column. A line that fits no column, or a
                    // column left without lines, would lose VAT: then the workbook's lines are not used for the document.
                    var only = parts.Count == 1 ? parts[0] : null;
                    var unplaced = new List<string>();
                    var replaced = new List<string>();
                    foreach (var il in importedLines)
                    {
                        // The account as written in the workbook: "7022" or "602/4"; empty = the article's (or the protocol's) account.
                        string acc;
                        string? sub;
                        var slash = il.Account.IndexOf('/');
                        if (il.Account.Length > 0) (acc, sub) = slash > 0 ? (il.Account[..slash], il.Account[(slash + 1)..]) : (il.Account, null);
                        else if (protocolLineAccount is not null) (acc, sub) = (protocolLineAccount, protocolLineSub);
                        else if (baseLines.FirstOrDefault() is { } first) (acc, sub) = (first.Account, first.SubCode);
                        else (acc, sub) = (headerAccount ?? "", null);
                        var amount = il.Amount ?? Round2((il.Quantity ?? 0) * (il.UnitPrice ?? 0));
                        var part = il.TaxCode.Length > 0 ? parts.FirstOrDefault(p => p.TaxCode == il.TaxCode) : null;
                        if (part is null && only is not null)
                        {
                            part = only;
                            if (il.TaxCode.Length > 0) replaced.Add($"{il.TaxCode} → {only.TaxCode ?? "?"}");
                        }
                        if (part is null) unplaced.Add($"{il.LineNo}: {(il.TaxCode.Length > 0 ? il.TaxCode : "—")}");
                        drafts.Add(new DraftLine(acc, sub, amount, null, il, part));
                    }
                    var empty = parts.Where(p => (p.Base != 0 || p.Vat != 0) && !drafts.Any(d => ReferenceEquals(d.Part, p))).ToList();
                    if (unplaced.Count > 0 || empty.Count > 0)
                    {
                        var why = unplaced.Select(u => "#" + u)
                            .Concat(empty.Select(p => $"{p.TaxCode ?? "?"}: 0 ≠ {F(p.Base)}"));
                        importedUnused.Add($"{row.DocNumber} ({string.Join(", ", why)})");
                        drafts.Clear();
                        importedRejected = true;
                    }
                    else
                    {
                        if (replaced.Count > 0) codeReplaced.Add($"{row.DocNumber} ({string.Join(", ", replaced.Distinct())})");
                        var off = parts.Select(p => (Part: p, Sum: drafts.Where(d => ReferenceEquals(d.Part, p)).Sum(d => d.Amount)))
                            .Where(x => Math.Abs(x.Sum - x.Part.Base) > 0.01m).ToList();
                        if (off.Count > 0)
                            importedDiff.Add(parts.Count == 1
                                ? $"{row.DocNumber} ({F(off[0].Sum)} ≠ {F(off[0].Part.Base)})"
                                : $"{row.DocNumber} ({string.Join(", ", off.Select(x => $"{x.Part.TaxCode ?? "?"}: {F(x.Sum)} ≠ {F(x.Part.Base)}"))})");
                    }
                }
                if (drafts.Count == 0 && baseLines.Count > 0 && Math.Abs(baseLines.Sum(signFor) - parts.Where(p => p.Column.Role != VatColumnRole.VatOnly).Sum(p => p.Base)) <= 0.01m)
                {
                    var bases = parts.Where(p => p.Column.Role != VatColumnRole.VatOnly).ToList();
                    var lines = baseLines.Select(l => new DraftLine(l.Account, l.SubCode, signFor(l), l, null, bases.Count == 1 ? bases[0] : null)).ToList();
                    if (bases.Count > 1)
                    {
                        // Several tax codes: each column must match the sum of one or more whole lines; else the ledger columns are used.
                        var free = lines.ToList();
                        foreach (var p in bases)
                        {
                            var hit = free.FirstOrDefault(l => Math.Abs(l.Amount - p.Base) <= 0.01m);
                            if (hit is null) break;
                            hit.Part = p;
                            free.Remove(hit);
                        }
                        if (free.Count > 0 || lines.Any(l => l.Part is null)) lines.Clear();
                    }
                    drafts.AddRange(lines);
                    foreach (var p in parts.Where(p => p.Column.Role == VatColumnRole.VatOnly))
                        drafts.Add(new DraftLine(baseLines[0].Account, baseLines[0].SubCode, p.Base, null, null, p));
                }
                if (drafts.Count == 0)
                {
                    var largest = baseLines.OrderByDescending(l => Math.Abs(l.Amount)).FirstOrDefault();
                    var lineAccount = protocolLineAccount ?? largest?.Account ?? headerAccount ?? "";
                    var lineSub = protocolLineAccount is not null ? protocolLineSub : largest?.SubCode;
                    foreach (var p in parts)
                        drafts.Add(new DraftLine(lineAccount, lineSub, p.Base, null, null, p));
                    if (protocolLineAccount is null && !importedRejected)
                    {
                        var ledgerBase = parts.Where(p => p.Column.Role != VatColumnRole.VatOnly).Sum(p => p.Base);
                        fromColumns.Add(baseLines.Count == 0 ? $"{row.DocNumber} ({ReportReader.F(ledgerBase)} / 0 lines)"
                            : $"{row.DocNumber} ({ReportReader.F(ledgerBase)} ≠ {ReportReader.F(baseLines.Sum(signFor))})");
                    }
                }
                // VAT per line: each column's VAT spread over its lines.
                foreach (var g in drafts.Where(d => d.Part is not null).GroupBy(d => d.Part!))
                    Spread(g.ToList(), g.Key.Vat);

                var invoiceType = row.DocType ?? VatColumns.DocTypeFromJournalCode(article?.DocCode);
                if (invoiceType is null)
                {
                    invoiceType = "01";
                    Issues.Warning("SA-B-INVTYPE", $"Видът на документ „{row.DocTypeName}“ № {row.DocNumber} не е разпознат — подава се 01 (фактура).",
                        $"The type of document '{row.DocTypeName}' no. {row.DocNumber} was not recognised — 01 (invoice) is reported.", row.SourceRef, "2", row.DocTypeName,
                        key: $"SA-B-INVTYPE|{side}|{docKey}|{row.DocDate:yyyyMMdd}");
                }
                var headerNra = headerKey is not null ? Nra(headerKey) : null;
                var ownParty = sales && invoiceType is "81" or "82";
                var info = new InvoiceParty();
                if (!ownParty)
                {
                    info.ID = sales ? CustomerId(party, headerNra) : SupplierId(party, headerNra);
                    info.Name = Short(party.Name, 256);
                    info.BillingAddress = AddressOf(party);
                }

                var invoice = new Invoice
                {
                    InvoiceNo = Short(row.DocNumber, 70),
                    CustomerInfo = sales ? info : null,
                    SupplierInfo = sales ? null : info,
                    AccountID = headerNra,
                    Period = _month,
                    PeriodYear = _year,
                    InvoiceDate = row.DocDate,
                    InvoiceType = invoiceType,
                    SelfBillingIndicator = "N",
                    GLPostingDate = article?.Posted is { } posted ? DateOnly.FromDateTime(posted) : null,
                    TransactionID = article?.Key,
                    SourceRef = row.SourceRef,
                };
                if (article is null) noGl.Add($"{row.DocNumber} ({row.PartyName})");
                else if (!_glTransactions.Contains(article.Key)) otherMonth.Add($"{row.DocNumber} → {article.Posted:MM.yyyy}");

                var n = 1;
                foreach (var d in drafts)
                {
                    var lineKey = d.Account.Length > 0 ? _maps.TaxpayerAccount(d.Account, d.Sub) : headerKey ?? "";
                    var importedCode = d.Imported is { ProductCode.Length: > 0 } ? d.Imported.ProductCode.Trim() : null;
                    var product = importedCode is not null ? _maps.ProductByCode(importedCode) : _maps.Product(d.Account, d.Sub);
                    var code = importedCode ?? product?.ProductCode;
                    if (importedCode is not null && importedCode != "0" && product is null && _unknownProducts.Add(importedCode))
                        _result.UnknownProducts[importedCode] = (d.Account.Length == 0 ? "" : d.Sub is null ? d.Account : $"{d.Account}/{d.Sub}", d.Imported?.Description?.Trim() ?? "");
                    if (string.IsNullOrWhiteSpace(code))
                    {
                        var missingKey = d.Sub is not null && _maps.AnalyticsOf(d.Account) == Analytics.Split ? $"{d.Account}/{d.Sub}" : d.Account.Length > 0 ? d.Account : "?";
                        if (ZeroProductAllowed(d.Account, sales, invoiceType)) code = "0";
                        else _missingProduct[missingKey] = _missingProduct.GetValueOrDefault(missingKey) + 1;
                    }
                    if (product is not null && !string.IsNullOrWhiteSpace(code) && code != "0") _products.TryAdd(code!, product);
                    decimal? quantity = d.Imported?.Quantity;
                    decimal? price = d.Imported?.UnitPrice;
                    if (quantity is null && d.Source is { Quantity: { } q } && q != 0 && Map(lineKey)?.QuantityMeaning == "quantity")
                    {
                        quantity = Math.Abs(q);
                        price = Round2(Math.Abs(d.Amount) / quantity.Value);
                    }
                    if (quantity is null && _data.Client.Options.QuantityOneWhenUnknown)
                    {
                        Open("Q3", $"{side} {row.DocNumber}");
                        quantity = 1;
                        price = Math.Abs(d.Amount);
                    }
                    if (quantity is null) _missingQuantity++;
                    if (quantity is not null && price is null && quantity != 0) price = Round2(Math.Abs(d.Amount) / quantity.Value);
                    var description = Short(d.Imported?.Description, 256) ?? Short(product?.Description, 256) ?? Short(d.Source?.Comment ?? d.Source?.Operation, 256)
                                      ?? Short(NameOf(lineKey), 256) ?? row.Description;
                    var line = new InvoiceLine
                    {
                        LineNumber = (n++).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        AccountID = lineKey.Length > 0 ? Nra(lineKey) : null,
                        ProductCode = code,
                        ProductDescription = Short(d.Imported?.Description ?? product?.Description, 256),
                        Quantity = quantity,
                        InvoiceUOM = Null(d.Imported?.Uom) ?? Null(product?.Uom),
                        UnitPrice = price,
                        TaxPointDate = row.DocDate,
                        Description = description,
                        InvoiceLineAmount = d.Source is not null ? Money(d.Amount, d.Source, Map(lineKey)) : new Amount(d.Amount, "EUR", d.Amount, 1m),
                        DebitCreditIndicator = "D",
                        SourceRef = d.Source?.SourceRef ?? row.SourceRef,
                    };
                    if (d.Part is { } p)
                        line.TaxInformation.Add(new TaxInformation
                        {
                            TaxType = "100",
                            TaxCode = p.TaxCode,
                            TaxPercentage = p.Rate is { } rate ? rate * 100m : null,
                            TaxBase = d.Amount,
                            TaxAmount = new Amount(d.Vat, "EUR", d.Vat, 1m),
                        });
                    invoice.Lines.Add(line);
                    if (row.DocDate is { } docDate)
                        _result.InvoiceLines.Add(new InvoiceLineExport(new InvoiceLineData
                        {
                            Side = side,
                            DocNumber = row.DocNumber ?? docKey,
                            DocDate = docDate,
                            LineNo = n - 1,
                            Account = d.Account.Length == 0 ? "" : d.Sub is null ? d.Account : $"{d.Account}/{d.Sub}",
                            ProductCode = code ?? "",
                            Description = description ?? "",
                            Quantity = quantity,
                            Uom = line.InvoiceUOM ?? "",
                            UnitPrice = price,
                            Amount = d.Amount,
                            TaxCode = d.Part?.TaxCode ?? "",
                        }, row.PartyName ?? party.Name, row.DocTypeName ?? "")
                        {
                            SourceRef = line.SourceRef,
                            DocumentRef = row.SourceRef,
                            PartyId = ownParty ? 0 : party.Id,
                            Stored = d.Imported,
                        });
                }
                var net = invoice.Lines.Sum(l => l.InvoiceLineAmount?.Value ?? 0m);
                var tax = invoice.Lines.SelectMany(l => l.TaxInformation).Sum(t => t.TaxAmount?.Value ?? 0m);
                invoice.DocumentTotals = new DocumentTotals { NetTotal = net, GrossTotal = net + tax };
                section.Invoices.Add(invoice);
            }
            if (sales) _result.SalesInvoices = section.Invoices.Count;
            else _result.PurchaseInvoices = section.Invoices.Count;
            if (fromColumns.Count > 0)
                Issues.Info("SA-B-INV-COLS",
                    $"{fromColumns.Count} документа от {title}: редовете са по колоните на дневника, защото статията няма редове с основа или сумите им не съвпадат с дневника (дневник ≠ статия): {ReportReader.Examples(fromColumns, 8)}.",
                    $"{fromColumns.Count} documents of the {titleEn}: the lines follow the ledger columns, because the article has no base lines or their amounts differ from the ledger (ledger ≠ article): {ReportReader.Examples(fromColumns, 8)}.",
                    ledger.FileName);
            if (protocols.Count > 0)
                Issues.Info("SA-B-PROTOCOL",
                    $"{protocols.Count} документа от {title} са само с ДДС записвания (протоколи, митнически декларации): сметката на фактурата е разчетната сметка на контрагента, сметката на редовете — от фактурата на контрагента със същата основа или най-често използваната от него сметка. Прегледайте: {ReportReader.Examples(protocols, 8)}.",
                    $"{protocols.Count} documents of the {titleEn} have only VAT postings (protocols, customs declarations): the invoice account is the party's settlement account, the line account comes from the party's invoice with the same base or the account it uses most. Please review: {ReportReader.Examples(protocols, 8)}.",
                    ledger.FileName, key: $"SA-B-PROTOCOL|{side}|{_year}{_month:00}");
            if (noGl.Count > 0)
                Issues.Error("SA-B-INV-NOGL",
                    $"{noGl.Count} документа от {title} нямат статия в хронологията — всяка фактура трябва да сочи статия от главната книга: {ReportReader.Examples(noGl, 8)}.",
                    $"{noGl.Count} documents of the {titleEn} have no journal article — every invoice must point to a general ledger entry: {ReportReader.Examples(noGl, 8)}.",
                    ledger.FileName, key: $"SA-B-INV-NOGL|{side}|{_year}{_month:00}");
            if (codeReplaced.Count > 0)
                Issues.Warning("SA-B-INV-IMPCODE",
                    $"{codeReplaced.Count} документа от {title}: импортиран ред е с данъчен код, който документът няма в дневника — използван е кодът от дневника (файл → дневник): {ReportReader.Examples(codeReplaced, 8)}. Ако дневникът е верен, поправете кода във файла за редове на фактурите.",
                    $"{codeReplaced.Count} documents of the {titleEn}: an imported line has a tax code the document does not have in the ledger — the ledger's code is used (workbook → ledger): {ReportReader.Examples(codeReplaced, 8)}. If the ledger is right, correct the code in the invoice lines workbook.",
                    ledger.FileName, key: $"SA-B-INV-IMPCODE|{side}|{_year}{_month:00}");
            if (importedUnused.Count > 0)
                Issues.Warning("SA-B-INV-IMPTAX",
                    $"{importedUnused.Count} документа от {title}: импортираните редове не могат да се разпределят по колоните на документа в дневника (ред без колона или колона без редове), затова не са използвани — редовете са по хронологията или по колоните на дневника: {ReportReader.Examples(importedUnused, 8)}. Дайте на всеки ред данъчния код на една от колоните на документа и импортирайте файла отново.",
                    $"{importedUnused.Count} documents of the {titleEn}: the imported lines cannot be placed on the document's ledger columns (a line without a column or a column without lines), so they are not used — the lines follow the journal or the ledger columns: {ReportReader.Examples(importedUnused, 8)}. Give each line the tax code of one of the document's columns and import the workbook again.",
                    ledger.FileName, key: $"SA-B-INV-IMPTAX|{side}|{_year}{_month:00}");
            if (importedDiff.Count > 0)
                Issues.Warning("SA-B-INV-IMPSUM",
                    $"{importedDiff.Count} документа от {title}: сумата на импортираните редове не е равна на основата в дневника (редове ≠ дневник): {ReportReader.Examples(importedDiff, 8)}. Поправете редовете във файла за редове на фактурите и го импортирайте отново.",
                    $"{importedDiff.Count} documents of the {titleEn}: the imported lines do not add up to the base in the ledger (lines ≠ ledger): {ReportReader.Examples(importedDiff, 8)}. Correct the lines in the invoice lines workbook and import it again.",
                    ledger.FileName, key: $"SA-B-INV-IMPSUM|{side}|{_year}{_month:00}");
            if (otherMonth.Count > 0)
                Issues.Warning("SA-B-INV-MONTH",
                    $"{otherMonth.Count} документа от {title} са осчетоводени в друг месец и статията им не е в този файл: {ReportReader.Examples(otherMonth, 8)}.",
                    $"{otherMonth.Count} documents of the {titleEn} were posted in another month, so their entry is not in this file: {ReportReader.Examples(otherMonth, 8)}.",
                    ledger.FileName, key: $"SA-B-INV-MONTH|{side}|{_year}{_month:00}");
        }

        // ------------------------------------------------------------------ payments

        private static bool IsCash(string account) => account.StartsWith("501", StringComparison.Ordinal) || account.StartsWith("502", StringComparison.Ordinal);

        private static bool IsBank(string account) => account.StartsWith("503", StringComparison.Ordinal) || account.StartsWith("504", StringComparison.Ordinal);

        /// <summary>The invoice a payment line settles: the other document with the same open item ("Партида").</summary>
        private string? InvoiceOfLot(JournalLine l, JournalArticle payment)
        {
            if (l.LotKey is null || !_lots.TryGetValue(l.LotKey, out var articles)) return null;
            return articles.Where(a => a.Key != payment.Key && a.DocCode is 1 or 2 or 3 or 9)
                .OrderBy(a => a.Posted).Select(a => a.DocNumber).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        }

        private void Payments()
        {
            var mixed = new List<string>();
            foreach (var a in _monthArticles.OrderBy(a => a.Posted).ThenBy(a => a.DocId).ThenBy(a => a.Article))
            {
                if (SourceChecks.IsVatClosing(a)) continue;
                var lines = a.Lines.Where(l => l.Amount != 0).ToList();
                var partyLines = lines.Where(l => _maps.IsPartyAccount(l.Account)).ToList();
                if (partyLines.Count == 0) continue;
                var cash = lines.Where(l => IsCash(l.Account)).ToList();
                var bank = lines.Where(l => IsBank(l.Account)).ToList();
                string method;
                if (cash.Count > 0 || bank.Count > 0)
                {
                    method = bank.Count >= cash.Count ? "03" : "01";
                    if (cash.Count > 0 && bank.Count > 0) mixed.Add(a.Key);
                }
                else if (partyLines.Count == lines.Count && partyLines.Any(l => _maps.IsCustomerAccount(l.Account)) && partyLines.Any(l => _maps.IsSupplierAccount(l.Account)))
                    method = "02";
                else continue;

                var expenses = lines.Where(l => l.Account.StartsWith('6')).Select(l => l.Account).Distinct().ToList();
                if (expenses.Count > 0) Open("Q7", $"{a.Key} ({string.Join(", ", expenses)})");

                var posted = DateOnly.FromDateTime(a.Posted!.Value);
                var payment = new Payment
                {
                    PaymentRefNo = Short(a.Key, 35),
                    Period = _month,
                    PeriodYear = _year,
                    TransactionID = a.Key,
                    TransactionDate = a.DocDate ?? posted,
                    PaymentMethod = method,
                    Description = Describe(a),
                    SystemID = Short(a.DocNumber, 18),
                    SourceRef = a.SourceRef,
                };
                var n = 1;
                foreach (var l in partyLines)
                {
                    var nra = Nra(l.Account);
                    var (customer, supplier) = LineParty(l, a, nra);
                    // D = money in, C = money out: a credit on the settlement account is money received.
                    var moneyIn = !l.IsDebit;
                    var amount = l.Amount;
                    if (amount < 0)
                    {
                        moneyIn = !moneyIn;
                        amount = -amount;
                    }
                    payment.Lines.Add(new PaymentLine
                    {
                        LineNumber = (n++).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        SourceDocumentID = Short(InvoiceOfLot(l, a), 35),
                        AccountID = nra,
                        CustomerID = customer,
                        SupplierID = supplier,
                        Description = Short(l.Comment ?? l.Operation, 256) ?? payment.Description,
                        DebitCreditIndicator = moneyIn ? "D" : "C",
                        PaymentLineAmount = Money(amount, l, Map(_maps.TaxpayerAccount(l.Account, l.SubCode))),
                        SourceRef = l.SourceRef,
                    });
                }
                _f.SourceDocuments.Payments.Payments.Add(payment);
            }
            _result.Payments = _f.SourceDocuments.Payments.Payments.Count;
            if (mixed.Count > 0)
                Issues.Info("SA-B-PAY-MIXED", $"{mixed.Count} статии са и с каса, и с банка — подават се като безкасово плащане (03): {ReportReader.Examples(mixed)}.",
                    $"{mixed.Count} articles have both cash and bank lines — reported as non-cash payments (03): {ReportReader.Examples(mixed)}.");
        }

        // ------------------------------------------------------------------ products

        private void Products()
        {
            foreach (var (code, p) in _products.OrderBy(p => p.Key, StringComparer.Ordinal))
                _f.MasterFiles.Products.Add(new Product
                {
                    ProductCode = code,
                    SourceRef = code,
                    GoodsServicesID = Null(p.GoodsServices),
                    ProductGroup = Null(p.ProductGroup),
                    Description = Short(p.Description, 256),
                    ProductCommodityCode = Null(p.CnCode),
                    UOMBase = Null(p.Uom),
                    UOMStandard = Null(p.Uom),
                    UOMToUOMBaseConversionFactor = 1m,
                });
            _result.Products = _products.Count;
            foreach (var (account, count) in _missingProduct) _result.MissingProducts[account] = count;
        }

        // ------------------------------------------------------------------ summary findings

        private void Summary()
        {
            var period = $"{_year}{_month:00}";
            if (_unmapped.Count > 0)
                Issues.Error("SA-B-NRA",
                    $"{_unmapped.Count} сметки нямат сметка по номенклатурата на НАП: {ReportReader.Examples(_unmapped, 15)}. Задайте я в „Съпоставяне“ › „Сметки“.",
                    $"{_unmapped.Count} accounts have no NRA account: {ReportReader.Examples(_unmapped, 15)}. Set it under 'Mapping' › 'Accounts'.", key: $"SA-B-NRA|{period}");
            if (_autoUsed.Count > 0)
                Issues.Warning("SA-B-ACC-AUTO",
                    $"{_autoUsed.Count} сметки не са записани при клиента и са съпоставени автоматично: {ReportReader.Examples(_autoUsed, 15)}. Импортирайте отчетите в „Импорт на отчети“, за да се запишат и прегледат.",
                    $"{_autoUsed.Count} accounts are not stored for the client and were mapped automatically: {ReportReader.Examples(_autoUsed, 15)}. Import the reports under 'Import reports' so they are stored and can be reviewed.");
            var unconfirmed = _unconfirmed.Where(a => !_autoUsed.Contains(a)).ToList();
            if (unconfirmed.Count > 0)
                Issues.Info("SA-B-ACC-CONF",
                    $"{unconfirmed.Count} сметки са по предложение и не са потвърдени: {ReportReader.Examples(unconfirmed, 15)}.",
                    $"{unconfirmed.Count} accounts use a suggestion that is not confirmed yet: {ReportReader.Examples(unconfirmed, 15)}.");
            var unlinked = _adhoc.Where(a => a.Key.StartsWith("sub:", StringComparison.Ordinal)).Select(a => $"{a.Key[4..]} {a.Value.Name}").ToList();
            if (unlinked.Count > 0)
                Issues.Warning("SA-B-PARTY-LINK",
                    $"{unlinked.Count} подсметки на клиенти/доставчици не са свързани с контрагент: {ReportReader.Examples(unlinked, 10)}. Импортирайте отчетите отново („Импорт на отчети“) — импортът създава липсващите контрагенти.",
                    $"{unlinked.Count} customer/supplier sub-accounts are not linked to a party: {ReportReader.Examples(unlinked, 10)}. Import the reports again ('Import reports') — the import creates the missing parties.");
            var ledgerParties = _adhoc.Where(a => a.Key.StartsWith("ledger:", StringComparison.Ordinal)).Select(a => a.Value.Name).ToList();
            if (ledgerParties.Count > 0)
                Issues.Warning("SA-B-INV-PARTY",
                    $"{ledgerParties.Count} контрагенти от дневниците не са записани при клиента: {ReportReader.Examples(ledgerParties, 10)}.",
                    $"{ledgerParties.Count} parties of the VAT ledgers are not stored for the client: {ReportReader.Examples(ledgerParties, 10)}.");
            if (_noAddress.Count > 0)
                Issues.Warning("SA-B-PARTY-ADDR",
                    $"{_noAddress.Count} контрагенти са без населено място или държава (задължителни в SAF-T): {ReportReader.Examples(_noAddress, 10)}. Попълнете ги в „Регистър на контрагенти“ — веднъж за всички клиенти — или в „Съпоставяне“ › „Контрагенти“.",
                    $"{_noAddress.Count} parties have no city or country (required in SAF-T): {ReportReader.Examples(_noAddress, 10)}. Fill them in under 'Counterparty register' — once for all clients — or under 'Mapping' › 'Parties'.");
            if (_testAddress.Count > 0)
                Issues.Warning("SA-B-TEST",
                    $"{_testAddress.Count} контрагенти са с тестови държава или населено място (червените бутони „ТЕСТ“): {ReportReader.Examples(_testAddress, 10)}. Файлът е само за проба — заменете ги с истинските или ги премахнете в „Регистър на контрагенти“.",
                    $"{_testAddress.Count} parties have a test country or city (the red TEST buttons): {ReportReader.Examples(_testAddress, 10)}. The file is for trying out only — replace them with the real ones or remove them under 'Counterparty register'.");
            if (_internalIds.Count > 0)
                Issues.Info("SA-B-PARTY-INT",
                    $"{_internalIds.Count} контрагенти нямат ЕИК, ЕГН или ДДС номер и се подават с вътрешен код (15…/14…): {ReportReader.Examples(_internalIds, 10)}.",
                    $"{_internalIds.Count} parties have no EIK, EGN or VAT number and are reported with an internal code (15…/14…): {ReportReader.Examples(_internalIds, 10)}.");
            if (_missingProduct.Count > 0)
                Issues.Warning("SA-B-PRODUCT",
                    $"Редове на фактури без продукт по сметки: {string.Join(", ", _missingProduct.OrderBy(p => p.Key, AccountComparer.Instance).Select(p => $"{p.Key} ({p.Value})"))}. Задайте продукт за сметката в „Съпоставяне“ › „Продукти“.",
                    $"Invoice lines without a product, by account: {string.Join(", ", _missingProduct.OrderBy(p => p.Key, AccountComparer.Instance).Select(p => $"{p.Key} ({p.Value})"))}. Set a product for the account under 'Mapping' › 'Products'.",
                    key: $"SA-B-PRODUCT|{period}");
            if (_unknownProducts.Count > 0)
                Issues.Warning("SA-B-PRODUCT-CODE",
                    $"Кодове на продукти от импортираните редове, които не са в продуктите на клиента: {ReportReader.Examples(_unknownProducts, 15)}. Добавете ги в „Съпоставяне“ › „Продукти“ или с файла за продукти (описание, вид, мярка, код по КН).",
                    $"Product codes of the imported invoice lines that are not in the client's products: {ReportReader.Examples(_unknownProducts, 15)}. Add them under 'Mapping' › 'Products' or with the products workbook (description, type, unit, CN code).",
                    key: $"SA-B-PRODUCT-CODE|{period}");
            if (_missingQuantity > 0)
                Issues.Warning("SA-B-QTY",
                    $"{_missingQuantity} реда на фактури са без количество и единична цена (отчетите ги нямат). Попълнете ги в „Месечен файл“ › „Редове на фактурите“ (или с файла за редовете на фактурите) или включете „Количество 1, когато липсва“ в „Клиенти“ › „Настройки“.",
                    $"{_missingQuantity} invoice lines have no quantity and unit price (the reports do not contain them). Fill them in under 'Monthly file' › 'Invoice lines' (or with the invoice lines workbook), or turn on 'Quantity 1 when unknown' under 'Clients' › 'Settings'.",
                    key: $"SA-B-QTY|{period}");
            if (_noCurrency.Count > 0)
                Issues.Warning("SA-B-CURRENCY",
                    $"Сметки с „Колич.“ като валутна сума, но без посочена валута: {ReportReader.Examples(_noCurrency, 10)}. Задайте валутата в „Съпоставяне“ › „Сметки“.",
                    $"Accounts where 'Колич.' is a currency amount but no currency is set: {ReportReader.Examples(_noCurrency, 10)}. Set the currency under 'Mapping' › 'Accounts'.");
            OpenQuestionFindings();
        }

        /// <summary>
        /// One warning per rule still in question (docs/For_Confirmation.md) that decided something in this file, with
        /// what it decided. Acknowledging it keeps it as information for the client (e.g. confirmed for this client).
        /// </summary>
        private void OpenQuestionFindings()
        {
            foreach (var name in _internalIds.Order(StringComparer.Ordinal)) Open("Q4", name);
            var notConfirmed = _unconfirmed.Concat(_autoUsed).Distinct().OrderBy(a => a, AccountComparer.Instance).ToList();
            foreach (var account in notConfirmed.Where(MappingSuggester.IsFiveDigitGroup)) Open("Q5", account);
            foreach (var a in _monthArticles.Where(a => !SourceChecks.IsVatClosing(a) && a.Lines.Any(l => l.Amount != 0 && l.Account.StartsWith("4536", StringComparison.Ordinal))))
                Open("Q8", a.DocNumber is { Length: > 0 } number ? $"{a.Key} ({number.Trim()})" : a.Key);
            foreach (var account in notConfirmed.Concat(_unmapped).Where(a => a.StartsWith("489", StringComparison.Ordinal)).Distinct()) Open("Q9", account);

            foreach (var q in OpenQuestions.All)
            {
                if (!_open.TryGetValue(q.Id, out var items) || items.Count == 0) continue;
                Issues.Warning($"SA-{q.Id}",
                    $"Непотвърдено ({q.Id} — {q.TitleBg}): {q.RuleBg} Засяга {items.Count}: {ReportReader.Examples(items, 8)}. Въпросът чака отговор от счетоводителите (docs/For_Confirmation.md).",
                    $"Not confirmed ({q.Id} — {q.TitleEn}): {q.RuleEn} Affects {items.Count}: {ReportReader.Examples(items, 8)}. The question awaits the accountants' answer (docs/For_Confirmation.md).",
                    key: $"SA-{q.Id}");
            }
        }
    }
}

/// <summary>Applies the client's decisions to findings: an acknowledged finding stays visible as information.</summary>
public static class Resolutions
{
    public const string Ignore = "ignore";
    public const string Value = "value";

    public static List<Issue> Apply(IEnumerable<Issue> issues, ClientMaps maps)
    {
        var result = new List<Issue>();
        foreach (var i in issues)
        {
            var r = i.Severity == Severity.Info ? null : maps.Resolution(i.Key);
            if (r is null) { result.Add(i); continue; }
            var note = r.Note.Length > 0 ? $" ({r.Note})" : "";
            var (bg, en) = r.Action == Value
                ? ($"[Решение: {r.Value}] {i.MessageBg}{note}", $"[Decision: {r.Value}] {i.MessageEn}{note}")
                : ($"[Прието] {i.MessageBg}{note}", $"[Acknowledged] {i.MessageEn}{note}");
            result.Add(i with { Severity = Severity.Info, MessageBg = bg, MessageEn = en });
        }
        return result;
    }
}
