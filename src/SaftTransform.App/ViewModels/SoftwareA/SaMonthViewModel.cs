using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.Views;
using SaftTransform.App.Views.SoftwareA;
using SaftTransform.Core.Building;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;
using Wpf.Ui.Controls;

namespace SaftTransform.App.ViewModels.SoftwareA;

public sealed record MonthItem(int Year, int Month)
{
    public string Display => $"{Month:00}.{Year}";

    public override string ToString() => Display;
}

/// <summary>A kind of finding of the monthly file (<see cref="IssueGroups"/>): its counts and the place it is fixed.</summary>
public sealed partial class IssueGroupItem : ObservableObject
{
    public IssueGroupItem(string group, int errors, int warnings, int parties)
    {
        Group = group;
        Errors = errors;
        Warnings = warnings;
        Parties = parties;
    }

    public string Group { get; }

    public int Errors { get; }

    public int Warnings { get; }

    /// <summary>Parties without an address (the address findings are capped per rule; this is the real number).</summary>
    public int Parties { get; }

    public string Title => Loc.Get("Grp_" + Group);

    /// <summary>Where the kind is fixed, in full (the tooltip) and short (the button).</summary>
    public string FixText => Loc.Get("Grp_" + Group + "_Fix");

    public string FixShort => Loc.Get("Grp_" + Group + "_Short");

    /// <summary>The errors (else the warnings) on the chip; the colour says which.</summary>
    public string Badge => (Errors > 0 ? Errors : Warnings).ToString(System.Globalization.CultureInfo.CurrentCulture);

    public System.Windows.Media.Brush BadgeBrush => Shell.ThemeBrush(Errors > 0 ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush");

    public string Counts
    {
        get
        {
            var parts = new List<string>();
            if (Errors > 0) parts.Add(Loc.Format(Errors == 1 ? "Grp_Error1" : "Grp_Errors", Errors));
            if (Warnings > 0) parts.Add(Loc.Format(Warnings == 1 ? "Grp_Warning1" : "Grp_Warnings", Warnings));
            if (Parties > 0) parts.Add(Loc.Format(Parties == 1 ? "Grp_Party1" : "Grp_Parties", Parties));
            return string.Join(" · ", parts);
        }
    }

    public SymbolRegular Icon => Group switch
    {
        IssueGroups.PartyAddress => SymbolRegular.GlobeLocation24,
        IssueGroups.NraAccount => SymbolRegular.BookNumber24,
        IssueGroups.Header => SymbolRegular.Building24,
        IssueGroups.PartyId => SymbolRegular.PersonTag24,
        IssueGroups.Products => SymbolRegular.BoxMultiple24,
        IssueGroups.Quantities => SymbolRegular.NumberSymbol24,
        _ => SymbolRegular.ReceiptMoney24,
    };

    /// <summary>The findings list shows only this kind.</summary>
    [ObservableProperty]
    private bool _isFiltered;

    public void Relocalize()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(FixText));
        OnPropertyChanged(nameof(FixShort));
        OnPropertyChanged(nameof(Counts));
        OnPropertyChanged(nameof(BadgeBrush));
    }
}

/// <summary>
/// Software A, step 3: build the monthly SAF-T file from the reports and the client's data, review the findings,
/// decide on them (acknowledge, or give the value to use), bring in missing data with the Excel workbooks, and save the XML.
/// </summary>
public sealed partial class SaMonthViewModel : ObservableObject
{
    private Dictionary<string, Resolution> _decisions = new(StringComparer.Ordinal);

