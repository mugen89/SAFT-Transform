using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.Views.SoftwareA;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using Wpf.Ui.Controls;

namespace SaftTransform.App.ViewModels.SoftwareA;

/// <summary>One report file in the list.</summary>
public sealed class SourceFileRow
{
    public SourceFileRow(SourceFileInfo f) => File = f;

    public SourceFileInfo File { get; }

    public string Name => File.FileName;

    public string Kind => Loc.Get("SaKind_" + File.Kind);

    public string Period => File.Period ?? "";

    public int Records => File.Records;

    public int Errors => File.Errors;

    public int Warnings => File.Warnings;
}

/// <summary>
/// Software A, step 1: read the exported reports (folder or files), check each report and the reports against each
/// other, and store what they say about the client (accounts, parties, IBANs) in the client database.
/// </summary>
public sealed partial class SaImportViewModel : ObservableObject
{
    public SaImportViewModel()
    {
        ClientState.Current.EnsureLoaded(out _);
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            var rows = Files.ToList();
            Files.Clear();
            foreach (var r in rows) Files.Add(new SourceFileRow(r.File));
            UpdateTexts();
        };
        ClientState.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClientState.Client)) UpdateTexts();
        };
        ShowSet();
    }

    public IssueListModel IssueList { get; } = new();

    public ObservableCollection<SourceFileRow> Files { get; } = new();

    [ObservableProperty] private string? _sourceLabel;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasSet;
    [ObservableProperty] private bool _canImport;
    [ObservableProperty] private string? _matchTitle;
    [ObservableProperty] private string? _matchText;
    [ObservableProperty] private InfoBarSeverity _matchSeverity = InfoBarSeverity.Informational;
    [ObservableProperty] private string? _learnedText;
    [ObservableProperty] private string? _periodText;

    [RelayCommand]
    private async Task BrowseFolderAsync()
    {
        var folder = Shell.PickFolder(Loc.Get("SaImp_PickFolder"), ClientState.Current.Client?.Options.LastFolder);
        if (folder is not null) await LoadAsync(SaState.FilesIn(folder));
    }

    [RelayCommand]
    private async Task BrowseFilesAsync()
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Excel (*.xls;*.xlsx)|*.xls;*.xlsx;*.xlsm",
            Multiselect = true,
            Title = Loc.Get("SaImp_PickFiles"),
            InitialDirectory = ClientState.Current.Client?.Options.LastFolder is { } f && Directory.Exists(f) ? f : null,
        };
        if (d.ShowDialog(System.Windows.Application.Current.MainWindow) == true) await LoadAsync(d.FileNames);
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        if (SaState.Current.Files.Count > 0) await LoadAsync(SaState.Current.Files);
    }

    /// <summary>Reads and checks the reports (nothing is stored yet).</summary>
    public async Task LoadAsync(IReadOnlyList<string> files)
    {
        if (IsBusy) return;
        if (files.Count == 0)
        {
            Notifier.Warning(Loc.Get("SaImp_NoFiles"), Loc.Get("SaImp_NoFilesText"));
            return;
        }
        IsBusy = true;
        try
        {
            var set = await SaState.LoadAsync(files);
            SaState.Current.PublishSet(set, files, null);
            LearnedText = null;
            ShowSet();
        }
        catch (IOException ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("SaImp_LoadFailed"), Loc.Format("Common_FileLocked", ex.Message));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("SaImp_LoadFailed"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// The client the reports belong to: the one with the EIK of the chart of accounts; without a chart, the client whose
    /// name the reports print (the selected one first). <c>NameDiffers</c>: no client has that name — the selected client is
    /// taken only when the user says the reports are its.
    /// </summary>
    private (ClientRecord? Existing, string? Eik, string? Name, bool NameDiffers) Target()
    {
        var set = SaState.Current.Set;
        if (set is null) return (null, null, null, false);
        var state = ClientState.Current;
        var eik = set.CompanyEik?.Trim();
        if (string.IsNullOrEmpty(eik))
        {
            var current = state.Client;
            if (current is null || SourceWorkflow.NamesMatch(set, current)) return (current, current?.Eik, current?.Name, false);
            if (set.CompanyNames.Any() && state.Clients.FirstOrDefault(c => SourceWorkflow.NamesMatch(set, c)) is { } named)
                return (named, named.Eik, named.Name, false);
            return (current, current.Eik, current.Name, true);
        }
        return (state.Clients.FirstOrDefault(c => c.Eik == eik), eik, set.CompanyNames.FirstOrDefault() ?? eik, false);
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var set = SaState.Current.Set;
        if (set is null || IsBusy) return;
        if (!ClientState.Current.TryOpen(out var error))
        {
            await Shell.ShowErrorAsync(Loc.Get("Cli_DbError"), error ?? "");
            return;
        }
        var (existing, eik, name, nameDiffers) = Target();
        if (string.IsNullOrEmpty(eik))
        {
            Notifier.Warning(Loc.Get("SaImp_NoEik"), Loc.Get("SaImp_NoEikText"));
            return;
        }
        // Reports without a chart that name another company: the user says whether they are the selected client's.
        if (nameDiffers && !await SaMappingsViewModel.ConfirmAsync(Loc.Get("SaImp_OtherNameTitle"),
                Loc.Format("SaImp_OtherNameConfirm", string.Join(", ", set.CompanyNames), existing), Loc.Get("SaImp_SameCompany")))
            return;
        // The import selects the reports' client: what is not saved for the one selected now is saved or dropped first.
        if ((existing is null || existing.Id != ClientState.Current.Client?.Id) && !await ClientSwitch.ReadyToLeaveAsync(existing?.Name ?? name))
            return;
        IsBusy = true;
        try
        {
            var db = ClientState.Current.Db;
            var result = await Task.Run(() =>
            {
                var (client, created) = SourceWorkflow.FindOrCreateClient(db, set, eik);
                return SourceWorkflow.Import(db, client, set, ReferenceData.Current, created);
            });
            ClientState.Current.Reload(result.Client.Id);
            SaState.Current.MarkImported(result.Client.Id);
            ClientState.Current.NotifyDataChanged();
            var l = result.Learned;
            LearnedText = Loc.Format("SaImp_Learned", l.NewAccounts, l.NewParties, l.UpdatedParties, l.NewKeys) +
                          (result.IbansAdded.Count > 0 ? " " + Loc.Format("SaImp_IbansAdded", result.IbansAdded.Count) : "");
            Notifier.Success(result.ClientCreated ? Loc.Get("SaImp_ClientCreated") : Loc.Get("SaImp_Imported"), result.Client.ToString());
            UpdateTexts();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowSet()
    {
        var s = SaState.Current;
        HasSet = s.Set is not null;
        SourceLabel = s.SourceLabel;
        Files.Clear();
        if (s.Set is null)
        {
            IssueList.Clear();
            UpdateTexts();
            return;
        }
        foreach (var f in s.Set.Files) Files.Add(new SourceFileRow(f));
        IssueList.Set(s.Set.Issues);
        UpdateTexts();
    }

    private void UpdateTexts()
    {
        var s = SaState.Current;
        if (s.Set is null)
        {
            CanImport = false;
            MatchTitle = MatchText = PeriodText = null;
            return;
        }
        var months = SourceWorkflow.Months(s.Set);
        PeriodText = months.Count == 0 ? null : Loc.Format("SaImp_Months", string.Join(", ", months.OrderBy(m => m).Select(m => $"{m.Month:00}.{m.Year}")));
        var (existing, eik, name, nameDiffers) = Target();
        CanImport = !string.IsNullOrEmpty(eik);
        if (string.IsNullOrEmpty(eik))
        {
            MatchSeverity = InfoBarSeverity.Warning;
            MatchTitle = Loc.Get("SaImp_NoEik");
            MatchText = Loc.Get("SaImp_NoEikText");
        }
        else if (nameDiffers)
        {
            MatchSeverity = InfoBarSeverity.Warning;
            MatchTitle = Loc.Format("SaImp_OtherName", string.Join(", ", s.Set.CompanyNames), existing);
            MatchText = Loc.Get("SaImp_OtherNameText");
        }
        else if (s.ClientId is { } id && existing?.Id == id)
        {
            MatchSeverity = InfoBarSeverity.Success;
            MatchTitle = Loc.Format("SaImp_ImportedInto", existing);
            MatchText = LearnedText ?? Loc.Get("SaImp_ImportedText");
        }
        else if (existing is not null)
        {
            MatchSeverity = InfoBarSeverity.Informational;
            MatchTitle = Loc.Format("SaImp_Match", existing);
            MatchText = Loc.Get("SaImp_MatchText");
        }
        else
        {
            MatchSeverity = InfoBarSeverity.Informational;
            MatchTitle = Loc.Format("SaImp_New", name, eik);
            MatchText = Loc.Get("SaImp_NewText");
        }
    }

    [RelayCommand]
    private async Task ExportIssuesAsync()
    {
        var s = SaState.Current;
        if (s.Set is null) return;
        var path = Shell.SaveFile(Shell.ExcelFilter, Loc.Get("SaImp_IssuesFile"), null, s.Files.Count > 0 ? Path.GetDirectoryName(s.Files[0]) : null);
        if (path is null) return;
        try
        {
            ExcelExporter.SaveIssues(s.Set.Issues, path, s.SourceLabel);
            Shell.Open(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    [RelayCommand]
    private static void GoMappings() => Navigator.Go(typeof(SaMappingsPage));

    [RelayCommand]
    private static void GoMonth() => Navigator.Go(typeof(SaMonthPage));
}
