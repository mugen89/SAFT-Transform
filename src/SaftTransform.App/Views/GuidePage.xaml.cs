using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SaftTransform.App.Infrastructure;
using Wpf.Ui.Appearance;

namespace SaftTransform.App.Views;

/// <summary>The bilingual guide (an embedded HTML page shown in WebView2, also available in the browser).</summary>
public partial class GuidePage : Page
{
    private bool _ready;
    private readonly TaskCompletionSource _shown = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GuidePage()
    {
        InitializeComponent();
        PageHost.OwnScrolling(this);
        Browser.CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SaftTransform", "WebView2"),
        };
        ApplyTheme();
        Loaded += async (_, _) => await ShowAsync();
        Loc.Instance.LanguageChanged += async (_, _) => await SetLanguageAsync();
        ApplicationThemeManager.Changed += (_, _) => ApplyTheme();
    }

    /// <summary>The guide follows the app's light or dark theme: its CSS answers to the preferred colour scheme.</summary>
    private void ApplyTheme()
    {
        var theme = ApplicationThemeManager.GetAppTheme();
        Browser.DefaultBackgroundColor = theme == ApplicationTheme.Dark
            ? System.Drawing.Color.FromArgb(0x1C, 0x1C, 0x1C)
            : System.Drawing.Color.White;
        if (Browser.CoreWebView2 is { } core)
        {
            core.Profile.PreferredColorScheme = theme switch
            {
                ApplicationTheme.Dark => CoreWebView2PreferredColorScheme.Dark,
                ApplicationTheme.Light => CoreWebView2PreferredColorScheme.Light,
                _ => CoreWebView2PreferredColorScheme.Auto,
            };
        }
    }

    /// <summary>The guide HTML (embedded at build time from docs/SAF-T-Guide.html).</summary>
    public static string Html()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("SaftTransform.App.Guide.html")
            ?? throw new InvalidOperationException("The guide is missing from the application.");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    private async Task ShowAsync()
    {
        if (_ready) return;
        try
        {
            await Browser.EnsureCoreWebView2Async();
            Browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            Browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
            ApplyTheme();
            Browser.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                // External links open in the default browser.
                e.Handled = true;
                Shell.Open(e.Uri);
            };
            Browser.CoreWebView2.NavigationStarting += (_, e) =>
            {
                // The guide stays in the app: a web link that would replace it opens in the default browser instead.
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
                {
                    e.Cancel = true;
                    Shell.Open(e.Uri);
                }
            };
            Browser.NavigationCompleted += async (_, _) =>
            {
                await SetLanguageAsync();
                _shown.TrySetResult();
            };
            Browser.NavigateToString(Html());
            _ready = true;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException)
        {
            App.Log(ex);
            Fallback.IsOpen = true;
            Browser.Visibility = Visibility.Collapsed;
        }
    }

    private async Task SetLanguageAsync()
    {
        if (!_ready || Browser.CoreWebView2 is null) return;
        try { await Browser.CoreWebView2.ExecuteScriptAsync($"window.setLang && window.setLang('{Loc.Instance.Code}')"); }
        catch { /* the page is still loading */ }
    }

    /// <summary>
    /// Screenshot mode: waits for the guide, then saves what WebView2 shows
    /// (WebView2 draws in its own window, outside WPF's visual tree).
    /// </summary>
    internal async Task<bool> CaptureAsync(string path)
    {
        if (await Task.WhenAny(_shown.Task, Task.Delay(TimeSpan.FromSeconds(20))) != _shown.Task || Browser.CoreWebView2 is null) return false;
        await SetLanguageAsync();
        await Task.Delay(800);
        using var fs = File.Create(path);
        await Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
        return true;
    }

    /// <summary>Writes the guide to a temporary file and opens it in the default browser.</summary>
    private void OnOpenInBrowser(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(Path.GetTempPath(), "SaftTransform", $"SAF-T-Guide-{Loc.Instance.Code}.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, WithLanguage(Html()));
        Shell.Open(path);
    }

    private void OnSaveAs(object sender, RoutedEventArgs e)
    {
        var path = Shell.SaveFile("HTML (*.html)|*.html", "SAF-T-Guide.html");
        if (path is null) return;
        File.WriteAllText(path, WithLanguage(Html()));
        Notifier.Success(Loc.Get("Gd_Saved"), Path.GetFileName(path));
    }

    /// <summary>Opens the saved copy in the current UI language.</summary>
    private static string WithLanguage(string html) =>
        html.Replace("data-default-lang=\"bg\"", $"data-default-lang=\"{Loc.Instance.Code}\"", StringComparison.Ordinal);
}
