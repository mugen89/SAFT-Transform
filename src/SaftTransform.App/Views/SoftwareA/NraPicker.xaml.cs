using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Reference;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace SaftTransform.App.Views.SoftwareA;

/// <summary>
/// Looks up an account of the NRA chart, by the start of its code or by words of its name and group (<see cref="NraSearch"/>),
/// for one or more of the client's accounts; a type may be chosen with it, or alone. The present NRA account is
/// selected when the list shows it.
/// </summary>
public partial class NraPicker : UserControl
{
    /// <summary>The type that follows the NRA account chosen (an expense account active, an income account passive …).</summary>
    public const string ByNra = "nra";

    private const int Max = 400;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly string? _current;
    private bool _chosen;

    private sealed record TypeChoice(string Code, string Text);

    private NraPicker(string target, string? query, string? current)
    {
        InitializeComponent();
        _current = current;
        Hint.Text = Loc.Format("SaAcc_PickText", target);
        if (NraSearch.Get(ReferenceData.Current, current) is { } now) Hint.Text += Environment.NewLine + Loc.Format("SaAcc_PickNow", now.Code, now.Name);
        Type.ItemsSource = new[]
        {
            new TypeChoice("", Loc.Get("SaAcc_TypeKeep")),
            new TypeChoice(ByNra, Loc.Get("SaAcc_TypeByNra")),
            new TypeChoice("Active", Loc.Get("SaAcc_TypeActive")),
            new TypeChoice("Passive", Loc.Get("SaAcc_TypePassive")),
            new TypeChoice("Bifunctional", Loc.Get("SaAcc_TypeBifunctional")),
        };
        Type.SelectedValue = "";
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Run();
        };
        // The words of the account's name may find nothing: then the whole chart, from the present account.
        Search.Text = query ?? "";
        if (Search.Text.Length > 0 && NraSearch.Find(ReferenceData.Current, Search.Text, 1).Count == 0) Search.Text = "";
        Run();
        Loaded += (_, _) =>
        {
            Search.Focus();
            Search.SelectAll();
            if (Hits.SelectedItem is { } item) Hits.ScrollIntoView(item);
        };
    }

    /// <summary>The search with a query typed in, for the screenshots.</summary>
    internal static NraPicker Preview(string target, string query, string? current = null) => new(target, query, current);

    /// <summary>
    /// Asks for the NRA account of the accounts <paramref name="target"/> names ("сметка 7095 „…“", "5 избрани сметки") and,
    /// if chosen, their type (<see cref="ByNra"/>: by the account chosen); either may be null (not changed). Null when
    /// cancelled or nothing was chosen. <paramref name="current"/>: their present NRA account, when they share one.
    /// </summary>
    public static async Task<(string? Code, string? Type)?> ShowAsync(string target, string? query, string? current)
    {
        var picker = new NraPicker(target, query, current);
        var box = new MessageBox
        {
            Title = Loc.Get("SaAcc_PickTitle"),
            Content = picker,
            PrimaryButtonText = Loc.Get("SaAcc_PickApply"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            IsSecondaryButtonEnabled = false,
        };
        var result = await box.ShowDialogAsync();
        if (result != MessageBoxResult.Primary && !picker._chosen) return null;
        var code = (picker.Hits.SelectedItem as NraHit)?.Code;
        var type = picker.Type.SelectedValue as string;
        if (code is null && string.IsNullOrEmpty(type)) return null;
        return (code, string.IsNullOrEmpty(type) ? null : type);
    }

    private void Run()
    {
        var q = Search.Text.Trim();
        var hits = NraSearch.Find(ReferenceData.Current, q, Max);
        Hits.ItemsSource = hits;
        var current = hits.FirstOrDefault(h => h.Code == _current);
        if (current is not null) Hits.SelectedItem = current;
        else if (hits.Count == 1) Hits.SelectedIndex = 0;
        Count.Text = q.Length == 0 ? Loc.Format("SaAcc_PickAll", hits.Count)
            : hits.Count >= Max ? Loc.Format("SaAcc_PickMore", Max)
            : hits.Count == 1 ? Loc.Get("SaAcc_PickCountOne")
            : Loc.Format("SaAcc_PickCount", hits.Count);
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Down arrow from the search box goes into the list.</summary>
    private void Search_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || Hits.Items.Count == 0) return;
        if (Hits.SelectedIndex < 0) Hits.SelectedIndex = 0;
        (Hits.ItemContainerGenerator.ContainerFromIndex(Hits.SelectedIndex) as ListBoxItem)?.Focus();
        e.Handled = true;
    }

    private void Hits_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Choose();
        e.Handled = true;
    }

    private void Hits_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Choose();

    /// <summary>A double click (or Enter) on an account applies it at once.</summary>
    private void Choose()
    {
        if (Hits.SelectedItem is null) return;
        _chosen = true;
        Window.GetWindow(this)?.Close();
    }
}
