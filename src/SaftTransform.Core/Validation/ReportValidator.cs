using System.Globalization;
using SaftTransform.Core.Building;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;

namespace SaftTransform.Core.Validation;

public sealed class ValidationOptions
{
    /// <summary>Allowed rounding difference for sums and reconciliations (EUR).</summary>
    public decimal Tolerance { get; set; } = 0.01m;

    /// <summary>At most this many messages per rule; the rest are summarised in one line.</summary>
    public int MaxPerRule { get; set; } = 100;

    public DateOnly Today { get; set; } = DateOnly.FromDateTime(DateTime.Today);
}

/// <summary>
/// Step 2 — business validation before the XML is built: mandatory values the XSD does not enforce,
/// NRA nomenclatures, party IDs, cross-references between sections, control totals and the
/// reconciliations and conventions from Appendix 2/3 and the NRA FAQ (v2, March 2026).
/// Run it after <see cref="ReportPreparer"/>; the zero structures it adds for empty sections are skipped.
/// </summary>
public static partial class ReportValidator
{
    public static IssueList Validate(AuditFile f, ReferenceData? reference = null, ValidationOptions? options = null)
    {
        var issues = new IssueList();
        Validate(f, reference ?? ReferenceData.Current, options ?? new ValidationOptions(), issues);
        return issues;
    }

    public static void Validate(AuditFile f, ReferenceData reference, ValidationOptions options, IssueList issues) =>
        new Run(f, reference, options, issues).Execute();

    private static readonly string[] CreditNoteTypes = { "03", "13", "23" };

    private sealed partial class Run
    {
        private readonly AuditFile _f;
        private readonly ReferenceData _r;
        private readonly ValidationOptions _o;
        private readonly IssueList _issues;
        private readonly string _own;
        private readonly DateOnly? _start, _end;
        private readonly Dictionary<string, (int Count, Severity Severity)> _perRule = new(StringComparer.Ordinal);

        // Built while validating master data, used by the transaction checks.
        private readonly HashSet<string> _customers = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _suppliers = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _owners = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Product> _products = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _glTx = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Marks header fields: <see cref="At"/> resolves them to the cell of the "Фирма" form.</summary>
        private const string HeaderSrc = "\u0001header";

        public Run(AuditFile f, ReferenceData r, ValidationOptions o, IssueList issues)
        {
            _f = f;
            _r = r;
            _o = o;
            _issues = issues;
            _own = f.OwnPartyId ?? "10";
            _start = f.Header.SelectionCriteria.EffectiveStart;
            _end = f.Header.SelectionCriteria.EffectiveEnd;
        }

        public void Execute()
        {
            Header();
            Owners();
            switch (_f.ReportType)
            {
                case ReportType.Monthly:
                    Accounts();
                    Parties();
                    Products();
                    GeneralLedger();
                    Invoices(sales: true);
                    Invoices(sales: false);
                    Payments();
                    CorrespondingAccounts();
                    TaxTable();
                    Uoms();
                    PartyBalances();
                    break;
                case ReportType.OnDemand:
                    Products();
                    MovementTypes();
                    PhysicalStock();
                    Movements();
                    TaxTable();
                    Uoms();
                    break;
                case ReportType.Annual:
                    Assets();
                    AssetTransactions();
                    break;
            }
            Summary();
        }

        // ------------------------------------------------------------------ reporting

        private void Add(Severity s, string code, string bg, string en, string? at, string? field = null, string? value = null)
        {
            var n = _perRule.TryGetValue(code, out var c) ? c.Count + 1 : 1;
            _perRule[code] = (n, n == 1 ? s : c.Severity);
            if (n <= _o.MaxPerRule) _issues.Add(s, code, bg, en, at, field, value);
        }

        private void Error(string code, string bg, string en, string? at, string? field = null, string? value = null) => Add(Severity.Error, code, bg, en, at, field, value);
        private void Warn(string code, string bg, string en, string? at, string? field = null, string? value = null) => Add(Severity.Warning, code, bg, en, at, field, value);
        private void Info(string code, string bg, string en, string? at, string? field = null, string? value = null) => Add(Severity.Info, code, bg, en, at, field, value);

        private void Summary()
        {
            foreach (var (code, (count, sev)) in _perRule.Where(kv => kv.Value.Count > _o.MaxPerRule))
                _issues.Add(sev, code, $"… и още {count - _o.MaxPerRule} съобщения от същия вид ({code}).",
                    $"… and {count - _o.MaxPerRule} more messages of the same kind ({code}).");
        }

        // ------------------------------------------------------------------ locations and labels

        private static string SheetName(string key) => Catalog.Get(key).Name;

        private static string Label(string sheetKey, string key, bool bg) =>
            Catalog.Get(sheetKey).Column(key) is { } c ? (bg ? c.Bg : c.En) : key;

        private string? At(string? sourceRef, string? key)
        {
            if (sourceRef == HeaderSrc)
                return key is not null && _f.Layout?.HeaderCells.TryGetValue(key, out var cell) == true ? cell : SheetName("Header");
            return _f.Layout?.Cell(sourceRef, key) ?? sourceRef;
        }

        private static bool IsPlaceholder(string? sourceRef) => ReportPreparer.IsPlaceholder(sourceRef);

        private static bool Blank(string? v) => string.IsNullOrWhiteSpace(v);

