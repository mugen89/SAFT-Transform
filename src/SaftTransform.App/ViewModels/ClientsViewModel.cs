using System.Collections;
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

/// <summary>A bank or payment account of the company in the grid: the IBAN, or an account number and its provider.</summary>
public sealed class BankAccountRow
{
    public string Iban { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string ProviderId { get; set; } = "";
    public string ProviderName { get; set; } = "";
    public string ProviderNameLatin { get; set; } = "";
    public string ProviderCountry { get; set; } = "";

    /// <summary>The stored account, whose other data (the provider's contacts) is kept.</summary>
    public BankAccount? Source { get; init; }

    public bool IsEmpty => (Iban + AccountNumber + AccountName + ProviderId + ProviderName + ProviderNameLatin).Trim().Length == 0;
}

/// <summary>
/// The clients (companies) and their data that no report contains: the SAF-T header (company, address, contact, bank
/// accounts, group and owners, the optional data included), which accounting software their exports come from, and the
/// settings used when their files are built. The editor has a tab for each part; a finding of the monthly file opens
/// the tab and the field it is about (<see cref="FieldTab"/>).
/// </summary>
public sealed partial class ClientsViewModel : ObservableObject
{
    public const int TabCompany = 0, TabAddress = 1, TabBank = 2, TabOwnership = 3, TabSettings = 4;

    private static readonly JsonSerializerOptions Json = new();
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

    public IReadOnlyList<CodeName> Regions => Picklists.Regions;

    public IReadOnlyList<CodeName> VatTaxTypes => Picklists.VatTaxTypes;

    public IReadOnlyList<CodeName> PartOfGroupList => Picklists.PartOfGroup;

    public IReadOnlyList<CodeName> AccountingBasisList => Picklists.AccountingBasis;

    public IReadOnlyList<CodeName> ProfileList => Picklists.Profiles;

    public ObservableCollection<BankAccountRow> BankAccounts { get; } = new();

    public ObservableCollection<BeneficialOwner> BeneficialOwners { get; } = new();

    public ObservableCollection<UltimateOwner> UltimateOwners { get; } = new();

    [ObservableProperty]
    private ClientRecord? _selected;

    partial void OnSelectedChanged(ClientRecord? value)
    {
        if (_loading || value is null) return;
        if (State.Client?.Id != value.Id) _ = SwitchAsync(value);
    }

    /// <summary>Another client chosen in the list: edits not saved are saved or dropped first; cancelled, the list shows the current client again.</summary>
    private async Task SwitchAsync(ClientRecord value)
    {
        if (await ClientSwitch.ToAsync(value)) return;
        _loading = true;
        try
        {
            Selected = State.Client;
        }
        finally
        {
            _loading = false;
        }
    }

    [ObservableProperty] private string? _dbPath;
    [ObservableProperty] private bool _dbPortable;
    [ObservableProperty] private string? _dbError;
    [ObservableProperty] private bool _hasClient;
    [ObservableProperty] private bool _isNew;
    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private int _selectedTab;

    // Company
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _eik = "";
    [ObservableProperty] private string _vatNumber = "";
    [ObservableProperty] private string _vatTaxType = "";
    [ObservableProperty] private string _accountingBasis = "A";
    [ObservableProperty] private string _profile = SourceWorkflow.Profile;
    [ObservableProperty] private string _notes = "";

    // Address
    [ObservableProperty] private string _street = "";
    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _building = "";
    [ObservableProperty] private string _additionalDetail = "";
    [ObservableProperty] private string _city = "";
    [ObservableProperty] private string _postalCode = "";
    [ObservableProperty] private string _region = "";
    [ObservableProperty] private string _country = "BG";

    // Contact
    [ObservableProperty] private string _firstName = "";
    [ObservableProperty] private string _lastName = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _email = "";
    [ObservableProperty] private string _fax = "";
    [ObservableProperty] private string _website = "";

