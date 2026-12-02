using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;
using SaftTransform.Core.Reference;

namespace SaftTransform.App.Views;

public partial class ReferencePage : Page
{
    public ReferencePage()
    {
        InitializeComponent();
        var vm = new ReferenceViewModel();
        DataContext = vm;
        PageHost.OwnScrolling(this);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReferenceViewModel.ItemsView)) FitColumns(vm.ItemsView);
        };
        FitColumns(vm.ItemsView);
    }

    /// <summary>
    /// Shows only the columns the chosen list fills (accounts have no English names, most lists no rates),
    /// and gives the group column room when it holds text (account groups) rather than a short code.
    /// </summary>
    private void FitColumns(ICollectionView view)
    {
        var items = view.SourceCollection.OfType<CodeItem>().ToList();
        static Visibility Show(bool any) => any ? Visibility.Visible : Visibility.Collapsed;

        ColNameEn.Visibility = Show(items.Any(i => !string.IsNullOrWhiteSpace(i.NameEn)));
        ColGroup.Visibility = Show(items.Any(i => !string.IsNullOrWhiteSpace(i.Group)));
        ColRate.Visibility = Show(items.Any(i => i.Rate is not null));
        ColNote.Visibility = Show(items.Any(i => !string.IsNullOrWhiteSpace(i.Note)));

        var longGroups = items.Any(i => (i.Group?.Length ?? 0) > 12);
        ColGroup.Width = longGroups ? new DataGridLength(2, DataGridLengthUnitType.Star) : new DataGridLength(90);
    }
}
