using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

public class PreparerTests
{
    [Fact]
    public void Empty_sections_get_the_NRA_placeholder_and_stay_xsd_valid()
    {
        var f = DemoData.Monthly();
        f.SourceDocuments.SalesInvoices.Invoices.Clear();
        f.SourceDocuments.Payments.Payments.Clear();

        var r = TestSupport.BuildAnyway(f);

        Assert.True(r.Issues.ErrorCount == 0, r.Issues.Describe());
        Assert.True(r.XsdValid, string.Join("\n", r.SchemaErrors));
        Assert.True(r.Issues.Count(i => i.Code == "PRE-EMPTY") >= 2, r.Issues.Describe(Severity.Info));
        Assert.Single(f.SourceDocuments.SalesInvoices.Invoices);
        Assert.Single(f.SourceDocuments.Payments.Payments);
    }

    [Fact]
    public void Tax_table_is_completed_and_rates_without_a_fixed_value_come_from_the_lines()
    {
        var f = DemoData.Monthly();
        f.MasterFiles.TaxTable.Clear();

        var r = TestSupport.BuildAnyway(f);

        Assert.True(r.Issues.ErrorCount == 0, r.Issues.Describe());
        var details = f.MasterFiles.TaxTable.SelectMany(t => t.TaxCodeDetails).ToDictionary(d => d.TaxCode!);
        Assert.Equal(new[] { "100211", "100215", "100331" }, details.Keys.OrderBy(k => k));
        Assert.Equal(20m, details["100211"].TaxPercentage);
        Assert.Equal(0m, details["100215"].TaxPercentage);
        Assert.Equal(20m, details["100331"].TaxPercentage);       // "Н/П" in the nomenclature → from the invoice lines
        Assert.True(r.Issues.Has("PRE-TT-RATE"), r.Issues.Describe(Severity.Info));
    }

    [Fact]
    public void Zero_tax_codes_are_normalised_to_000_and_000000()
    {
        var f = DemoData.Monthly();
        var t = f.GeneralLedgerEntries.AllLines.First().TaxInformation[0];
        t.TaxType = "0";
        t.TaxCode = "0";

        var r = TestSupport.BuildAnyway(f);

        Assert.Equal("000", t.TaxType);
        Assert.Equal("000000", t.TaxCode);
        Assert.True(r.Issues.ErrorCount == 0, r.Issues.Describe());
        Assert.True(r.Issues.Has("PRE-TAX-0", Severity.Info));
    }

    [Fact]
    public void Missing_line_parties_get_zero_or_the_own_id()
    {
        var f = DemoData.Monthly();
        var line = f.GeneralLedgerEntries.AllLines.First();
        line.SupplierID = null;                       // customer "0" stays → supplier becomes "0" too? no: one side given → other "0"
        line.CustomerID = null;

        TestSupport.BuildAnyway(f);

        Assert.Equal(DemoData.OwnId, line.CustomerID);
        Assert.Equal(DemoData.OwnId, line.SupplierID);
    }

    [Fact]
    public void Software_data_and_creation_date_are_filled_in()
    {
        var f = DemoData.Monthly();
        f.Header.SoftwareCompanyName = null;
        f.Header.SoftwareID = null;
        f.Header.AuditFileDateCreated = null;

        var r = TestSupport.BuildAnyway(f);

        Assert.False(string.IsNullOrWhiteSpace(f.Header.SoftwareCompanyName));
        Assert.False(string.IsNullOrWhiteSpace(f.Header.SoftwareID));
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), f.Header.AuditFileDateCreated);
        Assert.True(r.Issues.ErrorCount == 0, r.Issues.Describe());
    }
}
