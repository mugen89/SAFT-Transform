using System.Windows;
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
        foreach (var grid in new[] { BankGrid, UltimateGrid, BeneficialGrid })
        {
            grid.CellEditEnding += (_, e) =>
            {
                if (e.EditAction == DataGridEditAction.Commit) ViewModel.MarkChanged();
            };
            // Like a spreadsheet; a paste of more rows than there are adds them (bank accounts, owners from Excel).
            GridSheet.Enable(grid, ViewModel.MarkChanged, addRows: true);
        }
    }

    public ClientsViewModel ViewModel { get; }

    private void AddBank_Click(object sender, RoutedEventArgs e) => FocusHelper.ShowRow(BankGrid, ViewModel.AddBankAccountRow(), "Iban");

    private void AddUltimate_Click(object sender, RoutedEventArgs e) => FocusHelper.ShowRow(UltimateGrid, ViewModel.AddUltimateOwnerRow(), "NameCyrillicBG");

    private void AddBeneficial_Click(object sender, RoutedEventArgs e) => FocusHelper.ShowRow(BeneficialGrid, ViewModel.AddBeneficialOwnerRow(), "NameCyrillicBG");

    /// <summary>
    /// Opens the tab of a company field and puts the cursor in it (a finding of the monthly file). The field is a
    /// template column key (City, ContactFirstName, IsPartOfGroup …) or BankAccounts, BeneficialOwners, UltimateOwners;
    /// null opens the first tab with mandatory data missing.
    /// </summary>
    public void ShowField(string? field)
    {
        var vm = ViewModel;
        var tab = vm.FieldTab(field);
        vm.SelectedTab = tab;
        FrameworkElement? target = field switch
        {
            "Name" => NameBox,
            "RegistrationNumber" => EikBox,
            "VatNumber" or "VatTaxType" => VatBox,
            "TaxAccountingBasis" => BasisBox,
            "City" => CityBox,
            "Country" => CountryBox,
            "StreetName" => StreetBox,
            "Number" => NumberBox,
            "PostalCode" => PostalBox,
            "Region" => RegionBox,
            "Building" => BuildingBox,
            "AdditionalAddressDetail" => DetailBox,
            "ContactFirstName" or "FirstName" => FirstNameBox,
            "ContactLastName" or "LastName" => LastNameBox,
            "Telephone" => PhoneBox,
            "Email" => EmailBox,
            "Fax" => FaxBox,
            "Website" => WebsiteBox,
            "IsPartOfGroup" => GroupBox,
            "OutputFolder" => OutputBox,
            _ => null,
        };
        switch (field)
        {
            case "BankAccounts":
                // No account yet: a new row, open for the IBAN.
                var row = vm.BankAccounts.FirstOrDefault(b => !b.IsEmpty) ?? vm.BankAccounts.FirstOrDefault() ?? vm.AddBankAccountRow();
                FocusHelper.ShowRow(BankGrid, row, "Iban");
                return;
            case "UltimateOwners":
                // The parents are named for group 3 or 4 only: the group comes first.
                if (!vm.NeedsUltimateOwners) target = GroupBox;
                else
                {
                    FocusHelper.ShowRow(UltimateGrid, vm.UltimateOwners.FirstOrDefault() ?? vm.AddUltimateOwnerRow(), "NameCyrillicBG");
                    return;
                }
                break;
            case "BeneficialOwners":
                FocusHelper.ShowRow(BeneficialGrid, vm.BeneficialOwners.FirstOrDefault() ?? vm.AddBeneficialOwnerRow(), "NameCyrillicBG");
                return;
        }
        if (target is null)
        {
            // The whole company data: the first field that is missing on the tab.
            target = tab switch
            {
                ClientsViewModel.TabAddress => string.IsNullOrWhiteSpace(vm.City) ? CityBox : PhoneBox,
                ClientsViewModel.TabOwnership => GroupBox,
                ClientsViewModel.TabBank => BankGrid,
                _ => NameBox,
            };
            if (tab == ClientsViewModel.TabBank)
            {
                ShowField("BankAccounts");
                return;
            }
        }
        FocusHelper.Show(target);
    }
}
