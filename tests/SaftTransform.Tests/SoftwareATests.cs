using System.Globalization;
using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>The synthetic software-A reports: every file is recognised and parsed as the program prints it.</summary>
public class SoftwareAReportTests
{
    [Fact]
    public void Every_demo_report_is_recognised_and_parses_without_errors_or_warnings()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();

        var kinds = set.Files.ToDictionary(f => f.FileName, f => f.Kind);
        Assert.Equal(6, kinds.Count);
        Assert.Equal(ReportKind.ChartList, kinds[SoftwareADemo.ChartListFile]);
        Assert.Equal(ReportKind.ChartIndividual, kinds[SoftwareADemo.ChartIndividualFile]);
        Assert.Equal(ReportKind.TrialBalance, kinds[SoftwareADemo.TrialBalanceFile]);
        Assert.Equal(ReportKind.Journal, kinds[SoftwareADemo.JournalFile]);
        Assert.Equal(ReportKind.SalesLedger, kinds[SoftwareADemo.SalesLedgerFile]);
        Assert.Equal(ReportKind.PurchaseLedger, kinds[SoftwareADemo.PurchaseLedgerFile]);
        Assert.All(set.Files, f => Assert.True(f.Errors == 0 && f.Warnings == 0, $"{f.FileName}: {f.Errors} error(s), {f.Warnings} warning(s)\n{set.Issues.Describe()}"));
        Assert.All(set.Files, f => Assert.Equal(DemoData.CompanyName, f.Report?.CompanyName));
        Assert.Equal(DemoData.CompanyEik, set.CompanyEik);
        Assert.Equal(new[] { DemoData.CompanyName }, set.CompanyNames);
        Assert.Equal(new[] { (SoftwareADemo.Year, SoftwareADemo.Month) }, set.Months());
    }

    [Fact]
    public void Write_returns_the_six_paths_and_is_deterministic()
    {
        using var first = new SoftwareAWorkspace();
        using var second = new SoftwareAWorkspace();

        Assert.Equal(6, first.Files.Count);
        Assert.All(first.Files, p => Assert.True(File.Exists(p), p));
        Assert.Equal(first.Files.Select(Path.GetFileName), second.Files.Select(Path.GetFileName));
        foreach (var (a, b) in first.Files.Zip(second.Files))
            Assert.Equal(Dump(a), Dump(b));
    }

    private static string Dump(string path) =>
        string.Join("\n", SourceTableReader.Read(path).SelectMany(t => t.Rows)
            .Select(r => string.Join("|", r.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)))));

    [Fact]
    public void Charts_hold_the_accounts_sub_accounts_and_definitions()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();

        var list = set.ChartList!;
        Assert.Equal(DemoData.CompanyEik, list.CompanyEik);
        Assert.Equal(15, list.Accounts.Count);
        Assert.Equal(10, list.SubAccounts.Count);
        Assert.Equal(new[] { "1", "2", "3", "4" }, list.SubAccounts.Where(s => s.Account == "401").Select(s => s.Code));
        // The flat list cuts the names at 20 characters, as the program does.
        Assert.Equal("Счетоводна къща Прим", list.SubAccounts.Single(s => s.Account == "401" && s.Code == "2").Name);
        Assert.Equal(SoftwareADemo.Iban[..20], list.SubAccounts.Single(s => s.Account == "503").Name);
        Assert.True(set.Issues.Has("SA-CH-TRUNC", Severity.Info));

        var individual = set.ChartIndividual!;
        Assert.Equal(SoftwareADemo.PeriodEnd, individual.AsOf);
        Assert.Equal(14, individual.Accounts.Count);
        Assert.DoesNotContain(individual.Accounts, a => a.Account == "121");
        ChartAccount Account(string code) => individual.Accounts.Single(a => a.Account == code);
        Assert.Equal("AP", Account("401").Definition);
        Assert.Equal("P", Account("4532").Definition);
        Assert.Equal("A", Account("304").Definition);
        Assert.True(Account("304").ByQuantity);
        Assert.False(Account("602").ByQuantity);
        Assert.True(Account("411").Analytic);
        Assert.False(Account("702").Analytic);
        Assert.Equal("Средно претеглена цена", Account("304").WriteOffMethod);
    }

    [Fact]
    public void Trial_balance_has_the_period_the_rows_and_balanced_totals()
    {
        using var w = new SoftwareAWorkspace();
        var tb = w.Load().TrialBalances.Single();

        Assert.Equal(SoftwareADemo.PeriodStart, tb.From);
        Assert.Equal(SoftwareADemo.PeriodEnd, tb.To);
        Assert.True(tb.WithoutZeroRows);
        Assert.Equal(12, tb.AccountRows.Count());
        Assert.Equal(10, tb.SubAccountRows.Count());
        Assert.Equal(new[] { 9200m, 9200m, 13250m, 13250m, 13000m, 13000m }, tb.Totals);

        TrialBalanceRow Row(string account, string? sub = null) => tb.Rows.Single(r => r.Account == account && r.SubCode == sub);
        Assert.Equal(1200m, Row("401").OpeningCredit);
        Assert.Equal(2160m, Row("401").DebitTurnover);
        Assert.Equal(1920m, Row("401").CreditTurnover);
        Assert.Equal(960m, Row("401").ClosingCredit);
        Assert.Equal(960m, Row("401", "3").ClosingCredit);
        Assert.Equal("Имоти Пример ЕООД", Row("401", "3").SubName);
        Assert.Equal(2100m, Row("411").ClosingNet);
        Assert.Equal(300m, Row("411", "2").ClosingDebit);
        Assert.Equal(6700m, Row("503").ClosingDebit);
        Assert.Equal(1700m, Row("602").DebitTurnover);
        Assert.Equal(2800m, Row("702").CreditTurnover);
        Assert.Equal(490m, Row("4538").ClosingCredit);
    }

    [Fact]
    public void Journal_has_the_articles_lines_parties_lots_and_quantities()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var journal = set.Journals.Single();

        Assert.Equal(14, journal.Articles.Count);
        Assert.Equal(44, journal.Lines.Count);
        Assert.Empty(journal.ExtraColumns);
        Assert.Equal(13250m, set.JournalLines.Where(l => l.IsDebit).Sum(l => l.Amount));
        Assert.Equal(13250m, set.JournalLines.Where(l => !l.IsDebit).Sum(l => l.Amount));
        Assert.All(set.Articles, a => Assert.Equal(a.Debit, a.Credit));
        Assert.Equal(new DateOnly(2026, 1, 5), journal.FirstPosting);
        Assert.Equal(new DateOnly(2026, 1, 31), journal.LastPosting);

        JournalArticle Article(string key) => set.Articles.Single(a => a.Key == key);
        var invoice = Article("1001-1");
        Assert.Equal("Продажби", invoice.Folder);
        Assert.Equal(1, invoice.DocCode);
        Assert.Equal("Фактура", invoice.DocName);
        Assert.Equal("0000000101", invoice.DocNumber);
        Assert.Equal(new DateOnly(2026, 1, 5), invoice.DocDate);
        Assert.Equal(new DateTime(2026, 1, 5, 9, 15, 0), invoice.Posted);
        Assert.Equal("BG" + SoftwareADemo.CustomerEik, invoice.PartyId);
        Assert.Equal(PartyIdForm.Text, invoice.PartyIdForm);
        Assert.Equal(2400m, invoice.Debit);
        var receivable = invoice.Lines.First(l => l.IsDebit);
        Assert.Equal("411", receivable.Account);
        Assert.Equal("1", receivable.SubCode);
        Assert.Equal(SoftwareADemo.CustomerName, receivable.SubName);
        Assert.Equal("411/1/0000000101", receivable.LotKey);
        var goods = invoice.Lines.Single(l => !l.IsDebit && l.Account == "702");
        Assert.Equal(10m, goods.Quantity);
        Assert.Equal("бр.", goods.Unit);
        Assert.Null(goods.LotKey);

        // The program's placeholder ID is stored as a number and loses its last digits.
        Assert.Equal(PartyIdForm.Mangled, Article("1003-1").PartyIdForm);
        Assert.True(set.Issues.Has("SA-J-MANGLED", Severity.Info));
        // The credit note is a red reversal.
        Assert.Equal(-240m, Article("1004-1").Debit);
        Assert.True(set.Issues.Has("SA-J-NEG", Severity.Info));
        // The EU supplier's protocol has only VAT lines.
        Assert.All(Article("2004-1").Lines, l => Assert.StartsWith("453", l.Account));
        Assert.Equal(9, Article("2004-1").DocCode);
        // Only the VAT closing is a closing entry.
        Assert.Equal(new[] { "4001-1" }, set.Articles.Where(SourceChecks.IsVatClosing).Select(a => a.Key));
    }

    [Fact]
    public void Vat_ledgers_have_the_period_documents_types_and_totals()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();

        var sales = set.SalesLedgerFor(2026, 1)!;
        Assert.True(sales.IsSales);
        Assert.Equal(5, sales.Rows.Count);
        Assert.Equal(new[] { "01", "01", "01", "09", "03" }, sales.Rows.Select(r => r.DocType));
        Assert.Equal(new[] { "0000000101", "0000000102", "0000000103", "0000000001", "0000000104" }, sales.Rows.Select(r => r.DocNumber));
        Assert.Equal(new DateOnly(2026, 1, 5), sales.Rows[0].DocDate);
        Assert.Equal("BG" + SoftwareADemo.CustomerEik, sales.Rows[0].PartyId);
        Assert.Equal(SoftwareADemo.PrivateCustomerId, sales.Rows[2].PartyId);
        Assert.Equal(SoftwareADemo.EuSupplierVat, sales.Rows[3].PartyId);
        Assert.Equal(600m, sales.Rows[3].Amount("14"));
        Assert.Equal(120m, sales.Rows[3].Amount("15"));
        Assert.Equal(-40m, sales.Rows[4].Amount("12"));
        Assert.Equal(4150m, sales.Totals["9"]);
        Assert.Equal(830m, sales.Totals["10"]);
        Assert.Equal(3550m, sales.Totals["11"]);
        Assert.Equal(710m, sales.Totals["12"]);
        Assert.Equal(600m, sales.Totals["14"]);
        Assert.Equal(120m, sales.Totals["15"]);
        Assert.True(set.Issues.Has("SA-L-PSEUDO", Severity.Info));

        var purchases = set.PurchaseLedgerFor(2026, 1)!;
        Assert.False(purchases.IsSales);
        Assert.Equal(3, purchases.Rows.Count);
        Assert.Equal(new[] { "01", "01", "09" }, purchases.Rows.Select(r => r.DocType));
        Assert.Equal(1700m, purchases.Totals["10"]);
        Assert.Equal(340m, purchases.Totals["11"]);
    }
}

