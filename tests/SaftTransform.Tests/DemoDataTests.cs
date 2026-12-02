using SaftTransform.Core.Building;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Validation;
using SaftTransform.Core.Xml;

namespace SaftTransform.Tests;

/// <summary>The fictional demo company must pass every check: it is the reference for "valid data".</summary>
public class DemoDataTests
{
    public static TheoryData<ReportType> Types => new() { ReportType.Monthly, ReportType.OnDemand, ReportType.Annual };

    [Theory]
    [MemberData(nameof(Types))]
    public void Demo_builds_without_errors_or_warnings_and_is_xsd_valid(ReportType type)
    {
        var r = ReportBuilder.Build(DemoData.Create(type));

        Assert.True(r.Issues.ErrorCount == 0 && r.Issues.WarningCount == 0, r.Issues.Describe());
        Assert.NotNull(r.Xml);
        Assert.True(r.XsdValid, string.Join("\n", r.SchemaErrors.Select(e => e.ToString())));
        Assert.True(r.Success);
        Assert.Empty(SchemaValidator.Validate(r.Xml!));
    }

    [Theory]
    [InlineData(ReportType.Monthly, "999000009_11_2026.xml")]
    [InlineData(ReportType.OnDemand, "999000009_01_11_2026_30_11_2026.xml")]
    [InlineData(ReportType.Annual, "999000009_2025.xml")]
    public void File_name_follows_the_NRA_pattern(ReportType type, string expected)
    {
        Assert.Equal(expected, ReportBuilder.FileName(DemoData.Create(type)));
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Xml_round_trip_reproduces_the_same_file(ReportType type)
    {
        var first = ReportBuilder.Build(DemoData.Create(type));
        var reread = SaftXmlReader.Read(new MemoryStream(first.Xml!));
        var second = ReportBuilder.Build(reread);

        Assert.True(second.Issues.ErrorCount == 0 && second.Issues.WarningCount == 0, second.Issues.Describe());
        Assert.Equal(TestSupport.Lines(first.Xml!), TestSupport.Lines(second.Xml!));
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Excel_round_trip_reproduces_the_same_file(ReportType type)
    {
        var folder = TestSupport.TempFolder();
        try
        {
            var workbook = Path.Combine(folder, $"demo_{type}.xlsx");
            var notes = new IssueList();
            ExcelExporter.Save(DemoData.Create(type), workbook, notes: notes);
            Assert.DoesNotContain(notes, n => n.Severity <= Severity.Warning);

            var loaded = ReportBuilder.Load(workbook);
            Assert.Equal(type, loaded.File.ReportType);
            Assert.True(loaded.Issues.ErrorCount == 0, loaded.Issues.Describe());

            var fromExcel = ReportBuilder.Build(loaded.File, earlierIssues: loaded.Issues);
            Assert.True(fromExcel.Issues.ErrorCount == 0 && fromExcel.Issues.WarningCount == 0, fromExcel.Issues.Describe());
            Assert.True(fromExcel.XsdValid);

            // The template does not carry the (optional) exchange rate 1.0000 of EUR amounts.
            static bool Rate(string l) => l == "<nsSAFT:ExchangeRate>1.0000</nsSAFT:ExchangeRate>";
            var direct = ReportBuilder.Build(DemoData.Create(type));
            Assert.Equal(TestSupport.Lines(direct.Xml!, Rate), TestSupport.Lines(fromExcel.Xml!, Rate));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Generated_xml_is_utf8_without_bom_and_uses_the_nsSAFT_prefix(ReportType type)
    {
        var xml = ReportBuilder.Build(DemoData.Create(type)).Xml!;
        Assert.False(xml.Length >= 3 && xml[0] == 0xEF && xml[1] == 0xBB && xml[2] == 0xBF, "UTF-8 BOM found");
        var text = System.Text.Encoding.UTF8.GetString(xml);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", text, StringComparison.OrdinalIgnoreCase); // as in the NRA samples
        Assert.Contains("<nsSAFT:AuditFile xmlns:nsSAFT=\"mf:nra:dgti:dxxxx:declaration:v1\"", text);
    }
}
