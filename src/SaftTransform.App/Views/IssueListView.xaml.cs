using System.Windows.Controls;

namespace SaftTransform.App.Views;

/// <summary>Search, severity chips and the findings grid; the DataContext is an <see cref="ViewModels.IssueListModel"/>.</summary>
public partial class IssueListView : UserControl
{
    public IssueListView() => InitializeComponent();
}