/// <summary>The checks between the reports, on the demo set and on broken copies of it.</summary>
public class SoftwareASourceCheckTests
{
    [Fact]
    public void Demo_set_passes_the_cross_checks()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();

        Assert.False(set.Issues.HasErrors, set.Issues.Describe());
        Assert.True(set.Issues.Has("SA-X-TBJ-OK", Severity.Info));
        Assert.Equal(2, set.Issues.Count(i => i.Code == "SA-X-LJ-OK"));
        Assert.Equal(2, set.Issues.Count(i => i.Code == "SA-X-VAT-OK"));
        foreach (var code in new[] { "SA-X-TBJ", "SA-X-LJ", "SA-X-JL", "SA-X-VAT", "SA-X-COMPANY", "SA-X-CHART", "SA-X-CHSUB", "SA-X-SUBNAME", "SA-X-JDUP" })
            Assert.False(set.Issues.Has(code), $"{code}\n{set.Issues.Describe(Severity.Info)}");
        // The journal starts on 05.01, after the trial balance (01.01): no SA-X-TBPART while the turnovers match.
        Assert.True(set.Issues.WarningCount == 0, set.Issues.Describe());
    }

    [Fact]
    public void Changed_ledger_vat_is_found_by_the_vat_cross_check()
    {
        using var w = new SoftwareAWorkspace();
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws =>
        {
            var row = SoftwareAWorkspace.FindRow(ws, 1, (4, "0000000102"));
            var total = SoftwareAWorkspace.FindRow(ws, 1, (3, "Суми дневник"));
            foreach (var column in new[] { "10", "12" })
            {
                var c = SoftwareAWorkspace.LedgerColumn(ws, column);
                ws.Cell(row, c).Value = 310;
                ws.Cell(total, c).Value = ws.Cell(total, c).GetDouble() + 10;
            }
        });
        var set = w.Load();

        var vat = Assert.Single(set.Issues, i => i.Code == "SA-X-VAT");
        Assert.Equal(Severity.Warning, vat.Severity);
        Assert.Equal("SA-X-VAT|SalesLedger|202601", vat.Key);
        Assert.Contains("840.00", vat.MessageEn);
        Assert.Contains("830.00", vat.MessageEn);
        Assert.Single(set.Issues, i => i.Code == "SA-X-VAT-OK"); // the purchase ledger still matches
        Assert.True(set.Issues.Has("SA-L-RATE", Severity.Warning)); // 1500 × 20 % ≠ 310
        Assert.False(set.Issues.Has("SA-L-TOTAL"));
        Assert.False(set.Issues.HasErrors, set.Issues.Describe());
    }

    [Fact]
    public void Changed_journal_amount_is_found_by_the_trial_balance_cross_check()
    {
        using var w = new SoftwareAWorkspace();
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.JournalFile), ws =>
        {
            var row = SoftwareAWorkspace.FindRow(ws, 4, (1, "1002"), (20, "703"));
            ws.Cell(row, 19).Value = 510; // Дебит
            ws.Cell(row, 27).Value = 510; // Кредит
        });
        var set = w.Load();

        var differences = set.Issues.Where(i => i.Code == "SA-X-TBJ").ToList();
        Assert.All(differences, i => Assert.Equal(Severity.Error, i.Severity));
        Assert.Equal(new[] { "SA-X-TBJ|202601|411", "SA-X-TBJ|202601|703", "SA-X-TBJ|202601|411/1" }, differences.Select(i => i.Key));
        Assert.Contains("Kt 750.00", differences[1].MessageEn);
        Assert.Contains("Kt 760.00", differences[1].MessageEn);
        Assert.False(set.Issues.Has("SA-X-TBJ-OK"));
        Assert.False(set.Issues.Has("SA-J-BAL")); // the article still balances
        // With differences, a journal that starts after the trial balance is pointed out as a possible cause.
        Assert.True(set.Issues.Has("SA-X-TBPART", Severity.Warning));
    }

    [Fact]
    public void Ledger_document_not_in_the_journal_is_reported_in_both_directions()
    {
        using var w = new SoftwareAWorkspace();
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws =>
            ws.Cell(SoftwareAWorkspace.FindRow(ws, 1, (4, "0000000103")), 4).Value = "0000000199");
        var set = w.Load();

        var lj = Assert.Single(set.Issues, i => i.Code == "SA-X-LJ");
        Assert.Equal(Severity.Warning, lj.Severity);
        Assert.Equal("SA-X-LJ|SalesLedger|0000000199|20260119", lj.Key);
        var jl = Assert.Single(set.Issues, i => i.Code == "SA-X-JL");
        Assert.Equal(Severity.Warning, jl.Severity);
        Assert.Equal("SA-X-JL|SalesLedger|1003-1", jl.Key);
        Assert.Single(set.Issues, i => i.Code == "SA-X-LJ-OK"); // the purchase ledger
        Assert.False(set.Issues.HasErrors, set.Issues.Describe());
    }
}

