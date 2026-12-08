using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.App.Views.SoftwareA;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;
using SaftTransform.Core.Xml;

namespace SaftTransform.App.ViewModels;

/// <summary>A month of the client's folder, or the client's own files.</summary>
public sealed class FileGroupRow
{
    public FileGroupRow(ArchivedGroup g) => G = g;

    public ArchivedGroup G { get; }

    public string Text => G.IsMonth ? $"{G.Key[5..]}.{G.Key[..4]}" : Loc.Get("Files_Own");

    public string CountText => Loc.Format("Files_Count", G.Files.Count(f => !f.Replaced), G.Files.Count(f => f.Replaced));
}

/// <summary>A file kept in the client's folder.</summary>
public sealed class FileRow
{
    public FileRow(ArchivedGroup g, ArchivedFile f)
    {
        G = g;
        F = f;
    }

    public ArchivedGroup G { get; }
    public ArchivedFile F { get; }

    public string Path => G.FullPath(F);

    public bool IsReport => Enum.TryParse<ReportKind>(F.Kind, out var k) && k != ReportKind.Unknown;

    public bool IsXml => F.Kind == ClientFiles.XmlKind;

    public string KindText => IsReport ? Loc.Get("SaKind_" + F.Kind) : IsXml ? "XML" : Loc.Get("Files_Kind_" + F.Kind);

