using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace SaftTransform.App.Infrastructure;

/// <summary>Navigation between pages (the main window attaches its NavigationView).</summary>
public static class Navigator
{
    private static NavigationView? _view;

    public static void Attach(NavigationView view) => _view = view;

    public static void Go(Type pageType) => _view?.Navigate(pageType);
}

/// <summary>Short notifications at the bottom of the window.</summary>
public static class Notifier
{
    private static readonly SnackbarService Service = new();

    public static void Attach(SnackbarPresenter presenter) => Service.SetSnackbarPresenter(presenter);

    public static void Success(string title, string message) =>
        Show(title, message, ControlAppearance.Success, SymbolRegular.CheckmarkCircle24, 5);

    public static void Info(string title, string message) =>
        Show(title, message, ControlAppearance.Info, SymbolRegular.Info24, 5);

    public static void Warning(string title, string message) =>
        Show(title, message, ControlAppearance.Caution, SymbolRegular.Warning24, 7);

    public static void Error(string title, string message) =>
        Show(title, message, ControlAppearance.Danger, SymbolRegular.ErrorCircle24, 10);

    private static void Show(string title, string message, ControlAppearance appearance, SymbolRegular icon, int seconds)
    {
        if (Service.GetSnackbarPresenter() is null) return;
        Service.Show(title, message, appearance, new SymbolIcon(icon) { Filled = true }, TimeSpan.FromSeconds(seconds));
    }
}

/// <summary>File dialogs, Explorer and message boxes.</summary>
public static class Shell
{
    public const string SourceFilter = "SAF-T (*.xlsx;*.xlsm;*.xml)|*.xlsx;*.xlsm;*.xml|Excel (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|XML (*.xml)|*.xml";
    public const string ExcelFilter = "Excel (*.xlsx)|*.xlsx";
    public const string XmlFilter = "XML (*.xml)|*.xml";
    public const string MarkdownFilter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt";
    public const string SignatureFilter = "CAdES (*.p7s;*.p7m)|*.p7s;*.p7m";
    public const string PfxFilter = "PKCS#12 (*.pfx;*.p12)|*.pfx;*.p12";

    public static string? PickFile(string filter, string? title = null, string? folder = null)
    {
        var d = new OpenFileDialog { Filter = filter, Title = title ?? "", InitialDirectory = InitialFolder(folder), CheckFileExists = true };
        if (d.ShowDialog(Application.Current.MainWindow) != true) return null;
        Remember(d.FileName);
        return d.FileName;
    }

    public static string? SaveFile(string filter, string fileName, string? title = null, string? folder = null)
    {
        var d = new SaveFileDialog { Filter = filter, FileName = fileName, Title = title ?? "", InitialDirectory = InitialFolder(folder), OverwritePrompt = true, AddExtension = true };
        if (d.ShowDialog(Application.Current.MainWindow) != true) return null;
        Remember(d.FileName);
        return d.FileName;
    }

    public static string? PickFolder(string? title = null, string? folder = null)
    {
        var d = new OpenFolderDialog { Title = title ?? "", InitialDirectory = InitialFolder(folder) };
        return d.ShowDialog(Application.Current.MainWindow) == true ? d.FolderName : null;
    }

    public static void Open(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !(File.Exists(path) || Directory.Exists(path))) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Notifier.Error(Loc.Get("Common_Error"), ex.Message); }
    }

    /// <summary>Opens a web page (https only) in the default browser.</summary>
    public static void OpenLink(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Notifier.Error(Loc.Get("Common_Error"), ex.Message); }
    }

    public static void ShowInFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
        }
        catch (Exception ex) { Notifier.Error(Loc.Get("Common_Error"), ex.Message); }
    }

    public static async Task ShowErrorAsync(string title, string message)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 },
            CloseButtonText = Loc.Get("Common_Close"),
            IsPrimaryButtonEnabled = false,
            IsSecondaryButtonEnabled = false,
        };
        await box.ShowDialogAsync();
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.##} MB",
    };

    private static string? InitialFolder(string? folder)
    {
        var f = folder ?? AppSettings.Current.LastFolder;
        return f is not null && Directory.Exists(f) ? f : null;
    }

    private static void Remember(string file)
    {
        AppSettings.Current.LastFolder = Path.GetDirectoryName(file);
        AppSettings.Current.Save();
    }

    /// <summary>Theme brush by key (falls back to gray when the theme does not define it).</summary>
    public static Brush ThemeBrush(string key) =>
        Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
