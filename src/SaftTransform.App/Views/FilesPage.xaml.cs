using System.Windows.Controls;
using System.Windows.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

public partial class FilesPage : Page
{
    public FilesPage()
    {
        InitializeComponent();
        ViewModel = new FilesViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
        // Read again each time the page is shown: files are kept while working on the other pages.
        Loaded += (_, _) => ViewModel.Load();
        FilesGrid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && FilesGrid.SelectedItem is FileRow row) ViewModel.OpenCommand.Execute(row);
        };
    }

    public FilesViewModel ViewModel { get; }
}
