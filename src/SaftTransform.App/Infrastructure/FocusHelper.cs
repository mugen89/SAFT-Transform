using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// Puts the cursor where a finding is fixed: the row of a grid (scrolled into view, the cell in edit mode) or a field of
/// a form, once the page it is on has been shown and laid out.
/// </summary>
public static class FocusHelper
{
    /// <summary>Runs <paramref name="action"/> when the element is on screen and laid out (now, or when it loads).</summary>
    public static void WhenReady(FrameworkElement element, Action action)
    {
        void Run() => element.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, action);
        if (element.IsLoaded)
        {
            Run();
            return;
        }
        RoutedEventHandler? handler = null;
        handler = (_, _) =>
        {
            element.Loaded -= handler;
            Run();
        };
        element.Loaded += handler;
    }

    /// <summary>The column bound to a field ("City" finds the column of "P.City"), or null.</summary>
    public static DataGridColumn? ColumnFor(DataGrid grid, string? field)
    {
        if (string.IsNullOrEmpty(field)) return null;
        foreach (var c in grid.Columns)
        {
            var path = c switch
            {
                DataGridComboBoxColumn combo => (combo.SelectedValueBinding as Binding)?.Path?.Path ?? (combo.SelectedItemBinding as Binding)?.Path?.Path,
                DataGridBoundColumn bound => (bound.Binding as Binding)?.Path?.Path,
                _ => c.SortMemberPath,
            };
            if (path is null) continue;
            if (path == field || path.EndsWith("." + field, StringComparison.Ordinal) || path == field + "Text") return c;
        }
        return null;
    }

    /// <summary>
    /// Selects the row (in a grid of cells, the field's cell or the row's first), scrolls to it and, for a field that can
    /// be edited, opens its cell for editing.
    /// </summary>
    public static void ShowRow(DataGrid grid, object item, string? field, bool edit = true)
    {
        WhenReady(grid, () =>
        {
            if (!grid.Items.Contains(item)) return;
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            var column = ColumnFor(grid, field);
            var target = column;
            if (grid.SelectionUnit == DataGridSelectionUnit.FullRow)
            {
                if (grid.SelectionMode == DataGridSelectionMode.Extended) grid.SelectedItems.Clear();
                grid.SelectedItem = item;
            }
            else
            {
                // A sheet (GridSheet): one cell selected, so that a paste or a key goes to it alone.
                target ??= grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).FirstOrDefault();
                if (grid.SelectedItems.Count > 0) grid.UnselectAll();
                grid.UnselectAllCells();
                if (target is not null) grid.SelectedCells.Add(new DataGridCellInfo(item, target));
            }
            grid.ScrollIntoView(item, target);
            grid.UpdateLayout();
            if (target is not null) grid.CurrentCell = new DataGridCellInfo(item, target);
            grid.Focus();
            if (grid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row)
            {
                if (target?.GetCellContent(row)?.Parent is DataGridCell cell) cell.Focus();
                else row.Focus();
            }
            if (edit && column is not null && !column.IsReadOnly && !grid.IsReadOnly) grid.BeginEdit();
        });
    }

    /// <summary>Focuses a field of a form (a text box, a combo box, a grid) when its tab has been shown.</summary>
    public static void Show(FrameworkElement element)
    {
        WhenReady(element, () =>
        {
            element.BringIntoView();
            element.Focus();
            Keyboard.Focus(element);
            if (element is TextBox box) box.SelectAll();
        });
    }
}
