namespace SaftTransform.Core.Model;

/// <summary>
/// Where the data of an imported workbook sits (column per sheet and key, cells of the header form).
/// Used only to point messages at exact cells; it is not part of the SAF-T file.
/// </summary>
public sealed class SourceLayout
{
    private readonly Dictionary<string, Dictionary<string, string>> _columns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Header form: field key → cell, e.g. "Фирма!D9".</summary>
    public Dictionary<string, string> HeaderCells { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void SetColumns(string sheet, IReadOnlyDictionary<int, string> columnToKey)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (col, key) in columnToKey) d[key] = ColumnLetter(col);
        _columns[sheet] = d;
    }

    /// <summary>Column letter of a key on a sheet, if known.</summary>
    public string? Column(string sheet, string key) =>
        _columns.TryGetValue(sheet, out var cols) && cols.TryGetValue(key, out var letter) ? letter : null;

    /// <summary>"Sheet!12" + key → "Sheet!F12". Other references (or unknown columns) are returned unchanged.</summary>
    public string? Cell(string? sourceRef, string? key)
    {
        if (sourceRef is null || key is null) return sourceRef;
        var (sheet, row) = Split(sourceRef);
        if (sheet is null || row is null) return sourceRef;
        return Column(sheet, key) is { } letter ? $"{sheet}!{letter}{row}" : sourceRef;
    }

    /// <summary>Splits "Sheet!12" into its sheet name and row number.</summary>
    public static (string? Sheet, int? Row) Split(string? sourceRef)
    {
        if (string.IsNullOrEmpty(sourceRef)) return (null, null);
        var i = sourceRef.LastIndexOf('!');
        if (i <= 0 || i == sourceRef.Length - 1) return (null, null);
        var rest = sourceRef[(i + 1)..];
        return rest.All(char.IsAsciiDigit) && int.TryParse(rest, out var row) ? (sourceRef[..i], row) : (null, null);
    }

    public static string ColumnLetter(int column)
    {
        var s = "";
        while (column > 0)
        {
            var m = (column - 1) % 26;
            s = (char)('A' + m) + s;
            column = (column - 1) / 26;
        }
        return s;
    }
}
