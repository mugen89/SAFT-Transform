using System.Text;

namespace SaftTransform.Core.Excel;

/// <summary>
/// Cells as Excel puts them on the clipboard and reads them back: a tab between cells, a new line after each row, and a
/// cell holding a tab, a new line or a leading quote put in quotes (a quote inside doubled).
/// </summary>
public static class ClipboardTable
{
    /// <summary>The rows of cells in copied text. The new line Excel ends it with makes no row of its own.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Parse(string? text)
    {
        var rows = new List<IReadOnlyList<string>>();
        if (string.IsNullOrEmpty(text)) return rows;
        var row = new List<string>();
        var cell = new StringBuilder();
        var cellStart = true;
        var i = 0;
        while (i < text.Length)
        {
            var ch = text[i];
            if (cellStart && ch == '"' && Quoted(text, i, out var value, out var next))
            {
                cell.Append(value);
                i = next;
                cellStart = false;
                continue;
            }
            cellStart = false;
            if (ch == '\t')
            {
                row.Add(cell.ToString());
                cell.Clear();
                cellStart = true;
                i++;
            }
            else if (ch is '\r' or '\n')
            {
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = new List<string>();
                cellStart = true;
                i += ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
            }
            else
            {
                cell.Append(ch);
                i++;
            }
        }
        if (!cellStart || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>The text Excel reads back as these rows of cells.</summary>
    public static string Format(IEnumerable<IReadOnlyList<string>> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Count; c++)
            {
                if (c > 0) sb.Append('\t');
                sb.Append(Quote(row[c] ?? ""));
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    private static string Quote(string s) =>
        s.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0 || s.StartsWith('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    /// <summary>
    /// The cells as the HTML table Excel takes from the clipboard ("HTML Format", its header with the byte offsets
    /// included). A value Excel would turn into another one is marked as text: a code with leading zeros ("00123"), a
    /// number too long to keep, a text starting with + or =.
    /// </summary>
    public static string Html(IEnumerable<IReadOnlyList<string>> rows)
    {
        var table = new StringBuilder("<table>");
        foreach (var row in rows)
        {
            table.Append("<tr>");
            foreach (var cell in row)
            {
                var v = cell ?? "";
                table.Append(KeepsText(v) ? "<td style=\"mso-number-format:'\\@'\">" : "<td>");
                table.Append(Encode(v).Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "<br style=\"mso-data-placement:same-cell\">"));
                table.Append("</td>");
            }
            table.Append("</tr>");
        }
        table.Append("</table>");

        const string start = "<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
        const string end = "<!--EndFragment--></body></html>";
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        var body = table.ToString();
        var startHtml = Encoding.UTF8.GetByteCount(string.Format(System.Globalization.CultureInfo.InvariantCulture, header, 0, 0, 0, 0));
        var startFragment = startHtml + Encoding.UTF8.GetByteCount(start);
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(body);
        var endHtml = endFragment + Encoding.UTF8.GetByteCount(end);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, header, startHtml, endHtml, startFragment, endFragment) + start + body + end;
    }

    /// <summary>A value Excel would change when it reads it: kept as text.</summary>
    public static bool KeepsText(string value) =>
        value.StartsWith('+') || value.StartsWith('=') ||
        (value.Length > 1 && value.All(char.IsAsciiDigit) && (value[0] == '0' || value.Length > 15));

    private static string Encode(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    /// <summary>A cell in quotes from <paramref name="start"/>; false when the quotes do not close the cell (the quote is text).</summary>
    private static bool Quoted(string text, int start, out string value, out int next)
    {
        var sb = new StringBuilder();
        var j = start + 1;
        while (j < text.Length)
        {
            if (text[j] != '"')
            {
                sb.Append(text[j++]);
                continue;
            }
            if (j + 1 < text.Length && text[j + 1] == '"')
            {
                sb.Append('"');
                j += 2;
                continue;
            }
            var k = j + 1;
            if (k == text.Length || text[k] is '\t' or '\r' or '\n')
            {
                value = sb.ToString();
                next = k;
                return true;
            }
            break;
        }
        value = "";
        next = start;
        return false;
    }
}

/// <summary>A pasted value and its cell: the row and the column counted from the grid's first, in the order shown.</summary>
public readonly record struct PasteCell(int Row, int Column, string Text);

/// <summary>The cells a paste fills, and how many of the copied columns went past the grid's last one.</summary>
public sealed record PastePlan(IReadOnlyList<PasteCell> Cells, int CutColumns)
{
    public static PastePlan Empty { get; } = new(Array.Empty<PasteCell>(), 0);
}

/// <summary>Where copied cells go when pasted into a grid, as Excel lays them out.</summary>
public static class PasteLayout
{
    /// <summary>
    /// One value goes into every selected cell; a block goes over a selected area that holds it a whole number of times
    /// (one copied row over many rows); otherwise it goes once, from the selection's top left cell, over as many rows and
    /// columns as it has. Rows past the grid's end are left in (the caller adds rows or reports them); columns past
    /// <paramref name="columns"/> are cut. A short row of the block leaves the cells after its end as they are.
    /// </summary>
    /// <param name="block">The rows of copied cells (<see cref="ClipboardTable.Parse"/>).</param>
    /// <param name="selected">The selected cells: at least the current one.</param>
    /// <param name="columns">How many columns the grid shows.</param>
    public static PastePlan Plan(IReadOnlyList<IReadOnlyList<string>> block, IReadOnlyCollection<(int Row, int Column)> selected, int columns)
    {
        if (block.Count == 0 || selected.Count == 0 || columns <= 0) return PastePlan.Empty;
        var h = block.Count;
        var w = block.Max(r => r.Count);
        if (w == 0) return PastePlan.Empty;
        var cells = selected.Distinct().ToList();
        int top = cells.Min(c => c.Row), left = cells.Min(c => c.Column);
        int rows = cells.Max(c => c.Row) - top + 1, cols = cells.Max(c => c.Column) - left + 1;
        var plan = new List<PasteCell>();

        if (h == 1 && w == 1)
        {
            plan.AddRange(cells.OrderBy(c => c.Row).ThenBy(c => c.Column).Select(c => new PasteCell(c.Row, c.Column, block[0][0])));
            return new PastePlan(plan, 0);
        }

        var area = cells.Count == rows * cols;
        if (area && (rows > h || cols > w) && rows % h == 0 && cols % w == 0)
        {
            for (var r = 0; r < rows; r++)
            {
                var row = block[r % h];
                for (var c = 0; c < cols; c++)
                    if (c % w < row.Count) plan.Add(new PasteCell(top + r, left + c, row[c % w]));
            }
            return new PastePlan(plan, 0);
        }

        for (var r = 0; r < h; r++)
        {
            var row = block[r];
            for (var c = 0; c < row.Count && left + c < columns; c++) plan.Add(new PasteCell(top + r, left + c, row[c]));
        }
        return new PastePlan(plan, Math.Max(0, left + w - columns));
    }

    /// <summary>
    /// Whether a pasted value is what a cell shows, as Excel may give it back: spaces and case aside, and numbers and dates
    /// compared by value ("1 234,50" and "1234.5", "0012" and "12", "05.01.2026" and "5.1.2026").
    /// </summary>
    public static bool SameValue(string? pasted, string? shown)
    {
        var a = Clean(pasted);
        var b = Clean(shown);
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        if (a.Length == 0 || b.Length == 0) return false;
        // Dates first: "05.01.2026" also reads as a number with dots between thousands.
        if (Date(a) is { } d && Date(b) is { } e) return d == e;
        return CellParser.TryParseNumber(a, out var x) && CellParser.TryParseNumber(b, out var y) && x == y;
    }

    /// <summary>A date written with its parts ("05.01.2026", "2026-01-05"); not a bare number (Excel's day count).</summary>
    private static DateOnly? Date(string s) =>
        s.Count(c => c is '.' or '/' or '-') >= 2 && CellParser.TryParseDate(s, out var d) ? d : null;

    internal static string Clean(string? s) =>
        string.Join(' ', (s ?? "").Replace(' ', ' ').Replace(' ', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>A choice of a list column: the value kept, the text shown and other names it goes by.</summary>
public sealed record PickOption(string Value, string Display, IReadOnlyList<string> Names);

/// <summary>Which choice of a list a pasted or typed text means.</summary>
public static class PickMatch
{
    /// <summary>
    /// The choice by its value ("BG"), by the text shown ("BG — България"), by the value before a dash ("BG - Bulgaria"),
    /// by one of its names ("България", when no other choice has it) or by a number without its leading zeros ("1" for
    /// "01"); an empty text is the empty choice. -1 when nothing fits.
    /// </summary>
    public static int Find(string? text, IReadOnlyList<PickOption> options)
    {
        var t = PasteLayout.Clean(text);
        if (t.Length == 0) return First(options, o => o.Value.Length == 0);

        var i = First(options, o => Same(o.Value, t));
        if (i < 0) i = First(options, o => Same(PasteLayout.Clean(o.Display), t));
        if (i < 0 && Before(t) is { Length: > 0 } code) i = First(options, o => Same(o.Value, code));
        if (i < 0) i = Only(options, o => o.Names.Any(n => Same(PasteLayout.Clean(n), t)));
        if (i < 0 && t.All(char.IsAsciiDigit)) i = Only(options, o => o.Value.Length > 0 && o.Value.All(char.IsAsciiDigit) && Same(o.Value.TrimStart('0'), t.TrimStart('0')));
        return i;
    }

    private static bool Same(string a, string b) => a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The text before " — ", " – " or " - ", or null.</summary>
    private static string? Before(string t)
    {
        foreach (var dash in new[] { " — ", " – ", " - ", "—", "–" })
        {
            var at = t.IndexOf(dash, StringComparison.Ordinal);
            if (at > 0) return t[..at].Trim();
        }
        return null;
    }

    private static int First(IReadOnlyList<PickOption> options, Func<PickOption, bool> match)
    {
        for (var i = 0; i < options.Count; i++)
            if (match(options[i])) return i;
        return -1;
    }

    private static int Only(IReadOnlyList<PickOption> options, Func<PickOption, bool> match)
    {
        var found = -1;
        for (var i = 0; i < options.Count; i++)
        {
            if (!match(options[i])) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }
}

/// <summary>A tick box cell as text: "да"/"не" (or "yes"/"no") when copied; most ways of saying yes or no when pasted.</summary>
public static class CellFlag
{
    private static readonly HashSet<string> Yes = new(StringComparer.OrdinalIgnoreCase)
    {
        "1", "да", "д", "yes", "y", "true", "истина", "вярно", "x", "х", "+", "✓", "✔", "☑", "on",
    };

    private static readonly HashSet<string> No = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "0", "не", "н", "no", "n", "false", "неистина", "невярно", "-", "☐", "off",
    };

    /// <summary>True or false, or null for a text that says neither.</summary>
    public static bool? Parse(string? text)
    {
        var t = PasteLayout.Clean(text);
        if (Yes.Contains(t)) return true;
        if (No.Contains(t)) return false;
        return null;
    }

    public static string Text(bool value, bool bulgarian) => bulgarian ? (value ? "да" : "не") : (value ? "yes" : "no");
}
