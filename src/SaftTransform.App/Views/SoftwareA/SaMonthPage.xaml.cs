using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        // The lines are filled in like a spreadsheet (copied and pasted with Excel, cleared, filled down, undone); the
        // lines tell the month of their changes themselves.
        GridSheet.Enable(LinesGrid);
    }

    public SaMonthViewModel ViewModel { get; }

    /// <summary>Puts the cursor in a cell of an invoice line (the lines tab is already chosen).</summary>
    public void ShowLine(InvoiceLineRow row, string field) => FocusHelper.ShowRow(LinesGrid, row, field);

    // The less used files, in the "More" menu (its items are not in the page's tree: they call the commands here).

    private void Mappings_Click(object sender, RoutedEventArgs e) => Run(ViewModel.GoMappingsCommand);

    private void ExportExcel_Click(object sender, RoutedEventArgs e) => Run(ViewModel.ExportExcelCommand);

    private void ExportIssues_Click(object sender, RoutedEventArgs e) => Run(ViewModel.ExportIssuesCommand);

    private void Log_Click(object sender, RoutedEventArgs e) => Run(ViewModel.ExportLogCommand);

    private static void Run(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }
}
