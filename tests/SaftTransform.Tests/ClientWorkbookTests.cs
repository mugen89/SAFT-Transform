using ClosedXML.Excel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>The four mini workbooks: export from a client built from the demo reports, edit with ClosedXML, import.</summary>
public class ClientWorkbookTests
{
    private static ReferenceData R => ReferenceData.Current;

    /// <summary>First data row of every mini workbook (title, notes, header in row 5).</summary>
    private const int FirstRow = 6;

    private sealed record Exported(ClientDb Db, ClientRecord Client, SourceSet Set, IReadOnlyList<string> Paths)
    {
        public string PathOf(WorkbookKind kind) => Paths.Single(p => ClientWorkbooks.KindOf(p) == kind);
    }

    private static Exported Export(SoftwareAWorkspace w)
    {
        var set = w.Load();
        var db = w.NewDb();
        var (client, created) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set, created: created);
        var month = SourceWorkflow.BuildMonth(db, client.Id, set, 2026, 1);
        var paths = SourceWorkflow.ExportWorkbooks(db, client.Id, month, Path.Combine(w.Root, "workbooks"));
        return new Exported(db, client, set, paths);
    }

    private static void EditSheet(string path, string sheet, Action<IXLWorksheet> edit) => SoftwareAWorkspace.Edit(path, edit, sheet);

    private static int Row(IXLWorksheet ws, params (int Column, string Text)[] match) => SoftwareAWorkspace.FindRow(ws, FirstRow, match);

    /// <summary>The first row after the data (column A and B empty).</summary>
    private static int NextRow(IXLWorksheet ws)
    {
        var r = FirstRow;
        while (!ws.Cell(r, 1).Value.IsBlank || !ws.Cell(r, 2).Value.IsBlank) r++;
        return r;
    }

    [Fact]
    public void Exported_workbooks_are_recognised_and_import_unchanged_without_errors()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);

        Assert.Equal(new[] { "999000009_accounts.xlsx", "999000009_parties.xlsx", "999000009_products.xlsx", "999000009_invoice-lines_2026-01.xlsx" },
            e.Paths.Select(Path.GetFileName));
        Assert.Equal(new WorkbookKind?[] { WorkbookKind.Accounts, WorkbookKind.Parties, WorkbookKind.Products, WorkbookKind.InvoiceLines },
            e.Paths.Select(ClientWorkbooks.KindOf));
        Assert.Null(ClientWorkbooks.KindOf(w.PathOf(SoftwareADemo.JournalFile)));
        Assert.Throws<InvalidDataException>(() => ClientWorkbooks.Import(w.PathOf(SoftwareADemo.JournalFile), e.Db, e.Client.Id, R));

        var (kind, accounts) = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Accounts), e.Db, e.Client.Id, R);
        Assert.Equal(WorkbookKind.Accounts, kind);
        Assert.Equal((15, 0, 0, 0), (accounts.Read, accounts.Added, accounts.Changed, accounts.Removed));
        Assert.Empty(accounts.Issues);

        var parties = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Parties), e.Db, e.Client.Id, R).Result;
        Assert.Equal((6, 0, 0), (parties.Read, parties.Added, parties.Changed));
        Assert.Equal(0, parties.Issues.ErrorCount);
        Assert.Equal(6, parties.Issues.Count(i => i.Code == "WB-PTY-ADDR")); // no city yet

        // The suggested rows of the revenue accounts are stored when the workbook is imported.
        var products = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Products), e.Db, e.Client.Id, R).Result;
        Assert.Equal((2, 2, 0), (products.Read, products.Added, products.Changed));
        Assert.Equal(0, products.Issues.ErrorCount);
        Assert.Equal(1, products.Issues.Count(i => i.Code == "WB-PRD-REQ")); // no unit yet for the goods; the services come with theirs
        var stored = e.Db.Products(e.Client.Id);
        Assert.Equal(new[] { ("702", "702", "01", "", ""), ("703", "703", "02", "00000000", "H87") },
            stored.Select(p => (p.ProductCode, p.Account, p.GoodsServices, p.CnCode, p.Uom)));

        var lines = ClientWorkbooks.Import(e.PathOf(WorkbookKind.InvoiceLines), e.Db, e.Client.Id, R).Result;
        Assert.Equal((9, 9), (lines.Read, lines.Added));
        Assert.Empty(lines.Issues);
        var storedLines = e.Db.InvoiceLines(e.Client.Id);
        Assert.Equal(9, storedLines.Count);
        // Document numbers are stored without the leading zeros.
        Assert.Equal(new[] { "1", "101", "102", "103", "104" }, storedLines.Where(l => l.Side == "S").Select(l => l.DocNumber).Distinct().OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void Edited_workbooks_change_the_client_data_and_the_next_build()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);

        // Accounts: another NRA account for 602/3 (confirmed), "Колич." of 702 is a quantity.
        EditSheet(e.PathOf(WorkbookKind.Accounts), "Сметки", ws =>
        {
            var transport = Row(ws, (1, "602/3"));
            ws.Cell(transport, 3).Value = "60212";
            ws.Cell(transport, 9).Value = "Y";
            ws.Cell(Row(ws, (1, "702")), 8).Value = "quantity";
        });
        var accounts = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Accounts), e.Db, e.Client.Id, R).Result;
        Assert.Equal((15, 0, 2), (accounts.Read, accounts.Added, accounts.Changed));
        Assert.Empty(accounts.Issues);
        var maps = e.Db.Accounts(e.Client.Id).ToDictionary(a => a.Account);
        Assert.Equal(("60212", true, "import"), (maps["602/3"].NraAccount, maps["602/3"].Confirmed, maps["602/3"].Origin));
        Assert.Equal(("quantity", "import"), (maps["702"].QuantityMeaning, maps["702"].Origin));
        Assert.Equal(("60206", false, "auto"), (maps["602/1"].NraAccount, maps["602/1"].Confirmed, maps["602/1"].Origin));

        // Parties: a city and an address, a new party (its country from the VAT number).
        EditSheet(e.PathOf(WorkbookKind.Parties), "Контрагенти", ws =>
        {
            var customer = Row(ws, (2, SoftwareADemo.CustomerName));
            ws.Cell(customer, 6).Value = "София";
            ws.Cell(customer, 7).Value = "ул. „Примерна“ 5";
            ws.Cell(customer, 8).Value = "1000";
            ws.Cell(Row(ws, (2, SoftwareADemo.EuSupplierName)), 6).Value = "Berlin";
            var added = NextRow(ws);
            ws.Cell(added, 2).Value = "Нов Клиент Пример ЕООД";
            ws.Cell(added, 3).Value = "999000063";
            ws.Cell(added, 4).Value = "BG999000063";
            ws.Cell(added, 6).Value = "Пловдив";
        });
        var parties = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Parties), e.Db, e.Client.Id, R).Result;
        Assert.Equal((7, 1, 2), (parties.Read, parties.Added, parties.Changed));
        Assert.Equal(0, parties.Issues.ErrorCount);
        Assert.Equal(4, parties.Issues.Count(i => i.Code == "WB-PTY-ADDR"));
        var byName = e.Db.Parties(e.Client.Id).ToDictionary(p => p.Name);
        Assert.Equal(7, byName.Count);
        var customerRecord = byName[SoftwareADemo.CustomerName];
        Assert.Equal(("София", "ул. „Примерна“ 5", "1000"), (customerRecord.City, customerRecord.Street, customerRecord.PostalCode));
        Assert.Equal(("Berlin", "DE"), (byName[SoftwareADemo.EuSupplierName].City, byName[SoftwareADemo.EuSupplierName].Country));
        var added = byName["Нов Клиент Пример ЕООД"];
        Assert.True(added.Id > 0);
        Assert.Equal(("999000063", "BG999000063", "BG", "Пловдив"), (added.Registration, added.Vat, added.Country, added.City));
        Assert.Contains(e.Db.PartyKeys(e.Client.Id), k => k.Kind == PartyKinds.Name && k.Key == SourceText.NameKey(added.Name) && k.PartyId == added.Id);

        // Products: CN code and unit for the suggested rows, and a product used only by its code.
        EditSheet(e.PathOf(WorkbookKind.Products), "Продукти", ws =>
        {
            var goods = Row(ws, (1, "702"));
            ws.Cell(goods, 4).Value = "Стоки";
            ws.Cell(goods, 6).Value = "84713000";
            ws.Cell(goods, 7).Value = "H87";
            var services = Row(ws, (1, "703"));
            ws.Cell(services, 4).Value = "Монтаж и услуги";
            ws.Cell(services, 6).Value = "00000000";
            ws.Cell(services, 7).Value = "HUR";
            var added = NextRow(ws);
            ws.Cell(added, 1).Value = "P-100";
            ws.Cell(added, 4).Value = "Монитор Пример";
            ws.Cell(added, 5).Value = "01";
            ws.Cell(added, 6).Value = "84713000";
            ws.Cell(added, 7).Value = "H87";
        });
        var products = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Products), e.Db, e.Client.Id, R).Result;
        Assert.Equal((3, 3, 0), (products.Read, products.Added, products.Changed));
        Assert.Empty(products.Issues);
        var codes = e.Db.Products(e.Client.Id).ToDictionary(p => p.ProductCode);
        Assert.Equal(("84713000", "H87", "Стоки"), (codes["702"].CnCode, codes["702"].Uom, codes["702"].Description));
        Assert.Equal(("00000000", "HUR", "02"), (codes["703"].CnCode, codes["703"].Uom, codes["703"].GoodsServices));
        Assert.Equal(("", "01"), (codes["P-100"].Account, codes["P-100"].GoodsServices));

        // Invoice lines: quantity and price, and invoice 102's goods line split in two.
        EditSheet(e.PathOf(WorkbookKind.InvoiceLines), "Редове", ws =>
        {
            var first = Row(ws, (1, "S"), (2, "0000000101"), (6, "1"));
            ws.Cell(first, 8).Value = "702";
            ws.Cell(first, 10).Value = 10;
            ws.Cell(first, 11).Value = "H87";
            ws.Cell(first, 12).Value = 200;
            var split = Row(ws, (1, "S"), (2, "0000000102"), (6, "1"));
            ws.Cell(split, 8).Value = "702";
            ws.Cell(split, 10).Value = 3;
            ws.Cell(split, 11).Value = "H87";
            ws.Cell(split, 12).Value = 200;
            ws.Cell(split, 13).Value = 600;
            var added = NextRow(ws);
            ws.Cell(added, 1).Value = "S";
            ws.Cell(added, 2).Value = "0000000102";
            ws.Cell(added, 3).Value = new DateTime(2026, 1, 14);
            ws.Cell(added, 4).Value = "Фактура";
            ws.Cell(added, 5).Value = SoftwareADemo.CustomerName;
            ws.Cell(added, 6).Value = 3;
            ws.Cell(added, 7).Value = "702";
            ws.Cell(added, 8).Value = "P-100";
            ws.Cell(added, 9).Value = "Монитор Пример";
            ws.Cell(added, 10).Value = 2;
            ws.Cell(added, 11).Value = "H87";
            ws.Cell(added, 12).Value = 200;
            ws.Cell(added, 13).Value = 400;
            ws.Cell(added, 14).Value = "100211";
        });
        var lines = ClientWorkbooks.Import(e.PathOf(WorkbookKind.InvoiceLines), e.Db, e.Client.Id, R).Result;
        Assert.Equal((10, 10), (lines.Read, lines.Added));
        Assert.Empty(lines.Issues);
        var stored = e.Db.InvoiceLines(e.Client.Id);
        Assert.Equal(10, stored.Count);
        var doc102 = stored.Where(l => l.Side == "S" && l.DocNumber == "102").OrderBy(l => l.LineNo).ToList();
        Assert.Equal(new[] { 1, 2, 3 }, doc102.Select(l => l.LineNo));
        Assert.Equal(new decimal?[] { 600m, 500m, 400m }, doc102.Select(l => l.Amount));
        var line101 = stored.Single(l => l.Side == "S" && l.DocNumber == "101");
        Assert.Equal((10m, 200m, "H87", "702"), (line101.Quantity, line101.UnitPrice, line101.Uom, line101.ProductCode));

        // The next build uses all of it.
        var rebuilt = SourceWorkflow.BuildMonth(e.Db, e.Client.Id, e.Set, 2026, 1);
        var f = rebuilt.Assembled.File;
        Assert.Equal("60212", f.MasterFiles.GeneralLedgerAccounts.Single(a => a.TaxpayerAccountID == "602/3").AccountID);
        var invoices = f.SourceDocuments.SalesInvoices.Invoices;
        var i101 = Assert.Single(invoices.Single(i => i.InvoiceNo == "0000000101").Lines);
        Assert.Equal(("702", 10m, 200m, "H87"), (i101.ProductCode, i101.Quantity, i101.UnitPrice, i101.InvoiceUOM));
        var i102 = invoices.Single(i => i.InvoiceNo == "0000000102").Lines;
        Assert.Equal(new decimal?[] { 600m, 500m, 400m }, i102.Select(l => l.InvoiceLineAmount!.Value));
        Assert.Equal(new[] { "702", "703", "P-100" }, i102.Select(l => l.ProductCode));
        Assert.Equal(300m, i102.Sum(l => l.TaxInformation.Single().TaxAmount!.Value));
        Assert.False(rebuilt.Assembled.Issues.Has("SA-B-INV-IMPSUM"), rebuilt.Assembled.Issues.Describe());
        Assert.Empty(rebuilt.Assembled.MissingProducts);
    }

    [Fact]
    public void Invalid_values_are_reported_and_not_stored()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);

        EditSheet(e.PathOf(WorkbookKind.Accounts), "Сметки", ws =>
        {
            ws.Cell(Row(ws, (1, "503")), 3).Value = "50399";
            ws.Cell(Row(ws, (1, "4538")), 5).Value = "X";
            ws.Cell(Row(ws, (1, "411")), 6).Value = "partners";
            ws.Cell(Row(ws, (1, "702")), 8).Value = "pieces";
        });
        var accounts = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Accounts), e.Db, e.Client.Id, R).Result;
        Assert.Equal(new[] { "WB-ACC-NRA", "WB-ACC-TYPE", "WB-ACC-AN", "WB-ACC-QTY" }.OrderBy(c => c),
            accounts.Issues.Where(i => i.Severity == Severity.Error).Select(i => i.Code).OrderBy(c => c));
        Assert.Equal((15, 0), (accounts.Read, accounts.Changed));
        var maps = e.Db.Accounts(e.Client.Id).ToDictionary(a => a.Account);
        Assert.Equal("503", maps["503"].NraAccount);
        Assert.Equal("Bifunctional", maps["4538"].AccountType);
        Assert.Equal(Analytics.Customers, maps["411"].Analytics);
        Assert.Equal("", maps["702"].QuantityMeaning);

        EditSheet(e.PathOf(WorkbookKind.Parties), "Контрагенти", ws =>
        {
            var eu = Row(ws, (2, SoftwareADemo.EuSupplierName));
            ws.Cell(eu, 5).Value = "XX";
            ws.Cell(eu, 6).Value = "Berlin";
            ws.Cell(Row(ws, (2, SoftwareADemo.CustomerName)), 9).Value = "10BG999000017";
            var unknown = NextRow(ws);
            ws.Cell(unknown, 1).Value = 999;
            ws.Cell(unknown, 2).Value = "Няма Такъв ООД";
            ws.Cell(unknown + 1, 3).Value = "999000070";
        });
        var parties = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Parties), e.Db, e.Client.Id, R).Result;
        var country = Assert.Single(parties.Issues, i => i.Code == "WB-PTY-COUNTRY");
        Assert.Equal((Severity.Error, "XX"), (country.Severity, country.Value));
        Assert.True(parties.Issues.Has("WB-PTY-SAFTID", Severity.Error));
        Assert.True(parties.Issues.Has("WB-PTY-ID", Severity.Error));
        Assert.True(parties.Issues.Has("WB-PTY-NAME", Severity.Error));
        Assert.Equal(0, parties.Added);
        var byName = e.Db.Parties(e.Client.Id).ToDictionary(p => p.Name);
        Assert.Equal(6, byName.Count);
        // The row is stored without the invalid country.
        Assert.Equal(("DE", "Berlin"), (byName[SoftwareADemo.EuSupplierName].Country, byName[SoftwareADemo.EuSupplierName].City));
        Assert.Equal("", byName[SoftwareADemo.CustomerName].SaftId);

        EditSheet(e.PathOf(WorkbookKind.Products), "Продукти", ws =>
        {
            var r = NextRow(ws);
            ws.Cell(r, 1).Value = "702"; // a second row for the same code
            ws.Cell(r + 1, 1).Value = "P-1";
            ws.Cell(r + 1, 4).Value = "Стока";
            ws.Cell(r + 1, 5).Value = "03";
            ws.Cell(r + 2, 1).Value = "0";
            ws.Cell(r + 3, 2).Value = "702";
            ws.Cell(r + 3, 4).Value = "Без код";
        });
        var products = ClientWorkbooks.Import(e.PathOf(WorkbookKind.Products), e.Db, e.Client.Id, R).Result;
        Assert.True(products.Issues.Has("WB-PRD-DUP", Severity.Error));
        Assert.True(products.Issues.Has("WB-PRD-GS", Severity.Error));
        Assert.True(products.Issues.Has("WB-PRD-CODE", Severity.Error));
        Assert.True(products.Issues.Has("WB-PRD-ZERO", Severity.Warning));
        Assert.Equal(new[] { "702", "703" }, e.Db.Products(e.Client.Id).Select(p => p.ProductCode));

        EditSheet(e.PathOf(WorkbookKind.InvoiceLines), "Редове", ws =>
        {
            ws.Cell(Row(ws, (1, "P"), (2, "0000000789")), 14).Value = "999999";
            var r = NextRow(ws);
            ws.Cell(r, 1).Value = "S";
            ws.Cell(r, 2).Value = "0000000103";
            ws.Cell(r, 3).Value = new DateTime(2026, 1, 19);
            ws.Cell(r, 6).Value = 2;
            ws.Cell(r, 9).Value = "Без стойност";
            ws.Cell(r + 1, 1).Value = "X";
            ws.Cell(r + 1, 2).Value = "0000000103";
            ws.Cell(r + 1, 13).Value = 10;
        });
        var lines = ClientWorkbooks.Import(e.PathOf(WorkbookKind.InvoiceLines), e.Db, e.Client.Id, R).Result;
        Assert.True(lines.Issues.Has("WB-INV-TAX", Severity.Error));
        Assert.True(lines.Issues.Has("WB-INV-AMOUNT", Severity.Error));
        Assert.True(lines.Issues.Has("WB-INV-DOC", Severity.Error));
        Assert.DoesNotContain(e.Db.InvoiceLines(e.Client.Id), l => l.Description == "Без стойност");
    }

    [Fact]
    public void Deleting_a_product_in_the_workbook_removes_it()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);
        e.Db.SaveProducts(e.Client.Id, new[] { new ProductMap { ProductCode = "P-100", Description = "Монитор Пример", GoodsServices = "01", CnCode = "84713000", Uom = "H87" } });
        var path = Path.Combine(w.Root, "products-again.xlsx");
        var data = e.Db.Load(e.Client.Id);
        ClientWorkbooks.ExportProducts(path, data.Client, data.Products, data.Accounts, Array.Empty<string>(), R);

        EditSheet(path, "Продукти", ws => ws.Cell(Row(ws, (1, "P-100")), 9).Value = "Y");
        var (kind, result) = ClientWorkbooks.Import(path, e.Db, e.Client.Id, R);

        Assert.Equal(WorkbookKind.Products, kind);
        Assert.Equal((1, 1, 0), (result.Read, result.Removed, result.Added));
        Assert.Empty(e.Db.Products(e.Client.Id));
    }

    [Fact]
    public void Imported_line_with_another_tax_code_keeps_the_ledger_vat_and_is_reported()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);
        EditSheet(e.PathOf(WorkbookKind.InvoiceLines), "Редове", ws => ws.Cell(Row(ws, (1, "P"), (2, "0000000789")), 14).Value = "100332");
        var imported = ClientWorkbooks.Import(e.PathOf(WorkbookKind.InvoiceLines), e.Db, e.Client.Id, R).Result;
        Assert.Equal(0, imported.Issues.ErrorCount);

        var month = SourceWorkflow.BuildMonth(e.Db, e.Client.Id, e.Set, 2026, 1);

        // The document has one ledger column: its code and VAT win, and the replaced code is reported.
        var invoice = month.Assembled.File.SourceDocuments.PurchaseInvoices.Invoices.Single(i => i.InvoiceNo == "0000000789");
        Assert.Equal(160m, Vat(invoice));
        Assert.Equal("100331", invoice.Lines.Single().TaxInformation.Single().TaxCode);
        var issue = Assert.Single(month.Assembled.Issues, i => i.Code == "SA-B-INV-IMPCODE");
        Assert.Equal(Severity.Warning, issue.Severity);
        Assert.Contains("0000000789 (100332 → 100331)", issue.MessageEn);
    }

    [Fact]
    public void Imported_lines_are_placed_on_the_ledger_columns_of_their_tax_codes()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);
        // Invoice 0000000102 in the ledger: 1000 at 20 % and 500 at 9 % (the journal still says 1500 at 20 %).
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws =>
        {
            var row = SoftwareAWorkspace.FindRow(ws, 1, (4, "0000000102"));
            var total = SoftwareAWorkspace.FindRow(ws, 1, (3, "Суми дневник"));
            foreach (var (column, amount) in new[] { ("10", 245m), ("11", 1000m), ("12", 200m), ("17", 500m), ("18", 45m) })
            {
                var c = SoftwareAWorkspace.LedgerColumn(ws, column);
                var old = (decimal)(ws.Cell(row, c).Value.IsNumber ? ws.Cell(row, c).Value.GetNumber() : 0);
                ws.Cell(row, c).Value = amount;
                ws.Cell(total, c).Value = (decimal)(ws.Cell(total, c).Value.IsNumber ? ws.Cell(total, c).Value.GetNumber() : 0) - old + amount;
            }
        });
        var set = w.Load();
        Assert.Equal(0, ClientWorkbooks.Import(e.PathOf(WorkbookKind.InvoiceLines), e.Db, e.Client.Id, R).Result.Issues.ErrorCount);

        // Both imported lines still say 100211, so the 9 % column would get no line: the workbook's lines are not used,
        // the journal's lines are (one whole line per column), and the ledger's VAT is kept.
        var month = SourceWorkflow.BuildMonth(e.Db, e.Client.Id, set, 2026, 1);
        var unused = Assert.Single(month.Assembled.Issues, i => i.Code == "SA-B-INV-IMPTAX");
        Assert.Equal(Severity.Warning, unused.Severity);
        Assert.Contains("0000000102 (100213: 0 ≠ 500.00)", unused.MessageEn);
        var invoice = month.Assembled.File.SourceDocuments.SalesInvoices.Invoices.Single(i => i.InvoiceNo == "0000000102");
        Assert.Equal(245m, Vat(invoice));
        Assert.Equal(new[] { (1000m, "100211", 200m), (500m, "100213", 45m) }, Lines(invoice));

        // With the 9 % code on the installation line the workbook's lines are used.
        EditSheet(e.PathOf(WorkbookKind.InvoiceLines), "Редове", ws => ws.Cell(Row(ws, (1, "S"), (2, "0000000102"), (7, "703")), 14).Value = "100213");
        Assert.Equal(0, ClientWorkbooks.Import(e.PathOf(WorkbookKind.InvoiceLines), e.Db, e.Client.Id, R).Result.Issues.ErrorCount);
        month = SourceWorkflow.BuildMonth(e.Db, e.Client.Id, set, 2026, 1);
        Assert.False(month.Assembled.Issues.Has("SA-B-INV-IMPTAX"), month.Assembled.Issues.Describe());
        Assert.False(month.Assembled.Issues.Has("SA-B-INV-IMPSUM"), month.Assembled.Issues.Describe());
        Assert.False(month.Assembled.Issues.Has("SA-B-INV-IMPCODE"), month.Assembled.Issues.Describe());
        invoice = month.Assembled.File.SourceDocuments.SalesInvoices.Invoices.Single(i => i.InvoiceNo == "0000000102");
        Assert.Equal(245m, Vat(invoice));
        Assert.Equal(new[] { (1000m, "100211", 200m), (500m, "100213", 45m) }, Lines(invoice));
    }

    [Fact]
    public void A_document_in_sales_column_23_is_flagged_as_not_confirmed_until_the_client_sets_the_code()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);
        // Invoice 0000000103 as a supply with its place outside Bulgaria: base 250 in column 23, no VAT.
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws =>
        {
            var row = SoftwareAWorkspace.FindRow(ws, 1, (4, "0000000103"));
            foreach (var (column, amount) in new[] { ("10", 0m), ("11", 0m), ("12", 0m), ("23", 250m) })
                ws.Cell(row, SoftwareAWorkspace.LedgerColumn(ws, column)).Value = amount;
        });
        var set = w.Load();

        var month = SourceWorkflow.BuildMonth(e.Db, e.Client.Id, set, 2026, 1);
        var q1 = Assert.Single(month.Assembled.Issues, i => i.Code == "SA-Q1");
        Assert.Equal(Severity.Warning, q1.Severity);
        Assert.Contains("100218", q1.MessageEn);
        Assert.Contains("Affects 1: 0000000103", q1.MessageEn);
        var invoice = month.Assembled.File.SourceDocuments.SalesInvoices.Invoices.Single(i => i.InvoiceNo == "0000000103");
        Assert.Equal("100218", invoice.Lines.Single().TaxInformation.Single().TaxCode);

        var client = e.Db.Client(e.Client.Id)!;
        client.Options.TaxCodes["sales:23"] = "100218";
        e.Db.SaveClient(client);
        month = SourceWorkflow.BuildMonth(e.Db, e.Client.Id, set, 2026, 1);
        Assert.False(month.Assembled.Issues.Has("SA-Q1"), month.Assembled.Issues.Describe());
    }

    private static decimal Vat(SaftTransform.Core.Model.Invoice invoice) =>
        invoice.Lines.SelectMany(l => l.TaxInformation).Sum(t => t.TaxAmount?.Value ?? 0m);

    private static (decimal Base, string Code, decimal Vat)[] Lines(SaftTransform.Core.Model.Invoice invoice) =>
        invoice.Lines.Select(l => (l.InvoiceLineAmount?.Value ?? 0m, l.TaxInformation.Single().TaxCode ?? "", l.TaxInformation.Single().TaxAmount?.Value ?? 0m))
            .OrderBy(l => l.Item2, StringComparer.Ordinal).ToArray();

    [Fact]
    public void Credit_note_line_with_a_negative_quantity_is_consistent()
    {
        using var w = new SoftwareAWorkspace();
        var e = Export(w);
        EditSheet(e.PathOf(WorkbookKind.InvoiceLines), "Редове", ws =>
        {
            var row = Row(ws, (2, "0000000104"));
            ws.Cell(row, 10).Value = -1;
            ws.Cell(row, 12).Value = 200;
        });

        var result = ClientWorkbooks.Import(e.PathOf(WorkbookKind.InvoiceLines), e.Db, e.Client.Id, R).Result;

        Assert.False(result.Issues.Has("WB-INV-QxP"), result.Issues.Describe());
    }
}
