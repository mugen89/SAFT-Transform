using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.Views;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Validation;
using Wpf.Ui.Controls;

namespace SaftTransform.App.ViewModels;

/// <summary>One issue in the grid; the message follows the UI language.</summary>
public sealed class IssueRow : ObservableObject
{
    public IssueRow(Issue issue) => Issue = issue;

    public Issue Issue { get; }

    public Severity Severity => Issue.Severity;

    public string Code => Issue.Code;

    public string Location => Issue.Location;

    public string? Value => Issue.Value;

    public string Message => Issue.Message(Loc.Instance.IsBulgarian);

    public string SeverityText => Severity switch
    {
        Severity.Error => Loc.Get("Sev_Error"),
        Severity.Warning => Loc.Get("Sev_Warning"),
        _ => Loc.Get("Sev_Info"),
    };

    public void Relocalize()
    {
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(SeverityText));
    }
}

public sealed partial class ValidateViewModel : ObservableObject
{
    private List<IssueRow> _rows = new();

    public ValidateViewModel()
    {
        AppState.Current.ResultChanged += (_, _) => ShowState();
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            foreach (var r in _rows) r.Relocalize();
            UpdateTexts();
        };
        Themes.Changed += (_, _) => IssuesView.Refresh();
        ShowState();
    }

    [ObservableProperty]
    private ICollectionView _issuesView = new ListCollectionView(new List<IssueRow>());

    [ObservableProperty]
    private string? _filePath;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasResult;

    [ObservableProperty]
    private int _errorCount;

    [ObservableProperty]
    private int _warningCount;

    [ObservableProperty]
    private int _infoCount;

    [ObservableProperty]
    private bool? _xsdValid;

    [ObservableProperty]
    private string? _xsdText;

    [ObservableProperty]
    private string? _reportType;

    [ObservableProperty]
    private string? _reportDetails;

    [ObservableProperty]
    private string? _rowsText;

    [ObservableProperty]
    private string? _statusTitle;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private InfoBarSeverity _statusSeverity;

    [ObservableProperty]
    private bool _canBuild;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private bool _showErrors = true;

    [ObservableProperty]
    private bool _showWarnings = true;

    [ObservableProperty]
    private bool _showInfo;

    [ObservableProperty]
    private int _visibleCount;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnShowErrorsChanged(bool value) => ApplyFilter();

    partial void OnShowWarningsChanged(bool value) => ApplyFilter();

    partial void OnShowInfoChanged(bool value) => ApplyFilter();

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var path = Shell.PickFile(Shell.SourceFilter, Loc.Get("Val_PickTitle"));
        if (path is not null) await CheckAsync(path);
    }

    [RelayCommand]
    private async Task RecheckAsync()
    {
        if (FilePath is not null) await CheckAsync(FilePath);
    }

    public async Task CheckAsync(string path)
    {
        if (IsBusy) return;
        if (!AppState.IsSupportedSource(path))
        {
            Notifier.Warning(Loc.Get("Val_Unsupported"), Path.GetFileName(path));
            return;
        }
        FilePath = path;
        IsBusy = true;
        try
        {
            var (load, build) = await AppState.CheckAsync(path);
            AppState.Current.Publish(path, load, build);
        }
        catch (IOException ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Val_LoadFailed"), Loc.Format("Common_FileLocked", ex.Message));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Val_LoadFailed"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowState()
    {
        var s = AppState.Current;
        var r = s.Result;
        HasResult = r is not null;
        if (r is null) return;

        FilePath = s.SourcePath;
        _rows = r.Issues.Select((issue, i) => (issue, i))
            .OrderBy(x => x.issue.Severity).ThenBy(x => x.i)
            .Select(x => new IssueRow(x.issue)).ToList();
        var view = new ListCollectionView(_rows) { Filter = Filter };
        IssuesView = view;
        ErrorCount = r.Issues.ErrorCount;
        WarningCount = r.Issues.WarningCount;
        InfoCount = r.Issues.InfoCount;
        XsdValid = r.Xml is null ? null : r.XsdValid;
        CanBuild = r.Success;
        ApplyFilter();
        UpdateTexts();
    }

    private void UpdateTexts()
    {
        var s = AppState.Current;
        var r = s.Result;
        if (r is null) return;

        ReportType = ReportText.Type(r.File.ReportType);
        ReportDetails = $"{ReportText.Period(r.File)} · {ReportText.Company(r.File)}";
        XsdText = r.Xml is null ? Loc.Get("Val_XsdNotBuilt")
            : r.XsdValid ? Loc.Get("Val_XsdValid")
            : Loc.Format("Val_XsdInvalid", r.SchemaErrors.Count(e => !e.IsWarning));

        var counts = s.Loaded?.RowCounts.Where(kv => kv.Value > 0)
            .Select(kv => $"{Catalog.Sheets.FirstOrDefault(x => x.Key == kv.Key)?.Name ?? kv.Key}: {kv.Value}").ToList();
        RowsText = counts is { Count: > 0 } ? Loc.Get("Val_RowsRead") + " " + string.Join(" · ", counts) : null;

        if (r.Issues.ErrorCount > 0)
        {
            StatusSeverity = InfoBarSeverity.Error;
            StatusTitle = Loc.Format("Val_StatusErrorsTitle", r.Issues.ErrorCount);
            StatusMessage = Loc.Get("Val_StatusErrorsText");
        }
        else if (!r.XsdValid)
        {
            StatusSeverity = InfoBarSeverity.Error;
            StatusTitle = Loc.Get("Val_StatusXsdTitle");
            StatusMessage = Loc.Get("Val_StatusXsdText");
        }
        else if (r.Issues.WarningCount > 0)
        {
            StatusSeverity = InfoBarSeverity.Warning;
            StatusTitle = Loc.Format("Val_StatusWarningsTitle", r.Issues.WarningCount);
            StatusMessage = Loc.Get("Val_StatusWarningsText");
        }
        else
        {
            StatusSeverity = InfoBarSeverity.Success;
            StatusTitle = Loc.Get("Val_StatusOkTitle");
            StatusMessage = Loc.Get("Val_StatusOkText");
        }
    }

    private bool Filter(object o)
    {
        var r = (IssueRow)o;
        var shown = r.Severity switch
        {
            Severity.Error => ShowErrors,
            Severity.Warning => ShowWarnings,
            _ => ShowInfo,
        };
        if (!shown) return false;
        var q = SearchText?.Trim();
        if (string.IsNullOrEmpty(q)) return true;
        return Contains(r.Code, q) || Contains(r.Location, q) || Contains(r.Issue.MessageBg, q) || Contains(r.Issue.MessageEn, q) || Contains(r.Value, q);
    }

    private static bool Contains(string? text, string q) => text?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;

    private void ApplyFilter()
    {
        IssuesView.Refresh();
        VisibleCount = IssuesView is ListCollectionView l ? l.Count : 0;
    }

    [RelayCommand]
    private async Task ExportIssuesAsync()
    {
        var r = AppState.Current.Result;
        if (r is null || FilePath is null) return;
        var path = Shell.SaveFile(Shell.ExcelFilter, Loc.Format("Val_IssuesFile", Path.GetFileNameWithoutExtension(FilePath)), null, Path.GetDirectoryName(FilePath));
        if (path is null) return;
        try
        {
            ExcelExporter.SaveIssues(r.Issues, path, Path.GetFileName(FilePath));
            Notifier.Success(Loc.Get("Val_IssuesSaved"), Path.GetFileName(path));
            Shell.Open(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    [RelayCommand]
    private void OpenSource() => Shell.Open(FilePath);

    [RelayCommand]
    private static void GoBuild() => Navigator.Go(typeof(BuildSignPage));

    [RelayCommand]
    private static void GoTemplates() => Navigator.Go(typeof(TemplatesPage));
}
