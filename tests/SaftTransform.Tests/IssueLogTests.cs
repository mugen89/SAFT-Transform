using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;

namespace SaftTransform.Tests;

public sealed class IssueLogTests
{
    private static readonly DateTime Created = new(2026, 2, 3, 10, 30, 0);

    private static (MonthBuildResult Built, ClientDb Db, ClientRecord Client, SourceSet Set) DemoMonth(SoftwareAWorkspace w)
    {
        var set = w.Load();
        var db = w.NewDb();
        var (client, _) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set);
        return (SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month), db, client, set);
    }

    private static int TableRows(string text, string heading)
    {
        var start = text.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(start >= 0, heading);
        var section = text[start..];
        var next = section.IndexOf("\n## ", 3, StringComparison.Ordinal);
        if (next > 0) section = section[..next];
        return section.Split('\n').Count(l => l.StartsWith("| ", StringComparison.Ordinal)) - 1;
    }

    [Fact]
    public void A_masked_log_of_the_demo_month_has_every_section_and_no_name_or_number_of_the_firms()
    {
        using var w = new SoftwareAWorkspace();
        var (built, db, client, set) = DemoMonth(w);
        var issues = built.Build.Issues;
        var missing = built.Assembled.MissingAddress;
        Assert.NotEmpty(missing);
        var text = IssueLog.Write(built, new IssueLogOptions { Created = Created, Version = "1.2.3", Registry = db.RegistryMatches(client.Id, allowWeak: true) });

        foreach (var heading in new[]
                 {
                     "# SAF-T Transform — дневник на бележките", "## Обобщение", "## По вид", "## По код",
                     $"## Контрагенти без населено място или държава ({missing.Count})", "## Редове на фактурите и продукти", $"## Всички бележки ({issues.Count})",
                 })
            Assert.Contains(heading, text);
        Assert.Contains("SAF-T Transform 1.2.3", text);
        Assert.Contains("03.02.2026 10:30", text);
        Assert.Contains($"[фирмата] (клиент № {client.Id} в базата)", text);
        Assert.Contains($"Грешки: {issues.ErrorCount} · Предупреждения: {issues.WarningCount} · Информация: {issues.InfoCount}", text);
        Assert.Equal(issues.Count, TableRows(text, "## Всички бележки"));
        // The traits table (15 rows and its header), then one row per party.
        Assert.Equal(missing.Count, TableRows(text, "## Контрагенти без") - 16);
        Assert.Contains($"| без държава | {missing.Count(p => p.Country.Trim().Length == 0)} |", text);

        // The parties appear by their record only; nothing names the company or the firms and people it deals with.
        foreach (var p in missing) Assert.Contains($"| P-{p.Id} |", text);
        foreach (var secret in new[]
                 {
                     client.Name, client.Eik, DemoData.CompanyName, SoftwareADemo.Iban, SoftwareADemo.CustomerName, SoftwareADemo.CustomerEik,
                     SoftwareADemo.SupplierName, SoftwareADemo.SupplierEik, SoftwareADemo.AccountantName, SoftwareADemo.AccountantEik,
                     SoftwareADemo.LandlordName, SoftwareADemo.LandlordEik, SoftwareADemo.EuSupplierName, SoftwareADemo.EuSupplierVat,
                     SoftwareADemo.PrivateCustomerName,
                     // The chart cuts sub-account names at 20 characters (SA-CH-TRUNC quotes them).
                     SoftwareADemo.AccountantName[..20], SoftwareADemo.PrivateCustomerName[..20], SoftwareADemo.Iban[..20],
                 })
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);

        // A party with test values has no real address either: it stays in the list, marked.
        var tried = missing[0];
        Assert.Equal(1, db.FillTestValues(client.Id, new[] { tried.Id }, "BG", TestValues.DefaultCity));
        var trial = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        var again = IssueLog.Write(trial, new IssueLogOptions { Created = Created });
        Assert.Contains($"({missing.Count - 1}) и с тестови стойности (1)", again);
        var row = again.Split('\n').Single(l => l.StartsWith($"| P-{tried.Id} |", StringComparison.Ordinal));
        Assert.Contains($"| {TestValues.DefaultCity} (тест) |", row);
    }

    [Fact]
    public void An_unmasked_log_keeps_the_names_next_to_the_labels()
    {
        using var w = new SoftwareAWorkspace();
        var (built, _, client, _) = DemoMonth(w);
        var party = built.Assembled.MissingAddress[0];
        var text = IssueLog.Write(built, new IssueLogOptions { Mask = false, Bulgarian = false, Created = Created });

        Assert.Contains("# SAF-T Transform — issue log", text);
        Assert.Contains($"**Client:** {client}", text);
        Assert.Contains("**Hidden data:** none", text);
        Assert.Contains($"| {party.Name} (P-{party.Id}) |", text);
        Assert.Equal($"{client.Eik}_01_2026_log.md", IssueLog.FileName(built, false, Created));
        Assert.Equal("SAF-T-log_2026-01_20260203-1030.md", IssueLog.FileName(built, true, Created));
    }

    private static LogMasker Masker(bool on = true, IEnumerable<AccountMap>? accounts = null, SourceSet? sources = null)
    {
        var client = new ClientRecord { Id = 1, Name = DemoData.CompanyName, Eik = DemoData.CompanyEik };
        client.Header.Company.BankAccounts.Add(new BankAccount { IBANNumber = SoftwareADemo.Iban });
        var parties = new[]
        {
            new PartyRecord { Id = 7, Name = SoftwareADemo.SupplierName, Registration = SoftwareADemo.SupplierEik, Vat = "BG" + SoftwareADemo.SupplierEik },
            new PartyRecord { Id = 9, Name = "НАП" },
            new PartyRecord { Id = 11, Name = SoftwareADemo.EuSupplierName, Vat = SoftwareADemo.EuSupplierVat, Country = "DE" },
            new PartyRecord { Id = 12, Name = "Клон Север", Registration = SoftwareADemo.LandlordEik },
            new PartyRecord { Id = 13, Name = "Клон Юг", Registration = SoftwareADemo.LandlordEik },
            new PartyRecord { Id = 14, Name = SoftwareADemo.PrivateCustomerName, Registration = SoftwareADemo.PrivateCustomerId, Vat = "BG000000000" },
            new PartyRecord { Id = 15, Name = SoftwareADemo.AccountantName },
        };
        return new LogMasker(client, parties, bulgarian: false, on, accounts, sources);
    }

    [Fact]
    public void The_masker_hides_the_names_the_reports_give_people_and_firms_also_without_a_party()
    {
        var set = new SourceSet();
        var chart = new ChartReport { Kind = ReportKind.ChartList, FileName = "chart.xls" };
        void Sub(string account, string code, string name) =>
            chart.SubAccounts.Add(new ChartSubAccount { Account = account, Code = code, Name = name, SourceRef = $"chart.xls!{chart.SubAccounts.Count + 1}" });
        Sub("4012", "34", "Примерна Фирма Ексклузив");       // in the chart only: no movement, no party
        Sub("4012", "2", SoftwareADemo.AccountantName[..20]); // a stored party's name, cut at 20 characters
        Sub("4981", "1", "Примерия");                          // one word
        Sub("4011", "9", "Доставчици в USD");                  // the account's own words
        Sub("6021", "1", "Транспортни разходи");               // an expense: no person or firm
        set.Charts.Add(chart);
        var tb = new TrialBalanceReport { Kind = ReportKind.TrialBalance, FileName = "tb.xls" };
        tb.Rows.Add(new TrialBalanceRow { Account = "4112", SubCode = "40", SubName = "Друга Примерна Фирма ООД", SourceRef = "tb.xls!1" });
        set.TrialBalances.Add(tb);
        var article = new JournalArticle { DocId = 1, Article = 1 };
        article.Lines.Add(new JournalLine { DocId = 1, Article = 1, Side = 'D', Account = "602", PartyName = "Трета Примерна Фирма ЕООД", Amount = 10m, Row = 1, SourceRef = "j.xls!1" });
        set.Articles.Add(article);
        var ledger = new VatLedgerReport { Kind = ReportKind.PurchaseLedger, FileName = "p.xls" };
        ledger.Rows.Add(new VatLedgerRow { PartyName = "Четвърта Примерна Фирма АД", SourceRef = "p.xls!1" });
        set.PurchaseLedgers.Add(ledger);
        var accounts = new[] { new AccountMap { Account = "498/1", NraAccount = "498", Name = "Петър Примеров" } };

        var m = Masker(accounts: accounts, sources: set);
        Assert.Equal("Сметка 4012: подсметки 34, 35 са с едно и също име „[person or firm]“", m.Mask("Сметка 4012: подсметки 34, 35 са с едно и също име „Примерна Фирма Ексклузив“"));
        Assert.Equal("4012/2 „P-15“, 4981/1 „[person or firm]“", m.Mask($"4012/2 „{SoftwareADemo.AccountantName[..20]}“, 4981/1 „Примерия“"));
        Assert.Equal("[person or firm], [person or firm], [person or firm]; 498/1 [person or firm]",
            m.Mask("Друга Примерна Фирма ООД, Трета Примерна Фирма ЕООД, Четвърта Примерна Фирма АД; 498/1 Петър Примеров"));
        // What names nobody stays: the account's own words, an expense, the program's words.
        foreach (var kept in new[] { "4011/9 „Доставчици в USD“", "6021/1 „Транспортни разходи“", "Клиенти и доставчици" })
            Assert.Equal(kept, m.Mask(kept));
    }

    [Theory]
    // Known names, whatever the case, spacing and quotes; short ones would hide the program's own words.
    [InlineData("доставчик  пример ад has no city", "P-7 has no city")]
    [InlineData("Example Trading GmbH, Germany", "P-11, Germany")]
    [InlineData("the NRA chart (сметкоплана на НАП)", "the NRA chart (сметкоплана на НАП)")]
    [InlineData("Демо Търговия ЕООД, ЕИК 999000009", "[the company], ЕИК [company EIK]")]
    // A name cut at 20 characters (the chart's sub-accounts), but not a first word alone.
    [InlineData("401/2 „Счетоводна къща Прим“, 411/2 „Физическо лице Приме“", "401/2 „P-15“, 411/2 „P-14“")]
    [InlineData("Счетоводна справка", "Счетоводна справка")]
    [InlineData("503/1 „BG80BNBG966110203456“", "503/1 „[IBAN]“")]
    // Known numbers keep their prefix; a number two parties share names both.
    [InlineData("EIK 999000024, VAT BG999000024", "EIK #P-7, VAT BG#P-7")]
    [InlineData("VAT DE123456789", "VAT DE#P-11")]
    [InlineData("registration 999000056", "registration #P-12/P-13")]
    // By pattern: e-mail, IBAN (also in groups of four), VAT numbers, valid EGN and EIK.
    [InlineData("paid to BG80BNBG96611020345678", "paid to [IBAN]")]
    [InlineData("IBAN BG80 BNBG 9661 1020 3456 78.", "IBAN [IBAN].")]
    // Glued to the currency, or spaced irregularly, as bank accounts are named.
    [InlineData("503/2 „EURBG80BNBG96611020345678“", "503/2 „EUR[IBAN]“")]
    [InlineData("504/1 USDDE89370400440532013000 (USD)", "504/1 USD[IBAN] (USD)")]
    [InlineData("BG80BNBG9661 1020 345678 евро", "[IBAN] евро")]
    [InlineData("write to office@example.com", "write to [e-mail]")]
    [InlineData("ATU12345678 and ESX1234567X", "AT••• and ES•••")]
    [InlineData("owner 9952310000", "owner [EGN]")]
    [InlineData("accountant 999000031", "accountant [EIK]")]
    // What identifies nobody stays: document numbers, dates, amounts, accounts, placeholders.
    [InlineData("invoice 0000001234 of 05.01.2026 for 1234.56 on 411/2", "invoice 0000001234 of 05.01.2026 for 1234.56 on 411/2")]
    [InlineData("BG000000000 and 0000000000 and 99999999999999900013", "BG000000000 and 0000000000 and 99999999999999900013")]
    public void The_masker_hides_names_and_numbers_and_keeps_the_rest(string text, string masked) =>
        Assert.Equal(masked, Masker().Mask(text));

    [Fact]
    public void The_masker_counts_the_parties_behind_a_number_and_hides_nothing_when_off()
    {
        var m = Masker();
        Assert.Equal(2, m.Owners(SoftwareADemo.LandlordEik));
        Assert.Equal(1, m.Owners("bg " + SoftwareADemo.SupplierEik));
        Assert.Equal(0, m.Owners("BG000000000"));
        Assert.Equal("P-new1", m.Label(new PartyRecord { Name = "Нов контрагент" }));
        Assert.Equal("P-new1", m.Label(new PartyRecord { Name = "НОВ  КОНТРАГЕНТ" }));

        var off = Masker(on: false);
        const string text = "Доставчик Пример АД, BG999000024, office@example.com";
        Assert.Equal(text, off.Mask(text));
        Assert.Equal("P-7", off.Label(new PartyRecord { Id = 7 }));
    }

    [Theory]
    [InlineData("Клиент Пример ЕООД", "ЕООД")]
    [InlineData("„Доставчик Пример“ АД", "АД")]
    [InlineData("Example Trading GmbH", "GMBH")]
    [InlineData("Eta Logistics LLC", "LLC")]
    [InlineData("Iota S.R.L.", "SRL")]
    [InlineData("ООО «Ромашка»", "ООО")]
    [InlineData("Alpha Sp. z o.o.", "SP Z OO")]
    [InlineData("Физическо лице Пример", null)]
    [InlineData("GmbH", null)]
    public void The_legal_form_is_found_also_when_many_countries_use_it(string name, string? form) =>
        Assert.Equal(form, CountryHints.LegalForm(name));
}