    public string StateText => F.Replaced
        ? Loc.Format("Files_ReplacedOn", F.ReplacedUtc!.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm"))
        : Loc.Get("Files_Current");

    public string AddedText => F.AddedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    public string SizeText => F.Size < 1024 * 1024 ? $"{Math.Max(1, F.Size / 1024)} KB" : $"{F.Size / 1024.0 / 1024.0:0.0} MB";

    public bool Exists => File.Exists(Path);
}

/// <summary>
/// The client's files, by month: the reports each month was built from, the XML files saved and the workbooks, with the
/// versions replaced kept for comparison. A corrected export can be swapped in (checked to be the same client, kind and
/// month, with what changed shown first) and the month built again from the files kept.
/// </summary>
public sealed partial class FilesViewModel : ObservableObject
{
    public FilesViewModel()
    {
        FilesView = new ListCollectionView(Files) { Filter = o => ShowReplaced || !((FileRow)o).F.Replaced };
        ClientState.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClientState.Client)) Load();
        };
        Loc.Instance.LanguageChanged += (_, _) => Load();
    }

    public ObservableCollection<FileGroupRow> Groups { get; } = new();
    public ObservableCollection<FileRow> Files { get; } = new();
    public ICollectionView FilesView { get; }

    [ObservableProperty] private bool _hasClient;
    [ObservableProperty] private string? _clientText;
    [ObservableProperty] private string? _folderText;
    [ObservableProperty] private FileGroupRow? _selectedGroup;
    [ObservableProperty] private FileRow? _selectedFile;
    [ObservableProperty] private bool _showReplaced = true;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string? _error;

    partial void OnSelectedGroupChanged(FileGroupRow? value) => ShowGroup();
    partial void OnShowReplacedChanged(bool value) => FilesView.Refresh();

    /// <summary>Reads the client's folder again (the month shown stays shown).</summary>
    public void Load()
    {
        var keep = SelectedGroup?.G.Key;
        Groups.Clear();
        Files.Clear();
        Error = null;
        var client = ClientState.Current.Client;
        HasClient = client is not null;
        ClientText = client?.ToString();
        if (client is null || !ClientState.Current.TryOpen(out _))
        {
            FolderText = null;
            IsEmpty = true;
            return;
        }
        try
        {
            var files = ClientArchive.Files;
            FolderText = files.ClientFolder(ClientState.Current.Db, client);
            foreach (var g in files.Groups(ClientState.Current.Db, client)) Groups.Add(new FileGroupRow(g));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Error = ex.Message;
        }
        IsEmpty = Groups.Count == 0;
        SelectedGroup = Groups.FirstOrDefault(g => g.G.Key == keep) ?? Groups.FirstOrDefault();
    }

    private void ShowGroup()
    {
        Files.Clear();
        if (SelectedGroup is not { } g) return;
        foreach (var f in g.G.Files.OrderBy(f => f.Replaced).ThenBy(f => f.Folder, StringComparer.Ordinal).ThenBy(f => f.Kind, StringComparer.Ordinal)
                     .ThenByDescending(f => f.AddedUtc))
            Files.Add(new FileRow(g.G, f));
        FilesView.Refresh();
    }

    [RelayCommand]
    private void Refresh() => Load();

    [RelayCommand]
    private void OpenFolder()
    {
        if (FolderText is null) return;
        if (SelectedGroup is { } g && Directory.Exists(g.G.Path)) Shell.Open(g.G.Path);
        else if (Directory.Exists(FolderText)) Shell.Open(FolderText);
        else Notifier.Info(Loc.Get("Files_NoFolder"), FolderText);
    }

    [RelayCommand]
    private void Open(FileRow? row)
    {
        if ((row ?? SelectedFile) is { Exists: true } r) Shell.Open(r.Path);
    }

    [RelayCommand]
    private void ShowInFolder(FileRow? row)
    {
        if ((row ?? SelectedFile) is { Exists: true } r) Shell.ShowInFolder(r.Path);
    }

    // ------------------------------------------------------------------ compare

    /// <summary>
    /// Two files chosen: what changed from the older to the newer. One chosen: a replaced file against the current one of
    /// its kind, a current one against the version it replaced.
    /// </summary>
    [RelayCommand]
    private async Task CompareAsync(IList? selected)
    {
        var rows = selected?.OfType<FileRow>().ToList() ?? new List<FileRow>();
        if (rows.Count == 0 && SelectedFile is { } one) rows.Add(one);
        if (rows.Count == 1)
        {
            var r = rows[0];
            // The current version of the kind first, else the version replaced last.
            var pair = Files.Where(x => x != r && x.F.Slot == r.F.Slot).OrderBy(x => x.F.Replaced).ThenByDescending(x => x.F.ReplacedUtc).FirstOrDefault();
            if (pair is null)
            {
                Notifier.Info(Loc.Get("Files_CompareNone"), Loc.Get("Files_CompareNoneText"));
                return;
            }
            rows.Add(pair);
        }
        if (rows.Count != 2 || rows[0].IsXml != rows[1].IsXml || rows[0].IsReport != rows[1].IsReport || (!rows[0].IsXml && !rows[0].IsReport))
        {
            Notifier.Info(Loc.Get("Files_CompareTwo"), Loc.Get("Files_CompareTwoText"));
            return;
        }
        var ordered = rows.OrderBy(x => x.F.AddedUtc).ToList();
        await ShowCompareAsync(ordered[0].Path, ordered[1].Path, ordered[0].IsXml);
    }

    /// <summary>Two files from the disk: two XML files (one made elsewhere, say), or two versions of one report; the older first.</summary>
    [RelayCommand]
    private async Task CompareFilesAsync()
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "XML, Excel (*.xml;*.xls;*.xlsx)|*.xml;*.xls;*.xlsx;*.xlsm",
            Multiselect = true,
            Title = Loc.Get("Files_PickTwo"),
            InitialDirectory = SelectedGroup is { } g && Directory.Exists(g.G.Path) ? g.G.Path : null,
        };
        if (d.ShowDialog(System.Windows.Application.Current.MainWindow) != true) return;
        var xml = d.FileNames.Select(f => Path.GetExtension(f).Equals(".xml", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        if (d.FileNames.Length != 2 || xml.Count != 1)
        {
            Notifier.Info(Loc.Get("Files_CompareTwo"), Loc.Get("Files_CompareTwoText"));
            return;
        }
        var ordered = d.FileNames.OrderBy(File.GetLastWriteTimeUtc).ToList();
        await ShowCompareAsync(ordered[0], ordered[1], xml[0]);
    }

    private static async Task ShowCompareAsync(string older, string newer, bool xml)
    {
        try
        {
            var result = await Task.Run(() => Compare(older, newer, xml));
            await SaMappingsViewModel.ShowReportAsync(Loc.Format("Files_CompareTitle", Path.GetFileName(older), Path.GetFileName(newer)),
                Loc.Format("Files_CompareCounts", result.Added, result.Removed, result.Changed) + Environment.NewLine + Environment.NewLine +
                result.Text(Loc.Instance.IsBulgarian));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    private static CompareResult Compare(string older, string newer, bool xml)
    {
        if (xml) return XmlCompare.Compare(SaftXmlReader.Read(older), SaftXmlReader.Read(newer));
        var a = ReportReader.Read(older, new IssueList()) ?? throw new InvalidDataException(Path.GetFileName(older));
        var b = ReportReader.Read(newer, new IssueList()) ?? throw new InvalidDataException(Path.GetFileName(newer));
        return ReportCompare.Compare(a, b);
    }

    // ------------------------------------------------------------------ replace

    /// <summary>
    /// A corrected export in place of a report kept for the month: it must be the client's, of the same kind and period;
    /// what changed is shown before the old one moves to "Заменени". Then the month can be built again from the files kept.
    /// </summary>
    [RelayCommand]
    private async Task ReplaceAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null || SelectedFile is not { F.Replaced: false } row || SelectedGroup is not { G.IsMonth: true } group) return;
        if (!row.IsReport)
        {
            Notifier.Info(Loc.Get("Files_ReplaceReports"), Loc.Get("Files_ReplaceReportsText"));
            return;
        }
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "Excel (*.xls;*.xlsx)|*.xls;*.xlsx;*.xlsm", Title = Loc.Format("Files_ReplaceTitle", row.F.Name) };
        if (d.ShowDialog(System.Windows.Application.Current.MainWindow) != true) return;
        var path = d.FileName;
        try
        {
            if (string.Equals(await Task.Run(() => ClientFiles.Sha256Of(path)), row.F.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Notifier.Info(Loc.Get("Files_SameFile"), Loc.Format("Files_SameFileText", Path.GetFileName(path)));
                return;
            }
            var (problem, diff, period) = await Task.Run(() => CheckReplacement(client, row, path));
            if (problem is not null)
            {
                await Shell.ShowErrorAsync(Loc.Get("Files_ReplaceRefused"), problem);
                return;
            }
            var text = Loc.Format("Files_ReplaceConfirm", row.F.Name, Path.GetFileName(path)) + Environment.NewLine + Environment.NewLine +
                       Loc.Format("Files_CompareCounts", diff!.Added, diff.Removed, diff.Changed) + Environment.NewLine + diff.Text(Loc.Instance.IsBulgarian, 40);
            if (!await SaMappingsViewModel.ConfirmAsync(Loc.Get("Files_Replace"), text, Loc.Get("Files_ReplaceDo"))) return;
            var (kind, slot, name) = (row.F.Kind, row.F.Slot, row.F.Name);
            var db = ClientState.Current.Db;
            // Just the file chosen is replaced (another report of the kind stays as it is).
            await Task.Run(() => ClientArchive.Files.Keep(db, client, group.G.Key, ClientFiles.ReportsFolder, path, kind, period, slot,
                f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
            Load();
            if (await SaMappingsViewModel.ConfirmAsync(Loc.Get("Files_Replaced"), Loc.Get("Files_RebuildText"), Loc.Get("Files_Rebuild")))
                await RebuildAsync();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    /// <summary>Null when the new file may take the old one's place; else why not. Also what changed and the new file's period.</summary>
    private static (string? Problem, CompareResult? Diff, string? Period) CheckReplacement(ClientRecord client, FileRow row, string path)
    {
        var issues = new IssueList();
        var report = ReportReader.Read(path, issues);
        if (report is null || report.Kind.ToString() != row.F.Kind)
            return (Loc.Format("Files_ReplaceOtherKind", Path.GetFileName(path), Loc.Get("SaKind_" + row.F.Kind)), null, null);
        var set = SourceSet.Load(new[] { path });
        if (set.CompanyEik is { } eik && client.Eik.Trim().Length > 0 && eik.Trim() != client.Eik.Trim())
            return (Loc.Format("Files_ReplaceOtherClient", Path.GetFileName(path), eik, client.Name), null, null);
        if (string.IsNullOrWhiteSpace(set.CompanyEik) && !SourceWorkflow.NamesMatch(set, client))
            return (Loc.Format("Files_ReplaceOtherClient", Path.GetFileName(path), string.Join(", ", set.CompanyNames), client.Name), null, null);
        var period = set.Files.FirstOrDefault()?.Period;
        var month = row.G.Key;
        var (year, m) = (int.Parse(month[..4]), int.Parse(month[5..]));
        if (!InMonth(report, year, m, row.F.Period, period))
            return (Loc.Format("Files_ReplaceOtherMonth", Path.GetFileName(path), period ?? "?", $"{m:00}.{year}"), null, null);
        var old = ReportReader.Read(row.Path, new IssueList());
        var diff = old is null ? new CompareResult() : ReportCompare.Compare(old, report);
        return (null, diff, period);
    }

    /// <summary>The new report is for the month: the ledgers by month, the trial balance by period, the journal by postings; any chart.</summary>
    private static bool InMonth(SourceReport report, int year, int month, string oldPeriod, string? newPeriod) => report switch
    {
        VatLedgerReport l => l.Year == year && l.Month == month,
        TrialBalanceReport => string.Equals(oldPeriod, newPeriod, StringComparison.Ordinal),
        JournalReport j => j.Articles.Any(a => a.Posted is { } p && p.Year == year && p.Month == month),
        _ => true,
    };

    // ------------------------------------------------------------------ build again

    /// <summary>Builds the month again from the reports kept for it (after a corrected export was swapped in).</summary>
    [RelayCommand]
    private async Task RebuildAsync()
    {
        if (SelectedGroup is not { G.IsMonth: true } group) return;
        var reports = group.G.Files.Where(f => !f.Replaced && f.Folder == ClientFiles.ReportsFolder).Select(group.G.FullPath).Where(File.Exists).ToList();
        if (reports.Count == 0)
        {
            Notifier.Info(Loc.Get("Files_NoReports"), Loc.Get("Files_NoReportsText"));
            return;
        }
        var (year, month) = (int.Parse(group.G.Key[..4]), int.Parse(group.G.Key[5..]));
        Navigator.Go(typeof(SaMonthPage));
        if (System.Windows.Application.Current.MainWindow is MainWindow w && w.Pages.GetService(typeof(SaMonthPage)) is SaMonthPage page)
            await page.ViewModel.BuildFromAsync(reports, year, month);
        Load();
    }
}
