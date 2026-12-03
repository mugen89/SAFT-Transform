using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

public partial class ClientsPage : Page
{
    public ClientsPage()
    {
        InitializeComponent();
        ViewModel = new ClientsViewModel();
        DataContext = ViewModel;
        PageHost.OwnScrolling(this);
    }

    public ClientsViewModel ViewModel { get; }
}
