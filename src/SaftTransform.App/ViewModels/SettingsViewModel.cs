using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Building;

namespace SaftTransform.App.ViewModels;

public sealed record Choice(string Value, string Name);

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _s = AppSettings.Current;
    private bool _loading = true;

    public SettingsViewModel()
    {
        Loc.Instance.LanguageChanged += (_, _) => RefreshChoices();
        RefreshChoices();
        OutputFolder = _s.OutputFolder;
        ClientFilesFolder = _s.ClientFilesFolder;
        SoftwareCompanyName = _s.SoftwareCompanyName;
        SoftwareId = _s.SoftwareId;
        SoftwareVersion = _s.SoftwareVersion;
        Attached = _s.AttachedSignature;
        CheckUpdatesAtStartup = _s.CheckUpdatesAtStartup;
        IncludePrereleases = Updater.IncludePrereleases;
        _loading = false;
    }

    public IReadOnlyList<Choice> Languages { get; } = new[] { new Choice("bg", "Български"), new Choice("en", "English") };

    [ObservableProperty]
    private IReadOnlyList<Choice> _themesList = Array.Empty<Choice>();

    [ObservableProperty]
    private Choice? _language;

    [ObservableProperty]
    private Choice? _theme;

    [ObservableProperty]
    private string? _outputFolder;

    [ObservableProperty]
    private string? _clientFilesFolder;

    [ObservableProperty]
    private string? _softwareCompanyName;

    [ObservableProperty]
    private string? _softwareId;

    [ObservableProperty]
    private string? _softwareVersion;

    [ObservableProperty]
    private bool _attached;

    [ObservableProperty]
    private bool _checkUpdatesAtStartup;

    [ObservableProperty]
    private bool _includePrereleases;

    public Updater Updater => Updater.Instance;

    public string DefaultSoftwareCompany => PrepareOptions.DefaultSoftwareCompany;

    public string DefaultSoftwareId => PrepareOptions.DefaultSoftwareId;

    public string DefaultSoftwareVersion => PrepareOptions.DefaultSoftwareVersion;

    public string AppVersion => Updater.CurrentVersion;

    public string Runtime => $".NET {Environment.Version}";

    public string DataFolder => AppSettings.Folder;

    private void RefreshChoices()
    {
        var wasLoading = _loading;
        _loading = true;
        ThemesList = new[]
        {
            new Choice("Light", Loc.Get("Set_ThemeLight")),
            new Choice("Dark", Loc.Get("Set_ThemeDark")),
            new Choice("System", Loc.Get("Set_ThemeSystem")),
        };
        Theme = ThemesList.FirstOrDefault(t => t.Value == _s.Theme) ?? ThemesList[0];
        Language = Languages.First(l => l.Value == Loc.Instance.Code);
        _loading = wasLoading;
    }

    partial void OnLanguageChanged(Choice? value)
    {
        if (_loading || value is null) return;
        _s.Language = value.Value;
        _s.Save();
        Loc.Instance.SetLanguage(value.Value);
    }

    partial void OnThemeChanged(Choice? value)
    {
        if (_loading || value is null) return;
        _s.Theme = value.Value;
        _s.Save();
        if (Application.Current.MainWindow is MainWindow w) Themes.Apply(value.Value, w, w.WindowBackdropType);
    }

    partial void OnOutputFolderChanged(string? value) => Save(() => _s.OutputFolder = value);

    partial void OnClientFilesFolderChanged(string? value) => Save(() => _s.ClientFilesFolder = string.IsNullOrWhiteSpace(value) ? null : value.Trim());

    partial void OnSoftwareCompanyNameChanged(string? value) => Save(() => _s.SoftwareCompanyName = value);

    partial void OnSoftwareIdChanged(string? value) => Save(() => _s.SoftwareId = value);

    partial void OnSoftwareVersionChanged(string? value) => Save(() => _s.SoftwareVersion = value);

    partial void OnAttachedChanged(bool value) => Save(() => _s.AttachedSignature = value);

    partial void OnCheckUpdatesAtStartupChanged(bool value) => Save(() => _s.CheckUpdatesAtStartup = value);

    partial void OnIncludePrereleasesChanged(bool value)
    {
        if (_loading) return;
        Save(() => _s.IncludePrereleases = value);
        _ = Updater.CheckAsync();
    }

    private void Save(Action change)
    {
        if (_loading) return;
        change();
        _s.Save();
    }

    [RelayCommand]
    private void BrowseOutput()
    {
        var f = Shell.PickFolder(Loc.Get("Bld_PickFolder"), OutputFolder);
        if (f is not null) OutputFolder = f;
    }

    [RelayCommand]
    private void ClearOutput() => OutputFolder = null;

    [RelayCommand]
    private void BrowseClientFiles()
    {
        var f = Shell.PickFolder(Loc.Get("Set_ClientFilesPick"), ClientFilesFolder);
        if (f is not null) ClientFilesFolder = f;
    }

    [RelayCommand]
    private void ClearClientFiles() => ClientFilesFolder = null;

    [RelayCommand]
    private Task CheckUpdates() => Updater.CheckAsync();

    [RelayCommand]
    private Task InstallUpdate() => Updater.InstallAsync();

    [RelayCommand]
    private void ReleaseNotes() => Updater.OpenPage(Updater.Release?.PageUrl);

    [RelayCommand]
    private void OpenDataFolder()
    {
        System.IO.Directory.CreateDirectory(DataFolder);
        Shell.Open(DataFolder);
    }
}
