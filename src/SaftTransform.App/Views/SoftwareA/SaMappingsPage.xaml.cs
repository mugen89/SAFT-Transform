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
        {
            grid.CellEditEnding += (_, e) =>
            {
                if (e.EditAction == DataGridEditAction.Commit) ViewModel.MarkChanged();
            };
            // Like a spreadsheet: cells copied and pasted with Excel, cleared, filled down, undone; a paste past the last
            // product adds products.
            GridSheet.Enable(grid, ViewModel.MarkChanged);
        }
        ViewModel.ShowProductRequested = ShowProduct;
        // A double click on a CN code's name (or on the AI's proposal) looks the code up for that product.
        ProductsGrid.MouseDoubleClick += (_, _) =>
        {
            if ((ProductsGrid.CurrentColumn == CnNameColumn || ProductsGrid.CurrentColumn == AiColumn) && ProductsGrid.CurrentItem is ProductRow row)
                ViewModel.PickCnCommand.Execute(new List<object> { row });
        };
        // A double click on why an account has its NRA account (or on the AI's answer) looks the account up for that row.
        AccountsGrid.MouseDoubleClick += (_, _) =>
        {
            if ((AccountsGrid.CurrentColumn == WhyColumn || AccountsGrid.CurrentColumn == AccountAiColumn) && AccountsGrid.CurrentItem is AccountRow row)
                ViewModel.PickNraCommand.Execute(new List<object> { row });
        };
        // The AI columns are shown once there are proposals of an AI import (DataGrid columns take no bindings).
        AiColumn.Visibility = ViewModel.HasAiNotes ? Visibility.Visible : Visibility.Collapsed;
        AccountAiColumn.Visibility = ViewModel.HasAccountAiNotes ? Visibility.Visible : Visibility.Collapsed;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SaMappingsViewModel.HasAiNotes))
                AiColumn.Visibility = ViewModel.HasAiNotes ? Visibility.Visible : Visibility.Collapsed;
            if (e.PropertyName == nameof(SaMappingsViewModel.HasAccountAiNotes))
            {
                AccountAiColumn.Visibility = ViewModel.HasAccountAiNotes ? Visibility.Visible : Visibility.Collapsed;
                // The answers of an AI import are shown where they were asked for.
                if (ViewModel.HasAccountAiNotes) AccountsMore.IsExpanded = true;
            }
        };
        // The check boxes in the grids change their row at once (no edit mode).
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is CheckBox box && FindParent<DataGrid>(box) is not null) ViewModel.MarkChanged();
        }));
    }

    public SaMappingsViewModel ViewModel { get; }

    /// <summary>Puts the cursor in a row of the accounts, parties or products tab (the tab is already chosen).</summary>
    public void ShowAccount(AccountRow row, string? field) => FocusHelper.ShowRow(AccountsGrid, row, field ?? "NraAccount");

    public void ShowParty(PartyRow row, string? field) => FocusHelper.ShowRow(PartiesGrid, row, field);

    public void ShowProduct(ProductRow row, string? field) => FocusHelper.ShowRow(ProductsGrid, row, field ?? "ProductCode");

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var d = VisualTreeHelper.GetParent(child);
        while (d is not null and not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }
}
