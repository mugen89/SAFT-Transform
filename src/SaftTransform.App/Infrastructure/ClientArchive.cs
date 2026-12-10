using System.IO;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// Keeps the copies of each client's files in its folder, by month (<see cref="ClientFiles"/>): the reports a month is
/// built from, the XML files saved, the workbooks exported and read back. A copy that cannot be made never stops the work:
/// it is logged and told.
/// </summary>
public static class ClientArchive
{
    private static readonly SemaphoreSlim One = new(1, 1);

    /// <summary>The clients' folder: the one chosen in the settings, else "Клиенти" next to the Data folder.</summary>
    public static string Root => RootOverride
        ?? (string.IsNullOrWhiteSpace(AppSettings.Current.ClientFilesFolder)
            ? ClientFiles.DefaultRoot(ClientState.Current.Db.Path)
            : AppSettings.Current.ClientFilesFolder.Trim());

    /// <summary>A folder used in place of the settings' one, never saved: the screenshots keep the demo client's files next to the demo database.</summary>
    internal static string? RootOverride { get; set; }

    public static ClientFiles Files => new(Root);

    /// <summary>The name of a kind of file kept: the report kinds, the workbooks, XML.</summary>
    public static string KindName(string kind) =>
        Enum.TryParse<ReportKind>(kind, out var k) && k != ReportKind.Unknown ? Loc.Get("SaKind_" + kind)
        : kind == ClientFiles.XmlKind ? "XML"
        : Loc.Get("Files_Kind_" + kind);

    /// <summary>The reports the month was built from; told when they are not the ones of the month's last build.</summary>
    public static async Task KeepBuildAsync(ClientRecord client, MonthBuildResult b)
    {
        if (b.Sources is not { } set) return;
        var db = ClientState.Current.Db;
        var kept = await RunAsync(() => Files.KeepReports(db, client, set, b.Assembled.Year, b.Assembled.Month));
        if (kept is { Replaced.Count: > 0 })
            Notifier.Info(Loc.Get("Files_BuildChanged"), Loc.Format("Files_BuildChangedText", $"{b.Assembled.Month:00}.{b.Assembled.Year}",
                string.Join(", ", kept.Replaced.Select(f => KindName(f.Kind)).Distinct())));
    }

    /// <summary>An XML file saved for the month (a newer one moves the older to "Заменени").</summary>
    public static Task KeepXmlAsync(ClientRecord client, MonthBuildResult b, string path)
    {
        var db = ClientState.Current.Db;
        var month = ClientFiles.MonthKey(b.Assembled.Year, b.Assembled.Month);
        return RunAsync(() => Files.Keep(db, client, month, ClientFiles.XmlFolder, path, ClientFiles.XmlKind, $"{b.Assembled.Month:00}.{b.Assembled.Year}"));
    }

    /// <summary>Workbooks written or read back: the invoice lines in their month, the others with the client's own files.</summary>
    public static Task KeepWorkbooksAsync(ClientRecord client, IEnumerable<string> paths)
    {
        var db = ClientState.Current.Db;
        var list = paths.ToList();
        return RunAsync(() =>
        {
            var files = Files;
            foreach (var path in list.Where(File.Exists))
            {
                var stamp = FileStamps.Read(path);
                var kind = stamp?.Kind ?? KindOf(path);
                var month = kind == FileKinds.InvoiceLines && ClientFiles.IsMonthKey(stamp?.Period) ? stamp!.Period : null;
                files.Keep(db, client, month, ClientFiles.WorkbooksFolder, path, kind, month is null ? null : $"{month[5..]}.{month[..4]}");
            }
            return true;
        });
    }

    private static string KindOf(string path)
    {
        try
        {
            return ClientWorkbooks.KindOf(path) switch
            {
                WorkbookKind.Accounts => FileKinds.Accounts,
                WorkbookKind.Parties => FileKinds.Parties,
                WorkbookKind.Products => FileKinds.Products,
                WorkbookKind.InvoiceLines => FileKinds.InvoiceLines,
                _ => PartyAiWorkbook.IsAiWorkbook(path) ? FileKinds.PartiesAi
                    : AccountAiWorkbook.IsAiWorkbook(path) ? FileKinds.AccountsAi
                    : ProductAiWorkbook.IsAiWorkbook(path) ? FileKinds.ProductsAi
                    : "workbook",
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return "workbook";
        }
    }

    private static async Task<T?> RunAsync<T>(Func<T> keep)
    {
        await One.WaitAsync();
        try
        {
            return await Task.Run(keep);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Notifier.Warning(Loc.Get("Files_KeepFailed"), ex.Message);
            return default;
        }
        finally
        {
            One.Release();
        }
    }
}
