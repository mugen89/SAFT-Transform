using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

public partial class CounterpartiesPage : Page
{
    public CounterpartiesPage()
    {
        InitializeComponent();
        ViewModel = new CounterpartiesViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
        foreach (var grid in new[] { FillGrid, PartiesGrid, EntriesGrid })
        {
            grid.CellEditEnding += (_, e) =>
            {
                if (e.EditAction == DataGridEditAction.Commit) ViewModel.MarkChanged();
            };
            // Like a spreadsheet: cells copied and pasted with Excel, cleared, filled down, undone.
            GridSheet.Enable(grid, ViewModel.MarkChanged);
        }
        // The AI column is shown after an AI import (a grid's columns are not in the visual tree: no binding).
        AiColumn.Visibility = ViewModel.HasAiNotes ? Visibility.Visible : Visibility.Collapsed;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CounterpartiesViewModel.HasAiNotes))
                AiColumn.Visibility = ViewModel.HasAiNotes ? Visibility.Visible : Visibility.Collapsed;
        };
        // The check boxes in the grids change their row at once (no edit mode).
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is CheckBox box && FindParent<DataGrid>(box) is not null) ViewModel.MarkChanged();
        }));
    }

    public CounterpartiesViewModel ViewModel { get; }

    /// <summary>
    /// Opens a party of the monthly file in the list to fill in, its city or country cell ready for typing; false when the
    /// party is not in the list (it has an address). No party: the month's list, from the first row.
    /// </summary>
    public bool ShowParties(IReadOnlyCollection<long> ids, string? name, string? field, bool all)
    {
        var row = all || ids.Count == 0 ? ViewModel.RevealAll() : ViewModel.Reveal(ids, name);
        if (row is null) return all || ids.Count == 0;
        FocusHelper.ShowRow(FillGrid, row, field ?? "City");
        return true;
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var d = VisualTreeHelper.GetParent(child);
        while (d is not null and not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }
}
