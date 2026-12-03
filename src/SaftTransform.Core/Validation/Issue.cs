using System.Text.RegularExpressions;

namespace SaftTransform.Core.Validation;

public enum Severity
{
    /// <summary>The file would be rejected by NRA or is clearly wrong. Blocks the build.</summary>
    Error,
    /// <summary>Probably wrong or against NRA guidance; review before submitting.</summary>
    Warning,
    /// <summary>Information, e.g. a value the application filled in automatically.</summary>
    Info,
}

/// <summary>One finding of the import, the preparation or the validation, with a bilingual message.</summary>
public sealed record Issue(Severity Severity, string Code, string MessageBg, string MessageEn)
{
    /// <summary>Excel sheet name (or XML section).</summary>
    public string? Sheet { get; init; }
    public int? Row { get; init; }
    /// <summary>Cell address, e.g. "D7".</summary>
    public string? Cell { get; init; }
    /// <summary>Column key / XML element the issue refers to.</summary>
    public string? Field { get; init; }
    public string? Value { get; init; }

    /// <summary>
    /// Stable identity of the finding (e.g. "SA-J-BAL|415-1") so a decision about it can be stored and found again
    /// on the next import; null for findings that cannot be resolved one by one.
    /// </summary>
    public string? Key { get; init; }

    public string Location =>
        Sheet is null ? Field ?? ""
        : Cell is not null ? $"{Sheet}!{Cell}"
        : Row is not null ? $"{Sheet}!{Row}"
        : Sheet;

    public string Message(bool bulgarian) => bulgarian ? MessageBg : MessageEn;

    public override string ToString() =>
        $"{Severity.ToString().ToUpperInvariant(),-7} {Code,-10} {Location,-28} {MessageEn}" + (Value is null ? "" : $" [{Value}]");
}

/// <summary>A list of issues with helpers for adding them from model source references ("Sheet!Row").</summary>
public sealed class IssueList : List<Issue>
{
    private static readonly Regex CellRef = new(@"^(?<col>[A-Z]{1,3})(?<row>\d+)$", RegexOptions.CultureInvariant);

    public int ErrorCount => this.Count(i => i.Severity == Severity.Error);
    public int WarningCount => this.Count(i => i.Severity == Severity.Warning);
    public int InfoCount => this.Count(i => i.Severity == Severity.Info);
    public bool HasErrors => this.Any(i => i.Severity == Severity.Error);

    public Issue Add(Severity severity, string code, string bg, string en, string? sourceRef = null, string? field = null, string? value = null, string? key = null)
    {
        var (sheet, row, cell) = ParseRef(sourceRef);
        var issue = new Issue(severity, code, bg, en) { Sheet = sheet, Row = row, Cell = cell, Field = field, Value = Shorten(value), Key = key };
        Add(issue);
        return issue;
    }

    public Issue Error(string code, string bg, string en, string? sourceRef = null, string? field = null, string? value = null, string? key = null) =>
        Add(Severity.Error, code, bg, en, sourceRef, field, value, key);

    public Issue Warning(string code, string bg, string en, string? sourceRef = null, string? field = null, string? value = null, string? key = null) =>
        Add(Severity.Warning, code, bg, en, sourceRef, field, value, key);

    public Issue Info(string code, string bg, string en, string? sourceRef = null, string? field = null, string? value = null, string? key = null) =>
        Add(Severity.Info, code, bg, en, sourceRef, field, value, key);

    /// <summary>Splits "Sheet!12" or "Sheet!D12" into its parts.</summary>
    public static (string? Sheet, int? Row, string? Cell) ParseRef(string? sourceRef)
    {
        if (string.IsNullOrEmpty(sourceRef)) return (null, null, null);
        var i = sourceRef.LastIndexOf('!');
        if (i < 0) return (sourceRef, null, null);
        var sheet = sourceRef[..i];
        var rest = sourceRef[(i + 1)..];
        if (int.TryParse(rest, out var row)) return (sheet, row, null);
        var m = CellRef.Match(rest);
        if (m.Success) return (sheet, int.Parse(m.Groups["row"].Value), rest);
        return (sheet, null, null);
    }

    private static string? Shorten(string? v) => v is null ? null : v.Length <= 120 ? v : v[..117] + "...";
}
