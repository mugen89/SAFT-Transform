using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>Each test breaks one thing in the (valid) demo data and expects the matching rule.</summary>
public class ValidatorRuleTests
{
    private static IssueList Monthly(Action<AuditFile> change) => Run(DemoData.Monthly(), change);
    private static IssueList Run(AuditFile f, Action<AuditFile> change)
    {
        change(f);
        return TestSupport.BuildAnyway(f).Issues;
    }

    private static GlTransaction Tx(AuditFile f, string id) => f.GeneralLedgerEntries.AllTransactions.Single(t => t.TransactionID == id);

    [Fact]
    public void Unbalanced_entry_is_an_error()
    {
        var issues = Monthly(f => Tx(f, "000101").Lines[0].DebitAmount = new Amount(2100m));
        Assert.True(issues.Has("GL-BALANCE", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Closing_balance_must_follow_from_the_turnover()
    {
        var issues = Monthly(f => f.MasterFiles.GeneralLedgerAccounts.Single(a => a.AccountID == "503").ClosingDebitBalance = 9300m);
        Assert.True(issues.Has("GLA-RECON", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Invalid_company_eik_is_an_error()
    {
        var issues = Monthly(f => f.Header.Company.RegistrationNumber = "123456789");
        Assert.True(issues.Has("HDR-EIK", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Invalid_iban_is_an_error()
    {
        var issues = Monthly(f => f.Header.Company.BankAccounts[0].IBANNumber = "BG80BNBG96611020345679");
        Assert.True(issues.Has("BANK-IBAN", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Monthly_file_must_cover_a_whole_month()
    {
        var issues = Monthly(f => f.Header.SelectionCriteria.SelectionEndDate = new DateOnly(2026, 11, 29));
        Assert.True(issues.Has("HDR-PERIOD-M", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Period_given_as_month_and_year_is_accepted()
    {
        var issues = Monthly(f =>
        {
            var sc = f.Header.SelectionCriteria;
            sc.SelectionStartDate = null; sc.SelectionEndDate = null;
            sc.PeriodStart = 11; sc.PeriodStartYear = 2026; sc.PeriodEnd = 11; sc.PeriodEndYear = 2026;
        });
        Assert.False(issues.Has("REQ"), issues.Describe());
        Assert.False(issues.Has("HDR-PERIOD-M"), issues.Describe());
    }

    [Fact]
    public void Invoice_must_point_to_a_general_ledger_entry()
    {
        var issues = Monthly(f => f.SourceDocuments.SalesInvoices.Invoices[0].TransactionID = "999999");
        Assert.True(issues.Has("INV-GL", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Invoice_product_must_exist_in_products()
    {
        var issues = Monthly(f => f.SourceDocuments.SalesInvoices.Invoices[0].Lines[0].ProductCode = "NOPE");
        Assert.True(issues.Has("INVL-PRD", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Invoice_party_must_exist_in_master_data()
    {
        var issues = Monthly(f => f.SourceDocuments.SalesInvoices.Invoices[0].CustomerInfo!.ID = "10203112234");
        Assert.True(issues.Has("PARTY-MF", Severity.Error), issues.Describe());
    }

    // The NRA's notes on GL.19/GL.20 and GL.28/GL.29, and its rejection of a file with "0" in both fields.
    private const string Own = "10" + DemoData.CompanyEik;

    [Fact]
    public void An_entry_line_without_a_party_takes_the_own_id_in_both_fields_not_zero()
    {
        var issues = Monthly(f => Tx(f, "000101").Lines[0].SupplierID = "0");
        Assert.True(issues.Has("GL-PARTY-00", Severity.Error), issues.Describe());
    }

    [Fact]
    public void The_own_id_stands_in_both_fields_or_in_neither()
    {
        var issues = Monthly(f => { Tx(f, "000101").CustomerID = "0"; Tx(f, "000101").SupplierID = Own; });
        Assert.True(issues.Has("GL-PARTY-OWN", Severity.Error), issues.Describe());
        Assert.False(Monthly(_ => { }).Has("GL-PARTY-OWN"));
        Assert.False(Monthly(_ => { }).Has("GL-PARTY-00"));
    }

    [Fact]
    public void An_entry_with_several_suppliers_takes_the_own_id_in_both_fields()
    {
        var f = DemoData.Monthly();
        var t = Tx(f, "000101");
        t.Lines[1].SupplierID = "10999000031"; // a second supplier of the demo
        t.CustomerID = null;
        t.SupplierID = null;
        var built = TestSupport.BuildAnyway(f);
        var prepared = built.File.GeneralLedgerEntries.AllTransactions.Single(x => x.TransactionID == "000101");
        Assert.Equal((Own, Own), (prepared.CustomerID, prepared.SupplierID));
        Assert.False(built.Issues.Has("GL-PARTY-OWN"), built.Issues.Describe());
    }

    [Fact]
    public void A_contact_with_a_telephone_and_no_person_needs_no_name()
    {
        // Older versions of the program stored an empty contact person next to the telephone.
        var issues = Monthly(f => f.Header.Company.Contacts = new List<Contact> { new() { ContactPerson = new PersonName(), Telephone = { "+359 2 000 0000" } } });
        Assert.False(issues.Has("HDR-CONTACT"), issues.Describe());
        Assert.DoesNotContain(issues, i => i.Code is "REQ" or "XSD" && i.Field is "FirstName" or "LastName");
        // Half a name is still pointed out.
        var half = Monthly(f => f.Header.Company.Contacts = new List<Contact> { new() { ContactPerson = new PersonName { FirstName = "Иван" } } });
        Assert.True(half.Has("HDR-CONTACT", Severity.Error), half.Describe());
    }

    [Fact]
    public void Unknown_tax_code_is_an_error()
    {
        var issues = Monthly(f => f.SourceDocuments.SalesInvoices.Invoices[0].Lines[0].TaxInformation[0].TaxCode = "999999");
        Assert.True(issues.Has("TAX-CODE", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Party_id_needs_a_known_type_prefix()
    {
        var issues = Monthly(f => f.MasterFiles.Customers[0].CustomerID = "00999000017");
        Assert.True(issues.Has("PARTY-ID", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Payment_must_point_to_a_general_ledger_entry()
    {
        var issues = Monthly(f => f.SourceDocuments.Payments.Payments[0].TransactionID = "999999");
        Assert.True(issues.Has("PAY-GL", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Declared_totals_are_checked()
    {
        var issues = Monthly(f => f.GeneralLedgerEntries.Declared.NumberOfEntries = 5);
        Assert.True(issues.Has("TOT-COUNT", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Outgoing_stock_with_a_positive_quantity_is_a_warning()
    {
        var issues = Run(DemoData.OnDemand(), f => f.SourceDocuments.MovementOfGoods.StockMovements[1].Lines[0].Quantity = 1m);
        Assert.True(issues.Has("MGL-SIGN", Severity.Warning), issues.Describe());
        Assert.True(issues.Has("PS-QTY", Severity.Warning), issues.Describe());
    }

    [Fact]
    public void Asset_cost_must_follow_from_additions_and_disposals()
    {
        var issues = Run(DemoData.Annual(), f => f.MasterFiles.Assets[0].Valuations!.Sap[0].AcquisitionAndProductionCostsEnd = 2500m);
        Assert.True(issues.Has("AS-COST", Severity.Warning), issues.Describe());
    }

    [Fact]
    public void Asset_transaction_must_reference_a_known_asset()
    {
        var issues = Run(DemoData.Annual(), f => f.SourceDocuments.AssetTransactions.Transactions[0].AssetID = "ДМА-9999");
        Assert.True(issues.Has("AT-ASSET", Severity.Error), issues.Describe());
    }

    [Fact]
    public void Empty_mandatory_text_is_caught_after_writing()
    {
        // A ship-to address with a street but no city passes the XSD (empty text is allowed) — the checker must catch it.
        var issues = Monthly(f => f.SourceDocuments.SalesInvoices.Invoices[0].ShipTo = new ShippingPoint
        {
            Address = new Address { StreetName = "ул. „Тестова“ 5", Country = "BG" },
        });
        Assert.Contains(issues, i => i.Code == "REQ" && i.Field == "City");
    }
}