/// <summary>From the reports to an XSD-valid SAF-T file with a temp client database.</summary>
public class SoftwareAWorkflowTests
{
    [Fact]
    public void Import_learns_the_client_and_the_month_builds_without_errors_once_the_missing_data_is_filled()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var db = w.NewDb();

        // Client from the chart's EIK.
        var (client, created) = SourceWorkflow.FindOrCreateClient(db, set);
        Assert.True(created);
        Assert.True(client.Id > 0);
        Assert.Equal(DemoData.CompanyEik, client.Eik);
        Assert.Equal(DemoData.CompanyName, client.Name);
        Assert.Equal(SourceWorkflow.Profile, client.Profile);
        Assert.Equal(DemoData.CompanyEik, client.Header.Company.RegistrationNumber);
        Assert.Equal(DemoData.CompanyName, client.Header.Company.Name);
        var again = SourceWorkflow.FindOrCreateClient(db, set);
        Assert.False(again.Created);
        Assert.Equal(client.Id, again.Client.Id);

        // Import: accounts, parties, keys and the IBAN of 503/1.
        var imported = SourceWorkflow.Import(db, client, set, created: true);
        Assert.True(imported.ClientCreated);
        Assert.Equal(15, imported.Learned.NewAccounts);
        Assert.Equal(6, imported.Learned.NewParties);
        Assert.Equal(0, imported.Learned.UpdatedParties);
        Assert.Equal(18, imported.Learned.NewKeys);
        Assert.Equal(new[] { SoftwareADemo.Iban }, imported.IbansAdded);
        var stored = db.Client(client.Id)!;
        Assert.Equal(SoftwareADemo.Iban, Assert.Single(stored.Header.Company.BankAccounts).IBANNumber);
        Assert.Equal(w.Reports, stored.Options.LastFolder);
        Assert.Equal(6, db.Imports(client.Id).Count);

