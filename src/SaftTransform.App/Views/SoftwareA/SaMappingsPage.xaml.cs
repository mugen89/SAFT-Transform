using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;

namespace SaftTransform.App.Views.SoftwareA;

public partial class SaMappingsPage : Page
{
    public SaMappingsPage()
    {
        InitializeComponent();
        ViewModel = new SaMappingsViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
        foreach (var grid in new[] { AccountsGrid, PartiesGrid, ProductsGrid, VatGrid })
            grid.CellEditEnding += (_, e) =>
            {
                if (e.EditAction == DataGridEditAction.Commit) ViewModel.MarkChanged();
            };
        // The check boxes in the grids change their row at once (no edit mode).
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is CheckBox box && FindParent<DataGrid>(box) is not null) ViewModel.MarkChanged();
        }));
    }

    public SaMappingsViewModel ViewModel { get; }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var d = VisualTreeHelper.GetParent(child);
        while (d is not null and not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }
}
