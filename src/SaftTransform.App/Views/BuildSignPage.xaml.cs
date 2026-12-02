using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

public partial class BuildSignPage : Page
{
    public BuildSignPage()
    {
        InitializeComponent();
        ViewModel = new BuildSignViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
    }

    public BuildSignViewModel ViewModel { get; }
}