        var accounts = db.Accounts(client.Id).ToDictionary(a => a.Account);
        Assert.Equal(new[] { "101", "122", "304", "401", "411", "4531", "4532", "4538", "503", "602", "602/1", "602/2", "602/3", "702", "703" }, accounts.Keys);
        Assert.Equal((Analytics.Suppliers, "Bifunctional"), (accounts["401"].Analytics, accounts["401"].AccountType));
        Assert.Equal((Analytics.Customers, "Bifunctional"), (accounts["411"].Analytics, accounts["411"].AccountType));
        Assert.Equal(Analytics.Merge, accounts["503"].Analytics);
        Assert.Equal((Analytics.Split, "60212"), (accounts["602"].Analytics, accounts["602"].NraAccount));
        Assert.Equal("60206", accounts["602/1"].NraAccount);
        Assert.Equal("60202", accounts["602/2"].NraAccount);
        Assert.Equal("60203", accounts["602/3"].NraAccount);
        Assert.Equal("Passive", accounts["4532"].AccountType);
        Assert.All(accounts.Values, a => Assert.Equal("auto", a.Origin));

        var parties = db.Parties(client.Id).ToDictionary(p => p.Name);
        Assert.Equal(6, parties.Count);
        var eu = parties[SoftwareADemo.EuSupplierName];
        Assert.Equal((SoftwareADemo.EuSupplierVat, "DE", "123456789"), (eu.Vat, eu.Country, eu.Registration));
        var customer = parties[SoftwareADemo.CustomerName];
        Assert.Equal(("BG" + SoftwareADemo.CustomerEik, "BG", SoftwareADemo.CustomerEik), (customer.Vat, customer.Country, customer.Registration));
        var individual = parties[SoftwareADemo.PrivateCustomerName];
        Assert.Equal(("", "", "13"), (individual.Vat, individual.Registration, individual.InternalCode));
        // The accountant's name comes from the journal, not from the 20-character chart name.
        Assert.True(parties.ContainsKey(SoftwareADemo.AccountantName));
        var keys = db.PartyKeys(client.Id);
        Assert.Contains(keys, k => k.Kind == PartyKinds.Sub && k.Key == "411/2" && k.PartyId == individual.Id);
        Assert.Contains(keys, k => k.Kind == PartyKinds.Id && k.Key == SoftwareADemo.PrivateCustomerId && k.PartyId == individual.Id);
        Assert.Contains(keys, k => k.Kind == PartyKinds.Sub && k.Key == "401/4" && k.PartyId == eu.Id);

