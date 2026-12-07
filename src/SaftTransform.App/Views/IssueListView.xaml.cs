using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

/// <summary>Search, severity chips and the findings grid; the DataContext is an <see cref="IssueListModel"/>.</summary>
public partial class IssueListView : UserControl
{
    public IssueListView() => InitializeComponent();

    /// <summary>
    /// A double click on a finding opens it where it is fixed (on the pages that offer it). Handled on the grid, not with
    /// a row style: a style based on the theme's row style would keep the colours of the theme the program started with.
    /// </summary>
    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(FindingsGrid, source) is DataGridRow { Item: IssueRow row } && DataContext is IssueListModel model && model.Activate(row))
            e.Handled = true;
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && FindingsGrid.SelectedItem is IssueRow row && DataContext is IssueListModel model && model.Activate(row))
            e.Handled = true;
    }
}
