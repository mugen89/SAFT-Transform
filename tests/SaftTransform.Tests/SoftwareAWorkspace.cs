using System.Globalization;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;

namespace SaftTransform.Tests;

/// <summary>
/// A temp folder with the synthetic software-A reports of <see cref="SoftwareADemo"/> ("reports") and room for client
/// databases and workbooks; deleted on dispose.
/// </summary>
internal sealed class SoftwareAWorkspace : IDisposable
{
    public SoftwareAWorkspace()
    {
        Root = TestSupport.TempFolder();
        Reports = Path.Combine(Root, "reports");
        Files = SoftwareADemo.Write(Reports);
    }

    public string Root { get; }

    public string Reports { get; }

    public IReadOnlyList<string> Files { get; }

    public string PathOf(string fileName) => Path.Combine(Reports, fileName);

    public SourceSet Load() => SourceSet.Load(SourceSet.FilesIn(Reports));

    public ClientDb NewDb(string name = "clients.db") => new(Path.Combine(Root, "db", name));

    /// <summary>Opens a spreadsheet with ClosedXML, lets the test change a sheet (the first one when not named) and saves it.</summary>
    public static void Edit(string path, Action<IXLWorksheet> edit, string? sheet = null)
    {
        using var wb = new XLWorkbook(path);
        edit(sheet is null ? wb.Worksheet(1) : wb.Worksheet(sheet));
        wb.Save();
    }

    /// <summary>The cell text as the readers see it: numbers without a fraction as integers.</summary>
    public static string Text(IXLCell cell)
    {
        var v = cell.Value;
        if (v.IsBlank) return "";
        if (v.IsNumber) return v.GetNumber().ToString("0.############", CultureInfo.InvariantCulture);
        if (v.IsDateTime) return v.GetDateTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        if (v.IsText) return v.GetText().Trim();
        return cell.GetFormattedString().Trim();
    }

    /// <summary>The first row (from <paramref name="firstRow"/>) whose cells match all the given column texts.</summary>
    public static int FindRow(IXLWorksheet ws, int firstRow, params (int Column, string Text)[] match)
    {
        var last = ws.LastRowUsed()?.RowNumber() ?? 0;
        for (var r = firstRow; r <= last; r++)
            if (match.All(m => Text(ws.Cell(r, m.Column)) == m.Text))
                return r;
        throw new InvalidOperationException($"No row with {string.Join(", ", match.Select(m => $"{m.Column}='{m.Text}'"))} in sheet '{ws.Name}'.");
    }

    /// <summary>The column of a VAT ledger column number ("10", "8а" …), from the row of column numbers.</summary>
    public static int LedgerColumn(IXLWorksheet ws, string column)
    {
        for (var r = 1; r <= 12; r++)
        {
            if (Text(ws.Cell(r, 1)) != "1" || Text(ws.Cell(r, 2)) != "2" || Text(ws.Cell(r, 3)) != "3") continue;
            var last = ws.Row(r).LastCellUsed()?.Address.ColumnNumber ?? 0;
            for (var c = 1; c <= last; c++)
                if (Text(ws.Cell(r, c)) == column) return c;
        }
        throw new InvalidOperationException($"Ledger column {column} not found.");
    }

    public void Dispose()
    {
        // Pooled SQLite connections keep the database file open.
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // A file still in use: the temp folder is cleaned up by the system.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