    // Bank accounts and ownership
    [ObservableProperty] private string? _ibanProblem;
    [ObservableProperty] private string _partOfGroup = "";
    [ObservableProperty] private bool _needsUltimateOwners;
    [ObservableProperty] private string? _ownershipNote;

    // Settings for building
    [ObservableProperty] private string _outputFolder = "";
    [ObservableProperty] private bool _quantityOne;
    [ObservableProperty] private string _customerPrefixes = "";
    [ObservableProperty] private string _supplierPrefixes = "";
    [ObservableProperty] private string? _lastFolder;
    [ObservableProperty] private string? _missingText;

    partial void OnNameChanged(string value) => Touch();
    partial void OnEikChanged(string value) => Touch();
    partial void OnVatNumberChanged(string value) => Touch();
    partial void OnVatTaxTypeChanged(string value) => Touch();
    partial void OnProfileChanged(string value) => Touch();
    partial void OnNotesChanged(string value) => Touch();
    partial void OnStreetChanged(string value) => Touch();
    partial void OnNumberChanged(string value) => Touch();
    partial void OnBuildingChanged(string value) => Touch();
    partial void OnAdditionalDetailChanged(string value) => Touch();
    partial void OnCityChanged(string value) => Touch();
    partial void OnPostalCodeChanged(string value) => Touch();
    partial void OnRegionChanged(string value) => Touch();
    partial void OnCountryChanged(string value) => Touch();
    partial void OnFirstNameChanged(string value) => Touch();
    partial void OnLastNameChanged(string value) => Touch();
    partial void OnPhoneChanged(string value) => Touch();
    partial void OnEmailChanged(string value) => Touch();
    partial void OnFaxChanged(string value) => Touch();
    partial void OnWebsiteChanged(string value) => Touch();
    partial void OnAccountingBasisChanged(string value) => Touch();
    partial void OnOutputFolderChanged(string value) => Touch();
    partial void OnQuantityOneChanged(bool value) => Touch();
    partial void OnCustomerPrefixesChanged(string value) => Touch();
    partial void OnSupplierPrefixesChanged(string value) => Touch();

    partial void OnPartOfGroupChanged(string value)
    {
        Touch();
        UpdateOwnership();
    }

    private void Touch()
    {
        if (_loading) return;
        HasChanges = true;
        UpdateTexts();
    }

    /// <summary>Called by the page when a cell of the bank accounts or owners was edited, or a row added or removed.</summary>
    public void MarkChanged()
    {
        Touch();
        CheckIbans();
    }

    private static string Clean(string iban) => iban.Replace(" ", "").Replace(" ", "").ToUpperInvariant();

    private void CheckIbans()
    {
        var bad = BankAccounts.Select(b => Clean(b.Iban)).Where(i => i.Length > 0 && !Iban.IsValid(i)).ToList();
        IbanProblem = bad.Count == 0 ? null : Loc.Format("Cli_IbanInvalid", string.Join(", ", bad));
    }

