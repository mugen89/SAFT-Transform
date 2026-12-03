using System.Globalization;
using System.Text;
using ExcelDataReader;

namespace SaftTransform.Core.Sources;

/// <summary>
/// One worksheet of an exported report, read cell by cell without any interpretation: numbers stay
/// <see cref="double"/>, texts stay <see cref="string"/>, empty cells are null. Row and column indexes are 0-based;
/// <see cref="Ref"/> gives the 1-based row the user sees in Excel.
/// </summary>
public sealed class SourceTable
{
    public SourceTable(string fileName, string sheetName, IReadOnlyList<object?[]> rows)
    {
        FileName = fileName;
        SheetName = sheetName;
        Rows = rows;
        ColumnCount = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
    }

    /// <summary>File name without the folder — used in issue locations ("file!row").</summary>
    public string FileName { get; }

    public string SheetName { get; }

    public IReadOnlyList<object?[]> Rows { get; }

    public int RowCount => Rows.Count;

    public int ColumnCount { get; }

    public object? this[int row, int col] =>
        row >= 0 && row < Rows.Count && col >= 0 && col < Rows[row].Length ? Rows[row][col] : null;

    /// <summary>Issue location of a row: "file!row" with the Excel (1-based) row number.</summary>
    public string Ref(int row) => $"{FileName}!{row + 1}";

    public bool IsBlank(int row, int col) => SourceText.IsBlank(this[row, col]);

    public bool IsBlankRow(int row)
    {
        if (row < 0 || row >= Rows.Count) return true;
        foreach (var v in Rows[row]) if (!SourceText.IsBlank(v)) return false;
        return true;
    }

    /// <summary>Trimmed text of a cell; whole numbers without decimals ("4112", not "4112.0"). Null when empty.</summary>
    public string? Text(int row, int col) => SourceText.ToText(this[row, col]);

    /// <summary>Numeric value of a cell (a number, or a text that holds one). Null when empty or not a number.</summary>
    public double? Number(int row, int col) => SourceText.ToNumber(this[row, col]);

    /// <summary>All non-empty texts of a row joined by " | " — for messages and layout detection.</summary>
    public string RowText(int row)
    {
        if (row < 0 || row >= Rows.Count) return "";
        return string.Join(" | ", Rows[row].Select(SourceText.ToText).Where(t => t is not null));
    }
}

/// <summary>Reads .xls (BIFF8, including the slightly broken files some accounting programs write) and .xlsx.</summary>
public static class SourceTableReader
{
    static SourceTableReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static readonly string[] Extensions = { ".xls", ".xlsx", ".xlsm" };

    public static bool IsSupported(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Every worksheet of the file. The file may stay open in Excel (it is opened for shared reading).</summary>
    public static IReadOnlyList<SourceTable> Read(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Read(stream, Path.GetFileName(path));
    }

    public static IReadOnlyList<SourceTable> Read(Stream stream, string fileName)
    {
        var tables = new List<SourceTable>();
        using var reader = ExcelReaderFactory.CreateReader(stream, new ExcelReaderConfiguration { FallbackEncoding = Encoding.GetEncoding(1251) });
        do
        {
            var rows = new List<object?[]>();
            while (reader.Read())
            {
                var values = new object?[reader.FieldCount];
                for (var c = 0; c < values.Length; c++) values[c] = Normalize(reader.GetValue(c));
                rows.Add(values);
            }
            // Trailing empty rows carry no information.
            while (rows.Count > 0 && rows[^1].All(SourceText.IsBlank)) rows.RemoveAt(rows.Count - 1);
            tables.Add(new SourceTable(fileName, reader.Name ?? $"Sheet{tables.Count + 1}", rows));
        } while (reader.NextResult());
        return tables;
    }

    private static object? Normalize(object? v) => v switch
    {
        null => null,
        string s => s,
        double d => d,
        int i => (double)i,
        long l => (double)l,
        float f => (double)f,
        decimal m => (double)m,
        bool b => b,
        DateTime dt => dt,
        TimeSpan ts => ts,
        _ => Convert.ToString(v, CultureInfo.InvariantCulture),
    };
}

/// <summary>Cell conversions shared by the parsers.</summary>
public static class SourceText
{
    private static readonly CultureInfo Bg = CultureInfo.GetCultureInfo("bg-BG");

    public static bool IsBlank(object? v) => v is null || (v is string s && string.IsNullOrWhiteSpace(s));

    public static string? ToText(object? v)
    {
        switch (v)
        {
            case null:
                return null;
            case string s:
                var t = s.Trim();
                return t.Length == 0 ? null : t;
            case double d:
                if (double.IsNaN(d) || double.IsInfinity(d)) return null;
                if (Math.Abs(d) < 1e15 && d == Math.Floor(d)) return ((long)d).ToString(CultureInfo.InvariantCulture);
                return d.ToString("R", CultureInfo.InvariantCulture);
            case bool b:
                return b ? "TRUE" : "FALSE";
            case DateTime dt:
                return dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : dt.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            default:
                return Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim();
        }
    }