        // A second import learns nothing new.
        var second = SourceWorkflow.Import(db, db.Client(client.Id)!, set);
        Assert.Equal((0, 0, 0, 0), (second.Learned.NewAccounts, second.Learned.NewParties, second.Learned.UpdatedParties, second.Learned.NewKeys));
        Assert.Empty(second.IbansAdded);

        // The month as the reports give it: complete, but with the data the reports lack still missing.
        Assert.Equal(new[] { (2026, 1) }, SourceWorkflow.Months(set));
        var month = SourceWorkflow.BuildMonth(db, client.Id, set, 2026, 1);
        var a = month.Assembled;
        Assert.Equal((14, 44, 0), (a.Transactions, a.Lines, a.SkippedZeroLines));
        Assert.Equal((5, 3, 5), (a.SalesInvoices, a.PurchaseInvoices, a.Payments));
        Assert.Equal((3, 4), (a.Customers, a.Suppliers));
        Assert.Equal(new[] { "702=3", "703=2" }, a.MissingProducts.Select(m => $"{m.Key}={m.Value}").OrderBy(m => m, StringComparer.Ordinal));
        Assert.Equal(9, a.InvoiceLines.Count);
        foreach (var code in new[] { "SA-B-HDR", "SA-B-PARTY-ADDR", "SA-B-PRODUCT", "SA-B-QTY" })
            Assert.True(a.Issues.Has(code, Severity.Warning), code);
        Assert.True(month.Build.Issues.HasErrors);
        Assert.True(month.Build.Issues.Has("HDR-ADDR", Severity.Error));
        Assert.Equal(4, db.Client(client.Id)!.Options.JournalIds.Count);

