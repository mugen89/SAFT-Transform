using System.Windows;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.Views;
using Wpf.Ui.Controls;

namespace SaftTransform.App;

public partial class MainWindow : FluentWindow
{
    private readonly string? _screenshotFolder;
    private readonly string[] _args;

    public MainWindow(string? screenshotFolder = null, string[]? args = null)
    {
        _screenshotFolder = screenshotFolder;
        _args = args ?? Array.Empty<string>();
        InitializeComponent();

        if (screenshotFolder is not null)
        {
            // A solid background: the Mica backdrop is not part of a rendered bitmap.
            WindowBackdropType = WindowBackdropType.None;
            Width = 1360;
            Height = 880;

            // Render off-screen so the run does not get in the user's way.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -20000;
            Top = -20000;
            ShowInTaskbar = false;
            ShowActivated = false;
        }

        Themes.Apply(AppSettings.Current.Theme, this, WindowBackdropType);
        RootNavigation.SetServiceProvider(Pages);
        Navigator.Attach(RootNavigation);
        Notifier.Attach(SnackbarPresenter);
        Loaded += OnLoaded;
    }

    public PageProvider Pages { get; } = new();

    public NavigationView Navigation => RootNavigation;

    public FrameworkElement RootElement => Root;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        RootNavigation.Navigate(typeof(HomePage));
        if (_screenshotFolder is not null)
            await Screenshots.CaptureAsync(this, _screenshotFolder);
        else
            await Updater.Instance.StartAsync(_args);
    }

    private void OnLanguageClick(object sender, RoutedEventArgs e)
    {
        var next = Loc.Instance.IsBulgarian ? "en" : "bg";
        Loc.Instance.SetLanguage(next);
        AppSettings.Current.Language = next;
        AppSettings.Current.Save();
    }
}
