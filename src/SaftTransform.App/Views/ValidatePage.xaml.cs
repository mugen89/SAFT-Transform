using System.Windows;
using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

public partial class ValidatePage : Page
{
    public ValidatePage()
    {
        InitializeComponent();
        ViewModel = new ValidateViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    public ValidateViewModel ViewModel { get; }

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files
            ? files[0] : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = AppState.IsSupportedSource(DroppedFile(e)) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (DroppedFile(e) is { } path) await ViewModel.CheckAsync(path);
    }
}