        // Fill in what the reports do not contain.
        var c = db.Client(client.Id)!;
        c.Header.Company.Addresses.Add(new Address { StreetName = "ул. „Примерна“", Number = "1", City = "София", PostalCode = "1000", Country = "BG" });
        c.Header.Company.Contacts.Add(new Contact { ContactPerson = new PersonName { FirstName = "Мария", LastName = "Петрова" }, Telephone = { "+359 2 123 4567" } });
        c.Header.Ownership.IsPartOfGroup = "5";
        c.Options.QuantityOneWhenUnknown = true;
        db.SaveClient(c);
        foreach (var p in db.Parties(client.Id))
        {
            p.City = p.Country == "DE" ? "Berlin" : "София";
            if (p.Country.Length == 0) p.Country = "BG";
            db.SaveParty(client.Id, p);
        }
        db.SaveProducts(client.Id, new[]
        {
            new ProductMap { ProductCode = "702", Account = "702", Description = "Стоки", GoodsServices = "01", CnCode = "84713000", Uom = "H87" },
            new ProductMap { ProductCode = "703", Account = "703", Description = "Монтаж и услуги", GoodsServices = "02", CnCode = "00000000", Uom = "HUR" },
        });

        var done = SourceWorkflow.BuildMonth(db, client.Id, set, 2026, 1);
        Assert.True(done.Build.Issues.ErrorCount == 0, done.Build.Issues.Describe());
        Assert.True(done.Build.XsdValid, string.Join("\n", done.Build.SchemaErrors.Select(e => e.ToString())));
        Assert.True(done.Build.Success);
        Assert.Equal("999000009_01_2026.xml", done.Build.FileName);
        Assert.Empty(done.Assembled.MissingProducts);

