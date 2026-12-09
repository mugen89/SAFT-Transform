using System.Security.Cryptography;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>A column of the report rows shown for a finding: its place in the sheet and its title.</summary>
public sealed record EvidenceColumn(int Index, string Title, bool Highlight)
{
    /// <summary>The Excel column letter (A … Z, AA …).</summary>
    public string Letter => FindingEvidence.Letter(Index);

    /// <summary>The title, or the column letter when the report has none for it.</summary>
    public string Display => Title.Length > 0 ? Title : Letter;
}

/// <summary>A row of the report (its Excel row number) with the cells of the shown columns.</summary>
public sealed record EvidenceRow(int Row, IReadOnlyList<string?> Cells, bool Highlight);

/// <summary>The rows of a report that a finding is about, read again from the file (<see cref="FindingEvidence.For"/>).</summary>
public sealed class Evidence
{
    public required SourceFileInfo File { get; init; }

    public IReadOnlyList<EvidenceColumn> Columns { get; init; } = Array.Empty<EvidenceColumn>();

    public IReadOnlyList<EvidenceRow> Rows { get; init; } = Array.Empty<EvidenceRow>();

    /// <summary>The finding is about the whole file, not a row: the rows are the file's first ones (title, period, header).</summary>
    public bool Top { get; init; }

    /// <summary>Rows that belong to the finding but are not shown (at most <see cref="FindingEvidence.MaxRows"/> are).</summary>
    public int More { get; init; }

    /// <summary>The file is no longer the one that was read (exported again or edited): the rows may have moved.</summary>
    public bool Changed { get; init; }

    /// <summary>Why the file could not be read again (moved, deleted, locked); null when it was read.</summary>
    public string? Error { get; init; }
}

/// <summary>The report files read for a review, kept while it is open: going through the findings of one report reads it once.</summary>
public sealed class EvidenceCache
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<(SourceTable? Table, bool Changed)>> _files =
        new(StringComparer.OrdinalIgnoreCase);

    internal (SourceTable? Table, bool Changed) Get(SourceFileInfo file, Func<SourceFileInfo, (SourceTable? Table, bool Changed)> read) =>
        _files.GetOrAdd(file.Path, _ => new Lazy<(SourceTable?, bool)>(() => read(file))).Value;
}

/// <summary>
/// The report rows behind a finding, for its review in the monthly file: the finding's row with its whole document
/// (journal), its account and sub-accounts (trial balance) or its duplicates, and the column it is about. Column titles
/// are the report's own; the VAT ledgers, which print only the NRA column numbers, get the columns' meaning. The reports
/// are not kept in memory: the file is read again, and a file that changed since the import is flagged.
/// </summary>
public static class FindingEvidence
{
    /// <summary>The most rows shown for one finding.</summary>
    public const int MaxRows = 40;

