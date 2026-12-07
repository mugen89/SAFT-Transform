using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>A double click on a finding of the monthly file opens the form, the record and the field where it is fixed.</summary>
public sealed class FixTargetTests
{
    private static (MonthBuildResult Built, ClientDb Db, ClientRecord Client, SourceSet Set) DemoMonth(SoftwareAWorkspace w)
    {
        var set = w.Load();
        var db = w.NewDb();
        var (client, _) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set);
        return (SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month), db, client, set);
    }

    private static FixTarget Target(MonthBuildResult b, Func<Issue, bool> which) => FixTargets.Of(b.Build.Issues.First(which), b);

    private static long PartyId(ClientDb db, ClientRecord c, string name) => db.Parties(c.Id).Single(p => p.Name == name).Id;

    [Fact]
    public void A_party_without_a_city_opens_its_row_in_the_register()
    {
        using var w = new SoftwareAWorkspace();
        var (b, db, client, _) = DemoMonth(w);

        var supplier = Target(b, i => i.Code == "REQ" && i.Sheet == SoftwareADemo.SupplierName && i.Field == "City");
        Assert.Equal(FixPlace.PartyAddress, supplier.Place);
        Assert.Equal("City", supplier.Field);
        Assert.Equal(new[] { PartyId(db, client, SoftwareADemo.SupplierName) }, supplier.PartyIds);

        var country = Target(b, i => i.Code == "REQ" && i.Sheet == SoftwareADemo.PrivateCustomerName && i.Field == "Country");
        Assert.Equal("Country", country.Field);
        Assert.Equal(new[] { PartyId(db, client, SoftwareADemo.PrivateCustomerName) }, country.PartyIds);

        // A document's billing address: the party of the document, found by its VAT ledger row.
        var billing = b.Build.Issues.First(i => i.Code == "REQ" && i.Field == "BillingCity" && i.Sheet == SoftwareADemo.SalesLedgerFile);
        var target = FixTargets.Of(billing, b);
        Assert.Equal(FixPlace.PartyAddress, target.Place);
        var expected = b.Assembled.InvoiceLines.First(l => l.DocumentRef == $"{billing.Sheet}!{billing.Row}").PartyId;
        Assert.NotEqual(0, expected);
        Assert.Equal(new[] { expected }, target.PartyIds);

        // The month's summary: the whole list.
        var all = Target(b, i => i.Code == "SA-B-PARTY-ADDR");
        Assert.True(all.All);
        Assert.Empty(all.PartyIds);
    }

    [Fact]
    public void A_party_with_an_address_is_corrected_in_the_mapping()
    {
        using var w = new SoftwareAWorkspace();
        var (_, db, client, set) = DemoMonth(w);
        var supplier = db.Parties(client.Id).Single(p => p.Name == SoftwareADemo.SupplierName);
        supplier.City = "София";
        supplier.Country = "XX";
        db.SaveParty(client.Id, supplier);

        var b = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        var target = Target(b, i => i.Code == "ADDR-COUNTRY" && i.Sheet == SoftwareADemo.SupplierName);
        Assert.Equal(FixPlace.Party, target.Place);
        Assert.Equal("Country", target.Field);
        Assert.Equal(new[] { supplier.Id }, target.PartyIds);
    }

    [Fact]
    public void A_line_without_a_quantity_opens_the_line_and_a_line_without_a_product_its_account()
    {
        using var w = new SoftwareAWorkspace();
        var (b, _, _, _) = DemoMonth(w);

        // A line built from a journal row.
        var quantity = Target(b, i => i.Code == "REQ" && i.Field == "Quantity" && i.Sheet == SoftwareADemo.JournalFile);
        Assert.Equal(FixPlace.InvoiceLine, quantity.Place);
        Assert.Equal("Quantity", quantity.Field);
        Assert.NotNull(quantity.Line);
        Assert.Null(quantity.Line!.Line.Quantity);
        // A line built from the ledger's columns: the ledger row.
        var fromLedger = Target(b, i => i.Code == "REQ" && i.Field == "UnitPrice" && i.Sheet == SoftwareADemo.SalesLedgerFile);
        Assert.Equal("UnitPrice", fromLedger.Field);
        Assert.Equal(SoftwareADemo.SalesLedgerFile, IssueList.ParseRef(fromLedger.Line!.SourceRef).Sheet);
        Assert.True(Target(b, i => i.Code == "SA-B-QTY").All);

        var product = Target(b, i => i.Code == "REQ" && i.Field == "ProductCode");
        Assert.Equal(FixPlace.Product, product.Place);
        Assert.Contains(product.Account, b.Assembled.MissingProducts.Keys);
        Assert.True(Target(b, i => i.Code == "SA-B-PRODUCT").All);
    }

    [Fact]
    public void Account_and_product_findings_point_at_their_record()
    {
        using var w = new SoftwareAWorkspace();
        var (first, db, client, set) = DemoMonth(w);
        var account = db.Load(client.Id).Accounts.First(a => a.Account == first.Assembled.MissingProducts.Keys.First());
        account.NraAccount = "7999";
        db.SaveAccounts(client.Id, new[] { account });
        db.SaveProducts(client.Id, new[] { new ProductMap { ProductCode = "P-1", Account = account.Account, Description = "Стока", GoodsServices = "01" } });

        var b = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        // The chart's account: the finding is located at the account.
        var chart = b.Build.Issues.First(i => i.Code == "ACC-NOM" && i.Sheet == account.Account);
        var target = FixTargets.Of(chart, b);
        Assert.Equal(FixPlace.Account, target.Place);
        Assert.Equal(account.Account, target.Account);
        Assert.Equal("NraAccount", target.Field);
        // A journal line on the account: the line's account.
        var line = b.Build.Issues.First(i => i.Code == "ACC-NOM" && i.Sheet == SoftwareADemo.JournalFile);
        Assert.Equal(account.Account, FixTargets.Of(line, b).Account);

        // The product without CN code and unit: its row and the column.
        var cn = FixTargets.Of(b.Build.Issues.First(i => i.Code == "REQ" && i.Sheet == "P-1" && i.Field == "ProductCommodityCode"), b);
        Assert.Equal((FixPlace.Product, "P-1", "CnCode"), (cn.Place, cn.ProductCode, cn.Field));
        var unit = FixTargets.Of(b.Build.Issues.First(i => i.Code == "REQ" && i.Sheet == "P-1" && i.Field == "UOMBase"), b);
        Assert.Equal("Uom", unit.Field);
    }

    [Fact]
    public void Company_findings_open_the_part_of_the_client_they_are_about()
    {
        using var w = new SoftwareAWorkspace();
        var (b, db, client, set) = DemoMonth(w);

        Assert.Equal((FixPlace.Client, "City"), Pair(Target(b, i => i.Code == "HDR-ADDR")));
        Assert.Equal("IsPartOfGroup", Target(b, i => i.Code == "REQ" && i.Field == "IsPartOfGroup").Field);
        Assert.Equal("BeneficialOwners", Target(b, i => i.Code == "HDR-BO-NONE").Field);
        Assert.Equal("Telephone", Target(b, i => i.Code == "PRE-CONTACT").Field);
        Assert.Equal("UltimateOwners", Target(b, i => i.Code == "REQ" && i.Field == "UltimateOwnerUICBG").Field);
        var summary = Target(b, i => i.Code == "SA-B-HDR");
        Assert.Equal((FixPlace.Client, (string?)null, true), (summary.Place, summary.Field, summary.All));

        // A wrong IBAN of the company is company data too.
        var stored = db.Client(client.Id)!;
        stored.Header.Company.BankAccounts.Add(new BankAccount { IBANNumber = "BG80BNBG96611020345679" });
        db.SaveClient(stored);
        var again = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        var iban = again.Build.Issues.First(i => i.Code == "BANK-IBAN");
        Assert.Equal(IssueGroups.Header, IssueGroups.Of(iban));
        Assert.Equal((FixPlace.Client, "BankAccounts"), Pair(FixTargets.Of(iban, again)));
    }

    [Fact]
    public void Questions_are_decided_report_findings_point_at_the_report_and_notes_have_no_form()
    {
        using var w = new SoftwareAWorkspace();
        var (b, _, _, _) = DemoMonth(w);

        Assert.Equal(FixPlace.Decision, Target(b, i => i.Code.StartsWith("SA-Q", StringComparison.Ordinal)).Place);
        var report = Target(b, i => i.Code == "SA-J-NEG");
        Assert.Equal(FixPlace.Report, report.Place);
        Assert.Equal(w.PathOf(SoftwareADemo.JournalFile), report.File);
        Assert.Equal(11, report.Row);
        Assert.Equal(FixPlace.None, Target(b, i => i.Code == "PRE-EMPTY").Place);
    }

    [Fact]
    public void Findings_on_the_company_sheets_and_bank_fields_are_company_data()
    {
        Issue I(string code, string? sheet = null, string? field = null) => new(Severity.Error, code, "", "") { Sheet = sheet, Field = field };

        Assert.Equal(IssueGroups.Header, IssueGroups.Of(I("REQ", "Банкови сметки", "IBANNumber")));
        Assert.Equal(IssueGroups.Header, IssueGroups.Of(I("REQ", null, "IBANNumber")));
        Assert.Equal(IssueGroups.Header, IssueGroups.Of(I("XSD", "Действителни собственици", "EGN")));
        Assert.Equal(IssueGroups.Header, IssueGroups.Of(I("BANK-SORT")));
        // The owners of stock (an on-demand file) are not the company's owners.
        Assert.Equal(IssueGroups.Other, IssueGroups.Of(I("REQ", "Собственици на запаси", "OwnerID")));
    }

    [Fact]
    public void Lines_edited_in_the_program_are_stored_for_the_next_build()
    {
        using var w = new SoftwareAWorkspace();
        var (b, db, client, set) = DemoMonth(w);
        var line = b.Assembled.InvoiceLines.First(l => l.Line.Quantity is null && l.Stored is null);
        var document = InvoiceLineEdits.DocumentOf(line);
        var lines = b.Assembled.InvoiceLines.Where(l => InvoiceLineEdits.DocumentOf(l) == document).ToList();
        var price = InvoiceLineEdits.PriceOf(line.Line.Amount, 4m);

        var edited = lines.Select(l => ReferenceEquals(l, line)
            ? new EditedLine(l, 4m, "H87", price, l.Line.ProductCode, l.Line.Description)
            : new EditedLine(l, l.Line.Quantity, l.Line.Uom, l.Line.UnitPrice, l.Line.ProductCode, l.Line.Description)).ToList();
        var (store, issues) = InvoiceLineEdits.ToStore(edited, ReferenceData.Current);
        Assert.Empty(issues);
        Assert.Equal(lines.Count, store.Count);
        var saved = store.Single(l => l.LineNo == line.Line.LineNo);
        Assert.Equal((4m, "H87", price), (saved.Quantity, saved.Uom, saved.UnitPrice));
        // The account's default product stays a default; the document's key is the number without leading zeros.
        Assert.Equal("", saved.ProductCode);
        Assert.Equal(SourceChecks.DocNumberKey(line.Line.DocNumber), saved.DocNumber);
        db.SaveInvoiceLines(client.Id, store);

        var after = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        var rebuilt = after.Assembled.InvoiceLines.Single(l => InvoiceLineEdits.DocumentOf(l) == document && l.Line.LineNo == line.Line.LineNo);
        Assert.Equal((4m, price), (rebuilt.Line.Quantity, rebuilt.Line.UnitPrice));
        Assert.NotNull(rebuilt.Stored);
        Assert.Equal(line.Line.Amount, rebuilt.Line.Amount);
        Assert.DoesNotContain(after.Build.Issues, i => i.Code == "REQ" && i.Field == "Quantity" && i.Sheet == IssueList.ParseRef(line.SourceRef).Sheet &&
                                                         i.Row == IssueList.ParseRef(line.SourceRef).Row);

        // A unit outside the nomenclature is not taken; a price that does not fit the amount is pointed out.
        var (bad, problems) = InvoiceLineEdits.ToStore(new[] { new EditedLine(line, 2m, "бр.", 1m, "", line.Line.Description) }, ReferenceData.Current);
        Assert.Equal("", bad[0].Uom);
        Assert.True(problems.Has("INV-EDIT-UOM", Severity.Error));
        Assert.True(problems.Has("INV-EDIT-QxP", Severity.Warning));
    }

    [Fact]
    public void Accounts_that_need_a_product_get_a_default_one()
    {
        var accounts = new[] { new AccountMap { Account = "702", Name = "Приходи от продажби на стоки" }, new AccountMap { Account = "703", Name = "Приходи от услуги" } };
        var made = ClientWorkbooks.NewProducts(new[] { "702", "703", "702", "" }, new[] { new ProductMap { ProductCode = "X", Account = "601" } }, accounts);
        Assert.Equal(new[] { ("702", "01"), ("703", "02") }, made.Select(p => (p.ProductCode, p.GoodsServices)));
        Assert.Equal("Приходи от услуги", made[1].Description);
        // An account that has a product, or a code that is taken, gets none.
        Assert.Empty(ClientWorkbooks.NewProducts(new[] { "702" }, new[] { new ProductMap { ProductCode = "P", Account = "702" } }, accounts));
        Assert.Empty(ClientWorkbooks.NewProducts(new[] { "702" }, new[] { new ProductMap { ProductCode = "702", Account = "601" } }, accounts));
    }

    private static (FixPlace, string?) Pair(FixTarget t) => (t.Place, t.Field);
}