        // What is left are the rules the accountants have not confirmed yet (docs/For_Confirmation.md), each naming
        // what it decided: the protocols, quantity 1, the private customer's internal ID, the 602 sub-accounts.
        var open = done.Build.Issues.Where(i => i.Severity == Severity.Warning).ToList();
        Assert.True(open.All(i => i.Code.StartsWith("SA-Q", StringComparison.Ordinal)), done.Build.Issues.Describe());
        Assert.Equal(new[] { "SA-Q2", "SA-Q3", "SA-Q4", "SA-Q5" }, open.Select(i => i.Code).Order(StringComparer.Ordinal));
        Assert.Contains("S 0000000001, P 0000000001", open.Single(i => i.Code == "SA-Q2").MessageEn);
        Assert.Contains(SoftwareADemo.PrivateCustomerName, open.Single(i => i.Code == "SA-Q4").MessageEn);
        Assert.Contains("602, 602/1, 602/2, 602/3", open.Single(i => i.Code == "SA-Q5").MessageEn);
        Assert.All(open, i => Assert.Equal(i.Code, i.Key));

        // Confirming the account mapping answers Q5 for this client; acknowledging the others keeps them as information.
        var confirmed = db.Accounts(client.Id).ToList();
        foreach (var acc in confirmed) acc.Confirmed = true;
        db.SaveAccounts(client.Id, confirmed);
        foreach (var code in new[] { "SA-Q2", "SA-Q3", "SA-Q4" }) db.SaveResolution(client.Id, new Resolution { IssueKey = code, Note = "test" });
        done = SourceWorkflow.BuildMonth(db, client.Id, set, 2026, 1);
        Assert.True(done.Build.Issues.WarningCount == 0, done.Build.Issues.Describe());
        Assert.False(done.Build.Issues.Has("SA-Q5"));
        Assert.True(done.Build.Issues.Has("SA-Q2", Severity.Info));

        var f = done.Assembled.File;
        Assert.Equal(new[] { "10999000017", "11DE123456789", "14BG13" }, f.MasterFiles.Customers.Select(x => x.CustomerID).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(new[] { "10999000024", "10999000031", "10999000056", "11DE123456789" }, f.MasterFiles.Suppliers.Select(x => x.SupplierID).OrderBy(x => x, StringComparer.Ordinal));
        var known = f.MasterFiles.Customers.Single(x => x.CustomerID == "10999000017");
        Assert.Equal((1800m, 1800m), (known.OpeningDebitBalance, known.ClosingDebitBalance));
        var landlord = f.MasterFiles.Suppliers.Single(x => x.SupplierID == "10999000056");
        Assert.Equal(960m, landlord.ClosingCreditBalance);
        Assert.Equal(new[] { "01", "01", "01", "09", "03" }, f.SourceDocuments.SalesInvoices.Invoices.Select(i => i.InvoiceType));
        Assert.Equal(new[] { "01", "01", "09" }, f.SourceDocuments.PurchaseInvoices.Invoices.Select(i => i.InvoiceType));
        var first = f.SourceDocuments.SalesInvoices.Invoices[0];
        var line = Assert.Single(first.Lines);
        Assert.Equal(("702", 1m, 2000m, "100211"), (line.ProductCode, line.Quantity, line.UnitPrice, line.TaxInformation.Single().TaxCode));
        Assert.Equal(5, f.SourceDocuments.Payments.Payments.Count);
        Assert.All(f.SourceDocuments.Payments.Payments, p => Assert.Equal("03", p.PaymentMethod));
    }