    public static double? ToNumber(object? v)
    {
        switch (v)
        {
            case double d:
                return double.IsNaN(d) || double.IsInfinity(d) ? null : d;
            case string s:
                var t = s.Trim().Replace(" ", "").Replace(" ", "");
                if (t.Length == 0) return null;
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var inv)) return inv;
                if (double.TryParse(t, NumberStyles.Float, Bg, out var bg)) return bg;
                return null;
            case bool b:
                return b ? 1 : 0;
            default:
                return null;
        }
    }

    /// <summary>
    /// A money value as decimal rounded to 2 places. The reports store amounts as binary doubles, so a sum such as
    /// 20503621.87 arrives as 20503621.869999997; the conversion keeps 15 significant digits before rounding.
    /// </summary>
    public static decimal Money(double d) => Math.Round((decimal)d, 2, MidpointRounding.AwayFromZero);

    public static decimal? Money(double? d) => d is { } v ? Money(v) : null;

    /// <summary>A quantity (or currency amount) kept to 4 decimal places.</summary>
    public static decimal Quantity(double d) => Math.Round((decimal)d, 4, MidpointRounding.AwayFromZero);

    private static readonly string[] DateFormats = { "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy" };

    private static readonly string[] DateTimeFormats =
    {
        "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy H:mm:ss", "d.M.yyyy H:mm:ss", "dd.MM.yyyy HH:mm", "dd.MM.yyyy H:mm", "d.M.yyyy H:mm",
        "dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd",
    };

    /// <summary>A date from a text (dd.MM.yyyy and similar), an Excel date cell or an Excel serial number.</summary>
    public static DateOnly? ToDate(object? v)
    {
        switch (v)
        {
            case DateTime dt:
                return DateOnly.FromDateTime(dt);
            case double d when d > 20000 && d < 80000 && d == Math.Floor(d):
                return DateOnly.FromDateTime(DateTime.FromOADate(d));
            case string s:
                var t = s.Trim();
                if (t.EndsWith("г.", StringComparison.Ordinal)) t = t[..^2].Trim();
                else if (t.EndsWith('г')) t = t[..^1].Trim();
                if (DateOnly.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
                return null;
            default:
                return null;
        }
    }

    /// <summary>A date and time from a text such as "05.01.2026 18:44:50", "5.01.2026 9:26:55" or "05.01.2026".</summary>
    public static DateTime? ToDateTime(object? v)
    {
        switch (v)
        {
            case DateTime dt:
                return dt;
            case double d when d > 20000 && d < 80000:
                return DateTime.FromOADate(d);
            case string s:
                var t = s.Trim();
                if (DateTime.TryParseExact(t, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var r)) return r;
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Normalises a header label for comparison: lower case, Latin look-alike letters turned into Cyrillic
    /// (the exports mix them, e.g. "Kт" with a Latin K), no spaces, dots or line breaks.
    /// </summary>
    public static string Key(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return "";
        var sb = new StringBuilder(label.Length);
        foreach (var ch in label.Trim().ToLowerInvariant())
        {
            if (char.IsWhiteSpace(ch) || ch is '.' or '-' or '_' or ':' or ' ') continue;
            sb.Append(LatinToCyrillic(ch));
        }
        return sb.ToString();
    }

    /// <summary>Folds the Latin letters that look like Cyrillic ones (a, e, o, p, c, x, k, m, t, h, b, y) into Cyrillic.</summary>
    public static char LatinToCyrillic(char ch) => ch switch
    {
        'a' => 'а', 'e' => 'е', 'o' => 'о', 'p' => 'р', 'c' => 'с', 'x' => 'х', 'k' => 'к', 'm' => 'м',
        't' => 'т', 'h' => 'н', 'b' => 'в', 'y' => 'у',
        'A' => 'А', 'E' => 'Е', 'O' => 'О', 'P' => 'Р', 'C' => 'С', 'X' => 'Х', 'K' => 'К', 'M' => 'М',
        'T' => 'Т', 'H' => 'Н', 'B' => 'В', 'Y' => 'У',
        _ => ch,
    };

    /// <summary>Upper-case text with Cyrillic look-alikes folded to Latin and runs of spaces collapsed — for comparing party names.</summary>
    public static string NameKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var sb = new StringBuilder(name.Length);
        var space = false;
        foreach (var raw in name.Trim().ToUpperInvariant())
        {
            var ch = raw switch
            {
                'А' => 'A', 'В' => 'B', 'Е' => 'E', 'К' => 'K', 'М' => 'M', 'Н' => 'H', 'О' => 'O', 'Р' => 'P', 'С' => 'C', 'Т' => 'T', 'Х' => 'X', 'У' => 'Y',
                _ => raw,
            };
            if (char.IsWhiteSpace(ch) || ch is '_' or '"' or '\'' or '„' or '“' or '”')
            {
                space = sb.Length > 0;
                continue;
            }
            if (space) sb.Append(' ');
            space = false;
            sb.Append(ch);
        }
        return sb.ToString();
    }
}