    /// <summary>The report of the set a finding is in; null when the finding is not about a report file.</summary>
    public static SourceFileInfo? FileOf(Issue issue, SourceSet? set) =>
        issue.Sheet is null || set is null
            ? null
            : set.Files.FirstOrDefault(f => string.Equals(f.FileName, issue.Sheet, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The rows of the report a finding is about; null when it is not about a report of the set. With a cache, a file is
    /// read once for the findings reviewed one after another.
    /// </summary>
    public static Evidence? For(Issue issue, SourceSet? set, bool bulgarian, EvidenceCache? cache = null)
    {
        var file = FileOf(issue, set);
        if (file is null) return null;
        try
        {
            var (table, changed) = cache is null ? Read(file) : cache.Get(file, Read);
            if (table is null) return new Evidence { File = file, Changed = changed, Error = bulgarian ? "Файлът е празен." : "The file is empty." };
            return From(issue, file, table, changed, bulgarian);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Moved, deleted, locked or no longer a spreadsheet: the review says why and still shows the finding.
            return new Evidence { File = file, Error = ex.Message };
        }
    }

    /// <summary>The first sheet with data, as the import read it; changed when the file's hash differs from the imported one.</summary>
    private static (SourceTable? Table, bool Changed) Read(SourceFileInfo file)
    {
        byte[] bytes;
        using (var stream = File.Open(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var copy = new MemoryStream())
        {
            stream.CopyTo(copy);
            bytes = copy.ToArray();
        }
        var changed = file.Sha256.Length > 0 && !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), file.Sha256, StringComparison.OrdinalIgnoreCase);
        var tables = SourceTableReader.Read(new MemoryStream(bytes), file.FileName);
        return (tables.FirstOrDefault(t => t.RowCount > 0), changed);
    }

    /// <summary>Picks the rows and columns of a finding from a sheet already read (the tests build sheets in memory).</summary>
    internal static Evidence From(Issue issue, SourceFileInfo file, SourceTable t, bool changed, bool bulgarian)
    {
        var layout = LayoutOf(t, file.Kind, bulgarian);
        int? focus = issue.Row is { } r && r >= 1 && r <= t.RowCount ? r - 1 : null;
        var highlight = focus is null ? null : HighlightOf(issue, t, file.Kind, layout);
        var rows = focus is { } f ? RowsOf(issue, t, file.Kind, layout, f, highlight) : TopRows(t, layout);
        var more = 0;
        if (rows.Count > MaxRows)
        {
            more = rows.Count - MaxRows;
            // A window that keeps the finding's row, with a few rows before it.
            var at = focus is { } row ? Math.Max(0, rows.IndexOf(row)) : 0;
            rows = rows.GetRange(Math.Clamp(at - MaxRows / 4, 0, rows.Count - MaxRows), MaxRows);
        }
        var columns = Enumerable.Range(0, t.ColumnCount).Where(c => c == highlight || rows.Any(row => !t.IsBlank(row, c))).ToList();
        return new Evidence
        {
            File = file,
            Top = focus is null,
            More = more,
            Changed = changed,
            // The top of a file shows its own title and header rows: the columns are named by their letters.
            Columns = columns.Select(c => new EvidenceColumn(c, focus is null ? "" : layout.Title(c), c == highlight)).ToList(),
            Rows = rows.Select(row => new EvidenceRow(row + 1, columns.Select(c => t.Text(row, c)).ToList(), row == focus)).ToList(),
        };
    }

    // ------------------------------------------------------------------ the rows

    /// <summary>
    /// The rows that belong with the finding's row: the journal document (all its articles), the duplicates of a document
    /// or of a placeholder party ID, an account with its sub-accounts, or rows with the same value in the finding's column
    /// for the duplicates; a few rows around it in a file that is not a known report.
    /// </summary>
    private static List<int> RowsOf(Issue issue, SourceTable t, ReportKind kind, Layout layout, int focus, int? highlight)
    {
        var data = Enumerable.Range(layout.First, Math.Max(0, t.RowCount - layout.First)).Where(r => !t.IsBlankRow(r));
        List<int> rows;
        switch (kind)
        {
            case ReportKind.Journal when focus >= layout.First && layout.Column("id") is var id && id >= 0:
                var partyId = layout.Column(SourceText.Key("ИН ЗДДС"));
                if (partyId < 0) partyId = layout.Column(SourceText.Key("ИН"));
                if (issue.Code == "SA-J-DOCDUP")
                {
                    // The same document type, number and date under several IDs: the rows of every one of them (the number
                    // compared without its leading zeros, as the check does).
                    var same = new[] { layout.Column("коддок"), layout.Column("номер"), layout.Column("дата") }.Where(c => c >= 0).ToArray();
                    string? Part(int r, int c) => t.Text(r, c) is { } s && c == layout.Column("номер") ? s.TrimStart('0') : t.Text(r, c);
                    var ids = data.Where(r => same.All(c => Part(r, c) == Part(focus, c))).Select(r => t.Text(r, id)).OfType<string>().ToHashSet();
                    rows = data.Where(r => t.Text(r, id) is { } x && ids.Contains(x)).ToList();
                }
                else if (issue.Code == "SA-J-NUMID" && partyId >= 0 && t.Text(focus, partyId) is { } placeholder)
                    // A placeholder typed for several parties: every row that has it.
                    rows = data.Where(r => t.Text(r, partyId) == placeholder).ToList();
                else if (t.Text(focus, id) is { } doc)
                    // The whole document: all its articles.
                    rows = data.Where(r => t.Text(r, id) == doc).ToList();
                else rows = new List<int> { focus };
                break;
            case ReportKind.TrialBalance when focus >= layout.First && t.Text(focus, 0) is { } account:
                // The account row and its sub-accounts.
                rows = data.Where(r => t.Text(r, 0) == account).ToList();
                break;
            case ReportKind.Unknown:
                rows = Enumerable.Range(Math.Max(0, focus - 3), 7).Where(r => r < t.RowCount && !t.IsBlankRow(r)).ToList();
                break;
            default:
                // Ledgers and charts: the row itself, or every row with the same value for a duplicate.
                rows = issue.Code.EndsWith("-DUP", StringComparison.Ordinal) && highlight is { } c && focus >= layout.First && t.Text(focus, c) is { } value
                    ? data.Where(r => t.Text(r, c) == value).ToList()
                    : new List<int> { focus };
                break;
        }
        if (!rows.Contains(focus)) rows.Add(focus);
        rows.Sort();
        return rows;
    }

    /// <summary>The first rows of the file: its title, period and header (all of them when the file is not a known report).</summary>
    private static List<int> TopRows(SourceTable t, Layout layout)
    {
        var last = layout.Header >= 0 ? Math.Min(layout.Header, 14) : 11;
        return Enumerable.Range(0, Math.Min(last + 1, t.RowCount)).Where(r => !t.IsBlankRow(r)).ToList();
    }

    // ------------------------------------------------------------------ the columns

    /// <summary>The column a finding is about: its cell, its ledger column number or its header label.</summary>
    private static int? HighlightOf(Issue issue, SourceTable t, ReportKind kind, Layout layout)
    {
        if (issue.Cell is { } cell && ColumnOfCell(cell) is { } byCell) return byCell;
        if (string.IsNullOrWhiteSpace(issue.Field)) return null;
        if (kind is ReportKind.SalesLedger or ReportKind.PurchaseLedger)
        {
            var number = VatLedgerParser.ColumnLabel(issue.Field);
            var index = Array.IndexOf(layout.Numbers, number);
            return number is not null && index >= 0 ? index : null;
        }
        var key = layout.Column(SourceText.Key(issue.Field));
        return key >= 0 ? key : null;
    }

    /// <summary>"D7" → 3.</summary>
    private static int? ColumnOfCell(string cell)
    {
        var index = 0;
        var letters = 0;
        foreach (var ch in cell.ToUpperInvariant())
        {
            if (ch is < 'A' or > 'Z') break;
            index = index * 26 + (ch - 'A' + 1);
            letters++;
        }
        return letters is > 0 and <= 3 ? index - 1 : null;
    }

    /// <summary>0 → "A", 26 → "AA".</summary>
    public static string Letter(int index)
    {
        var s = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    /// <summary>Where a report's header is, where its data starts and what its columns are called.</summary>
    private sealed class Layout
    {
        public Layout(int columns)
        {
            Titles = new string[columns];
            Keys = new string[columns];
            Numbers = new string?[columns];
            Array.Fill(Titles, "");
            Array.Fill(Keys, "");
        }

        /// <summary>The last header row (0-based); -1 when none was found.</summary>
        public int Header { get; set; } = -1;

        /// <summary>The first row that may hold data.</summary>
        public int First => Header + 1;

        /// <summary>The titles shown.</summary>
        public string[] Titles { get; }

        /// <summary>The header labels folded with <see cref="SourceText.Key"/>, to find a column.</summary>
        public string[] Keys { get; }

        /// <summary>The VAT ledgers' NRA column numbers ("1" … "8a" … "25").</summary>
        public string?[] Numbers { get; }

        public string Title(int c) => c >= 0 && c < Titles.Length ? Titles[c] : "";

        public int Column(string key) => key.Length == 0 ? -1 : Array.IndexOf(Keys, key);

        /// <summary>The labels of a header row, as printed.</summary>
        public void Label(SourceTable t, int row)
        {
            if (row < 0) return;
            for (var c = 0; c < Titles.Length; c++)
            {
                var text = t.Text(row, c);
                if (text is null) continue;
                Titles[c] = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
                Keys[c] = SourceText.Key(text);
            }
        }
    }

    private static Layout LayoutOf(SourceTable t, ReportKind kind, bool bulgarian)
    {
        var l = new Layout(t.ColumnCount);
        switch (kind)
        {
            case ReportKind.Journal:
                l.Header = HeaderRow(t, 10, k => k.Contains("id") && k.Contains("сс") && k.Contains("папка"));
                l.Label(t, l.Header);
                break;
            case ReportKind.ChartList:
                l.Header = HeaderRow(t, 12, k => k.Contains("сметка") && k.Contains("кодподсм"));
                l.Label(t, l.Header);
                break;
            case ReportKind.ChartIndividual:
                var top = HeaderRow(t, 12, k => k.Contains("сметка") && k.Contains("наименование"));
                l.Label(t, top);
                if (top >= 0 && top + 1 < t.RowCount)
                    for (var c = 0; c < l.Titles.Length; c++)
                    {
                        // Labels split over two rows: "Анали-" + "тичност", "Метод на" + "изписване".
                        if (t.Number(top + 1, c) is not null || t.Text(top + 1, c) is not { } rest) continue;
                        l.Titles[c] = l.Titles[c].EndsWith('-') ? l.Titles[c][..^1] + rest : (l.Titles[c] + " " + rest).Trim();
                    }
                // The second header row and the row with the column numbers are not data.
                l.Header = top < 0 ? -1 : Math.Min(top + 2, t.RowCount - 1);
                break;
            case ReportKind.SalesLedger:
            case ReportKind.PurchaseLedger:
                for (var r = 0; r < Math.Min(t.RowCount, 12) && l.Header < 0; r++)
                    if (t.Text(r, 0) == "1" && t.Text(r, 1) == "2" && t.Text(r, 2) == "3") l.Header = r;
                if (l.Header < 0) break;
                var columns = VatColumns.Defaults(kind == ReportKind.SalesLedger);
                for (var c = 0; c < l.Titles.Length; c++)
                {
                    if (VatLedgerParser.ColumnLabel(t.Text(l.Header, c)) is not { } number) continue;
                    l.Numbers[c] = number;
                    var meaning = columns.FirstOrDefault(x => x.Column == number) is { } known
                        ? bulgarian ? known.DescriptionBg : known.DescriptionEn
                        : LedgerColumn(number, bulgarian);
                    l.Titles[c] = meaning is null ? number : $"{number} · {meaning}";
                }
                break;
            case ReportKind.TrialBalance:
                // The printed header has fewer labels than the data has columns: the titles follow the analytic path column.
                for (var r = 0; r < t.RowCount && l.Header < 0; r++)
                {
                    if (t.Number(r, 0) is null) continue;
                    for (var c = 1; c < Math.Min(t.Rows[r].Length, 6); c++)
                    {
                        if (t.Text(r, c) is not { } s || s[0] != '\\') continue;
                        l.Header = r - 1;
                        var names = bulgarian
                            ? new[] { "Наименование", "Аналитичност", "Подсметка", "Начално салдо Дт", "Начално салдо Кт", "Оборот Дт", "Оборот Кт", "Крайно салдо Дт", "Крайно салдо Кт" }
                            : new[] { "Name", "Analytic path", "Sub-account", "Opening debit", "Opening credit", "Turnover debit", "Turnover credit", "Closing debit", "Closing credit" };
                        l.Titles[0] = bulgarian ? "Сметка" : "Account";
                        for (var i = 0; i < names.Length && c - 1 + i < l.Titles.Length; i++) l.Titles[c - 1 + i] = names[i];
                        break;
                    }
                }
                break;
        }
        return l;
    }

    private static int HeaderRow(SourceTable t, int within, Func<HashSet<string>, bool> isHeader)
    {
        for (var r = 0; r < Math.Min(t.RowCount, within); r++)
            if (isHeader(ReportReader.RowKeys(t, r))) return r;
        return -1;
    }

    /// <summary>The VAT ledgers' first columns (the amounts are named by <see cref="VatColumns"/>).</summary>
    private static string? LedgerColumn(string number, bool bulgarian) => number switch
    {
        "1" => bulgarian ? "№ по ред" : "No.",
        "3" => bulgarian ? "Вид на документа" : "Document type",
        "4" => bulgarian ? "Номер на документа" : "Document number",
        "5" => bulgarian ? "Дата на документа" : "Document date",
        "6" => bulgarian ? "Идентификационен номер на контрагента" : "Party ID",
        "7" => bulgarian ? "Име на контрагента" : "Party name",
        "8" => bulgarian ? "Вид на стоката / услугата" : "Goods / services",
        _ => null,
    };
}