        private static string F(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Q(decimal v) => v.ToString("0.######", CultureInfo.InvariantCulture);

        /// <summary>A counterparty ID other than "0" and the company's own ID.</summary>
        private bool IsReal(string? id) => !Blank(id) && id!.Trim() != "0" && !string.Equals(id.Trim(), _own, StringComparison.OrdinalIgnoreCase);

        private bool InPeriod(DateOnly? d) => d is null || _start is null || _end is null || (d >= _start && d <= _end);

        // ------------------------------------------------------------------ generic checks

        /// <summary>Error when a mandatory text is empty (the XSD accepts empty text). True when filled.</summary>
        private bool Required(string? value, string? src, string sheetKey, string key)
        {
            if (!Blank(value)) return true;
            Error("REQ", $"Попълнете „{Label(sheetKey, key, true)}“.", $"Fill in '{Label(sheetKey, key, false)}'.", At(src, key), key);
            return false;
        }

        private bool RequiredValue<T>(T? value, string? src, string sheetKey, string key) where T : struct
        {
            if (value.HasValue) return true;
            Error("REQ", $"Попълнете „{Label(sheetKey, key, true)}“.", $"Fill in '{Label(sheetKey, key, false)}'.", At(src, key), key);
            return false;
        }

        private bool InList(string list, string? code, string? src, string sheetKey, string key, string rule, Severity severity = Severity.Error)
        {
            if (Blank(code)) return false;
            var c = code!.Trim();
            if (_r.Contains(list, c) || (FixedLists.All.TryGetValue(list, out var items) && items.Any(i => i.Code.Equals(c, StringComparison.OrdinalIgnoreCase))))
                return true;
            Add(severity, rule, $"„{Label(sheetKey, key, true)}“: стойността „{c}“ не е от номенклатурата.",
                $"'{Label(sheetKey, key, false)}': value '{c}' is not in the nomenclature.", At(src, key), key, c);
            return false;
        }

        /// <summary>Mandatory NRA account (NRA_Nom_Accounts).</summary>
        private bool Account(string? id, string? src, string sheetKey, string key)
        {
            if (!Required(id, src, sheetKey, key)) return false;
            if (_r.Contains(ListNames.Accounts, id)) return true;
            Error("ACC-NOM", $"Сметка „{id}“ не е в номенклатурата на сметките на НАП — посочете сметка от списъка (напр. 411, 401, 503, 70201).",
                $"Account '{id}' is not in the NRA chart-of-accounts nomenclature — choose an account from the list (e.g. 411, 401, 503, 70201).",
                At(src, key), key, id);
            return false;
        }

        /// <summary>Party ID syntax (10 + EIK, 11 + EU VAT …) and, when <paramref name="master"/> is given, its presence in the master list.</summary>
        private void Party(string? id, string? src, string sheetKey, string key, HashSet<string>? master, string masterSheetKey)
        {
            if (!Required(id, src, sheetKey, key)) return;
            var v = id!.Trim();
            // Your own ID ("10" + EIK) is checked once, with the company data (HDR-EIK).
            if (string.Equals(v, _own, StringComparison.OrdinalIgnoreCase)) return;
            var check = PartyId.Check(v);
            var label = Label(sheetKey, key, true);
            var labelEn = Label(sheetKey, key, false);
            if (!check.IsValid)
            {
                Error("PARTY-ID", $"„{label}“ = „{v}“: {check.ProblemBg}", $"'{labelEn}' = '{v}': {check.ProblemEn}", At(src, key), key, v);
                return;
            }
            if (check.ChecksumWarning)
                Warn("PARTY-CHK", $"„{label}“ = „{v}“: {check.ProblemBg}", $"'{labelEn}' = '{v}': {check.ProblemEn}", At(src, key), key, v);
            if (master is null || !IsReal(v) || master.Contains(v)) return;
            Error("PARTY-MF", $"„{v}“ липсва в лист „{SheetName(masterSheetKey)}“ — всеки контрагент от документите трябва да е в основните данни (ЧЗВ IV.2.4).",
                $"'{v}' is missing from the '{SheetName(masterSheetKey)}' sheet — every counterparty used in documents must be in the master data (FAQ IV.2.4).",
                At(src, key), key, v);
        }

        /// <summary>
        /// Customer and supplier of an entry or a general ledger line (GL.19/GL.20, GL.28/GL.29), by the NRA's notes: the
        /// party's ID and "0" in the other field, or the filer's own ID in both. The NRA rejects "0" in both, and the own ID
        /// is not in the master data, so it may not stand in one field only.
        /// </summary>
        private void PartyPair(string? customer, string? supplier, string? src, string key)
        {
            if (Blank(customer) || Blank(supplier)) return;
            var c = customer!.Trim();
            var s = supplier!.Trim();
            var ownC = string.Equals(c, _own, StringComparison.OrdinalIgnoreCase);
            var ownS = string.Equals(s, _own, StringComparison.OrdinalIgnoreCase);
            if (c == "0" && s == "0")
                Error("GL-PARTY-00", "Клиент и доставчик са „0“: без контрагент НАП изисква идентификатора на Вашата фирма и в двете полета.",
                    "Customer and supplier are both \"0\": without a party the NRA requires your company's ID in both fields.", At(src, key), key, s);
            else if (ownC != ownS)
                Error("GL-PARTY-OWN", "Идентификаторът на Вашата фирма се подава и в двете полета (клиент и доставчик) или в нито едно; при контрагент — неговият идентификатор и „0“ в другото поле.",
                    "Your company's ID goes into both fields (customer and supplier) or neither; with a party, its ID and \"0\" in the other field.", At(src, key), key, ownC ? s : c);
        }

        private void Address(Address a, string? src, string sheetKey, string prefix)
        {
            Required(a.City, src, sheetKey, prefix + "City");
            if (Required(a.Country, src, sheetKey, prefix + "Country")) Country(a.Country, src, sheetKey, prefix + "Country");
            if (!Blank(a.Region) && string.Equals(a.Country?.Trim(), "BG", StringComparison.OrdinalIgnoreCase) && !_r.Contains(ListNames.Regions, a.Region))
                Warn("ADDR-REGION", $"Област „{a.Region}“ не е код по ISO 3166-2:BG (напр. BG-22 за София-град).",
                    $"Region '{a.Region}' is not an ISO 3166-2:BG code (e.g. BG-22 for Sofia city).", At(src, prefix + "Region"), prefix + "Region", a.Region);
        }

        private void Country(string? code, string? src, string sheetKey, string key)
        {
            if (Blank(code) || _r.Contains(ListNames.Countries, code)) return;
            Error("ADDR-COUNTRY", $"„{code}“ не е двубуквен код на държава по ISO 3166-1 (напр. BG, DE, GR).",
                $"'{code}' is not a two-letter ISO 3166-1 country code (e.g. BG, DE, GR).", At(src, key), key, code);
        }

        private void TaxRegistration(TaxRegistration t, string? src, string sheetKey, string? registrationNumber)
        {
            var n = t.TaxRegistrationNumber?.Trim().Replace(" ", "");
            if (string.IsNullOrEmpty(n)) return;
            var at = At(src, "VatNumber");
            var prefix = n.Length >= 2 && char.IsAsciiLetter(n[0]) && char.IsAsciiLetter(n[1]) ? n[..2].ToUpperInvariant() : null;
            if (prefix is null)
                Warn("VAT-PREFIX", $"ДДС номер „{n}“ трябва да започва с кода на държавата (напр. BG{registrationNumber?.Trim()}).",
                    $"VAT number '{n}' must start with the country code (e.g. BG{registrationNumber?.Trim()}).", at, "VatNumber", n);
            else if (prefix == "BG")
            {
                var body = n[2..];
                var eik = registrationNumber?.Trim();
                if (!(body.Length is 9 or 10 && body.All(char.IsAsciiDigit)))
                    Warn("VAT-BG", $"Български ДДС номер „{n}“: BG + 9 или 10 цифри.", $"Bulgarian VAT number '{n}': BG + 9 or 10 digits.", at, "VatNumber", n);
                else if (body.Length == 9 && eik is not null && eik.Length is 9 or 13 && eik.All(char.IsAsciiDigit) && body != eik[..9])
                    Warn("VAT-EIK", $"ДДС номер {n} не съответства на ЕИК {eik}.", $"VAT number {n} does not match EIK {eik}.", at, "VatNumber", n);
            }
            else if (prefix == "GR")
                Warn("VAT-EL", "Гръцките ДДС номера започват с EL, не с GR.", "Greek VAT numbers start with EL, not GR.", at, "VatNumber", n);
            if (!Blank(t.TaxType)) InList(ListNames.VatTaxTypes, t.TaxType, src, sheetKey, "VatTaxType", "VAT-TYPE");
        }

        private void CompanyInfo(CompanyInfo c, string? src, string sheetKey)
        {
            Required(c.RegistrationNumber, src, sheetKey, "RegistrationNumber");
            if (Blank(c.Name) && Blank(c.NameLatin))
                Error("REQ", "Попълнете наименование (на кирилица или на латиница).", "Fill in the name (Cyrillic or Latin).", At(src, "Name"), "Name");
            if (c.Addresses.Count == 0)
                Error("REQ", "Попълнете адрес — населено място и държава са задължителни.", "Fill in the address — city and country are mandatory.", At(src, "City"), "City");
            foreach (var a in c.Addresses) Address(a, src, sheetKey, "");
            if (Required(c.RelatedParty, src, sheetKey, "RelatedParty") && c.RelatedParty!.Trim() is not ("Y" or "N"))
                Error("PARTY-RELATED", "Свързано лице: Y (да) или N (не).", "Related party: Y (yes) or N (no).", At(src, "RelatedParty"), "RelatedParty", c.RelatedParty);
            foreach (var t in c.TaxRegistrations) TaxRegistration(t, src, sheetKey, c.RegistrationNumber);
            foreach (var b in c.BankAccounts)
                if (!Blank(b.IBANNumber) && !Iban.IsValid(b.IBANNumber, IbanLength(b.IBANNumber)))
                    Warn("PARTY-IBAN", $"IBAN „{b.IBANNumber}“ е невалиден.", $"IBAN '{b.IBANNumber}' is invalid.", At(src, "IBANNumber"), "IBANNumber", b.IBANNumber);
        }

        private int? IbanLength(string? iban)
        {
            var v = iban?.Trim();
            return v is { Length: >= 2 } ? _r.Find(ListNames.IbanFormats, v[..2].ToUpperInvariant())?.Number : null;
        }

        /// <summary>The party ID should be derived from the registration number (10 + EIK, 11 + VAT …).</summary>
        private void PartyMatchesRegistration(string? id, CompanyInfo c, string? src, string key)
        {
            if (Blank(id) || Blank(c.RegistrationNumber)) return;
            var expected = PartyId.Suggest(c.RegistrationNumber, c.Addresses.FirstOrDefault()?.Country);
            var v = id!.Trim();
            if (expected is null || string.Equals(expected, v, StringComparison.OrdinalIgnoreCase)) return;
            if (v.StartsWith("11", StringComparison.Ordinal) && c.TaxRegistrations.Any(t => string.Equals("11" + t.TaxRegistrationNumber?.Trim(), v, StringComparison.OrdinalIgnoreCase)))
                return;
            Warn("PARTY-REG", $"Идентификаторът „{v}“ не съответства на регистрационния номер „{c.RegistrationNumber}“ (очаква се „{expected}“).",
                $"ID '{v}' does not match registration number '{c.RegistrationNumber}' (expected '{expected}').", At(src, key), key, v);
        }

        // ------------------------------------------------------------------ tax information

        private static bool IsPurchaseVatCode(string code) => code.StartsWith("1003", StringComparison.Ordinal) || code == "100242";

        /// <summary>TaxType/TaxCode: both filled, a valid TAX-IMP pair, 000 only with 000000. Returns the code entry.</summary>
        /// <summary>The nomenclature item of a valid type/code pair, without messages (null when not valid).</summary>
        private CodeItem? TaxPairQuiet(string? taxType, string? taxCode)
        {
            if (Blank(taxType) || Blank(taxCode)) return null;
            var type = taxType!.Trim();
            var code = taxCode!.Trim();
            if ((type == "000") != (code == "000000")) return null;
            var item = _r.Find(ListNames.TaxCodes, code);
            return item is not null && string.Equals(item.Group, type, StringComparison.Ordinal) ? item : null;
        }

        private CodeItem? TaxPair(string? taxType, string? taxCode, string? src, string sheetKey)
        {
            if (Blank(taxType) || Blank(taxCode))
            {
                Error("TAX-EMPTY", "Вид данък и данъчен код са задължителни — когато не е приложимо, посочете 000 / 000000 (ЧЗВ IV.2.3).",
                    "Tax type and tax code are mandatory — use 000 / 000000 when not applicable (FAQ IV.2.3).", At(src, "TaxCode"), "TaxCode");
                return null;
            }
            var type = taxType!.Trim();
            var code = taxCode!.Trim();
            if ((type == "000") != (code == "000000"))
            {
                Error("TAX-000", "Вид данък 000 се използва само с код 000000 (и обратно).", "Tax type 000 is used only with code 000000 (and vice versa).",
                    At(src, "TaxCode"), "TaxCode", $"{type}/{code}");
                return null;
            }
            var item = _r.Find(ListNames.TaxCodes, code);
            if (item is null)
            {
                Error("TAX-CODE", $"Данъчен код „{code}“ не е в номенклатурата TAX-IMP.", $"Tax code '{code}' is not in the TAX-IMP nomenclature.", At(src, "TaxCode"), "TaxCode", code);
                return null;
            }
            if (!string.Equals(item.Group, type, StringComparison.Ordinal))
            {
                Error("TAX-PAIR", $"Код „{code}“ е от вид данък {item.Group}, а е посочен вид {type}.", $"Code '{code}' belongs to tax type {item.Group}, but type {type} is given.",
                    At(src, "TaxType"), "TaxType", $"{type}/{code}");
                return null;
            }
            return item;
        }

        /// <param name="sales">true / false for sales / purchase invoice lines (VAT code side check); null elsewhere.</param>
        /// <param name="lineAmount">Line amount used as the tax base when TaxBase is empty.</param>
        private void Tax(TaxInformation t, string? src, string sheetKey, bool? sales, decimal? lineAmount)
        {
            var item = TaxPair(t.TaxType, t.TaxCode, src, sheetKey);
            if (t.TaxAmount?.Value is null)
            {
                Error("TAX-AMOUNT", "Попълнете сумата на данъка (0, ако няма данък).", "Fill in the tax amount (0 when there is no tax).", At(src, "TaxAmount"), "TaxAmount");
                return;
            }
            if (item is null) return;
            var type = t.TaxType!.Trim();
            var code = t.TaxCode!.Trim();
            if (sales is not null && type == "100" && code is not ("100100" or "100200"))
            {
                var purchase = IsPurchaseVatCode(code);
                if (sales == true && purchase)
                    Warn("TAX-VAT-SIDE", $"Код {code} е код за покупки, а е използван във фактура за продажба.",
                        $"Code {code} is a purchase code but is used on a sales invoice.", At(src, "TaxCode"), "TaxCode", code);
                else if (sales == false && !purchase)
                    Warn("TAX-VAT-SIDE", $"Код {code} е код за продажби, а е използван във фактура за покупка. За покупки се използват 100330, 100331 или 100332 (ЧЗВ).",
                        $"Code {code} is a sales code but is used on a purchase invoice. Purchases use 100330, 100331 or 100332 (FAQ).", At(src, "TaxCode"), "TaxCode", code);
            }
            if (t.TaxPercentage is { } pct)
            {
                if (pct is > 0 and < 1)
                    Warn("TAX-PCT", $"Ставка {Q(pct)} изглежда като дроб — ставката се посочва в проценти (напр. 20, не 0,2).",
                        $"Rate {Q(pct)} looks like a fraction — the rate is given in percent (e.g. 20, not 0.2).", At(src, "TaxPercentage"), "TaxPercentage", Q(pct));
                else if (item.Rate is { } rate && type != "100" && Math.Abs(pct - rate * 100m) > 0.001m)
                    Info("TAX-RATE", $"Ставка {Q(pct)}% се различава от ставката по номенклатурата за код {code} ({Q(rate * 100m)}%).",
                        $"Rate {Q(pct)}% differs from the nomenclature rate of code {code} ({Q(rate * 100m)}%).", At(src, "TaxPercentage"), "TaxPercentage", Q(pct));
                else if (item.Rate is { } r2 && type == "100" && !IsPurchaseVatCode(code) && Math.Abs(pct - r2 * 100m) > 0.001m)
                    Warn("TAX-RATE", $"Ставка {Q(pct)}% не съответства на код {code} ({Q(r2 * 100m)}%).",
                        $"Rate {Q(pct)}% does not match code {code} ({Q(r2 * 100m)}%).", At(src, "TaxPercentage"), "TaxPercentage", Q(pct));
                var basis = t.TaxBase ?? lineAmount;
                if (basis is { } b && pct >= 1)
                {
                    var expected = Math.Round(b * pct / 100m, 2, MidpointRounding.AwayFromZero);
                    var actual = t.TaxAmount.Value.Value;
                    if (Math.Abs(expected - actual) > Math.Max(0.05m, Math.Abs(b) * 0.0005m))
                        Warn("TAX-CALC", $"Данък {F(actual)} не съответства на основа {F(b)} × {Q(pct)}% = {F(expected)}.",
                            $"Tax {F(actual)} does not match base {F(b)} × {Q(pct)}% = {F(expected)}.", At(src, "TaxAmount"), "TaxAmount", F(actual));
                }
            }
        }

        private void Money(Amount a, string? src, string key)
        {
            if (a.Value is null) return;
            var cur = a.CurrencyCode?.Trim();
            if (!Blank(cur) && !_r.Contains(ListNames.Currencies, cur))
                Error("CUR-CODE", $"„{cur}“ не е код на валута по ISO 4217.", $"'{cur}' is not an ISO 4217 currency code.", At(src, "CurrencyCode"), "CurrencyCode", cur);
            if (string.Equals(cur, "EUR", StringComparison.OrdinalIgnoreCase) && a.CurrencyAmount is { } ca && ca != a.Value)
                Warn("CUR-EUR", $"При валута EUR сумата във валута ({F(ca)}) трябва да е равна на сумата ({F(a.Value.Value)}).",
                    $"With currency EUR the currency amount ({F(ca)}) must equal the amount ({F(a.Value.Value)}).", At(src, "CurrencyAmount"), "CurrencyAmount", F(ca));
            else if (!Blank(cur) && !string.Equals(cur, "EUR", StringComparison.OrdinalIgnoreCase) && a.CurrencyAmount is { } fa && a.ExchangeRate is { } rate && rate > 0)
            {
                var expected = Math.Round(fa * rate, 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(expected - a.Value.Value) > Math.Max(0.02m, Math.Abs(a.Value.Value) * 0.001m))
                    Warn("CUR-RATE", $"Сума {F(a.Value.Value)} EUR ≠ {Q(fa)} {cur} × курс {Q(rate)} = {F(expected)}.",
                        $"Amount {F(a.Value.Value)} EUR ≠ {Q(fa)} {cur} × rate {Q(rate)} = {F(expected)}.", At(src, key), key, F(a.Value.Value));
            }
        }

        // ------------------------------------------------------------------ header (all report types)

        private void Header()
        {
            const string S = "Header";
            var src = HeaderSrc;
            var h = _f.Header;
            var co = h.Company;

            if (Required(co.RegistrationNumber, src, S, "RegistrationNumber") && !Eik.IsValid(co.RegistrationNumber!.Trim()))
                Error("HDR-EIK", $"ЕИК „{co.RegistrationNumber}“ е невалиден — 9 или 13 цифри с вярна контролна цифра, без „BG“.",
                    $"EIK '{co.RegistrationNumber}' is invalid — 9 or 13 digits with a valid check digit, without 'BG'.", At(src, "RegistrationNumber"), "RegistrationNumber", co.RegistrationNumber);
            Required(co.Name, src, S, "Name");
            if (co.Addresses.Count == 0)
                Error("HDR-ADDR", "Липсва адрес на фирмата — населено място и държава са задължителни.", "The company address is missing — city and country are mandatory.",
                    At(src, "City"), "City");
            foreach (var a in co.Addresses) Address(a, src, S, "");
            foreach (var c in co.Contacts)
                if (c.ContactPerson is { } p && (Blank(p.FirstName) || Blank(p.LastName)))
                    Error("HDR-CONTACT", "Лице за контакт: попълнете и име, и фамилия (или оставете и двете празни).",
                        "Contact person: fill in both first and last name (or leave both empty).", At(src, Blank(p.FirstName) ? "ContactFirstName" : "ContactLastName"), "ContactFirstName");
            if (co.BankAccounts.Count == 0)
                Error("HDR-BANK", $"Посочете поне една банкова или платежна сметка на фирмата (лист „{SheetName("BankAccounts")}“).",
                    $"Give at least one bank or payment account of the company (sheet '{SheetName("BankAccounts")}').", SheetName("BankAccounts"));
            foreach (var b in co.BankAccounts) BankAccount(b);
            foreach (var t in co.TaxRegistrations) TaxRegistration(t, src, S, co.RegistrationNumber);

            Required(h.SoftwareCompanyName, src, S, "SoftwareCompanyName");
            Required(h.SoftwareID, src, S, "SoftwareID");
            Required(h.SoftwareVersion, src, S, "SoftwareVersion");

            var sc = h.SelectionCriteria;
            var periodForm = sc.SelectionStartDate is null && sc.SelectionEndDate is null
                && (sc.PeriodStart is not null || sc.PeriodStartYear is not null || sc.PeriodEnd is not null || sc.PeriodEndYear is not null);
            if (periodForm)
            {
                // XSD choice: month and year (S.SC.5–8) instead of the dates (S.SC.3–4).
                if (sc.EffectiveStart is { } ps && sc.EffectiveEnd is { } pe) PeriodRules(ps, pe);
                else
                    Error("HDR-PERIOD", "Периодът е зададен с месец и година, но непълно — нужни са месец (1–12) и година и за началото, и за края.",
                        "The period is given as month and year but is incomplete — a month (1–12) and a year are needed for both the start and the end.",
                        At(src, "SelectionStartDate"), "SelectionStartDate");
            }
            else
            {
                var hasStart = RequiredValue(sc.SelectionStartDate, src, S, "SelectionStartDate");
                var hasEnd = RequiredValue(sc.SelectionEndDate, src, S, "SelectionEndDate");
                if (hasStart && hasEnd) PeriodRules(sc.SelectionStartDate!.Value, sc.SelectionEndDate!.Value);
            }

            if (RequiredValue(h.AuditFileDateCreated, src, S, "AuditFileDateCreated"))
            {
                var created = h.AuditFileDateCreated!.Value;
                if (sc.EffectiveEnd is { } e && created < e)
                    Warn("HDR-CREATED", $"Датата на създаване на файла ({created:dd.MM.yyyy}) е преди края на отчетния период ({e:dd.MM.yyyy}).",
                        $"The file creation date ({created:dd.MM.yyyy}) is before the end of the reporting period ({e:dd.MM.yyyy}).", At(src, "AuditFileDateCreated"), "AuditFileDateCreated");
                if (created > _o.Today)
                    Warn("HDR-CREATED", "Датата на създаване на файла е в бъдещето.", "The file creation date is in the future.", At(src, "AuditFileDateCreated"), "AuditFileDateCreated");
            }
            if (!string.Equals(h.DefaultCurrencyCode?.Trim(), "EUR", StringComparison.Ordinal))
                Error("HDR-CUR", "Основната валута (DefaultCurrencyCode) по схема 1.0.3 е EUR.", "The default currency (DefaultCurrencyCode) must be EUR under schema 1.0.3.",
                    At(src, "DefaultCurrencyCode"), "DefaultCurrencyCode", h.DefaultCurrencyCode);
            if (h.TaxAccountingBasis?.Trim() is not ("A" or "P" or "BANK" or "INSURANCE"))
                Error("HDR-BASIS", "Вид счетоводна база: A, P, BANK или INSURANCE.", "Tax accounting basis: A, P, BANK or INSURANCE.", At(src, "TaxAccountingBasis"), "TaxAccountingBasis", h.TaxAccountingBasis);
            if (!string.Equals(h.HeaderComment?.Trim(), _f.ReportType.HeaderComment(), StringComparison.Ordinal))
                Error("HDR-TYPE", $"Вид на файла „{h.HeaderComment}“ не съответства на съдържанието ({_f.ReportType.HeaderComment()} — {_f.ReportType.DisplayBg()}).",
                    $"File type '{h.HeaderComment}' does not match the content ({_f.ReportType.HeaderComment()} — {_f.ReportType.DisplayEn()}).", At(src, "HeaderComment"), "HeaderComment", h.HeaderComment);

            if (h.SegmentIndex is not null || h.TotalSegmentsInSequence is not null)
            {
                if (h.SegmentIndex is null || h.TotalSegmentsInSequence is null)
                    Error("HDR-SEG", "Попълнете и номер на частта, и общия брой части (или нито едното).", "Fill in both the segment index and the total number of segments (or neither).",
                        At(src, "SegmentIndex"), "SegmentIndex");
                else if (h.SegmentIndex < 1 || h.SegmentIndex > h.TotalSegmentsInSequence)
                    Error("HDR-SEG", "Номерът на частта трябва да е между 1 и общия брой части.", "The segment index must be between 1 and the total number of segments.",
                        At(src, "SegmentIndex"), "SegmentIndex");
                if (_f.ReportType == ReportType.Annual && h.TotalSegmentsInSequence > 1)
                    Error("HDR-SEG-A", "Годишният файл не може да се подава на части (ЧЗВ II.4.5).", "The annual file cannot be split into segments (FAQ II.4.5).",
                        At(src, "TotalSegmentsInSequence"), "TotalSegmentsInSequence");
            }

            Ownership(h.Ownership);
        }

        private void PeriodRules(DateOnly s, DateOnly e)
        {
            var at = At(HeaderSrc, "SelectionStartDate");
            if (s > e)
            {
                Error("HDR-PERIOD", "Началната дата на периода е след крайната.", "The period start date is after the end date.", at, "SelectionStartDate");
                return;
            }
            switch (_f.ReportType)
            {
                case ReportType.Monthly:
                    if (s.Day != 1 || e != new DateOnly(s.Year, s.Month, DateTime.DaysInMonth(s.Year, s.Month)))
                        Error("HDR-PERIOD-M", "Месечният файл обхваща един календарен месец — от първо до последно число на месеца.",
                            "A monthly file covers one calendar month — from the first to the last day of the month.", at, "SelectionStartDate");
                    break;
                case ReportType.Annual:
                    if (!(s.Month == 1 && s.Day == 1 && e.Month == 12 && e.Day == 31 && s.Year == e.Year))
                        Warn("HDR-PERIOD-A", "Годишният файл обхваща цялата отчетна година (обикновено 01.01–31.12) — проверете периода.",
                            "The annual file covers the whole reporting year (usually 01.01–31.12) — check the period.", at, "SelectionStartDate");
                    break;
            }
        }

        private void BankAccount(BankAccount b)
        {
            const string S = "BankAccounts";
            if (!Blank(b.IBANNumber))
            {
                if (!Iban.IsValid(b.IBANNumber, IbanLength(b.IBANNumber)))
                    Error("BANK-IBAN", $"IBAN „{b.IBANNumber}“ е невалиден (контролна сума или дължина).", $"IBAN '{b.IBANNumber}' is invalid (checksum or length).",
                        At(b.SourceRef, "IBANNumber"), "IBANNumber", b.IBANNumber);
            }
            else if (!Blank(b.AccountNumber))
            {
                var sc = b.SortCode;
                if (sc is null || Blank(sc.RegistrationNumber) || (Blank(sc.Name) && Blank(sc.NameLatin)) || sc.AddressCountry.Count == 0)
                    Error("BANK-SORT", "Сметка без IBAN: попълнете рег. номер, наименование и държава на доставчика на платежни услуги.",
                        "Account without IBAN: fill in the registration number, name and country of the payment service provider.",
                        At(b.SourceRef, "BankRegistrationNumber"), "BankRegistrationNumber");
            }
            else Required(null, b.SourceRef, S, "IBANNumber");
        }

        private static bool IsFill(string? v) => Blank(v) || v!.Trim() == "00";

        private void Ownership(Ownership o)
        {
            var src = HeaderSrc;
            if (Required(o.IsPartOfGroup, src, "Header", "IsPartOfGroup") && o.IsPartOfGroup!.Trim() is not ("1" or "2" or "3" or "4" or "5"))
                Error("HDR-GROUP", "„Част от група“: допустими стойности 1–5.", "'Part of a group': allowed values 1–5.", At(src, "IsPartOfGroup"), "IsPartOfGroup", o.IsPartOfGroup);

            if (o.BeneficialOwners.Count == 0 || o.BeneficialOwners.All(b => IsFill(b.NameCyrillicBG) && IsFill(b.NameLatinForeign)))
                Info("HDR-BO-NONE", $"Не са посочени действителни собственици (лист „{SheetName("BeneficialOwners")}“) — попълнете ги, ако фирмата има такива по ЗМИП.",
                    $"No beneficial owners are given (sheet '{SheetName("BeneficialOwners")}') — fill them in if the company has any under the AML Act.", SheetName("BeneficialOwners"));
            foreach (var b in o.BeneficialOwners)
            {
                var egn = b.EGN?.Trim();
                if (!IsFill(egn) && !(Egn.IsValid(egn) || Egn.IsValidLnc(egn)))
                    Warn("HDR-BO-EGN", $"ЕГН/ЛНЧ „{egn}“ е невалиден (контролна цифра).", $"EGN/LNC '{egn}' is invalid (check digit).", At(b.SourceRef, "EGN"), "EGN", egn);
            }

            if (o.IsPartOfGroup?.Trim() is "3" or "4")
            {
                var real = o.UltimateOwners.Where(u => !(IsFill(u.NameCyrillicBG) && IsFill(u.NameLatinForeign) && IsFill(u.NameCyrillicForeign))).ToList();
                if (real.Count == 0)
                    Error("HDR-ULT", $"При „част от група“ 3 или 4 посочете крайното предприятие майка (лист „{SheetName("UltimateOwners")}“).",
                        $"With 'part of a group' 3 or 4, give the ultimate parent company (sheet '{SheetName("UltimateOwners")}').", SheetName("UltimateOwners"));
                foreach (var u in real)
                    if (!IsFill(u.UICBG) && !Eik.IsValid(u.UICBG!.Trim()))
                        Warn("HDR-ULT-EIK", $"ЕИК „{u.UICBG}“ на предприятието майка е невалиден.", $"Parent company EIK '{u.UICBG}' is invalid.", At(u.SourceRef, "UICBG"), "UICBG", u.UICBG);
            }
        }

        // ------------------------------------------------------------------ master data shared by several report types

        private void Owners()
        {
            const string S = "Owners";
            foreach (var o in _f.MasterFiles.Owners)
            {
                var s = o.SourceRef;
                if (Required(o.OwnerID, s, S, "OwnerID"))
                {
                    Party(o.OwnerID, s, S, "OwnerID", null, S);
                    _owners.Add(o.OwnerID!.Trim());
                    PartyMatchesRegistration(o.OwnerID, o.Company, s, "OwnerID");
                }
                CompanyInfo(o.Company, s, S);
                Account(o.AccountID, s, S, "AccountID");
            }
        }

        private void Products()
        {
            const string S = "Products";
            foreach (var p in _f.MasterFiles.Products)
            {
                if (IsPlaceholder(p.SourceRef)) continue;
                var s = p.SourceRef;
                if (Required(p.ProductCode, s, S, "ProductCode") && !_products.TryAdd(p.ProductCode!.Trim(), p))
                    Error("PRD-DUP", $"Код на продукт „{p.ProductCode}“ се повтаря.", $"Product code '{p.ProductCode}' is repeated.", At(s, "ProductCode"), "ProductCode", p.ProductCode);
                if (!Blank(p.GoodsServicesID) && p.GoodsServicesID!.Trim() is not ("01" or "02"))
                    Error("PRD-GS", "Стока / услуга: 01 (стока) или 02 (услуга).", "Goods / services: 01 (goods) or 02 (services).", At(s, "GoodsServicesID"), "GoodsServicesID", p.GoodsServicesID);
                Required(p.Description, s, S, "Description");
                if (Required(p.ProductCommodityCode, s, S, "ProductCommodityCode")) CnCode(p.ProductCommodityCode!, p.GoodsServicesID?.Trim(), s, "ProductCommodityCode");
                Required(p.UOMBase, s, S, "UOMBase");
                Required(p.UOMStandard, s, S, "UOMStandard");
                if (RequiredValue(p.UOMToUOMBaseConversionFactor, s, S, "UOMToUOMBaseConversionFactor") && !Blank(p.UOMBase) && !Blank(p.UOMStandard))
                {
                    var factor = p.UOMToUOMBaseConversionFactor!.Value;
                    var same = string.Equals(p.UOMBase!.Trim(), p.UOMStandard!.Trim(), StringComparison.OrdinalIgnoreCase);
                    if (factor <= 0)
                        Error("PRD-FACTOR", "Коефициентът на преобразуване трябва да е положително число.", "The conversion factor must be a positive number.",
                            At(s, "UOMToUOMBaseConversionFactor"), "UOMToUOMBaseConversionFactor", Q(factor));
                    else if (same && factor != 1)
                        Warn("PRD-FACTOR", "Основната и стандартната мерна единица съвпадат — коефициентът трябва да е 1.",
                            "The base and standard units are the same — the factor must be 1.", At(s, "UOMToUOMBaseConversionFactor"), "UOMToUOMBaseConversionFactor", Q(factor));
                    else if (!same && factor == 1 && _r.Contains(ListNames.UnitsOfMeasure, p.UOMBase) && _r.Contains(ListNames.UnitsOfMeasure, p.UOMStandard))
                        Warn("PRD-FACTOR", "Мерните единици са различни, а коефициентът е 1 — проверете коефициента.",
                            "The units differ but the factor is 1 — check the factor.", At(s, "UOMToUOMBaseConversionFactor"), "UOMToUOMBaseConversionFactor", Q(factor));
                }
                foreach (var t in p.Taxes) TaxPair(t.TaxType, t.TaxCode, s, S);
            }
        }

        /// <summary>CN8 code: 8 digits from NC8_TARIC, "00000000" for services, "0" when the goods are not in the CN.</summary>
        private void CnCode(string code, string? goodsServices, string? src, string key)
        {
            code = code.Trim();
            if (code == "0") return;
            if (code == "00000000")
            {
                if (goodsServices == "01")
                    Warn("CN-SERVICE", "Код 00000000 е за услуги, а продуктът е отбелязан като стока (01).", "Code 00000000 is for services, but the product is marked as goods (01).",
                        At(src, key), key, code);
                return;
            }
            if (!(code.Length == 8 && code.All(char.IsAsciiDigit)))
            {
                Error("CN-FORMAT", $"Код по КН „{code}“: 8 цифри (КН8), „00000000“ за услуги или „0“, ако стоката не е в КН.",
                    $"CN code '{code}': 8 digits (CN8), '00000000' for services, or '0' if the goods are not in the CN.", At(src, key), key, code);
                return;
            }
            if (goodsServices == "02")
                Warn("CN-SERVICE", "За услуги се посочва код 00000000.", "Services use code 00000000.", At(src, key), key, code);
            else if (!_r.Contains(ListNames.CnCodes, code))
                Warn("CN-NOM", $"Код по КН „{code}“ не е намерен в номенклатурата КН8 — проверете кода.", $"CN code '{code}' was not found in the CN8 nomenclature — check the code.",
                    At(src, key), key, code);
        }

        private IEnumerable<TaxInformation> AllTaxInformation()
        {
            foreach (var l in _f.GeneralLedgerEntries.AllLines) foreach (var t in l.TaxInformation) yield return t;
            foreach (var l in _f.SourceDocuments.SalesInvoices.Invoices.SelectMany(i => i.Lines)) foreach (var t in l.TaxInformation) yield return t;
            foreach (var l in _f.SourceDocuments.PurchaseInvoices.Invoices.SelectMany(i => i.Lines)) foreach (var t in l.TaxInformation) yield return t;
            foreach (var l in _f.SourceDocuments.Payments.Payments.SelectMany(p => p.Lines)) foreach (var t in l.TaxInformation) yield return t;
            foreach (var l in _f.SourceDocuments.MovementOfGoods.StockMovements.SelectMany(s => s.Lines)) foreach (var t in l.TaxInformation) yield return t;
        }

        private void TaxTable()
        {
            const string S = "TaxTable";
            var used = new HashSet<(string, string)>();
            foreach (var t in AllTaxInformation())
                if (!Blank(t.TaxType) && !Blank(t.TaxCode)) used.Add((t.TaxType!.Trim(), t.TaxCode!.Trim()));
            foreach (var t in _f.MasterFiles.Products.SelectMany(p => p.Taxes))
                if (!Blank(t.TaxType) && !Blank(t.TaxCode)) used.Add((t.TaxType!.Trim(), t.TaxCode!.Trim()));

            var listed = new HashSet<(string, string)>();
            var seenPairs = new HashSet<(string, string)>();
            foreach (var e in _f.MasterFiles.TaxTable)
                foreach (var d in e.TaxCodeDetails)
                {
                    var s = d.SourceRef;
                    if (IsPlaceholder(s)) continue;
                    if (!Blank(e.TaxType) && !Blank(d.TaxCode)) listed.Add((e.TaxType!.Trim(), d.TaxCode!.Trim()));
                    if (s is null && TaxPairQuiet(e.TaxType, d.TaxCode) is null) continue;
                    if (s is not null && TaxPair(e.TaxType, d.TaxCode, s, S) is null) continue;
                    var pair = (e.TaxType!.Trim(), d.TaxCode!.Trim());
                    if (!seenPairs.Add(pair))
                        Warn("TT-DUP", $"Код {pair.Item1}/{pair.Item2} е посочен повече от веднъж в данъчната таблица.",
                            $"Code {pair.Item1}/{pair.Item2} is listed more than once in the tax table.", At(s, "TaxCode"), "TaxCode");
                    if (d.TaxPercentage is null && d.FlatTaxRate?.Value is null)
                        Error("TT-RATE", $"Код {pair.Item2}: попълнете данъчна ставка (%) или фиксирана сума.", $"Code {pair.Item2}: fill in the tax rate (%) or a flat amount.",
                            At(s, "TaxPercentage"), "TaxPercentage");
                    if (d.BaseRate is { } br && (br < 0 || br > 1))
                        Error("TT-BASERATE", "Коефициентът (BaseRate) е между 0 и 1.", "The base rate is between 0 and 1.", At(s, "BaseRate"), "BaseRate", Q(br));
                    if (pair.Item2 == "100332" && (d.BaseRate ?? 1m) == 1m)
                        Warn("TT-100332", "Код 100332 (частичен данъчен кредит): посочете коефициента по чл. 73 ЗДДС (BaseRate), различен от 1.",
                            "Code 100332 (partial tax credit): give the art. 73 VAT Act coefficient (BaseRate), other than 1.", At(s, "BaseRate"), "BaseRate");
                    if (!string.Equals(d.Country?.Trim(), "BG", StringComparison.Ordinal))
                        Error("TT-COUNTRY", "Държава в данъчната таблица: BG.", "Country in the tax table: BG.", At(s, "Country"), "Country", d.Country);
                    if (!used.Contains(pair))
                        Info("TT-UNUSED", $"Код {pair.Item1}/{pair.Item2} е в данъчната таблица, но не се използва — посочват се само използваните кодове (ЧЗВ).",
                            $"Code {pair.Item1}/{pair.Item2} is in the tax table but not used — only codes in use are listed (FAQ).", At(s, "TaxCode"), "TaxCode");
                }
            foreach (var (type, code) in used.Where(u => u.Item2 != "000000" && !listed.Contains(u)))
                Error("TT-MISSING", $"Код {type}/{code} се използва във файла, но липсва в данъчната таблица.", $"Code {type}/{code} is used in the file but missing from the tax table.",
                    SheetName(S), "TaxCode", $"{type}/{code}");
        }

        private void Uoms()
        {
            const string S = "UOMTable";
            var used = new List<(string? Unit, string? Src, string Key)>();
            foreach (var p in _f.MasterFiles.Products.Where(p => !IsPlaceholder(p.SourceRef))) used.Add((p.UOMStandard, p.SourceRef, "UOMStandard"));
            foreach (var l in _f.SourceDocuments.SalesInvoices.Invoices.Concat(_f.SourceDocuments.PurchaseInvoices.Invoices)
                         .Where(i => !IsPlaceholder(i.SourceRef)).SelectMany(i => i.Lines)) used.Add((l.InvoiceUOM, l.SourceRef, "InvoiceUOM"));
            foreach (var p in _f.MasterFiles.PhysicalStock.Where(p => !IsPlaceholder(p.SourceRef))) used.Add((p.UOMPhysicalStock, p.SourceRef, "UOMPhysicalStock"));
            foreach (var l in _f.SourceDocuments.MovementOfGoods.StockMovements.Where(m => !IsPlaceholder(m.SourceRef)).SelectMany(m => m.Lines))
                used.Add((l.UnitOfMeasure, l.SourceRef, "UnitOfMeasure"));
            var firstUse = used.Where(u => !Blank(u.Unit) && u.Unit!.Trim() != "0")
                .GroupBy(u => u.Unit!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var u in _f.MasterFiles.UOMTable)
            {
                if (IsPlaceholder(u.SourceRef)) continue;
                if (Required(u.UnitOfMeasure, u.SourceRef, S, "UnitOfMeasure"))
                {
                    var unit = u.UnitOfMeasure!.Trim();
                    listed.Add(unit);
                    if (!_r.Contains(ListNames.UnitsOfMeasure, unit))
                    {
                        // A unit added automatically has no row of its own: point at its first use.
                        var (at, key) = u.SourceRef is null && firstUse.TryGetValue(unit, out var fu) ? (At(fu.Src, fu.Key), fu.Key) : (At(u.SourceRef, "UnitOfMeasure"), "UnitOfMeasure");
                        Warn("UOM-NOM", $"Мерна единица „{unit}“ не е от номенклатурата (UN/ECE Rec. 20), напр. H87 — брой, KGM — килограм, HUR — час.",
                            $"Unit '{unit}' is not in the nomenclature (UN/ECE Rec. 20), e.g. H87 — piece, KGM — kilogram, HUR — hour.", at, key, unit);
                    }
                }
                Required(u.Description, u.SourceRef, S, "Description");
            }

            foreach (var u in firstUse.Keys)
                if (!listed.Contains(u))
                    Error("UOM-MISSING", $"Мерна единица „{u}“ се използва във файла, но липсва в таблицата с мерни единици.",
                        $"Unit '{u}' is used in the file but missing from the units table.", SheetName(S), "UnitOfMeasure", u);
        }
    }
}