    public SaMonthViewModel()
    {
        ClientState.Current.EnsureLoaded(out _);
        SaState.Current.SetChanged += (_, _) => UpdateSet();
        SaState.Current.BuildChanged += (_, _) => ShowBuild();
        ClientState.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClientState.Client)) UpdateSet();
        };
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            UpdateTexts();
            foreach (var g in Groups) g.Relocalize();
        };
        IssueList.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IssueListModel.Selected)) UpdateDecision();
        };
        // The status above the list says that a double click opens the place where a finding is fixed.
        IssueList.Activated += async (_, row) =>
        {
            try
            {
                await OpenFindingAsync(row);
            }
            catch (Exception ex)
            {
                App.Log(ex);
                await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
            }
        };
        Lines.Rebuild = BuildAsync;
        UpdateSet();
        ShowBuild();
    }

    public IssueListModel IssueList { get; } = new();

    /// <summary>The month's invoice lines, to fill in quantities, units and prices (the second tab under the summary).</summary>
    public InvoiceLinesModel Lines { get; } = new();

    public const int TabFindings = 0, TabLines = 1;

    [ObservableProperty]
    private int _selectedTab;

    /// <summary>The summary tiles, the file buttons and the "fix all" strip: on the findings tab (the lines tab needs the room).</summary>
    public bool ShowSummary => HasBuild && SelectedTab == TabFindings;

    public bool ShowGroups => HasGroups && SelectedTab == TabFindings;

    partial void OnSelectedTabChanged(int value)
    {
        OnPropertyChanged(nameof(ShowSummary));
        OnPropertyChanged(nameof(ShowGroups));
    }

    partial void OnHasBuildChanged(bool value) => OnPropertyChanged(nameof(ShowSummary));

    partial void OnHasGroupsChanged(bool value) => OnPropertyChanged(nameof(ShowGroups));

    /// <summary>The kinds of findings with a place to fix them, most errors first.</summary>
    public ObservableCollection<IssueGroupItem> Groups { get; } = new();

    public ObservableCollection<MonthItem> Months { get; } = new();

    public IReadOnlyList<CodeName> VatCodes => Picklists.VatCodes;

    [ObservableProperty] private MonthItem? _selectedMonth;
    [ObservableProperty] private bool _hasClient;
    [ObservableProperty] private bool _ready;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasBuild;
    [ObservableProperty] private bool _hasGroups;
    [ObservableProperty] private string? _clientText;
    [ObservableProperty] private string? _sourceText;
    [ObservableProperty] private string? _setTitle;
    [ObservableProperty] private string? _setText;

    [ObservableProperty] private bool? _xsdValid;
    [ObservableProperty] private string? _xsdText;
    [ObservableProperty] private string? _contentText;
    [ObservableProperty] private string? _contentDetails;
    [ObservableProperty] private string? _statusTitle;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private InfoBarSeverity _statusSeverity;
    [ObservableProperty] private bool _canSave;
    [ObservableProperty] private string? _xmlPath;

    [ObservableProperty] private bool _canDecide;
    [ObservableProperty] private bool _hasDecision;
    [ObservableProperty] private bool _needsValue;
    [ObservableProperty] private string? _decisionTitle;
    [ObservableProperty] private string? _decisionText;
    [ObservableProperty] private string _decisionValue = "";
    [ObservableProperty] private string _decisionNote = "";

    private ClientRecord? Client => ClientState.Current.Client;

    /// <summary>The loaded reports were imported into the current client.</summary>
    private bool SetIsForClient => SaState.Current.Set is not null && Client is not null && SaState.Current.ClientId == Client.Id;

    private void UpdateSet()
    {
        var client = Client;
        HasClient = client is not null;
        ClientText = client?.ToString();
        Ready = SetIsForClient;
        var set = SaState.Current.Set;
        SourceText = Ready ? SaState.Current.SourceLabel : client?.Options.LastFolder;
        var selected = SelectedMonth;
        Months.Clear();
        if (Ready)
        {
            foreach (var (y, m) in SourceWorkflow.Months(set!)) Months.Add(new MonthItem(y, m));
            var withLedger = set!.SalesLedgers.Concat(set.PurchaseLedgers).Where(l => l.Year is not null && l.Month is not null)
                .Select(l => new MonthItem(l.Year!.Value, l.Month!.Value)).OrderByDescending(m => m.Year).ThenByDescending(m => m.Month).FirstOrDefault();
            SelectedMonth = Months.FirstOrDefault(m => m == selected) ?? Months.FirstOrDefault(m => m == withLedger) ?? Months.FirstOrDefault();
        }
        UpdateTexts();
    }

    private void ShowBuild()
    {
        var b = SaState.Current.Build;
        HasBuild = b is not null && SetIsForClient;
        if (!HasBuild)
        {
            IssueList.Clear();
            Lines.Load(null);
            UpdateGroups(null);
            XmlPath = null;
            UpdateTexts();
            return;
        }
        LoadDecisions();
        IssueList.Set(b!.Build.Issues);
        Lines.Load(b);
        UpdateGroups(b);
        XsdValid = b.Build.Xml is null ? null : b.Build.XsdValid;
        CanSave = b.Build.Xml is not null;
        UpdateTexts();
        UpdateDecision();
    }

    private void UpdateGroups(MonthBuildResult? b)
    {
        var filter = IssueList.GroupFilter;
        foreach (var g in Groups) g.PropertyChanged -= OnGroupChanged;
        Groups.Clear();
        if (b is not null)
            foreach (var (group, issues) in IssueGroups.Split(b.Build.Issues))
            {
                var item = new IssueGroupItem(group, issues.Count(i => i.Severity == Severity.Error), issues.Count(i => i.Severity == Severity.Warning),
                    group == IssueGroups.PartyAddress ? b.Assembled.MissingAddress.Count : 0);
                // Information only: nothing to fix.
                if (item.Errors + item.Warnings == 0) continue;
                item.IsFiltered = group == filter;
                item.PropertyChanged += OnGroupChanged;
                Groups.Add(item);
            }
        if (filter is not null && Groups.All(g => g.Group != filter)) IssueList.GroupFilter = null;
        HasGroups = Groups.Count > 0;
    }

    private void OnGroupChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IssueGroupItem.IsFiltered) || sender is not IssueGroupItem item) return;
        if (item.IsFiltered)
        {
            foreach (var other in Groups.Where(g => g != item)) other.IsFiltered = false;
            IssueList.GroupFilter = item.Group;
        }
        else if (IssueList.GroupFilter == item.Group) IssueList.GroupFilter = null;
    }

    /// <summary>Opens the place where a kind of finding is fixed (all of them at once).</summary>
    [RelayCommand]
    private Task FixGroupAsync(IssueGroupItem? item)
    {
        if (item is null) return Task.CompletedTask;
        switch (item.Group)
        {
            case IssueGroups.PartyAddress:
                return OpenAsync(new FixTarget(FixPlace.PartyAddress) { All = true, Field = "City" }, null);
            case IssueGroups.NraAccount:
                return OpenAsync(new FixTarget(FixPlace.Account) { All = true, Field = "NraAccount" }, null);
            case IssueGroups.PartyId:
                return OpenAsync(new FixTarget(FixPlace.Party) { All = true, Field = "SaftId" }, null);
            case IssueGroups.Products:
                return OpenAsync(new FixTarget(FixPlace.Product) { All = true, Field = "ProductCode" }, null);
            case IssueGroups.Header:
                return OpenAsync(new FixTarget(FixPlace.Client), null);
            case IssueGroups.Quantities:
                return OpenAsync(new FixTarget(FixPlace.InvoiceLine) { All = true, Field = "Quantity" }, null);
            default:
                // Tax codes: decided per document in the panel next to the list.
                SelectedTab = TabFindings;
                item.IsFiltered = true;
                IssueList.Selected = IssueList.View.Cast<IssueRow>().FirstOrDefault();
                return Task.CompletedTask;
        }
    }

    /// <summary>Opens the form where a finding is fixed, at its record and field (a double click or Enter on the finding).</summary>
    private Task OpenFindingAsync(IssueRow row)
    {
        var b = SaState.Current.Build;
        if (b is null || !SetIsForClient) return Task.CompletedTask;
        return OpenAsync(FixTargets.Of(row.Issue, b), row);
    }

    private async Task OpenAsync(FixTarget target, IssueRow? row)
    {
        var w = System.Windows.Application.Current.MainWindow as MainWindow;
        T? Page<T>() where T : class => w?.Pages.GetService(typeof(T)) as T;
        switch (target.Place)
        {
            case FixPlace.PartyAddress:
                // The register's list to fill in; a party that is not in it (it has an address) is in the mapping.
                if (Page<CounterpartiesPage>() is { } register && register.ShowParties(target.PartyIds, target.PartyName, target.Field, target.All))
                    Navigator.Go(typeof(CounterpartiesPage));
                else OpenParty(Page<SaMappingsPage>(), target);
                return;
            case FixPlace.Party:
                OpenParty(Page<SaMappingsPage>(), target);
                return;
            case FixPlace.Account:
                if (Page<SaMappingsPage>() is { } accounts)
                {
                    if (accounts.ViewModel.RevealAccount(target.Account, target.All) is { } account) accounts.ShowAccount(account, target.Field);
                    else if (target.Account is not null) Notifier.Info(Loc.Get("SaMonth_NotInChart"), Loc.Format("SaMonth_NotInChartText", target.Account));
                }
                Navigator.Go(typeof(SaMappingsPage));
                return;
            case FixPlace.Product:
                if (Page<SaMappingsPage>() is { } products && products.ViewModel.RevealProduct(target.ProductCode, target.Account, target.All) is { } product)
                    products.ShowProduct(product, target.All ? SaMappingsViewModel.FirstMissing(product) : target.Field);
                Navigator.Go(typeof(SaMappingsPage));
                return;
            case FixPlace.InvoiceLine:
                SelectedTab = TabLines;
                if (Lines.Reveal(target.Line, target.All) is { } line && Page<SaMonthPage>() is { } month) month.ShowLine(line, target.Field ?? "Quantity");
                return;
            case FixPlace.Client:
                if (Page<ClientsPage>() is { } clients) clients.ShowField(target.Field);
                Navigator.Go(typeof(ClientsPage));
                return;
            case FixPlace.Decision when CanDecide:
                if (Page<SaMonthPage>() is { } decide) decide.ShowDecision(NeedsValue);
                return;
            case FixPlace.Report when target.File is not null:
                var file = Path.GetFileName(target.File);
                var text = target.Row is { } r ? Loc.Format("SaMonth_InReportRow", file, r) : Loc.Format("SaMonth_InReport", file);
                if (await SaMappingsViewModel.ConfirmAsync(Loc.Get("SaMonth_InReportTitle"), text, Loc.Get("SaMonth_OpenReport"))) Shell.Open(target.File);
                return;
            default:
                if (row is not null) Notifier.Info(Loc.Get("SaMonth_NoForm"), row.Message);
                return;
        }
    }

    private static void OpenParty(SaMappingsPage? page, FixTarget target)
    {
        if (page?.ViewModel.RevealParty(target.PartyIds, target.PartyName, target.All) is { } party) page.ShowParty(party, target.Field);
        Navigator.Go(typeof(SaMappingsPage));
    }

    private void LoadDecisions()
    {
        _decisions = Client is { } c && ClientState.Current.TryOpen(out _)
            ? ClientState.Current.Db.Resolutions(c.Id).ToDictionary(r => r.IssueKey, StringComparer.Ordinal)
            : new Dictionary<string, Resolution>(StringComparer.Ordinal);
    }

    private void UpdateTexts()
    {
        if (!HasClient)
        {
            SetTitle = Loc.Get("SaMonth_NoClient");
            SetText = Loc.Get("SaMonth_NoClientText");
        }
        else if (!Ready)
        {
            SetTitle = Loc.Get("SaMonth_NoReports");
            SetText = Client?.Options.LastFolder is { } f && Directory.Exists(f) ? Loc.Format("SaMonth_NoReportsLast", f) : Loc.Get("SaMonth_NoReportsText");
        }
        else SetTitle = SetText = null;

        var b = SaState.Current.Build;
        if (!HasBuild || b is null) return;
        var a = b.Assembled;
        ContentText = Loc.Format("SaMonth_Content", a.Transactions, a.Lines);
        ContentDetails = Loc.Format("SaMonth_ContentDetails", a.SalesInvoices, a.PurchaseInvoices, a.Payments, a.Customers, a.Suppliers, a.Products, a.Accounts);
        var r = b.Build;
        XsdText = r.Xml is null ? Loc.Get("Val_XsdNotBuilt") : r.XsdValid ? Loc.Get("Val_XsdValid") : Loc.Format("Val_XsdInvalid", r.SchemaErrors.Count(e => !e.IsWarning));
        if (r.Issues.ErrorCount > 0)
        {
            StatusSeverity = InfoBarSeverity.Error;
            StatusTitle = Loc.Format("Val_StatusErrorsTitle", r.Issues.ErrorCount);
            StatusMessage = Loc.Get("SaMonth_ErrorsText");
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
            StatusMessage = Loc.Get("SaMonth_WarningsText");
        }
        else
        {
            StatusSeverity = InfoBarSeverity.Success;
            StatusTitle = Loc.Get("Val_StatusOkTitle");
            StatusMessage = Loc.Get("SaMonth_OkText");
        }
    }

    // ------------------------------------------------------------------ reports and build

    /// <summary>
    /// Reads the client's reports from disk again (the files loaded for this client, else the client's last folder)
    /// and stores what is new in them, so a fresh export is picked up; then builds the selected month.
    /// </summary>
    [RelayCommand]
    private async Task PrepareAsync()
    {
        var client = Client;
        if (client is null || IsBusy) return;
        var state = SaState.Current;
        IReadOnlyList<string>? files = null;
        if (SetIsForClient) files = state.Files.Where(File.Exists).ToList();
        if ((files is null || files.Count == 0) && client.Options.LastFolder is { } folder && Directory.Exists(folder)) files = SaState.FilesIn(folder);
        if (files is null || files.Count == 0)
        {
            Navigator.Go(typeof(SaImportPage));
            return;
        }
        if (await LoadAsync(client, files, rememberFolder: true) && SelectedMonth is not null) await BuildAsync();
    }

    /// <summary>
    /// Builds a month from the reports kept in the client's folder (the Files page, after a corrected export was swapped
    /// in): they are read and stored like a new export, and the month is built from them. The client's export folder
    /// stays the one it was.
    /// </summary>
    public async Task BuildFromAsync(IReadOnlyList<string> reports, int year, int month)
    {
        if (Client is not { } client || IsBusy) return;
        if (!await LoadAsync(client, reports, rememberFolder: false)) return;
        if (Months.FirstOrDefault(m => m.Year == year && m.Month == month) is not { } item)
        {
            Notifier.Warning(Loc.Get("Files_NoMonth"), Loc.Format("Files_NoMonthText", $"{month:00}.{year}"));
            return;
        }
        SelectedMonth = item;
        await BuildAsync();
    }

    /// <summary>Reads the reports and stores what is new in them for the client; false when they are not the client's or cannot be read.</summary>
    private async Task<bool> LoadAsync(ClientRecord client, IReadOnlyList<string> files, bool rememberFolder)
    {
        IsBusy = true;
        try
        {
            var set = await SaState.LoadAsync(files);
            if (set.CompanyEik is { } eik && eik.Trim() != client.Eik)
            {
                await Shell.ShowErrorAsync(Loc.Get("SaMonth_OtherClient"), Loc.Format("SaMonth_OtherClientText", eik, client));
                return false;
            }
            // Without a chart there is no EIK: the company name the reports print must be the client's.
            if (string.IsNullOrWhiteSpace(set.CompanyEik) && !SourceWorkflow.NamesMatch(set, client) &&
                !await SaMappingsViewModel.ConfirmAsync(Loc.Get("SaImp_OtherNameTitle"),
                    Loc.Format("SaImp_OtherNameConfirm", string.Join(", ", set.CompanyNames), client), Loc.Get("SaImp_SameCompany")))
                return false;
            var db = ClientState.Current.Db;
            var loaded = set;
            await Task.Run(() => SourceWorkflow.Import(db, client, loaded, ReferenceData.Current, rememberFolder: rememberFolder));
            SaState.Current.PublishSet(loaded, files, client.Id);
            ClientState.Current.Reload(client.Id);
            ClientState.Current.NotifyDataChanged();
            return true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("SaImp_LoadFailed"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task BuildAsync()
    {
        var client = Client;
        var set = SaState.Current.Set;
        if (client is null || set is null || SelectedMonth is not { } month || IsBusy || !SetIsForClient) return;
        // Lines edited and not saved yet go into this build.
        if (Lines.HasChanges && !await Lines.SaveChangesAsync(rebuild: false)) return;
        // So do the mapping's (the products added, say), if the user wants them.
        if (!await SaveMappingFirstAsync()) return;
        IsBusy = true;
        try
        {
            var db = ClientState.Current.Db;
            var options = new BuildOptions { AllowErrors = true, Prepare = AppSettings.Current.CreatePrepareOptions() };
            var built = await Task.Run(() => SourceWorkflow.BuildMonth(db, client.Id, set, month.Year, month.Month, options, ReferenceData.Current));
            XmlPath = null;
            SaState.Current.PublishBuild(built);
            // The reports the month was built from, in the client's folder for the month.
            await ClientArchive.KeepBuildAsync(client, built);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("SaMonth_BuildFailed"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Changes in the mapping that are not saved (products added, say) would not be in the build: they are saved first, or
    /// left out, as the user chooses. False: the build is cancelled.
    /// </summary>
    private static async Task<bool> SaveMappingFirstAsync()
    {
        var w = System.Windows.Application.Current.MainWindow as MainWindow;
        if (w?.Pages.GetService(typeof(SaMappingsPage)) is not SaMappingsPage { ViewModel.HasChanges: true } page) return true;
        var box = new MessageBox
        {
            Title = Loc.Get("SaMonth_MappingUnsaved"),
            Content = new System.Windows.Controls.TextBlock { Text = Loc.Get("SaMonth_MappingUnsavedText"), TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 520 },
            PrimaryButtonText = Loc.Get("SaMonth_SaveAndBuild"),
            SecondaryButtonText = Loc.Get("SaMonth_BuildWithout"),
            CloseButtonText = Loc.Get("Common_Cancel"),
        };
        var answer = await box.ShowDialogAsync();
        if (answer == MessageBoxResult.Secondary) return true;
        if (answer != MessageBoxResult.Primary) return false;
        await page.ViewModel.SaveCommand.ExecuteAsync(null);
        return !page.ViewModel.HasChanges;
    }

    private string OutputFolder()
    {
        var client = Client;
        if (!string.IsNullOrWhiteSpace(client?.Options.OutputFolder)) return client.Options.OutputFolder!;
        if (!string.IsNullOrWhiteSpace(AppSettings.Current.OutputFolder)) return AppSettings.Current.OutputFolder!;
        var first = SaState.Current.Files.FirstOrDefault();
        return first is not null ? Path.GetDirectoryName(first)! : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    [RelayCommand]
    private async Task SaveXmlAsync()
    {
        var b = SaState.Current.Build;
        if (b?.Build.Xml is null) return;
        if (b.Build.Issues.ErrorCount > 0 &&
            !await SaMappingsViewModel.ConfirmAsync(Loc.Get("SaMonth_SaveWithErrors"), Loc.Format("SaMonth_SaveWithErrorsText", b.Build.Issues.ErrorCount), Loc.Get("SaMonth_SaveAnyway")))
            return;
        try
        {
            var path = ReportBuilder.Save(b.Build, OutputFolder());
            XmlPath = path;
            AppState.Current.XmlPath = path;
            Notifier.Success(Loc.Get("SaMonth_Saved"), path);
            if (Client is { } client && SaState.Current.ClientId == client.Id) await ClientArchive.KeepXmlAsync(client, b, path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    [RelayCommand]
    private void ShowXml() => Shell.ShowInFolder(XmlPath);

    [RelayCommand]
    private void Sign()
    {
        if (XmlPath is null) return;
        Navigator.Go(typeof(BuildSignPage));
        if (System.Windows.Application.Current.MainWindow is MainWindow w && w.Pages.GetService(typeof(BuildSignPage)) is BuildSignPage page)
            page.ViewModel.FileToSign = XmlPath;
    }

    [RelayCommand]
    private async Task ExportExcelAsync()
    {
        var b = SaState.Current.Build;
        if (b is null || Client is not { } client) return;
        var name = $"{client.Eik}_{b.Assembled.Month:00}_{b.Assembled.Year}.xlsx";
        var path = Shell.SaveFile(Shell.ExcelFilter, name, Loc.Get("SaMonth_ExportExcel"), OutputFolder());
        if (path is null) return;
        try
        {
            ExcelExporter.Save(b.Assembled.File, path);
            Notifier.Success(Loc.Get("SaMonth_Exported"), Path.GetFileName(path));
            Shell.Open(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportIssuesAsync()
    {
        var b = SaState.Current.Build;
        if (b is null || Client is not { } client) return;
        var path = Shell.SaveFile(Shell.ExcelFilter, $"{client.Eik}_{b.Assembled.Month:00}_{b.Assembled.Year}_issues.xlsx", null, OutputFolder());
        if (path is null) return;
        try
        {
            ExcelExporter.SaveIssues(b.Build.Issues, path, $"{client} — {b.Assembled.Month:00}.{b.Assembled.Year}");
            Shell.Open(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    /// <summary>
    /// Writes the issue log for analysis (Markdown): the findings by kind and by code, the parties without an address, the
    /// invoice lines and products, the decisions and every finding. Names and numbers are hidden unless the box is cleared.
    /// The file's path goes to the clipboard, ready to be pasted where the log is shared.
    /// </summary>
    [RelayCommand]
    private async Task ExportLogAsync()
    {
        var b = SaState.Current.Build;
        if (b is null || Client is not { } client) return;
        var mask = new System.Windows.Controls.CheckBox { Content = Loc.Get("SaMonth_LogMask"), IsChecked = true, Margin = new System.Windows.Thickness(0, 14, 0, 0) };
        var box = new MessageBox
        {
            Title = Loc.Get("SaMonth_LogTitle"),
            Content = new System.Windows.Controls.StackPanel
            {
                MaxWidth = 540,
                Children =
                {
                    new System.Windows.Controls.TextBlock { Text = Loc.Get("SaMonth_LogText"), TextWrapping = System.Windows.TextWrapping.Wrap },
                    mask,
                    new System.Windows.Controls.TextBlock
                    {
                        Text = Loc.Get("SaMonth_LogMaskNote"), TextWrapping = System.Windows.TextWrapping.Wrap, Opacity = 0.75, Margin = new System.Windows.Thickness(28, 4, 0, 0),
                    },
                },
            },
            PrimaryButtonText = Loc.Get("SaMonth_LogSave"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            IsSecondaryButtonEnabled = false,
        };
        if (await box.ShowDialogAsync() != MessageBoxResult.Primary) return;
        var hide = mask.IsChecked == true;
        var now = DateTime.Now;
        var path = Shell.SaveFile(Shell.MarkdownFilter, IssueLog.FileName(b, hide, now), null, OutputFolder());
        if (path is null) return;
        try
        {
            var options = new IssueLogOptions
            {
                Mask = hide, Bulgarian = Loc.Instance.IsBulgarian, Created = now, Registry = ClientState.Current.Db.RegistryMatches(client.Id, allowWeak: true),
            };
            await File.WriteAllTextAsync(path, IssueLog.Write(b, options), new System.Text.UTF8Encoding(false));
            try { System.Windows.Clipboard.SetText(path); }
            catch (Exception ex) { App.Log(ex); }
            Notifier.Success(Loc.Get("SaMonth_LogSaved"), Loc.Format("SaMonth_LogSavedText", Path.GetFileName(path)));
            Shell.ShowInFolder(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    /// <summary>Writes the four mini workbooks (accounts, parties, products, the month's invoice lines) to a folder.</summary>
    [RelayCommand]
    private async Task ExportWorkbooksAsync()
    {
        var b = SaState.Current.Build;
        if (b is null || Client is not { } client) return;
        var folder = Shell.PickFolder(Loc.Get("SaMonth_WorkbooksFolder"), client.Options.LastFolder);
        if (folder is null) return;
        try
        {
            var db = ClientState.Current.Db;
            var paths = await Task.Run(() => SourceWorkflow.ExportWorkbooks(db, client.Id, b, folder, ReferenceData.Current));
            Notifier.Success(Loc.Get("SaMonth_WorkbooksSaved"), string.Join(", ", paths.Select(Path.GetFileName)));
            await ClientArchive.KeepWorkbooksAsync(client, paths);
            Shell.ShowInFolder(paths.LastOrDefault());
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    [RelayCommand]
    private async Task ImportWorkbooksAsync()
    {
        if (Client is not { } client) return;
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Shell.ExcelFilter,
            Multiselect = true,
            Title = Loc.Get("SaMap_Import"),
            InitialDirectory = client.Options.LastFolder is { } f && Directory.Exists(f) ? f : null,
        };
        if (d.ShowDialog(System.Windows.Application.Current.MainWindow) != true) return;
        var report = await SaMappingsViewModel.ImportWorkbooksAsync(client, d.FileNames);
        if (report is not null) await SaMappingsViewModel.ShowReportAsync(Loc.Get("SaMap_ImportResult"), report);
        await BuildAsync();
    }

    // ------------------------------------------------------------------ decisions

    private void UpdateDecision()
    {
        var issue = IssueList.Selected?.Issue;
        var key = issue?.Key;
        var decision = key is null ? null : _decisions.GetValueOrDefault(key);
        HasDecision = decision is not null;
        CanDecide = key is not null && (issue!.Severity != Severity.Info || HasDecision);
        NeedsValue = key?.StartsWith("SA-B-TAX|", StringComparison.Ordinal) == true;
        DecisionTitle = issue is null ? null : string.IsNullOrWhiteSpace(issue.Location) ? issue.Code : $"{issue.Code} · {issue.Location}";
        DecisionText = decision is null ? null
            : decision.Action == Resolutions.Value ? Loc.Format("SaMonth_DecisionValue", decision.Value, decision.CreatedUtc.ToLocalTime())
            : Loc.Format("SaMonth_DecisionIgnore", decision.CreatedUtc.ToLocalTime());
        DecisionValue = decision?.Value ?? "";
        DecisionNote = decision?.Note ?? "";
    }

    private async Task DecideAsync(string action)
    {
        var key = IssueList.Selected?.Issue.Key;
        if (Client is not { } client || key is null) return;
        if (action == Resolutions.Value && DecisionValue.Trim().Length == 0)
        {
            Notifier.Warning(Loc.Get("SaMonth_NeedValue"), Loc.Get("SaMonth_NeedValueText"));
            return;
        }
        ClientState.Current.Db.SaveResolution(client.Id, new Resolution
        {
            IssueKey = key,
            Action = action,
            Value = action == Resolutions.Value ? DecisionValue.Trim() : "",
            Note = DecisionNote.Trim(),
        });
        ClientState.Current.NotifyDataChanged();
        await BuildAsync();
    }

    [RelayCommand]
    private Task AcknowledgeAsync() => DecideAsync(Resolutions.Ignore);

    [RelayCommand]
    private Task UseValueAsync() => DecideAsync(Resolutions.Value);

    [RelayCommand]
    private async Task RemoveDecisionAsync()
    {
        var key = IssueList.Selected?.Issue.Key;
        if (Client is not { } client || key is null) return;
        ClientState.Current.Db.DeleteResolution(client.Id, key);
        ClientState.Current.NotifyDataChanged();
        await BuildAsync();
    }

    [RelayCommand]
    private static void GoImport() => Navigator.Go(typeof(SaImportPage));

    [RelayCommand]
    private static void GoMappings() => Navigator.Go(typeof(SaMappingsPage));

    [RelayCommand]
    private static void GoClients() => Navigator.Go(typeof(ClientsPage));
}
