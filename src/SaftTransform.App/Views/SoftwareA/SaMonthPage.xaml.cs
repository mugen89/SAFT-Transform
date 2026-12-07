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

    /// <summary>Puts the cursor in a cell of an invoice line (the lines tab is already chosen).</summary>
    public void ShowLine(InvoiceLineRow row, string field) => FocusHelper.ShowRow(LinesGrid, row, field);

    /// <summary>Puts the cursor in the decision panel: the tax code to use, or the button that acknowledges the finding.</summary>
    public void ShowDecision(bool needsValue) => FocusHelper.Show(needsValue ? DecisionCombo : AcknowledgeButton);
}
