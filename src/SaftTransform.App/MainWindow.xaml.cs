using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.Views;
using SaftTransform.Core.Storage;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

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
        ClientState.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClientState.Client)) ShowClient();
        };
        ClientState.Current.DataChanged += (_, _) => ShowClient();
        Loc.Instance.LanguageChanged += (_, _) => ShowClient();
        ClientList.SelectionChanged += OnClientPicked;
    }

    public PageProvider Pages { get; } = new();

    public NavigationView Navigation => RootNavigation;

    public FrameworkElement RootElement => Root;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // The screenshots use a database of their own: the default one is not opened for them.
        if (_screenshotFolder is null) ClientState.Current.EnsureLoaded(out _);
        ShowClient();
        RootNavigation.Navigate(typeof(HomePage));
        if (_screenshotFolder is not null)
            await Screenshots.CaptureAsync(this, _screenshotFolder);
        else
            await Updater.Instance.StartAsync(_args);
    }

    // ------------------------------------------------------------------ the client

    /// <summary>The selected client in the title bar: badge, name, EIK in the tooltip.</summary>
    private void ShowClient()
    {
        var c = ClientState.Current.Client;
        ClientName.Text = c?.Name ?? Loc.Get("Switch_None");
        ClientInitials.Text = ClientBadges.Initials(c);
        ClientBadge.Background = ClientBadges.Brush(c);
        ClientButton.ToolTip = c is null
            ? Loc.Get("Switch_Tip")
            : $"{c.Name}{(c.Eik.Trim().Length > 0 ? " · " + Loc.Format("Switch_Eik", c.Eik) : "")}{Environment.NewLine}{Loc.Get("Switch_Tip")}";
    }

    private void OnClientClick(object sender, RoutedEventArgs e)
    {
        ClientState.Current.EnsureLoaded(out _);
        ClientSearch.Text = "";
        FillClients("");
        ClientPopup.IsOpen = true;
        Dispatcher.BeginInvoke(() => ClientSearch.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnClientSearchChanged(object sender, TextChangedEventArgs e) => FillClients(ClientSearch.Text);

    private void OnClientSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ClientList.Items.Count > 0) ClientList.SelectedIndex = 0;
        else if (e.Key == Key.Escape) ClientPopup.IsOpen = false;
    }

    /// <summary>The clients whose name or EIK has the text, each with its badge; the selected one marked.</summary>
    private void FillClients(string query)
    {
        var q = query.Trim();
        var current = ClientState.Current.Client?.Id;
        ClientList.SelectionChanged -= OnClientPicked;
        ClientList.Items.Clear();
        foreach (var c in ClientState.Current.Clients.Where(c => q.Length == 0 || c.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || c.Eik.Contains(q, StringComparison.Ordinal)))
        {
            var badge = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = ClientBadges.Brush(c), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = ClientBadges.Initials(c), Foreground = System.Windows.Media.Brushes.White, FontSize = 10, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = c.Name, FontWeight = c.Id == current ? FontWeights.Bold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis });
            if (c.Eik.Trim().Length > 0)
                text.Children.Add(new TextBlock { Text = Loc.Format("Switch_Eik", c.Eik), FontSize = 11, Opacity = 0.7 });
            var row = new DockPanel { Margin = new Thickness(2, 3, 2, 3) };
            row.Children.Add(badge);
            if (c.Id == current)
            {
                var check = new SymbolIcon { Symbol = SymbolRegular.Checkmark16, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(check, Dock.Right);
                row.Children.Add(check);
            }
            row.Children.Add(text);
            ClientList.Items.Add(new ListBoxItem { Content = row, Tag = c });
        }
        ClientListEmpty.Visibility = ClientList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClientList.SelectionChanged += OnClientPicked;
    }

    private async void OnClientPicked(object sender, SelectionChangedEventArgs e)
    {
        if (ClientList.SelectedItem is not ListBoxItem { Tag: ClientRecord c }) return;
        ClientPopup.IsOpen = false;
        await ClientSwitch.ToAsync(c);
    }

    private void OnManageClients(object sender, RoutedEventArgs e)
    {
        ClientPopup.IsOpen = false;
        RootNavigation.Navigate(typeof(ClientsPage));
    }

    private void OnLanguageClick(object sender, RoutedEventArgs e)
    {
        var next = Loc.Instance.IsBulgarian ? "en" : "bg";
        Loc.Instance.SetLanguage(next);
        AppSettings.Current.Language = next;
        AppSettings.Current.Save();
    }
}
