using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.Core.Storage;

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
        ViewModel.ShowProductRequested = ShowProduct;
        // A double click on a CN code's name looks the code up for that product.
        ProductsGrid.MouseDoubleClick += (_, _) =>
        {
            if (ProductsGrid.CurrentColumn == CnNameColumn && ProductsGrid.CurrentItem is ProductRow row)
                ViewModel.PickCnCommand.Execute(new List<object> { row });
        };
        // The check boxes in the grids change their row at once (no edit mode).
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is CheckBox box && FindParent<DataGrid>(box) is not null) ViewModel.MarkChanged();
        }));
    }

    public SaMappingsViewModel ViewModel { get; }

    /// <summary>Puts the cursor in a row of the accounts, parties or products tab (the tab is already chosen).</summary>
    public void ShowAccount(AccountMap row, string? field) => FocusHelper.ShowRow(AccountsGrid, row, field ?? "NraAccount");

    public void ShowParty(PartyRow row, string? field) => FocusHelper.ShowRow(PartiesGrid, row, field);

    public void ShowProduct(ProductRow row, string? field) => FocusHelper.ShowRow(ProductsGrid, row, field ?? "ProductCode");

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var d = VisualTreeHelper.GetParent(child);
        while (d is not null and not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }
}
