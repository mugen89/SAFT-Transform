using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Building;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Model;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using Wpf.Ui.Controls;

namespace SaftTransform.App.ViewModels;

/// <summary>
/// The clients (companies) and their data that no report contains: SAF-T header (address, contact, bank accounts,
/// group), which accounting software their exports come from, and the settings used when their files are built.
/// </summary>
public sealed partial class ClientsViewModel : ObservableObject
{
    private bool _loading;

    public ClientsViewModel()
    {
        State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClientState.Client)) Show(State.Client);
        };
        Loc.Instance.LanguageChanged += (_, _) => UpdateTexts();
        if (State.EnsureLoaded(out var error))
        {
            DbPath = State.Db.Path;
            DbPortable = State.Db.IsPortable;
        }
        else DbError = error;
        Show(State.Client);
    }

    public ClientState State => ClientState.Current;

    public ObservableCollection<ClientRecord> Clients => State.Clients;

    public IReadOnlyList<CodeName> Countries => Picklists.Countries;

    public IReadOnlyList<CodeName> PartOfGroupList => Picklists.PartOfGroup;

    public IReadOnlyList<CodeName> AccountingBasisList => Picklists.AccountingBasis;

    public IReadOnlyList<CodeName> ProfileList => Picklists.Profiles;

    [ObservableProperty]
    private ClientRecord? _selected;

    partial void OnSelectedChanged(ClientRecord? value)
    {
        if (_loading || value is null) return;
        if (State.Client?.Id != value.Id) State.Client = value;
    }

    [ObservableProperty] private string? _dbPath;
    [ObservableProperty] private bool _dbPortable;
    [ObservableProperty] private string? _dbError;
    [ObservableProperty] private bool _hasClient;
    [ObservableProperty] private bool _isNew;
    [ObservableProperty] private bool _hasChanges;

    // Client
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _eik = "";
    [ObservableProperty] private string _profile = SourceWorkflow.Profile;
    [ObservableProperty] private string _notes = "";

    // Address
    [ObservableProperty] private string _street = "";
    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _city = "";
    [ObservableProperty] private string _postalCode = "";
    [ObservableProperty] private string _country = "BG";

    // Contact
    [ObservableProperty] private string _firstName = "";
    [ObservableProperty] private string _lastName = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _email = "";

    // Bank accounts and ownership
    [ObservableProperty] private string _ibans = "";
    [ObservableProperty] private string? _ibanProblem;
    [ObservableProperty] private string _partOfGroup = "";
    [ObservableProperty] private string _accountingBasis = "A";
    [ObservableProperty] private string? _ownersText;

    // Settings for building
    [ObservableProperty] private string _outputFolder = "";
    [ObservableProperty] private bool _quantityOne;
    [ObservableProperty] private string _customerPrefixes = "";
    [ObservableProperty] private string _supplierPrefixes = "";
    [ObservableProperty] private string? _lastFolder;
    [ObservableProperty] private string? _missingText;

    partial void OnNameChanged(string value) => Touch();
    partial void OnEikChanged(string value) => Touch();
    partial void OnProfileChanged(string value) => Touch();
    partial void OnNotesChanged(string value) => Touch();
    partial void OnStreetChanged(string value) => Touch();
    partial void OnNumberChanged(string value) => Touch();
    partial void OnCityChanged(string value) => Touch();
    partial void OnPostalCodeChanged(string value) => Touch();
    partial void OnCountryChanged(string value) => Touch();
    partial void OnFirstNameChanged(string value) => Touch();
    partial void OnLastNameChanged(string value) => Touch();
    partial void OnPhoneChanged(string value) => Touch();
    partial void OnEmailChanged(string value) => Touch();
    partial void OnPartOfGroupChanged(string value) => Touch();
    partial void OnAccountingBasisChanged(string value) => Touch();
    partial void OnOutputFolderChanged(string value) => Touch();
    partial void OnQuantityOneChanged(bool value) => Touch();
    partial void OnCustomerPrefixesChanged(string value) => Touch();
    partial void OnSupplierPrefixesChanged(string value) => Touch();

    partial void OnIbansChanged(string value)
    {
        Touch();
        var bad = IbanList(value).Where(i => !Iban.IsValid(i)).ToList();
        IbanProblem = bad.Count == 0 ? null : Loc.Format("Cli_IbanInvalid", string.Join(", ", bad));
    }

    private void Touch()
    {
        if (!_loading) HasChanges = true;
    }

    private static List<string> IbanList(string text) =>
        text.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(i => i.Replace(" ", "").ToUpperInvariant()).Where(i => i.Length > 0).Distinct().ToList();

    private static List<string> Prefixes(string text) =>
        text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    private void Show(ClientRecord? c)
    {
        _loading = true;
        try
        {
            Selected = c;
            HasClient = c is not null;
            IsNew = false;
            var h = c?.Header ?? new Header();
            var address = h.Company.Addresses.FirstOrDefault();
            var contact = h.Company.Contacts.FirstOrDefault();
            Name = c?.Name ?? "";
            Eik = c?.Eik ?? "";
            Profile = string.IsNullOrEmpty(c?.Profile) ? SourceWorkflow.Profile : c!.Profile;
            Notes = c?.Notes ?? "";
            Street = address?.StreetName ?? "";
            Number = address?.Number ?? "";
            City = address?.City ?? "";
            PostalCode = address?.PostalCode ?? "";
            Country = address?.Country ?? "BG";
            FirstName = contact?.ContactPerson?.FirstName ?? "";
            LastName = contact?.ContactPerson?.LastName ?? "";
            Phone = contact?.Telephone.FirstOrDefault() ?? "";
            Email = contact?.Email.FirstOrDefault() ?? "";
            Ibans = string.Join(Environment.NewLine, h.Company.BankAccounts.Select(b => b.IBANNumber).Where(i => !string.IsNullOrWhiteSpace(i)));
            PartOfGroup = h.Ownership.IsPartOfGroup ?? "";
            AccountingBasis = h.TaxAccountingBasis ?? "A";
            var o = c?.Options ?? new ClientOptions();
            OutputFolder = o.OutputFolder ?? "";
            QuantityOne = o.QuantityOneWhenUnknown;
            CustomerPrefixes = string.Join(", ", o.CustomerAccountPrefixes);
            SupplierPrefixes = string.Join(", ", o.SupplierAccountPrefixes);
            LastFolder = o.LastFolder;
            HasChanges = false;
        }
        finally
        {
            _loading = false;
        }
        UpdateTexts();
    }

    private void UpdateTexts()
    {
        var h = State.Client?.Header;
        OwnersText = h is null ? null : Loc.Format("Cli_Owners", h.Ownership.BeneficialOwners.Count, h.Ownership.UltimateOwners.Count);
        var missing = new List<string>();
        if (HasClient)
        {
            if (string.IsNullOrWhiteSpace(City)) missing.Add(Loc.Get("Cli_City"));
            if (IbanList(Ibans).Count == 0) missing.Add(Loc.Get("Cli_Ibans"));
            if (string.IsNullOrWhiteSpace(PartOfGroup)) missing.Add(Loc.Get("Cli_PartOfGroup"));
            if (string.IsNullOrWhiteSpace(Phone) && string.IsNullOrWhiteSpace(Email)) missing.Add(Loc.Get("Cli_Contact"));
        }
        MissingText = missing.Count == 0 ? null : Loc.Format("Cli_Missing", string.Join(", ", missing));
    }

    /// <summary>The form's values written into a copy of the stored client.</summary>
    private ClientRecord Collect()
    {
        var source = IsNew ? new ClientRecord() : State.Client ?? new ClientRecord();
        var c = JsonSerializer.Deserialize<ClientRecord>(JsonSerializer.Serialize(source))!;
        c.Name = Name.Trim();
        c.Eik = Eik.Trim();
        c.Profile = Profile;
        c.Notes = Notes;
        var h = c.Header;
        h.Company.RegistrationNumber = c.Eik;
        h.Company.Name = c.Name;
        var address = h.Company.Addresses.FirstOrDefault();
        if (address is null && (City.Trim().Length > 0 || Street.Trim().Length > 0))
            h.Company.Addresses.Add(address = new Address());
        if (address is not null)
        {
            address.StreetName = Blank(Street);
            address.Number = Blank(Number);
            address.City = Blank(City);
            address.PostalCode = Blank(PostalCode);
            address.Country = Blank(Country);
        }
        var contact = h.Company.Contacts.FirstOrDefault();
        if (contact is null && (FirstName + LastName + Phone + Email).Trim().Length > 0)
            h.Company.Contacts.Add(contact = new Contact());
        if (contact is not null)
        {
            contact.ContactPerson ??= new PersonName();
            contact.ContactPerson.FirstName = Blank(FirstName);
            contact.ContactPerson.LastName = Blank(LastName);
            contact.Telephone = Blank(Phone) is { } phone ? new List<string> { phone } : new List<string>();
            contact.Email = Blank(Email) is { } email ? new List<string> { email } : new List<string>();
        }
        var ibans = IbanList(Ibans);
        var kept = h.Company.BankAccounts.Where(b => b.IBANNumber is not null && ibans.Contains(b.IBANNumber.Replace(" ", "").ToUpperInvariant())).ToList();
        foreach (var iban in ibans.Where(i => kept.All(b => b.IBANNumber!.Replace(" ", "").ToUpperInvariant() != i)))
            kept.Add(new BankAccount { IBANNumber = iban });
        h.Company.BankAccounts = kept;
        h.Ownership.IsPartOfGroup = Blank(PartOfGroup);
        h.TaxAccountingBasis = Blank(AccountingBasis) ?? "A";
        c.Options.OutputFolder = Blank(OutputFolder);
        c.Options.QuantityOneWhenUnknown = QuantityOne;
        c.Options.CustomerAccountPrefixes = Prefixes(CustomerPrefixes);
        c.Options.SupplierAccountPrefixes = Prefixes(SupplierPrefixes);
        return c;
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [RelayCommand]
    private void New()
    {
        Show(null);
        _loading = true;
        HasClient = true;
        IsNew = true;
        Country = "BG";
        _loading = false;
        HasChanges = true;
        UpdateTexts();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (DbError is not null) return;
        if (Name.Trim().Length == 0)
        {
            Notifier.Warning(Loc.Get("Cli_NeedName"), Loc.Get("Cli_NeedNameText"));
            return;
        }
        var eik = Eik.Trim();
        if (!Core.Identifiers.Eik.IsValid(eik))
        {
            Notifier.Warning(Loc.Get("Cli_BadEik"), Loc.Format("Cli_BadEikText", eik));
            return;
        }
        var other = State.Clients.FirstOrDefault(c => c.Eik == eik && (IsNew || c.Id != State.Client?.Id));
        if (other is not null)
        {
            Notifier.Warning(Loc.Get("Cli_EikExists"), other.ToString());
            return;
        }
        try
        {
            var c = Collect();
            State.Db.SaveClient(c);
            HasChanges = false;
            State.Reload(c.Id);
            Show(State.Client);
            State.NotifyDataChanged();
            Notifier.Success(Loc.Get("Cli_Saved"), c.ToString());
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
        }
    }

    [RelayCommand]
    private void Undo() => Show(State.Client);

    [RelayCommand]
    private async Task DeleteAsync()
    {
        var c = State.Client;
        if (c is null || IsNew) return;
        var box = new MessageBox
        {
            Title = Loc.Get("Cli_DeleteTitle"),
            Content = new System.Windows.Controls.TextBlock { Text = Loc.Format("Cli_DeleteText", c), TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 480 },
            PrimaryButtonText = Loc.Get("Cli_DeleteConfirm"),
            CloseButtonText = Loc.Get("Common_Cancel"),
            IsSecondaryButtonEnabled = false,
        };
        if (await box.ShowDialogAsync() != MessageBoxResult.Primary) return;
        try
        {
            State.Db.DeleteClient(c.Id);
            State.Client = null;
            State.Reload();
            Show(State.Client);
            State.NotifyDataChanged();
            Notifier.Info(Loc.Get("Cli_Deleted"), c.ToString());
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
        }
    }

    [RelayCommand]
    private void BrowseOutput()
    {
        var f = Shell.PickFolder(Loc.Get("Cli_Output"), Blank(OutputFolder));
        if (f is not null) OutputFolder = f;
    }

    [RelayCommand]
    private void OpenDbFolder() => Shell.ShowInFolder(DbPath);

    /// <summary>Writes the client's header into the program's Excel template, to fill in the owners and the rest in Excel.</summary>
    [RelayCommand]
    private async Task ExportHeaderAsync()
    {
        if (State.Client is not { } client || IsNew) return;
        if (HasChanges) await SaveAsync();
        var path = Shell.SaveFile(Shell.ExcelFilter, $"{client.Eik}_header.xlsx", Loc.Get("Cli_ExportHeader"), client.Options.LastFolder);
        if (path is null) return;
        try
        {
            var file = new AuditFile { ReportType = ReportType.Monthly };
            file.Header = JsonSerializer.Deserialize<Header>(JsonSerializer.Serialize(State.Client!.Header))!;
            ExcelExporter.Save(file, path);
            Notifier.Success(Loc.Get("Cli_HeaderExported"), Path.GetFileName(path));
            Shell.Open(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    /// <summary>Takes the header (company, address, contacts, bank accounts, owners) from a filled Excel template.</summary>
    [RelayCommand]
    private async Task ImportHeaderAsync()
    {
        if (State.Client is not { } client || IsNew) return;
        var path = Shell.PickFile(Shell.SourceFilter, Loc.Get("Cli_ImportHeader"), client.Options.LastFolder);
        if (path is null) return;
        try
        {
            var load = await Task.Run(() => ReportBuilder.Load(path));
            var header = load.File.Header;
            var eik = header.Company.RegistrationNumber?.Trim();
            if (!string.IsNullOrEmpty(eik) && eik != client.Eik)
            {
                await Shell.ShowErrorAsync(Loc.Get("Cli_HeaderOther"), Loc.Format("Cli_HeaderOtherText", eik, client));
                return;
            }
            var c = JsonSerializer.Deserialize<ClientRecord>(JsonSerializer.Serialize(client))!;
            header.Company.RegistrationNumber = client.Eik;
            if (string.IsNullOrWhiteSpace(header.Company.Name)) header.Company.Name = client.Name;
            header.SelectionCriteria = new SelectionCriteria();
            header.AuditFileDateCreated = null;
            header.HeaderComment = null;
            c.Header = header;
            State.Db.SaveClient(c);
            State.Reload(c.Id);
            Show(State.Client);
            State.NotifyDataChanged();
            Notifier.Success(Loc.Get("Cli_HeaderImported"), Loc.Format("Cli_Owners", header.Ownership.BeneficialOwners.Count, header.Ownership.UltimateOwners.Count));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    [RelayCommand]
    private static void GoImport() => Navigator.Go(typeof(Views.SoftwareA.SaImportPage));
}
