using SaftTransform.Core.Building;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Validation;
using SaftTransform.Core.Xml;
using Xunit.Abstractions;

namespace SaftTransform.Tests;

public class SampleAndTemplateTests
{
    private readonly ITestOutputHelper _out;

    public SampleAndTemplateTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Official_samples_are_read_and_written_back_xsd_valid()
    {
        var samples = TestSupport.OfficialSamples();
        if (samples.Count == 0) { _out.WriteLine("Official NRA samples not found — skipped."); return; }
        foreach (var path in samples)
        {
            var f = SaftXmlReader.Read(path);
            var xml = SaftXmlWriter.ToBytes(f);
            var errors = SchemaValidator.Validate(xml);
            Assert.True(errors.Count == 0, $"{Path.GetFileName(path)}: {string.Join("; ", errors.Take(5))}");
        }
    }

    [Fact]
    public void Official_samples_build_xsd_valid_even_with_their_demo_data_errors()
    {
        var samples = TestSupport.OfficialSamples();
        if (samples.Count == 0) { _out.WriteLine("Official NRA samples not found — skipped."); return; }
        foreach (var path in samples)
        {
            var r = TestSupport.BuildAnyway(SaftXmlReader.Read(path));
            Assert.True(r.XsdValid, $"{Path.GetFileName(path)}: {string.Join("; ", r.SchemaErrors.Take(5))}");
            // The NRA samples contain placeholder data (fake EIK, IBAN-SAMPLE …), which the validator must report.
            Assert.True(r.Issues.Has("HDR-EIK", Severity.Error));
            Assert.True(r.Issues.Has("BANK-IBAN", Severity.Error));
        }
    }

    [Theory]
    [InlineData(ReportType.Monthly)]
    [InlineData(ReportType.OnDemand)]
    [InlineData(ReportType.Annual)]
    public void Empty_template_is_created_and_read_back(ReportType type)
    {
        var folder = TestSupport.TempFolder();
        try
        {
            var path = Path.Combine(folder, $"template_{type}.xlsx");
            TemplateWriter.Save(type, ReferenceData.Current, path);

            var r = ExcelImporter.Import(path);

            Assert.Equal(type, r.File.ReportType);
            foreach (var sheet in Catalog.For(type))
                Assert.True(r.File.Layout is null || sheet.Name.Length > 0);
            // An empty template is not a valid report: the company data are missing.
            var built = TestSupport.BuildAnyway(r.File);
            Assert.True(built.Issues.Has("REQ", Severity.Error), built.Issues.Describe());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Template_comments_name_the_program_not_the_windows_user()
    {
        var folder = TestSupport.TempFolder();
        try
        {
            var path = Path.Combine(folder, "template.xlsx");
            TemplateWriter.Save(ReportType.Monthly, ReferenceData.Current, path);

            var authors = new HashSet<string>();
            using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
            {
                foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("xl/comments", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new StreamReader(entry.Open());
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(reader.ReadToEnd(), "<(?:x:)?author>([^<]*)</(?:x:)?author>"))
                        authors.Add(m.Groups[1].Value);
                }
            }

            // ClosedXML would write the Windows user name here, and the templates are passed on to others.
            Assert.Equal(new[] { "SAF-T Transform" }, authors);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
