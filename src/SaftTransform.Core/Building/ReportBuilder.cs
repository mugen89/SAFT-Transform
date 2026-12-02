using System.Xml.Schema;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Validation;
using SaftTransform.Core.Xml;

namespace SaftTransform.Core.Building;

public sealed class BuildOptions
{
    public PrepareOptions Prepare { get; set; } = new();
    public ValidationOptions Validation { get; set; } = new();
    /// <summary>Write the XML even when the validation finds errors (the XSD check still runs). Use with care.</summary>
    public bool AllowErrors { get; set; }
    public bool Indent { get; set; } = true;
    /// <summary>Schema to validate against; null = the embedded official XSD 1.0.3.</summary>
    public XmlSchemaSet? Schemas { get; set; }
}

public sealed class LoadResult
{
    public required AuditFile File { get; init; }
    public IssueList Issues { get; init; } = new();
    public string? SourcePath { get; init; }
    /// <summary>Rows per sheet key (Excel) — empty for XML.</summary>
    public IReadOnlyDictionary<string, int> RowCounts { get; init; } = new Dictionary<string, int>();
}

public sealed class BuildResult
{
    public required AuditFile File { get; init; }
    /// <summary>Everything found: import, preparation, validation and XSD check.</summary>
    public IssueList Issues { get; } = new();
    public byte[]? Xml { get; set; }
    /// <summary>File name required by NRA (Appendix 3, I.2), e.g. 123456789_01_2026.xml.</summary>
    public string? FileName { get; set; }
    public IReadOnlyList<SchemaError> SchemaErrors { get; set; } = Array.Empty<SchemaError>();
    /// <summary>True when the validation found errors and no XML was produced.</summary>
    public bool BlockedByErrors { get; set; }
    public bool XsdValid => Xml is not null && SchemaErrors.All(e => e.IsWarning);
    /// <summary>XML produced, valid against the XSD, and no errors anywhere.</summary>
    public bool Success => XsdValid && !Issues.HasErrors;
}

/// <summary>
/// The whole pipeline: load (Excel or XML) → prepare (defaults, lookup tables, empty sections) →
/// validate (business rules) → write the XML → XSD check → NRA file name. Signing is separate
/// (<see cref="Signing.CadesSigner"/>), so the user can review the result first.
/// </summary>
public static class ReportBuilder
{
    /// <summary>Reads a filled Excel template (.xlsx/.xlsm) or an existing SAF-T XML file.</summary>
    public static LoadResult Load(string path, ReportType? expected = null, ReferenceData? reference = null)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".xml")
        {
            var issues = new IssueList();
            var file = SaftXmlReader.Read(path);
            if (expected is not null && expected != file.ReportType)
                issues.Warning("IMP-TYPE", $"Файлът е {file.ReportType.DisplayBg()} отчет, а е избран {expected.Value.DisplayBg()}. Използва се типът от файла.",
                    $"The file is a {file.ReportType.DisplayEn()} report but {expected.Value.DisplayEn()} was selected. The file type is used.");
            return new LoadResult { File = file, Issues = issues, SourcePath = path };
        }
        if (ext is ".xlsx" or ".xlsm")
        {
            var r = ExcelImporter.Import(path, expected, reference);
            return new LoadResult { File = r.File, Issues = r.Issues, SourcePath = path, RowCounts = r.RowCounts };
        }
        throw new NotSupportedException($"Unsupported file type '{ext}'. Use an Excel template (.xlsx) or a SAF-T XML file.");
    }

    /// <summary>Prepares and validates the file, then (unless blocked by errors) writes and checks the XML.</summary>
    public static BuildResult Build(AuditFile f, BuildOptions? options = null, ReferenceData? reference = null, IEnumerable<Issue>? earlierIssues = null)
    {
        options ??= new BuildOptions();
        reference ??= ReferenceData.Current;
        var result = new BuildResult { File = f };
        if (earlierIssues is not null) result.Issues.AddRange(earlierIssues);

        ReportPreparer.Prepare(f, reference, options.Prepare, result.Issues);
        ReportValidator.Validate(f, reference, options.Validation, result.Issues);
        result.FileName = FileName(f);

        if (result.Issues.HasErrors && !options.AllowErrors)
        {
            result.BlockedByErrors = true;
            return result;
        }

        result.Xml = SaftXmlWriter.ToBytes(f, options.Indent);
        result.SchemaErrors = XmlChecker.Check(f, result.Xml, result.Issues, options.Schemas);
        return result;
    }

    /// <summary>NRA file name, or null while the EIK or the period is missing.</summary>
    public static string? FileName(AuditFile f)
    {
        var eik = f.Header.Company.RegistrationNumber?.Trim();
        var start = f.Header.SelectionCriteria.EffectiveStart;
        var end = f.Header.SelectionCriteria.EffectiveEnd;
        if (string.IsNullOrEmpty(eik) || start is null || end is null) return null;
        return SaftFormat.FileName(f.ReportType, eik, start.Value, end.Value);
    }

    /// <summary>Writes the XML to <paramref name="folder"/> under the NRA file name and returns the full path.</summary>
    public static string Save(BuildResult r, string folder, string? fileName = null)
    {
        if (r.Xml is null) throw new InvalidOperationException("No XML was produced — fix the errors first.");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName ?? r.FileName ?? "saft.xml");
        File.WriteAllBytes(path, r.Xml);
        return path;
    }
}
