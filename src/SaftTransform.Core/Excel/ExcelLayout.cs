using System.Globalization;
using System.Text.RegularExpressions;
using SaftTransform.Core.Reference;

namespace SaftTransform.Core.Excel;

/// <summary>Row layout shared by the template writer and the importer.</summary>
public static class ExcelLayout
{
    public const int TitleRow = 1;
    public const int DescriptionRow = 2;
    public const int SectionRow = 3;
    public const int BgLabelRow = 4;
    public const int EnLabelRow = 5;
    /// <summary>Row with the technical column keys — the importer maps columns by these keys.</summary>
    public const int KeyRow = 6;
    public const int FirstDataRow = 7;

    // Form sheet (Header): one field per row.
    public const int FormMarkerRow = 3;
    public const int FormFirstFieldRow = 5;
    public const int FormSectionCol = 1, FormBgCol = 2, FormEnCol = 3, FormValueCol = 4, FormNeedCol = 5, FormHintCol = 6, FormKeyCol = 7;
    public const string FormValueMarker = "VALUE";
    public const string FormKeyMarker = "KEY";

    public const string ListsSheetName = "Списъци";
    public const string FieldsSheetName = "Полета";
    public const string InstructionsSheetName = "Инструкции";

    /// <summary>Custom document property holding the report type (M / D / A).</summary>
    public const string ReportTypeProperty = "SaftReportType";
    public const string TemplateVersionProperty = "SaftTemplateVersion";
    public const string TemplateVersion = "1";

    public const string Separator = " — ";

    /// <summary>Dropdown text for a nomenclature entry: "code — name".</summary>
    public static string Display(CodeItem item)
    {
        var name = item.Name;
        if (name.Length > 180) name = name[..177] + "...";
        return string.IsNullOrEmpty(name) ? item.Code : item.Code + Separator + name;
    }

    private static readonly Regex CodePrefix = new(@"^\s*(?<code>[^\s—–]+?)\s+[—–-]\s+", RegexOptions.CultureInvariant);

    /// <summary>Extracts the code from a dropdown value ("411 — Клиенти" → "411"); plain codes are returned as is.</summary>
    public static string ExtractCode(string value)
    {
        var v = value.Trim();
        var idx = v.IndexOf(Separator, StringComparison.Ordinal);
        if (idx > 0) return v[..idx].Trim();
        var m = CodePrefix.Match(v);
        return m.Success ? m.Groups["code"].Value : v;
    }

    public static string FormatDate(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
