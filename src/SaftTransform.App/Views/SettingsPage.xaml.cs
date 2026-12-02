using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

public partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        DataContext = new SettingsViewModel();
        PageHost.OwnScrolling(this);
    }
}
