using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels.SoftwareA;

namespace SaftTransform.App.Views.SoftwareA;

public partial class SaMonthPage : Page
{
    public SaMonthPage()
    {
        InitializeComponent();
        ViewModel = new SaMonthViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
    }

    public SaMonthViewModel ViewModel { get; }
}