    [Fact]
    public void Stored_decision_turns_a_report_finding_into_information_when_the_month_is_built()
    {
        using var w = new SoftwareAWorkspace();
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws =>
        {
            var row = SoftwareAWorkspace.FindRow(ws, 1, (4, "0000000102"));
            var total = SoftwareAWorkspace.FindRow(ws, 1, (3, "Суми дневник"));
            foreach (var column in new[] { "10", "12" })
            {
                var col = SoftwareAWorkspace.LedgerColumn(ws, column);
                ws.Cell(row, col).Value = 310;
                ws.Cell(total, col).Value = ws.Cell(total, col).GetDouble() + 10;
            }
        });
        var set = w.Load();
        var db = w.NewDb();
        var (client, created) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set, created: created);

        var before = SourceWorkflow.BuildMonth(db, client.Id, set, 2026, 1);
        var finding = Assert.Single(before.Build.Issues, i => i.Code == "SA-X-VAT");
        Assert.Equal(Severity.Warning, finding.Severity);

        db.SaveResolution(client.Id, new Resolution { IssueKey = finding.Key!, Note = "проверено" });
        var after = SourceWorkflow.BuildMonth(db, client.Id, set, 2026, 1);
        var resolved = Assert.Single(after.Build.Issues, i => i.Code == "SA-X-VAT");
        Assert.Equal(Severity.Info, resolved.Severity);
        Assert.Equal($"[Прието] {finding.MessageBg} (проверено)", resolved.MessageBg);
        Assert.Equal($"[Acknowledged] {finding.MessageEn} (проверено)", resolved.MessageEn);
        // The finding itself stays in the report findings: only the build sees the decision.
        Assert.Equal(Severity.Warning, set.Issues.Single(i => i.Code == "SA-X-VAT").Severity);
    }
}

/// <summary>Decisions about findings (<see cref="Resolutions.Apply"/>).</summary>
public class ResolutionsTests
{
    [Fact]
    public void Apply_turns_resolved_errors_and_warnings_into_information_and_leaves_the_rest()
    {
        var data = new ClientData
        {
            Client = new ClientRecord { Id = 1, Name = DemoData.CompanyName, Eik = DemoData.CompanyEik },
            Resolutions =
            {
                new Resolution { IssueKey = "K-IGNORE", Action = Resolutions.Ignore, Note = "проверено" },
                new Resolution { IssueKey = "K-VALUE", Action = Resolutions.Value, Value = "100211" },
                new Resolution { IssueKey = "K-INFO" },
            },
        };
        var issues = new IssueList();
        issues.Error("SA-X-TBJ", "Разлика", "Difference", "file.xlsx!7", key: "K-IGNORE");
        issues.Warning("SA-B-NOVAT", "Без ДДС", "No VAT", key: "K-VALUE");
        var info = issues.Info("SA-X-NOTE", "Бележка", "Note", key: "K-INFO");
        var withoutKey = issues.Error("SA-X-OTHER", "Друго", "Other");
        var unresolved = issues.Warning("SA-X-OPEN", "Отворено", "Open", key: "K-NONE");

        var result = Resolutions.Apply(issues, new ClientMaps(data));

        Assert.Equal(issues.Select(i => i.Code), result.Select(i => i.Code));
        Assert.Equal(Severity.Info, result[0].Severity);
        Assert.Equal("[Прието] Разлика (проверено)", result[0].MessageBg);
        Assert.Equal("[Acknowledged] Difference (проверено)", result[0].MessageEn);
        Assert.Equal(("file.xlsx", 7, "K-IGNORE"), (result[0].Sheet, result[0].Row, result[0].Key));
        Assert.Equal(Severity.Info, result[1].Severity);
        Assert.Equal("[Решение: 100211] Без ДДС", result[1].MessageBg);
        Assert.Equal("[Decision: 100211] No VAT", result[1].MessageEn);
        Assert.Same(info, result[2]);
        Assert.Same(withoutKey, result[3]);
        Assert.Same(unresolved, result[4]);
        Assert.Equal(Severity.Error, issues[0].Severity); // the input list is not changed
    }
}
