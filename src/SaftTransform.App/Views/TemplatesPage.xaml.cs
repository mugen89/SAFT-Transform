using System.Windows.Controls;
using SaftTransform.App.Infrastructure;
using SaftTransform.App.ViewModels;

namespace SaftTransform.App.Views;

public partial class TemplatesPage : Page
{
    public TemplatesPage()
    {
        InitializeComponent();
        DataContext = new TemplatesViewModel();
        PageHost.OwnScrolling(this);
    }
}