    private static List<string> Prefixes(string text) =>
        text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json)!;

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
            var vat = h.Company.TaxRegistrations.FirstOrDefault();
            Name = c?.Name ?? "";
            Eik = c?.Eik ?? "";
            VatNumber = vat?.TaxRegistrationNumber ?? "";
            VatTaxType = vat?.TaxType ?? "";
            AccountingBasis = h.TaxAccountingBasis ?? "A";
            Profile = string.IsNullOrEmpty(c?.Profile) ? SourceWorkflow.Profile : c!.Profile;
            Notes = c?.Notes ?? "";
            Street = address?.StreetName ?? "";
            Number = address?.Number ?? "";
            Building = address?.Building ?? "";
            AdditionalDetail = address?.AdditionalAddressDetail ?? "";
            City = address?.City ?? "";
            PostalCode = address?.PostalCode ?? "";
            Region = address?.Region ?? "";
            Country = address?.Country ?? "BG";
            FirstName = contact?.ContactPerson?.FirstName ?? "";
            LastName = contact?.ContactPerson?.LastName ?? "";
            Phone = contact?.Telephone.FirstOrDefault() ?? "";
            Email = contact?.Email.FirstOrDefault() ?? "";
            Fax = contact?.Fax ?? "";
            Website = contact?.Website.FirstOrDefault() ?? "";
            BankAccounts.Clear();
            foreach (var b in h.Company.BankAccounts)
                BankAccounts.Add(new BankAccountRow
                {
                    Source = b,
                    Iban = b.IBANNumber ?? "",
                    AccountNumber = b.AccountNumber ?? "",
                    AccountName = b.AccountName ?? "",
                    ProviderId = b.SortCode?.RegistrationNumber ?? "",
                    ProviderName = b.SortCode?.Name ?? "",
                    ProviderNameLatin = b.SortCode?.NameLatin ?? "",
                    ProviderCountry = b.SortCode?.AddressCountry.FirstOrDefault() ?? "",
                });
            BeneficialOwners.Clear();
            foreach (var o in h.Ownership.BeneficialOwners) BeneficialOwners.Add(Copy(o));
            UltimateOwners.Clear();
            foreach (var o in h.Ownership.UltimateOwners) UltimateOwners.Add(Copy(o));
            PartOfGroup = h.Ownership.IsPartOfGroup ?? "";
            var o2 = c?.Options ?? new ClientOptions();
            OutputFolder = o2.OutputFolder ?? "";
            QuantityOne = o2.QuantityOneWhenUnknown;
            CustomerPrefixes = string.Join(", ", o2.CustomerAccountPrefixes);
            SupplierPrefixes = string.Join(", ", o2.SupplierAccountPrefixes);
            LastFolder = o2.LastFolder;
            HasChanges = false;
        }
        finally
        {
            _loading = false;
        }
        CheckIbans();
        UpdateOwnership();
        UpdateTexts();
    }

    private bool HasBankAccount => BankAccounts.Any(b => Clean(b.Iban).Length > 0 || b.AccountNumber.Trim().Length > 0);

    private static bool Filled(params string?[] values) => values.Any(v => !string.IsNullOrWhiteSpace(v) && v.Trim() != "00");

    private bool HasUltimateOwner => UltimateOwners.Any(u => Filled(u.NameCyrillicBG, u.NameCyrillicForeign, u.NameLatinForeign));

    /// <summary>Group 3 or 4 names the ultimate parents; 1, 2 and 5 report "00" for them.</summary>
    private void UpdateOwnership()
    {
        NeedsUltimateOwners = PartOfGroup.Trim() is "3" or "4";
        OwnershipNote = PartOfGroup.Trim() switch
        {
            "1" or "2" or "5" => Loc.Get("Cli_UltimateNotNeeded"),
            "" => Loc.Get("Cli_GroupFirst"),
            _ => null,
        };
    }

    private void UpdateTexts()
    {
        var missing = new List<string>();
        if (HasClient)
        {
            if (string.IsNullOrWhiteSpace(City)) missing.Add(Loc.Get("Cli_City"));
            if (!HasBankAccount) missing.Add(Loc.Get("Cli_BankAccountsShort"));
            if (string.IsNullOrWhiteSpace(PartOfGroup)) missing.Add(Loc.Get("Cli_PartOfGroup"));
            else if (NeedsUltimateOwners && !HasUltimateOwner) missing.Add(Loc.Get("Cli_UltimateShort"));
            if (string.IsNullOrWhiteSpace(Phone) && string.IsNullOrWhiteSpace(Email)) missing.Add(Loc.Get("Cli_Contact"));
        }
        MissingText = missing.Count == 0 ? null : Loc.Format("Cli_Missing", string.Join(", ", missing));
        UpdateOwnership();
    }

    /// <summary>
    /// The tab of a field of the company (the template's column keys, or BankAccounts, BeneficialOwners, UltimateOwners);
    /// for none, the first tab where mandatory data is missing.
    /// </summary>
    public int FieldTab(string? field) => field switch
    {
        null or "" => string.IsNullOrWhiteSpace(City) ? TabAddress
            : !HasBankAccount ? TabBank
            : string.IsNullOrWhiteSpace(PartOfGroup) || (NeedsUltimateOwners && !HasUltimateOwner) ? TabOwnership
            : string.IsNullOrWhiteSpace(Phone) && string.IsNullOrWhiteSpace(Email) ? TabAddress
            : TabCompany,
        "Name" or "RegistrationNumber" or "VatNumber" or "VatTaxType" or "TaxAccountingBasis" => TabCompany,
        "BankAccounts" => TabBank,
        "IsPartOfGroup" or "BeneficialOwners" or "UltimateOwners" => TabOwnership,
        "OutputFolder" => TabSettings,
        _ => TabAddress,
    };

    /// <summary>The form's values written into a copy of the stored client.</summary>
    private ClientRecord Collect()
    {
        var source = IsNew ? new ClientRecord() : State.Client ?? new ClientRecord();
        var c = Copy(source);
        c.Name = Name.Trim();
        c.Eik = Eik.Trim();
        c.Profile = Profile;
        c.Notes = Notes;
        var h = c.Header;
        h.Company.RegistrationNumber = c.Eik;
        h.Company.Name = c.Name;

        var vat = Blank(VatNumber)?.Replace(" ", "").ToUpperInvariant();
        var registration = h.Company.TaxRegistrations.FirstOrDefault();
        if (vat is null && registration is not null) h.Company.TaxRegistrations.Remove(registration);
        else if (vat is not null)
        {
            if (registration is null) h.Company.TaxRegistrations.Add(registration = new TaxRegistration());
            registration.TaxRegistrationNumber = vat;
            registration.TaxType = Blank(VatTaxType);
        }

        var address = h.Company.Addresses.FirstOrDefault();
        if (address is null && (City + Street + Number + PostalCode + Building + AdditionalDetail).Trim().Length > 0)
            h.Company.Addresses.Add(address = new Address());
        if (address is not null)
        {
            address.StreetName = Blank(Street);
            address.Number = Blank(Number);
            address.Building = Blank(Building);
            address.AdditionalAddressDetail = Blank(AdditionalDetail);
            address.City = Blank(City);
            address.PostalCode = Blank(PostalCode);
            address.Region = Blank(Region);
            address.Country = Blank(Country);
        }
        var contact = h.Company.Contacts.FirstOrDefault();
        if (contact is null && (FirstName + LastName + Phone + Email + Fax + Website).Trim().Length > 0)
            h.Company.Contacts.Add(contact = new Contact());
        if (contact is not null)
        {
            if (Blank(FirstName) is null && Blank(LastName) is null) contact.ContactPerson = null;
            else
            {
                contact.ContactPerson ??= new PersonName();
                contact.ContactPerson.FirstName = Blank(FirstName);
                contact.ContactPerson.LastName = Blank(LastName);
            }
            contact.Telephone = Blank(Phone) is { } phone ? new List<string> { phone } : new List<string>();
            contact.Email = Blank(Email) is { } email ? new List<string> { email } : new List<string>();
            contact.Fax = Blank(Fax);
            contact.Website = Blank(Website) is { } site ? new List<string> { site } : new List<string>();
        }

        var accounts = new List<BankAccount>();
        foreach (var r in BankAccounts.Where(r => !r.IsEmpty))
        {
            var b = r.Source is null ? new BankAccount() : Copy(r.Source);
            b.IBANNumber = Blank(Clean(r.Iban));
            b.AccountNumber = Blank(r.AccountNumber);
            b.AccountName = Blank(r.AccountName);
            if (Blank(r.ProviderId) is null && Blank(r.ProviderName) is null && Blank(r.ProviderNameLatin) is null && Blank(r.ProviderCountry) is null)
            {
                if (b.SortCode is { Contacts.Count: 0 }) b.SortCode = null;
            }
            else
            {
                b.SortCode ??= new SortCode();
                b.SortCode.RegistrationNumber = Blank(r.ProviderId);
                b.SortCode.Name = Blank(r.ProviderName);
                b.SortCode.NameLatin = Blank(r.ProviderNameLatin);
                b.SortCode.AddressCountry = Blank(r.ProviderCountry) is { } country ? new List<string> { country.ToUpperInvariant() } : new List<string>();
            }
            accounts.Add(b);
        }
        h.Company.BankAccounts = accounts;

        h.Ownership.IsPartOfGroup = Blank(PartOfGroup);
        h.Ownership.BeneficialOwners = BeneficialOwners.Where(o => Filled(o.NameCyrillicBG, o.EGN, o.NameLatinForeign, o.CountryForeign, o.CountryForeignCode))
            .Select(o => Trimmed(Copy(o))).ToList();
        h.Ownership.UltimateOwners = UltimateOwners.Where(o => Filled(o.NameCyrillicBG, o.UICBG, o.NameCyrillicForeign, o.NameLatinForeign, o.CountryForeign))
            .Select(o => Trimmed(Copy(o))).ToList();
        h.TaxAccountingBasis = Blank(AccountingBasis) ?? "A";
        c.Options.OutputFolder = Blank(OutputFolder);
        c.Options.QuantityOneWhenUnknown = QuantityOne;
        c.Options.CustomerAccountPrefixes = Prefixes(CustomerPrefixes);
        c.Options.SupplierAccountPrefixes = Prefixes(SupplierPrefixes);
        return c;
    }

    private static BeneficialOwner Trimmed(BeneficialOwner o)
    {
        o.NameCyrillicBG = Blank(o.NameCyrillicBG);
        o.EGN = Blank(o.EGN);
        o.NameLatinForeign = Blank(o.NameLatinForeign);
        o.CountryForeign = Blank(o.CountryForeign)?.ToUpperInvariant();
        o.CountryForeignCode = Blank(o.CountryForeignCode)?.ToUpperInvariant();
        return o;
    }

    private static UltimateOwner Trimmed(UltimateOwner o)
    {
        o.NameCyrillicBG = Blank(o.NameCyrillicBG);
        o.UICBG = Blank(o.UICBG);
        o.NameCyrillicForeign = Blank(o.NameCyrillicForeign);
        o.NameLatinForeign = Blank(o.NameLatinForeign);
        o.CountryForeign = Blank(o.CountryForeign)?.ToUpperInvariant();
        return o;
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
        SelectedTab = TabCompany;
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

    // ------------------------------------------------------------------ rows of the grids

    /// <summary>Adds an empty bank account and returns it (the page opens it for editing; it counts once it is filled in).</summary>
    public BankAccountRow AddBankAccountRow()
    {
        var row = new BankAccountRow();
        BankAccounts.Add(row);
        return row;
    }

    public UltimateOwner AddUltimateOwnerRow()
    {
        var row = new UltimateOwner();
        UltimateOwners.Add(row);
        return row;
    }

    public BeneficialOwner AddBeneficialOwnerRow()
    {
        var row = new BeneficialOwner();
        BeneficialOwners.Add(row);
        return row;
    }

    [RelayCommand]
    private void RemoveBankAccounts(IList? selected) => Remove(BankAccounts, selected);

    [RelayCommand]
    private void RemoveBeneficialOwners(IList? selected) => Remove(BeneficialOwners, selected);

    [RelayCommand]
    private void RemoveUltimateOwners(IList? selected) => Remove(UltimateOwners, selected);

    private void Remove<T>(ObservableCollection<T> list, IList? selected)
    {
        var rows = selected?.OfType<T>().ToList() ?? new List<T>();
        if (rows.Count == 0) return;
        foreach (var r in rows) list.Remove(r);
        MarkChanged();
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
            file.Header = Copy(State.Client!.Header);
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
            var c = Copy(client);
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
