using System.Text.RegularExpressions;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// Recognises the exported reports by their titles and headers and hands each one to its parser.
/// Every finding goes to the issue list with the file name and the Excel row ("file!row").
/// </summary>
public static class ReportReader
{
    /// <summary>Reads one file. Returns null (and an issue) when it cannot be read or is not a known report.</summary>
    public static SourceReport? Read(string path, IssueList issues)
    {
        IReadOnlyList<SourceTable> tables;
        var name = Path.GetFileName(path);
        try
        {
            tables = SourceTableReader.Read(path);
        }
        catch (Exception ex)
        {
            issues.Error("SA-FILE", $"Файлът „{name}“ не може да бъде прочетен: {ex.Message}", $"File '{name}' cannot be read: {ex.Message}", name);
            return null;
        }
        var table = tables.FirstOrDefault(t => t.RowCount > 0);
        if (table is null)
        {
            issues.Error("SA-FILE", $"Файлът „{name}“ е празен.", $"File '{name}' is empty.", name);
            return null;
        }
        if (tables.Count(t => t.RowCount > 0) > 1)
            issues.Info("SA-SHEETS", $"Файлът „{name}“ има няколко листа с данни — чете се само първият („{table.SheetName}“).",
                $"File '{name}' has several sheets with data — only the first one ('{table.SheetName}') is read.", name);
        return Parse(table, issues, path);
    }

    /// <summary>Parses an already loaded sheet (used by the tests with sheets built in memory).</summary>
    public static SourceReport? Parse(SourceTable table, IssueList issues, string? path = null)
    {
        var kind = Detect(table);
        switch (kind)
        {
            case ReportKind.ChartList:
                return ChartParser.ParseList(table, issues, path);
            case ReportKind.ChartIndividual:
                return ChartParser.ParseIndividual(table, issues, path);
            case ReportKind.TrialBalance:
                return TrialBalanceParser.Parse(table, issues, path);
            case ReportKind.Journal:
                return JournalParser.Parse(table, issues, path);
            case ReportKind.SalesLedger:
            case ReportKind.PurchaseLedger:
                return VatLedgerParser.Parse(table, kind, issues, path);
            default:
                issues.Warning("SA-KIND",
                    $"„{table.FileName}“ не е разпознат като отчет (сметкоплан, оборотна ведомост, хронология или дневник по ДДС) и се пропуска.",
                    $"'{table.FileName}' is not recognised as a report (chart of accounts, trial balance, journal or VAT ledger) and is skipped.", table.FileName);
                return null;
        }
    }

    /// <summary>Which report a sheet holds, from the title and header rows (the first 12 rows are enough).</summary>
    public static ReportKind Detect(SourceTable t)
    {
        var limit = Math.Min(t.RowCount, 12);
        for (var r = 0; r < limit; r++)
        {
            var text = t.RowText(r).ToUpperInvariant();
            if (text.Contains("ИНДИВИДУАЛЕН СМЕТКОПЛАН", StringComparison.Ordinal)) return ReportKind.ChartIndividual;
            if (text.Contains("ОБОРОТНА ВЕДОМОСТ", StringComparison.Ordinal)) return ReportKind.TrialBalance;
            if (text.Contains("ДНЕВНИК ПРОДАЖБИ", StringComparison.Ordinal) || text.Contains("ДНЕВНИК ЗА ПРОДАЖБИТЕ", StringComparison.Ordinal)) return ReportKind.SalesLedger;
            if (text.Contains("ДНЕВНИК ПОКУПКИ", StringComparison.Ordinal) || text.Contains("ДНЕВНИК ЗА ПОКУПКИТЕ", StringComparison.Ordinal)) return ReportKind.PurchaseLedger;
            var keys = RowKeys(t, r);
            if (keys.Contains("id") && keys.Contains("сс") && keys.Contains("папка")) return ReportKind.Journal;
            if (keys.Contains("сметка") && keys.Contains("кодподсм")) return ReportKind.ChartList;
        }
        return ReportKind.Unknown;
    }

    internal static HashSet<string> RowKeys(SourceTable t, int row)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (row < 0 || row >= t.RowCount) return set;
        foreach (var v in t.Rows[row])
            if (v is string s && SourceText.Key(s) is { Length: > 0 } k) set.Add(k);
        return set;
    }

    /// <summary>Column index of the first header cell in <paramref name="row"/> whose key is one of <paramref name="keys"/>, from <paramref name="start"/>.</summary>
    internal static int FindColumn(SourceTable t, int row, int start, params string[] keys)
    {
        if (row < 0 || row >= t.RowCount) return -1;
        var cells = t.Rows[row];
        for (var c = Math.Max(0, start); c < cells.Length; c++)
            if (cells[c] is string s && keys.Contains(SourceText.Key(s))) return c;
        return -1;
    }

    /// <summary>An account or sub-account code: "4112" from 4112.0 or " 4112 ".</summary>
    internal static string? Code(SourceTable t, int row, int col) => col < 0 ? null : t.Text(row, col);

    private static readonly Regex Period = new(@"(?<m>\d{1,2})\D{1,3}(?<y>(19|20)\d{2})", RegexOptions.CultureInvariant);

    /// <summary>"1`2026г." → (1, 2026).</summary>
    internal static (int? Month, int? Year) MonthYear(string? text)
    {
        if (text is null) return (null, null);
        var m = Period.Match(text);
        if (!m.Success) return (null, null);
        var month = int.Parse(m.Groups["m"].Value);
        return month is >= 1 and <= 12 ? (month, int.Parse(m.Groups["y"].Value)) : (null, null);
    }

    private static readonly Regex Range = new(@"от\s*:?\s*(?<from>\d{1,2}\.\d{1,2}\.\d{4}).*?до\s*:?\s*(?<to>\d{1,2}\.\d{1,2}\.\d{4})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>"за период от: 01.01.2026 до: 31.01.2026 г." → the two dates.</summary>
    internal static (DateOnly? From, DateOnly? To) DateRange(string? text)
    {
        if (text is null) return (null, null);
        var m = Range.Match(text);
        if (!m.Success) return (null, null);
        return (SourceText.ToDate(m.Groups["from"].Value), SourceText.ToDate(m.Groups["to"].Value));
    }

    /// <summary>Amounts in messages, as in the validator: 1234.50.</summary>
    internal static string F(decimal v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    internal static string Q(decimal v) => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Lists up to <paramref name="max"/> examples for an aggregated message.</summary>
    internal static string Examples(IEnumerable<string> items, int max = 5)
    {
        var list = items.Distinct().ToList();
        var shown = string.Join(", ", list.Take(max));
        return list.Count > max ? $"{shown} … (+{list.Count - max})" : shown;
    }
}
