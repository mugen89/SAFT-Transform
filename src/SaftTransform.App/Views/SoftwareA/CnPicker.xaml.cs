using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace SaftTransform.App.Views.SoftwareA;

/// <summary>
/// Looks up a CN code in the NRA's CN8 list, by the start of the code or by words of its name (and of its heading's), for
/// one or more products; a unit may be chosen with it. Services (00000000, not in the list) are offered first.
/// </summary>
public partial class CnPicker : UserControl
{
    private const int Max = 300;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _chosen;

    private CnPicker(int count, string? query)
    {
        InitializeComponent();
        Hint.Text = Loc.Format("SaMap_PickCnText", count);
        Unit.ItemsSource = Picklists.ProductUnits;
        Unit.SelectedValue = "";
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Run();
        };
        Search.Text = query ?? "";
        Run();
        Loaded += (_, _) =>
        {
            Search.Focus();
            Search.SelectAll();
        };
    }

    /// <summary>The search with a query typed in, for the screenshots.</summary>
    internal static CnPicker Preview(int count, string query) => new(count, query);

    /// <summary>Asks for the CN code of <paramref name="count"/> products (and a unit, if one is chosen); null when cancelled.</summary>
    public static async Task<(string Code, string? Unit)?> ShowAsync(int count, string? query)
    {
        var picker = new CnPicker(count, query);
        var box = new MessageBox
        {
            Title = Loc.Get("SaMap_PickCnTitle"),
            Content = picker,
            PrimaryButtonText = Loc.Get("SaMap_PickCnApply"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            IsSecondaryButtonEnabled = false,
        };
        var result = await box.ShowDialogAsync();
        if ((result != MessageBoxResult.Primary && !picker._chosen) || picker.Hits.SelectedItem is not CnHit hit) return null;
        var unit = picker.Unit.SelectedValue as string;
        return (hit.Code, string.IsNullOrEmpty(unit) ? null : unit);
    }

    private void Run()
    {
        var q = Search.Text.Trim();
        var hits = new List<CnHit>();
        if (ServicesAsked(q)) hits.Add(new CnHit(ProductNeeds.ServiceCn, "", Loc.Get("SaMap_CnServices")));
        var found = CnSearch.Find(ReferenceData.Current, q, Max);
        hits.AddRange(found);
        Hits.ItemsSource = hits;
        if (found.Count == 1 && hits.Count == 1) Hits.SelectedIndex = 0;
        Count.Text = q.Length == 0 ? "" : found.Count >= Max ? Loc.Format("SaMap_PickCnMore", Max) : Loc.Format("SaMap_PickCnCount", found.Count);
    }

    /// <summary>Services are offered with nothing typed, for "услуг…" / "servic…", and for a code of zeros.</summary>
    private static bool ServicesAsked(string q)
    {
        if (q.Length == 0) return true;
        var digits = q.Replace(" ", "").Replace(".", "");
        if (digits.Length > 0 && digits.All(c => c == '0')) return true;
        return q.Contains("услуг", StringComparison.OrdinalIgnoreCase) || q.Contains("servic", StringComparison.OrdinalIgnoreCase);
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

    /// <summary>A double click (or Enter) on a code applies it at once.</summary>
    private void Choose()
    {
        if (Hits.SelectedItem is null) return;
        _chosen = true;
        Window.GetWindow(this)?.Close();
    }
}
