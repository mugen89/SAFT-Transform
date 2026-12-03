using System.IO;
using System.Windows;
using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;

namespace SaftTransform.App.Views.SoftwareA;

public partial class SaImportPage : Page
{
    public SaImportPage()
    {
        InitializeComponent();
        ViewModel = new SaImportViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    public SaImportViewModel ViewModel { get; }

    /// <summary>A dropped folder, or the dropped report files.</summary>
    private static IReadOnlyList<string> Dropped(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] items) return Array.Empty<string>();
        return items.SelectMany(p => Directory.Exists(p) ? SaState.FilesIn(p) : new[] { p }).Where(Core.Sources.SourceTableReader.IsSupported).ToList();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = Dropped(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        var files = Dropped(e);
        if (files.Count > 0) await ViewModel.LoadAsync(files);
    }
}
