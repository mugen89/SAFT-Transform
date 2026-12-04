using System.Windows;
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

    /// <summary>Scrolls the updates section to the top of the page (an update in progress shows there).</summary>
    public void ShowUpdates()
    {
        if (Content is not ScrollViewer scroll || !UpdatesTitle.IsVisible) return;
        var top = UpdatesTitle.TransformToAncestor(scroll).Transform(new Point()).Y;
        scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset + top - 12));
    }
}
