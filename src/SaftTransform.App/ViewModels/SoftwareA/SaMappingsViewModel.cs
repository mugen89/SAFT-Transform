using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;
using Wpf.Ui.Controls;

namespace SaftTransform.App.ViewModels.SoftwareA;

/// <summary>
/// An account in the grid: the stored row, why it has its NRA account and how sure that is
/// (<see cref="AccountAdvice.Why"/>), what looks wrong about it (<see cref="AccountAdvice"/>) and the last AI answer for
/// it. A value changed here makes the row the user's choice when saved; a copy or an AI answer marks it as such.
/// </summary>
public sealed class AccountRow : ObservableObject, ISheetRow
{
    private MappingWhy? _why;
    private string? _doubt;

    public AccountRow(AccountMap a) => A = a;

    public AccountMap A { get; }

    /// <summary>The origin the row gets when saved (<see cref="AccountOrigins"/>); null = as it was.</summary>
    public string? NewOrigin { get; set; }

    public string Account => A.Account;

    public string Name => A.Name;

    public string NraAccount
    {
        get => A.NraAccount;
        set => Set(value, v => A.NraAccount = v.Trim(), A.NraAccount);
    }

    public string AccountType
    {
        get => A.AccountType;
        set => Set(value, v => A.AccountType = v, A.AccountType);
    }

    public string Analytics
    {
        get => A.Analytics;
        set => Set(value, v => A.Analytics = v, A.Analytics);
    }

    public string Currency
    {
        get => A.Currency;
        set => Set(value, v => A.Currency = v, A.Currency);
    }

    public string QuantityMeaning
    {
        get => A.QuantityMeaning;
        set => Set(value, v => A.QuantityMeaning = v, A.QuantityMeaning);
    }

    /// <summary>Confirming does not make the row the user's choice: the reason of the program's proposal stays shown.</summary>
    public bool Confirmed
    {
        get => A.Confirmed;
        set
        {
            if (A.Confirmed == value) return;
            A.Confirmed = value;
            Changed();
        }
    }

    public string Origin => NewOrigin ?? A.Origin;

    /// <summary>The account's balances in the month built for the client (debit minus credit), for the check of their side; null without a build.</summary>
    public (decimal Open, decimal Close)? Balance { get; set; }

    /// <summary>The month of <see cref="Balance"/> ("01.2026").</summary>
    public string? BalanceMonth { get; set; }

    private MappingWhy WhyInfo => _why ??= AccountAdvice.Why(A, ReferenceData.Current, NewOrigin);

    public MappingCertainty Certainty => WhyInfo.Certainty;

    /// <summary>The word of the certainty for the "Why" column; "Doubtful" when something looks wrong.</summary>
    public string CertaintyWord => HasDoubt ? Loc.Get("SaAcc_Doubtful") : Loc.Get("SaAcc_Certainty" + Certainty);

    /// <summary>Why the row has its NRA account; what looks wrong instead, when something does.</summary>
    public string WhyText => HasDoubt ? Doubt : WhyInfo.Text(Loc.Instance.IsBulgarian);

    /// <summary>The why column as one text: what a copy of its cell gives.</summary>
    public string WhyLine => WhyText.Length == 0 ? CertaintyWord : $"{CertaintyWord} — {WhyText}";

    /// <summary>Why, and what looks wrong, for the tooltip.</summary>
    public string WhyTip => HasDoubt ? $"{WhyInfo.Text(Loc.Instance.IsBulgarian)}\n⚠ {Doubt}" : WhyInfo.Text(Loc.Instance.IsBulgarian);

    /// <summary>What looks wrong about the mapping (<see cref="AccountAdvice"/>), "" when nothing does.</summary>
    public string Doubt => _doubt ??= Doubts();

    public bool HasDoubt => Doubt.Length > 0;

    /// <summary>To check by hand: a guess, no NRA account, or something that looks wrong.</summary>
    public bool ToCheck => Certainty is MappingCertainty.Guess or MappingCertainty.None || HasDoubt;

    private string Doubts()
    {
        var words = new List<string>();
        if (AccountAdvice.ClassMismatch(A, ReferenceData.Current) is { } c)
            words.Add(Loc.Format("SaAcc_DoubtClass", c.Account, Loc.Pick(AccountAdvice.ClassName(c.Account).Bg, AccountAdvice.ClassName(c.Account).En),
                c.Nra, Loc.Pick(AccountAdvice.ClassName(c.Nra).Bg, AccountAdvice.ClassName(c.Nra).En)));
        if (AccountAdvice.PartyMismatch(A) is { } p)
            words.Add(Loc.Get(A.Analytics == Core.Storage.Analytics.Customers ? "SaAcc_DoubtCustomers" : "SaAcc_DoubtSuppliers") + " " + Loc.Get("SaAcc_Doubt" + p));
        if (Balance is { } b && AccountAdvice.WrongSide(AccountAdvice.TypeOf(A), b.Open, b.Close) is { } side)
            words.Add(Loc.Format(side.Balance < 0 ? "SaAcc_DoubtCredit" : "SaAcc_DoubtDebit", BalanceMonth ?? "", Math.Abs(side.Balance)));
        return string.Join(" · ", words);
    }

    /// <summary>The proposal of the last AI import for this account (applied or not); not stored.</summary>
    public AiAccountRow? AiProposal { get; private set; }

    public bool HasAi => AiProposal is not null;

    public AiCertainty Ai => AiProposal?.Certainty ?? AiCertainty.None;

    public string AiWord => AiProposal is null ? "" : Ai switch
    {
        AiCertainty.High => Loc.Get("SaAi_High"),
        AiCertainty.Medium => Loc.Get("SaAi_Medium"),
        AiCertainty.Low => Loc.Get("SaAi_Low"),
        _ => Loc.Get("SaAi_NotRated"),
    };

    /// <summary>Not applied, the user decides; the AI's account when it was not applied; its note or question and its other accounts.</summary>
    public string AiNote => AiProposal is not { } a ? "" : string.Join(" · ", new[]
    {
        a.Apply ? "" : Loc.Get("SaAi_NotApplied"),
        !a.Apply && a.NraAccount.Length > 0 && a.NraAccount != A.NraAccount ? Loc.Format("SaAcc_AiProposes", a.NraAccount) : "",
        a.Note,
        a.Alternatives.Length > 0 ? Loc.Format("SaAi_Others", a.Alternatives) : "",
    }.Where(t => t.Length > 0));

    public void SetAi(AiAccountRow? proposal)
    {
        AiProposal = proposal;
        Changed();
    }

    /// <summary>Puts values in from outside the grid (the NRA account search, a copy, an AI answer) as the given origin.</summary>
    public void Take(string origin, Action<AccountMap> change)
    {
        change(A);
        NewOrigin = origin;
        Changed();
    }

    // An undo in the grid gives the row back who chose its mapping (a cell changed makes it the user's choice).
    object? ISheetRow.State => NewOrigin;

    void ISheetRow.Restore(object? state)
    {
        NewOrigin = state as string;
        Changed();
    }

    /// <summary>Tells the grid that every cell of the row may have changed.</summary>
    public void Changed()
    {
        _why = null;
        _doubt = null;
        OnPropertyChanged(string.Empty);
    }

    private void Set(string? value, Action<string> set, string old)
    {
        value ??= "";
        if (value == old) return;
        set(value);
        NewOrigin = AccountOrigins.User;
        Changed();
    }
}

/// <summary>A party in the grid: the stored record, how it appears in the reports and the SAF-T ID it gets.</summary>
public sealed class PartyRow
{
    public PartyRow(PartyRecord p, string keys)
    {
        P = p;
        Keys = keys;
    }

    public PartyRecord P { get; }

    public string Keys { get; }

    public string SaftIdUsed => ClientMaps.SaftId(P) ?? ClientMaps.InternalId(P);

    public bool Related
    {
        get => P.Related == "Y";
        set => P.Related = value ? "Y" : "N";
    }

    public bool Incomplete => P.City.Trim().Length == 0 || P.Country.Trim().Length == 0;
}

/// <summary>
/// A product in the grid: the stored record, what it still lacks for the NRA file and the name of its CN code.
/// Choosing services fills in CN code 00000000 and the unit "piece" where they are empty.
/// </summary>
public sealed class ProductRow : ObservableObject
{
    public ProductRow() : this(new ProductMap()) { }

    public ProductRow(ProductMap p) => P = p;

    public ProductMap P { get; }

    public string ProductCode
    {
        get => P.ProductCode;
        set => Set(value, v => P.ProductCode = v, P.ProductCode);
    }

    public string Account
    {
        get => P.Account;
        set => Set(value, v => P.Account = v, P.Account);
    }

    public string Description
    {
        get => P.Description;
        set => Set(value, v => P.Description = v, P.Description);
    }

    public string GoodsServices
    {
        get => P.GoodsServices;
        set => Set(value, v => P.GoodsServices = v, P.GoodsServices);
    }

    public string CnCode
    {
        get => P.CnCode;
        set => Set(ProductNeeds.CleanCn(value), v => P.CnCode = v, P.CnCode);
    }

    public string Uom
    {
        get => P.Uom;
        set => Set(value, v => P.Uom = v, P.Uom);
    }

    public string ProductGroup
    {
        get => P.ProductGroup;
        set => Set(value, v => P.ProductGroup = v, P.ProductGroup);
    }

    /// <summary>The product lacks something the NRA file needs (see <see cref="Missing"/>).</summary>
    public bool ToFill => ProductNeeds.Missing(P, ReferenceData.Current).Count > 0;

    /// <summary>What the product lacks, by the names of the grid's columns ("CN code, Unit").</summary>
    public string Missing => string.Join(", ", ProductNeeds.Missing(P, ReferenceData.Current).Select(f => Loc.Get(f switch
    {
        nameof(ProductMap.Description) => "SaMap_ColDescription",
        nameof(ProductMap.CnCode) => "SaMap_ColCn",
        _ => "SaMap_ColUnit",
    })));

    /// <summary>The name of the CN code: its heading and its own name in the NRA list.</summary>
    public string CnName => P.CnCode.Trim() switch
    {
        "" => "",
        ProductNeeds.ServiceCn => Loc.Get("SaMap_CnServices"),
        "0" => Loc.Get("SaMap_CnOutside"),
        var c => CnSearch.Get(ReferenceData.Current, c)?.Text ?? Loc.Get("SaMap_CnUnknown"),
    };

    /// <summary>The proposal of the last AI import for this product (applied or not); not stored.</summary>
    public AiProductRow? AiProposal { get; private set; }

    public bool HasAi => AiProposal is not null;

    /// <summary>How sure the AI was (<see cref="AiCertainty.None"/> without a proposal).</summary>
    public AiCertainty Ai => AiProposal?.Certainty ?? AiCertainty.None;

    /// <summary>"High", "Medium", "Low" or "not rated", for the AI column.</summary>
    public string AiWord => AiProposal is null ? "" : Ai switch
    {
        AiCertainty.High => Loc.Get("SaAi_High"),
        AiCertainty.Medium => Loc.Get("SaAi_Medium"),
        AiCertainty.Low => Loc.Get("SaAi_Low"),
        _ => Loc.Get("SaAi_NotRated"),
    };

    /// <summary>Not applied, the user decides; then the AI's note or question and its other possible codes.</summary>
    public string AiNote => AiProposal is not { } a ? "" : string.Join(" · ", new[]
    {
        a.Apply ? "" : Loc.Get("SaAi_NotApplied"),
        a.Note,
        a.Alternatives.Length > 0 ? Loc.Format("SaAi_Others", a.Alternatives) : "",
    }.Where(t => t.Length > 0));

    /// <summary>The first 8-digit code the AI offered (its code, else the first of the others): where the CN search starts.</summary>
    public string? AiCandidate => AiProposal is not { } a ? null :
        new[] { a.CnCode }.Concat(System.Text.RegularExpressions.Regex.Matches(a.Alternatives, @"(?<!\d)\d{8}(?!\d)").Select(m => m.Value))
            .FirstOrDefault(c => c.Length == 8 && c != ProductNeeds.ServiceCn && ReferenceData.Current.Contains(ListNames.CnCodes, c));

    public void SetAi(AiProductRow? proposal)
    {
        AiProposal = proposal;
        Changed();
    }

    /// <summary>
    /// Puts a CN code in (and a unit, when one is given): 00000000 makes the product a service, another code goods; the
    /// defaults of a service follow.
    /// </summary>
    public void ApplyCn(string code, string? unit)
    {
        P.CnCode = code;
        if (code == ProductNeeds.ServiceCn) P.GoodsServices = "02";
        else if (code != "0") P.GoodsServices = "01";
        if (!string.IsNullOrEmpty(unit)) P.Uom = unit;
        ProductNeeds.FillDefaults(P);
        Changed();
    }

    /// <summary>Tells the grid that every cell of the row may have changed.</summary>
    public void Changed() => OnPropertyChanged(string.Empty);

    private void Set(string? value, Action<string> set, string old)
    {
        value ??= "";
        if (value == old) return;
        set(value);
        // A service gets CN code 00000000 and a unit where it has none (or a typed 00000000 makes it a service).
        ProductNeeds.FillDefaults(P);
        Changed();
    }
}

/// <summary>A VAT ledger column with its default tax code and the client's override.</summary>
public sealed class VatColumnRow : INotifyPropertyChanged
{
    private string _override;

    public VatColumnRow(bool sales, VatColumn column, string overrideCode)
    {
        Sales = sales;
        Column = column;
        _override = overrideCode;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Sales { get; }

    public VatColumn Column { get; }

    public string Side => Loc.Get(Sales ? "SaMap_Sales" : "SaMap_Purchases");

    public string Number => Column.Column;

    public string Description => Loc.Pick(Column.DescriptionBg, Column.DescriptionEn);

    public string Role => Column.Role.ToString();

    public string DefaultCode => Column.TaxCode ?? "";

    public string Override
    {
        get => _override;
        set
        {
            if (_override == value) return;
            _override = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Override)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Confirmation)));
        }
    }

    public string Key => $"{(Sales ? "sales" : "purchases")}:{Column.Column}";

    /// <summary>"Not confirmed (Q1)" while the column's default code is in question and the client has no code of its own.</summary>
    public string Confirmation =>
        OpenQuestions.UnconfirmedColumns.Contains(Key) && (Override ?? "").Trim().Length == 0 ? Loc.Get("SaMap_NotConfirmed") : "";
}

/// <summary>
/// Software A, step 2: what the reports do not say — the NRA account of every account, the parties' identification
/// and addresses, the products, the tax codes of the VAT ledger columns — and the decisions taken on findings.
/// Edited in the grids or in the Excel workbooks.
/// </summary>
public sealed partial class SaMappingsViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new();
    private readonly Dictionary<string, string> _accountSnapshot = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _partySnapshot = new();
    private readonly Dictionary<string, string> _productSnapshot = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ProductRow> _storedProducts = new();
    private bool _saving;

    public SaMappingsViewModel()
    {
        ClientState.Current.EnsureLoaded(out _);
        AccountsView = new ListCollectionView(Accounts) { Filter = AccountFilter };
        PartiesView = new ListCollectionView(Parties) { Filter = PartyFilter };
        ProductsView = new ListCollectionView(Products) { Filter = ProductFilter };
        ClientState.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ClientState.Client)) return;
            if (HasChanges) Notifier.Warning(Loc.Get("SaMap_Discarded"), Loc.Get("SaMap_DiscardedText"));
            Load();
        };
        ClientState.Current.DataChanged += (_, _) =>
        {
            if (!_saving) Load();
        };
        // The balances of the month built: the check of their side follows a new build.
        SaState.Current.BuildChanged += (_, _) => UpdateBalances();
        Loc.Instance.LanguageChanged += (_, _) => Load();
        Load();
    }

    public IReadOnlyList<CodeName> NraAccounts => Picklists.NraAccounts;
    public IReadOnlyList<CodeName> AccountTypes => Picklists.AccountTypes;
    public IReadOnlyList<CodeName> AnalyticsList => Picklists.Analytics;
    public IReadOnlyList<CodeName> QuantityMeanings => Picklists.QuantityMeanings;
    public IReadOnlyList<CodeName> Countries => Picklists.Countries;
    public IReadOnlyList<CodeName> Units => Picklists.Units;
    public IReadOnlyList<CodeName> ProductUnits => Picklists.ProductUnits;
    public IReadOnlyList<CodeName> GoodsServices => Picklists.GoodsServices;
    public IReadOnlyList<CodeName> VatCodes => Picklists.VatCodes;

    public ObservableCollection<AccountRow> Accounts { get; } = new();
    public ObservableCollection<PartyRow> Parties { get; } = new();
    public ObservableCollection<ProductRow> Products { get; } = new();
    public ObservableCollection<VatColumnRow> VatColumns { get; } = new();
    public ObservableCollection<Resolution> Decisions { get; } = new();

    public ICollectionView AccountsView { get; }

    /// <summary>The accounts as stored (with the changes not saved yet).</summary>
    public List<AccountMap> AccountMaps => Accounts.Select(r => r.A).ToList();
    public ICollectionView PartiesView { get; }
    public ICollectionView ProductsView { get; }

    [ObservableProperty] private bool _hasClient;
    [ObservableProperty] private string? _clientText;
    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string? _dbError;

    [ObservableProperty] private string _accountSearch = "";
    [ObservableProperty] private bool _accountsToReview;
    [ObservableProperty] private string? _accountsSummary;

    /// <summary>Only the accounts to check by hand: a guess, no NRA account, or something that looks wrong (<see cref="AccountRow.ToCheck"/>).</summary>
    [ObservableProperty] private bool _accountsToCheck;
    [ObservableProperty] private string _partySearch = "";
    [ObservableProperty] private bool _partiesIncomplete;
    [ObservableProperty] private string? _partiesSummary;
    [ObservableProperty] private string? _productsSummary;
    [ObservableProperty] private string _productSearch = "";
    [ObservableProperty] private bool _productsToFill;

    /// <summary>The proposals of the last AI import, by product code: shown until another client is chosen.</summary>
    private readonly Dictionary<string, AiProductRow> _ai = new(StringComparer.OrdinalIgnoreCase);
    private long? _aiClient;

    /// <summary>An AI import was made for this client: the AI column and its filter are shown.</summary>
    [ObservableProperty] private bool _hasAiNotes;

    /// <summary>Only the products of the last AI import are shown.</summary>
    [ObservableProperty] private bool _productsFromAi;

    /// <summary>The answers of the last AI import for the accounts, by account: shown until another client is chosen.</summary>
    private readonly Dictionary<string, AiAccountRow> _aiAccounts = new(StringComparer.Ordinal);
    private long? _aiAccountsClient;

    /// <summary>An AI import of the accounts was made for this client: its column and filter are shown.</summary>
    [ObservableProperty] private bool _hasAccountAiNotes;

    /// <summary>Only the accounts of the last AI import are shown.</summary>
    [ObservableProperty] private bool _accountsFromAi;

    partial void OnAccountSearchChanged(string value) => AccountsView.Refresh();
    partial void OnAccountsToReviewChanged(bool value) => AccountsView.Refresh();
    partial void OnAccountsToCheckChanged(bool value) => AccountsView.Refresh();
    partial void OnAccountsFromAiChanged(bool value) => AccountsView.Refresh();
    partial void OnPartySearchChanged(string value) => PartiesView.Refresh();
    partial void OnPartiesIncompleteChanged(bool value) => PartiesView.Refresh();
    partial void OnProductSearchChanged(string value) => RefreshProducts();
    partial void OnProductsToFillChanged(bool value) => RefreshProducts();
    partial void OnProductsFromAiChanged(bool value) => RefreshProducts();

    /// <summary>Called by the page when a cell was edited.</summary>
    public void MarkChanged() => HasChanges = true;

    private bool AccountFilter(object o)
    {
        var a = (AccountRow)o;
        if (AccountsFromAi && !a.HasAi) return false;
        if (AccountsToReview && a.Confirmed && a.NraAccount.Length > 0) return false;
        if (AccountsToCheck && !a.ToCheck) return false;
        var q = AccountSearch.Trim();
        return q.Length == 0 || a.Account.StartsWith(q, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               a.NraAccount.StartsWith(q, StringComparison.OrdinalIgnoreCase);
    }

    private bool PartyFilter(object o)
    {
        var r = (PartyRow)o;
        if (PartiesIncomplete && !r.Incomplete) return false;
        var q = PartySearch.Trim();
        return q.Length == 0 || r.P.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.P.Registration.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               r.P.Vat.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Keys.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private bool ProductFilter(object o)
    {
        var r = (ProductRow)o;
        if (ProductsFromAi && !r.HasAi) return false;
        // A row added here stays in view: it is being filled in.
        if (!_storedProducts.Contains(r)) return true;
        if (ProductsToFill && !r.ToFill && !(ProductsFromAi && r.HasAi)) return false;
        var q = ProductSearch.Trim();
        return q.Length == 0 || r.ProductCode.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Account.StartsWith(q, StringComparison.OrdinalIgnoreCase) ||
               r.Description.Contains(q, StringComparison.OrdinalIgnoreCase) || r.CnCode.StartsWith(q, StringComparison.Ordinal);
    }

    /// <summary>Filters the products again (a row being edited or added is committed first: the view cannot refresh during an edit).</summary>
    private void RefreshProducts()
    {
        EndProductEdit();
        ProductsView.Refresh();
    }

    private void EndProductEdit()
    {
        if (ProductsView is not IEditableCollectionView edit) return;
        if (edit.IsAddingNew) edit.CommitNew();
        if (edit.IsEditingItem) edit.CommitEdit();
    }

    private static string Snap<T>(T value) => JsonSerializer.Serialize(value, Json);

    /// <summary>Reads the current client's data again (unsaved edits are dropped).</summary>
    public void Load()
    {
        EndProductEdit();
        Accounts.Clear();
        Parties.Clear();
        Products.Clear();
        VatColumns.Clear();
        Decisions.Clear();
        _accountSnapshot.Clear();
        _partySnapshot.Clear();
        _productSnapshot.Clear();
        _storedProducts.Clear();
        HasChanges = false;
        var client = ClientState.Current.Client;
        HasClient = client is not null;
        ClientText = client?.ToString();
        if (client is null)
        {
            _ai.Clear();
            _aiAccounts.Clear();
            HasAiNotes = ProductsFromAi = false;
            HasAccountAiNotes = AccountsFromAi = false;
            return;
        }
        if (!ClientState.Current.TryOpen(out var error))
        {
            DbError = error;
            return;
        }
        var data = ClientState.Current.Db.Load(client.Id);
        if (_aiAccountsClient != client.Id)
        {
            _aiAccounts.Clear();
            _aiAccountsClient = null;
        }
        foreach (var a in data.Accounts)
        {
            var row = new AccountRow(a);
            if (_aiAccounts.TryGetValue(a.Account, out var answer)) row.SetAi(answer);
            Accounts.Add(row);
            _accountSnapshot[a.Account] = Snap(a);
        }
        SetBalances();
        HasAccountAiNotes = _aiAccounts.Count > 0;
        if (!HasAccountAiNotes) AccountsFromAi = false;
        var keys = data.PartyKeys.ToLookup(k => k.PartyId);
        foreach (var p in data.Parties.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var shown = string.Join("; ", keys[p.Id].Where(k => k.Kind != PartyKinds.Name).Select(k => k.Kind == PartyKinds.Sub ? k.Key : $"ID {k.Key}"));
            Parties.Add(new PartyRow(p, shown));
            _partySnapshot[p.Id] = Snap(p);
        }
        if (_aiClient != client.Id)
        {
            _ai.Clear();
            _aiClient = null;
        }
        foreach (var p in data.Products)
        {
            var row = new ProductRow(p);
            if (_ai.TryGetValue(p.ProductCode.Trim(), out var proposal)) row.SetAi(proposal);
            Products.Add(row);
            _storedProducts.Add(row);
            _productSnapshot[p.ProductCode] = Snap(p);
        }
        HasAiNotes = _ai.Count > 0;
        if (!HasAiNotes) ProductsFromAi = false;
        foreach (var sales in new[] { true, false })
            foreach (var c in VatColumnsFor(sales))
                VatColumns.Add(new VatColumnRow(sales, c, data.Client.Options.TaxCodes.GetValueOrDefault($"{(sales ? "sales" : "purchases")}:{c.Column}") ?? ""));
        foreach (var r in data.Resolutions.OrderByDescending(r => r.CreatedUtc)) Decisions.Add(r);
        AccountsView.Refresh();
        PartiesView.Refresh();
        RefreshProducts();
        UpdateSummaries();
        HasChanges = false;
    }

    /// <summary>The ledger columns that carry amounts with a tax meaning (totals are left out).</summary>
    private static IEnumerable<VatColumn> VatColumnsFor(bool sales) => Core.Sources.SoftwareA.VatColumns.Defaults(sales).Where(c => c.Role != VatColumnRole.Vat);

    /// <summary>
    /// The balances of the month built for the client on each account's row (debit minus credit), for the check of their
    /// side; none without a build for the client.
    /// </summary>
    private void SetBalances()
    {
        var build = SaState.Current.Build;
        var client = ClientState.Current.Client;
        var accounts = build is not null && client is not null && SaState.Current.ClientId == client.Id
            ? build.Assembled.File.MasterFiles.GeneralLedgerAccounts.Where(g => !string.IsNullOrEmpty(g.TaxpayerAccountID))
                .GroupBy(g => g.TaxpayerAccountID!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal)
            : null;
        var month = build is null ? null : $"{build.Assembled.Month:00}.{build.Assembled.Year}";
        foreach (var row in Accounts)
        {
            row.Balance = accounts?.GetValueOrDefault(row.Account) is { } g
                ? ((g.OpeningDebitBalance ?? 0m) - (g.OpeningCreditBalance ?? 0m), (g.ClosingDebitBalance ?? 0m) - (g.ClosingCreditBalance ?? 0m))
                : null;
            row.BalanceMonth = month;
            row.Changed();
        }
    }

    /// <summary>A new build: the balances of the rows follow it (unsaved changes are kept).</summary>
    private void UpdateBalances()
    {
        SetBalances();
        if (AccountsToCheck) AccountsView.Refresh();
        UpdateSummaries();
    }

    internal void UpdateSummaries()
    {
        AccountsSummary = Loc.Format("SaMap_AccountsSummary", Accounts.Count, Accounts.Count(a => !a.Confirmed), Accounts.Count(a => a.NraAccount.Length == 0),
            Accounts.Count(a => a.ToCheck));
        PartiesSummary = Loc.Format("SaMap_PartiesSummary", Parties.Count, Parties.Count(p => p.Incomplete), Parties.Count(p => ClientMaps.SaftId(p.P) is null));
        var products = Products.Where(p => p.ProductCode.Trim().Length > 0).ToList();
        ProductsSummary = Loc.Format("SaMap_ProductsSummary", products.Count, products.Count(p => p.ToFill));
    }

    [RelayCommand]
    private void Undo() => Load();

    [RelayCommand]
    private async Task SaveAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null) return;
        var problems = new List<string>();
        var comesBack = new List<string>();
        var db = ClientState.Current.Db;
        try
        {
            _saving = true;
            // Accounts: a changed row takes its new origin (the user's choice, a copy, an AI's answer); confirming keeps the old one.
            var accounts = Accounts.Where(r => !_accountSnapshot.TryGetValue(r.Account, out var old) || old != Snap(r.A)).ToList();
            foreach (var r in accounts.Where(r => r.NewOrigin is not null)) r.A.Origin = r.NewOrigin!;
            db.SaveAccounts(client.Id, accounts.Select(r => r.A).ToList());

            // Parties.
            var parties = Parties.Select(r => r.P).Where(p => !_partySnapshot.TryGetValue(p.Id, out var old) || old != Snap(p)).ToList();
            foreach (var p in parties)
            {
                p.Country = p.Country.Trim().ToUpperInvariant();
                if (p.SaftId.Length > 0 && Core.Identifiers.PartyId.Check(p.SaftId) is { IsValid: false } bad)
                    problems.Add($"{p.Name}: SAF-T ID „{p.SaftId}“ — {Loc.Pick(bad.ProblemBg, bad.ProblemEn)}");
            }
            var savedParties = db.SaveParties(client.Id, parties);
            comesBack.AddRange(savedParties.ComesBack.Select(p => p.Name));

            // Products: rows without a code are dropped; a code that disappeared is deleted.
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var products = new List<ProductMap>();
            foreach (var p in Products.Select(r => r.P))
            {
                p.ProductCode = p.ProductCode.Trim();
                if (p.ProductCode.Length == 0 || p.ProductCode == "0") continue;
                if (!codes.Add(p.ProductCode))
                {
                    problems.Add(Loc.Format("SaMap_ProductDup", p.ProductCode));
                    continue;
                }
                if (!_productSnapshot.TryGetValue(p.ProductCode, out var old) || old != Snap(p)) products.Add(p);
            }
            foreach (var gone in _productSnapshot.Keys.Where(k => !codes.Contains(k)).ToList()) db.DeleteProduct(client.Id, gone);
            db.SaveProducts(client.Id, products);

            // VAT ledger columns and their tax codes.
            var stored = db.Client(client.Id) ?? client;
            var taxCodes = VatColumns.Where(v => v.Override.Trim().Length > 0).ToDictionary(v => v.Key, v => v.Override.Trim(), StringComparer.Ordinal);
            if (!taxCodes.OrderBy(k => k.Key).SequenceEqual(stored.Options.TaxCodes.OrderBy(k => k.Key)))
            {
                stored.Options.TaxCodes = taxCodes;
                db.SaveClient(stored);
            }
            ClientState.Current.NotifyDataChanged();
            Notifier.Success(Loc.Get("SaMap_Saved"), savedParties.RegistryCorrected > 0
                ? Loc.Format("SaMap_SavedTextRegistry", accounts.Count, parties.Count, products.Count, savedParties.RegistryCorrected)
                : Loc.Format("SaMap_SavedText", accounts.Count, parties.Count, products.Count));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
        }
        finally
        {
            _saving = false;
        }
        Load();
        if (problems.Count > 0) await ShowReportAsync(Loc.Get("SaMap_SaveProblems"), string.Join(Environment.NewLine, problems));
        if (comesBack.Count > 0) await ShowReportAsync(Loc.Get("Reg_ComesBack"), Loc.Format("Reg_ComesBackText", string.Join(Environment.NewLine, comesBack)));
    }

    private bool Guard()
    {
        if (!HasChanges) return true;
        Notifier.Warning(Loc.Get("SaMap_SaveFirst"), Loc.Get("SaMap_SaveFirstText"));
        return false;
    }

    // ------------------------------------------------------------------ accounts

    [RelayCommand]
    private void ConfirmAccounts(IList? selected)
    {
        var rows = selected?.OfType<AccountRow>().ToList() ?? new List<AccountRow>();
        if (rows.Count == 0) rows = AccountsView.OfType<AccountRow>().ToList();
        foreach (var a in rows.Where(a => a.NraAccount.Length > 0)) a.Confirmed = true;
        AccountsView.Refresh();
        HasChanges = true;
        UpdateSummaries();
    }

    /// <summary>
    /// Looks up an NRA account (by the start of its code or by words of its name, <see cref="NraSearch"/>) for the
    /// selected accounts, and a type if one is chosen: they go into each of them, as the user's choice.
    /// </summary>
    [RelayCommand]
    private async Task PickNraAsync(IList? selected)
    {
        var rows = selected?.OfType<AccountRow>().ToList() ?? new List<AccountRow>();
        if (rows.Count == 0)
        {
            Notifier.Info(Loc.Get("SaAcc_PickNone"), Loc.Get("SaAcc_PickNoneText"));
            return;
        }
        // The search starts from the row's name (one row) or from the NRA account they share.
        var shared = rows.Select(r => r.NraAccount.Trim()).Distinct().ToList();
        var query = rows.Count == 1 ? NraSearch.QueryOf(rows[0].Name) : shared.Count == 1 ? shared[0] : "";
        var target = rows.Count == 1 ? Loc.Format("SaAcc_PickOne", rows[0].Account, rows[0].Name) : Loc.Format("SaAcc_PickMany", rows.Count);
        var pick = await Views.SoftwareA.NraPicker.ShowAsync(target, query, shared.Count == 1 ? shared[0] : null);
        if (pick is not { } chosen) return;
        foreach (var r in rows)
            r.Take(AccountOrigins.User, a =>
            {
                if (chosen.Code is { Length: > 0 } code) a.NraAccount = code;
                if (chosen.Type is { Length: > 0 } type) a.AccountType = type == Views.SoftwareA.NraPicker.ByNra ? MappingSuggester.AccountType(a.NraAccount, null) : type;
            });
        AccountsView.Refresh();
        HasChanges = true;
        UpdateSummaries();
    }

    // ------------------------------------------------------------------ accounts: AI and other clients

    /// <summary>
    /// The accounts workbook for an AI assistant: the accounts the table shows, the NRA chart and the rules; no client
    /// name. The accounts must be saved first, so that the answers can be matched to them even after the program is closed.
    /// </summary>
    [RelayCommand]
    private async Task ExportAccountsAiAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null || !Guard()) return;
        var rows = AccountsView.OfType<AccountRow>().ToList();
        if (rows.Count == 0)
        {
            Notifier.Info(Loc.Get("SaAcc_AiExportNone"), Loc.Get("SaAcc_AiExportNoneText"));
            return;
        }
        var path = Shell.SaveFile(Shell.ExcelFilter, AccountAiWorkbook.FileName(DateTime.Now), Loc.Get("SaAi_Export"), client.Options.LastFolder);
        if (path is null) return;
        try
        {
            var accounts = rows.Select(r => r.A).ToList();
            var key = FileStamps.EnsureFileKey(ClientState.Current.Db, client);
            await Task.Run(() => AccountAiWorkbook.Export(path, accounts, ReferenceData.Current, key));
            Notifier.Success(Loc.Get("SaAi_Exported"), Loc.Format("SaAcc_AiExportedText", rows.Count, Path.GetFileName(path)));
            await ClientArchive.KeepWorkbooksAsync(client, new[] { path });
            Shell.ShowInFolder(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    /// <summary>The prompts for the assistant on the accounts: the built-in ones and the user's own.</summary>
    [RelayCommand]
    private async Task ShowAccountsAiTemplatesAsync() => await Views.SoftwareA.AiTemplatesDialog.ShowAsync(Core.Ai.AiTemplates.Accounts);

    [RelayCommand]
    private async Task ImportAccountsAiAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null) return;
        var path = Shell.PickFile(Shell.ExcelFilter, Loc.Get("SaAi_ImportTitle"), client.Options.LastFolder);
        if (path is null) return;
        await ShowReportAsync(Loc.Get("SaAi_ImportResult"), await ApplyAccountsAiFilesAsync(new[] { path }));
    }

    /// <summary>
    /// Puts the AI's answers on the accounts into the table for review: the rows of high and medium certainty with an
    /// account of the NRA chart are applied (and are no longer confirmed), the others only shown with the AI's question;
    /// nothing is stored until the user saves. Returns the report.
    /// </summary>
    internal async Task<string> ApplyAccountsAiFilesAsync(IReadOnlyList<string> paths)
    {
        var text = new StringBuilder();
        var changedAny = false;
        foreach (var path in paths)
        {
            // Made for another client: its answers are about that client's accounts.
            if (ClientState.Current.Client is { } owner && !await FileGuard.AiFileAsync(path, owner))
            {
                text.AppendLine($"{Path.GetFileName(path)}: {Loc.Get("Guard_NotImported")}");
                continue;
            }
            AiAccountsResult result;
            try
            {
                result = await Task.Run(() => AccountAiWorkbook.Read(path, ReferenceData.Current));
                if (ClientState.Current.Client is { } keeper) await ClientArchive.KeepWorkbooksAsync(keeper, new[] { path });
            }
            catch (Exception ex)
            {
                text.AppendLine($"{Path.GetFileName(path)}: {(ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message)}");
                continue;
            }
            var rows = Accounts.GroupBy(r => r.Account.Trim(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            int applied = 0, changed = 0, undecided = 0, unanswered = 0;
            var notFound = new List<string>();
            foreach (var answer in result.Rows)
            {
                if (!rows.TryGetValue(answer.Account.Trim(), out var row))
                {
                    notFound.Add(answer.Account);
                    continue;
                }
                var changedRow = AccountAiWorkbook.Apply(row.A, answer);
                // A row the assistant has not come to yet (and nobody changed): counted apart and left unmarked.
                if (!changedRow && !answer.Answered)
                {
                    unanswered++;
                    continue;
                }
                if (changedRow)
                {
                    changed++;
                    row.A.Confirmed = false;
                    row.NewOrigin = AccountOrigins.Ai;
                }
                if (answer.Apply) applied++;
                else undecided++;
                _aiAccounts[row.Account] = answer;
                row.SetAi(answer);
            }
            changedAny |= changed > 0;
            text.AppendLine(Loc.Format("SaAi_ImportCounts", Path.GetFileName(path), result.Rows.Count, applied, changed, undecided, unanswered, notFound.Count));
            foreach (var i in result.Issues.OrderBy(i => i.Severity).Take(60))
                text.AppendLine($"   {(i.Severity == Severity.Error ? "✖" : i.Severity == Severity.Warning ? "⚠" : "ℹ")} {i.Location}  {i.Message(Loc.Instance.IsBulgarian)}");
            if (result.Issues.Count > 60) text.AppendLine($"   … (+{result.Issues.Count - 60})");
            foreach (var account in notFound.Take(20)) text.AppendLine("   ⚠ " + Loc.Format("SaAcc_AiNotFound", account));
            if (notFound.Count > 20) text.AppendLine($"   … (+{notFound.Count - 20})");
        }
        _aiAccountsClient = ClientState.Current.Client?.Id;
        if (changedAny) HasChanges = true;
        HasAccountAiNotes = _aiAccounts.Count > 0;
        SelectedTab = 0;
        if (HasAccountAiNotes)
        {
            AccountSearch = "";
            AccountsToReview = AccountsToCheck = false;
            AccountsFromAi = true;
        }
        AccountsView.Refresh();
        UpdateSummaries();
        text.AppendLine().AppendLine(Loc.Get("SaAcc_AiImportNext"));
        return text.ToString();
    }

    /// <summary>Drops the answers of the last AI import on the accounts (the screenshots go on without them).</summary>
    internal void ForgetAccountsAi()
    {
        _aiAccounts.Clear();
        _aiAccountsClient = null;
        foreach (var row in Accounts) row.SetAi(null);
        AccountsFromAi = false;
        HasAccountAiNotes = false;
    }

    /// <summary>
    /// Copies another client's mapping onto this client's accounts of the same number (<see cref="MappingCopy"/>): into
    /// the table, for review; nothing is stored until the user saves.
    /// </summary>
    [RelayCommand]
    private async Task CopyMappingAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null) return;
        var others = ClientState.Current.Clients.Where(c => c.Id != client.Id).ToList();
        if (others.Count == 0)
        {
            Notifier.Info(Loc.Get("SaAcc_CopyNoClients"), Loc.Get("SaAcc_CopyNoClientsText"));
            return;
        }
        var db = ClientState.Current.Db;
        var result = await Views.SoftwareA.CopyMappingDialog.ShowAsync(others, AccountMaps, db.Accounts);
        if (result is not { } copy) return;
        ApplyCopy(copy.Plan);
        Notifier.Info(Loc.Get("SaAcc_Copied"), Loc.Format("SaAcc_CopiedText", copy.Plan.Changes.Count, copy.Plan.Added.Count, copy.From.Name));
    }

    /// <summary>Puts a copy's values into the table (the rows as copies, not confirmed) and shows what it changed.</summary>
    internal void ApplyCopy(MappingCopyPlan plan)
    {
        var rows = Accounts.ToDictionary(r => r.A);
        foreach (var (target, from) in plan.Changes)
            if (rows.TryGetValue(target, out var row)) row.Take(AccountOrigins.Copy, a => MappingCopy.Take(a, from));
        foreach (var added in plan.Added) Accounts.Add(new AccountRow(added) { NewOrigin = AccountOrigins.Copy });
        SetBalances();
        AccountSearch = "";
        AccountsFromAi = AccountsToCheck = false;
        AccountsToReview = true;
        AccountsView.Refresh();
        if (plan.Changes.Count + plan.Added.Count > 0) HasChanges = true;
        UpdateSummaries();
    }

    // ------------------------------------------------------------------ parties

    [RelayCommand]
    private async Task MergePartiesAsync(IList? selected)
    {
        var rows = selected?.OfType<PartyRow>().ToList() ?? new List<PartyRow>();
        var client = ClientState.Current.Client;
        if (client is null || rows.Count != 2)
        {
            Notifier.Info(Loc.Get("SaMap_MergeTwo"), Loc.Get("SaMap_MergeTwoText"));
            return;
        }
        if (!Guard()) return;
        var keep = rows[0];
        var remove = rows[1];
        if (!await ConfirmAsync(Loc.Get("SaMap_MergeTitle"), Loc.Format("SaMap_MergeText", remove.P.Name, keep.P.Name), Loc.Get("SaMap_Merge"))) return;
        ClientState.Current.Db.MergeParties(client.Id, keep.P.Id, remove.P.Id);
        ClientState.Current.NotifyDataChanged();
        Load();
    }

    [RelayCommand]
    private async Task DeletePartiesAsync(IList? selected)
    {
        var rows = selected?.OfType<PartyRow>().ToList() ?? new List<PartyRow>();
        var client = ClientState.Current.Client;
        if (client is null || rows.Count == 0 || !Guard()) return;
        if (!await ConfirmAsync(Loc.Get("SaMap_DeleteTitle"), Loc.Format("SaMap_DeletePartiesText", rows.Count, string.Join(", ", rows.Take(5).Select(r => r.P.Name))), Loc.Get("Cli_DeleteConfirm"))) return;
        foreach (var r in rows) ClientState.Current.Db.DeleteParty(client.Id, r.P.Id);
        ClientState.Current.NotifyDataChanged();
        Load();
    }

    // ------------------------------------------------------------------ products

    [RelayCommand]
    private void DeleteProducts(IList? selected)
    {
        foreach (var p in selected?.OfType<ProductRow>().ToList() ?? new List<ProductRow>()) Products.Remove(p);
        HasChanges = true;
        UpdateSummaries();
    }

    /// <summary>The products the month needs, all at once (<see cref="PullNeeded"/>), from the first to fill in.</summary>
    [RelayCommand]
    private void PullProducts()
    {
        if (PullNeeded() is { } first && ShowProductRequested is { } show) show(first, first.ToFill ? FirstMissing(first) : "ProductCode");
    }

    /// <summary>Raised to put the cursor in a product's row (the page does it: the grid is there).</summary>
    public Action<ProductRow, string?>? ShowProductRequested { get; set; }

    /// <summary>
    /// Everything the month needs at once: a product for every account and every imported code of the month's file that
    /// has none (with defaults), the defaults of the services that lack them, and only the products still to fill in
    /// shown. Unsaved until saved: then they are the client's and serve every month. Returns the first row shown.
    /// </summary>
    public ProductRow? PullNeeded()
    {
        SelectedTab = 2;
        var build = SaState.Current.Build;
        var month = build is not null && SaState.Current.ClientId == ClientState.Current.Client?.Id ? build.Assembled : null;
        var added = month is null
            ? new List<ProductMap>()
            : ProductNeeds.ForMonth(month.MissingProducts.Keys, month.UnknownProducts, Products.Select(r => r.P).ToList(), AccountMaps);
        var filled = Products.Count(r =>
        {
            if (!ProductNeeds.FillDefaults(r.P)) return false;
            r.Changed();
            return true;
        });
        var rows = added.Select(p => new ProductRow(p)).ToList();
        for (var i = rows.Count - 1; i >= 0; i--) Products.Insert(0, rows[i]);
        if (rows.Count > 0 || filled > 0) HasChanges = true;
        ProductSearch = "";
        ProductsFromAi = false;
        ProductsToFill = true;
        RefreshProducts();
        UpdateSummaries();
        var toFill = Products.Count(r => r.ProductCode.Trim().Length > 0 && r.ToFill);
        if (month is null) Notifier.Info(Loc.Get("SaMap_Pulled"), Loc.Format("SaMap_PulledNoMonth", toFill));
        else Notifier.Info(Loc.Get("SaMap_Pulled"), Loc.Format("SaMap_PulledText", rows.Count, toFill));
        // OfType: the grid's new-row placeholder is in the view too.
        return ProductsView.OfType<ProductRow>().FirstOrDefault(r => r.ToFill) ?? ProductsView.OfType<ProductRow>().FirstOrDefault();
    }

    /// <summary>The first column of a row that lacks something (the CN code, say).</summary>
    public static string FirstMissing(ProductRow row) => ProductNeeds.Missing(row.P, ReferenceData.Current).FirstOrDefault() ?? "ProductCode";

    /// <summary>
    /// Looks up a CN code (in the NRA's CN8 list, by the start of the code or by words) for the selected products, and
    /// a unit if one is chosen: the code goes into each of them.
    /// </summary>
    [RelayCommand]
    private async Task PickCnAsync(IList? selected)
    {
        var rows = selected?.OfType<ProductRow>().ToList() ?? new List<ProductRow>();
        if (rows.Count == 0)
        {
            Notifier.Info(Loc.Get("SaMap_PickCnNone"), Loc.Get("SaMap_PickCnNoneText"));
            return;
        }
        var known = rows.Select(r => r.CnCode.Trim()).FirstOrDefault(c => c.Length == 8 && c != ProductNeeds.ServiceCn)
                    ?? rows.Select(r => r.AiCandidate).FirstOrDefault(c => c is not null)?[..4];
        var pick = await Views.SoftwareA.CnPicker.ShowAsync(rows.Count, known);
        if (pick is not { } chosen) return;
        foreach (var r in rows) r.ApplyCn(chosen.Code, chosen.Unit);
        HasChanges = true;
        UpdateSummaries();
    }

    // ------------------------------------------------------------------ decisions

    [RelayCommand]
    private async Task DeleteDecisionsAsync(IList? selected)
    {
        var rows = selected?.OfType<Resolution>().ToList() ?? new List<Resolution>();
        var client = ClientState.Current.Client;
        if (client is null || rows.Count == 0 || !Guard()) return;
        if (!await ConfirmAsync(Loc.Get("SaMap_DeleteTitle"), Loc.Format("SaMap_DeleteDecisionsText", rows.Count), Loc.Get("Cli_DeleteConfirm"))) return;
        foreach (var r in rows) ClientState.Current.Db.DeleteResolution(client.Id, r.IssueKey);
        ClientState.Current.NotifyDataChanged();
        Load();
    }

    // ------------------------------------------------------------------ findings of the monthly file

    /// <summary>
    /// The accounts tab showing an account of a finding (or its base account, for a sub-account the client's chart does
    /// not have); null when the chart has neither. No account: the accounts without an NRA account, from the first.
    /// </summary>
    public AccountRow? RevealAccount(string? account, bool all)
    {
        SelectedTab = 0;
        AccountSearch = "";
        AccountsFromAi = false;
        if (all || string.IsNullOrWhiteSpace(account))
        {
            // The accounts that look wrong first: they may be confirmed, and "to review" would hide them.
            var doubted = Accounts.FirstOrDefault(a => a.HasDoubt);
            AccountsToReview = doubted is null;
            AccountsToCheck = doubted is not null;
            var shown = AccountsView.OfType<AccountRow>().ToList();
            return doubted ?? shown.FirstOrDefault(a => a.NraAccount.Length == 0) ?? shown.FirstOrDefault();
        }
        var key = account.Trim();
        var slash = key.IndexOf('/');
        var row = Accounts.FirstOrDefault(a => a.Account == key) ?? (slash > 0 ? Accounts.FirstOrDefault(a => a.Account == key[..slash]) : null);
        if (row is null)
        {
            AccountSearch = slash > 0 ? key[..slash] : key;
            return null;
        }
        if (!AccountsView.Contains(row)) AccountsToReview = AccountsToCheck = false;
        return row;
    }

    /// <summary>
    /// The parties tab showing a party of a finding (the first, when several share a name, which the search then shows);
    /// no party: the parties without a SAF-T ID of their own, from the first.
    /// </summary>
    public PartyRow? RevealParty(IReadOnlyCollection<long> ids, string? name, bool all)
    {
        SelectedTab = 1;
        PartiesIncomplete = false;
        PartySearch = "";
        if (all || ids.Count == 0)
        {
            if (!all && !string.IsNullOrWhiteSpace(name)) PartySearch = name.Trim();
            var shown = PartiesView.Cast<PartyRow>().ToList();
            return all ? shown.FirstOrDefault(r => ClientMaps.SaftId(r.P) is null) ?? shown.FirstOrDefault() : shown.FirstOrDefault();
        }
        var rows = Parties.Where(r => ids.Contains(r.P.Id)).ToList();
        if (rows.Count > 1 && !string.IsNullOrWhiteSpace(name)) PartySearch = name.Trim();
        if (rows.Count > 0 && !PartiesView.Contains(rows[0])) PartySearch = "";
        return rows.FirstOrDefault();
    }

    /// <summary>
    /// The products tab showing the product of a finding: by its code, else the account's default product. A code or an
    /// account without a product gets a new row with defaults (the account's or the line's name, goods or services by the
    /// account), to be checked and saved. No product (all of them): everything the month needs (<see cref="PullNeeded"/>).
    /// </summary>
    public ProductRow? RevealProduct(string? code, string? account, bool all)
    {
        SelectedTab = 2;
        if (all || (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(account))) return PullNeeded();
        ProductRow? row;
        if (!string.IsNullOrWhiteSpace(code))
        {
            var key = code.Trim();
            row = Products.FirstOrDefault(p => string.Equals(p.ProductCode.Trim(), key, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                // A line names a code the products do not have: the code is added, used only by its code, with its line's defaults.
                var build = SaState.Current.Build;
                var line = build is not null && SaState.Current.ClientId == ClientState.Current.Client?.Id && build.Assembled.UnknownProducts.TryGetValue(key, out var l)
                    ? l
                    : (Account: account?.Trim() ?? "", Description: "");
                row = Added(ProductNeeds.ForMonth(Array.Empty<string>(), new Dictionary<string, (string Account, string Description)>(StringComparer.OrdinalIgnoreCase) { [key] = line },
                    Products.Select(r => r.P).ToList(), AccountMaps));
            }
        }
        else
        {
            var key = account!.Trim();
            row = Products.FirstOrDefault(p => p.Account.Trim() == key)
                  ?? Added(ProductNeeds.ForMonth(new[] { key }, null, Products.Select(r => r.P).ToList(), AccountMaps))
                  ?? Products.FirstOrDefault(p => string.Equals(p.ProductCode.Trim(), key, StringComparison.OrdinalIgnoreCase));
        }
        if (row is not null && !ProductsView.Contains(row))
        {
            ProductSearch = "";
            ProductsFromAi = false;
            ProductsToFill = false;
        }
        return row;
    }

    /// <summary>Puts proposed products at the top of the list, unsaved; returns the first (null for none).</summary>
    private ProductRow? Added(List<ProductMap> products)
    {
        if (products.Count == 0) return null;
        var rows = products.Select(p => new ProductRow(p)).ToList();
        for (var i = rows.Count - 1; i >= 0; i--) Products.Insert(0, rows[i]);
        HasChanges = true;
        UpdateSummaries();
        Notifier.Info(Loc.Get("SaMap_ProductsProposed"), Loc.Format("SaMap_ProductsProposedText", rows.Count));
        return rows[0];
    }

    // ------------------------------------------------------------------ Excel

    [RelayCommand]
    private async Task ExportAsync(string? kind)
    {
        var client = ClientState.Current.Client;
        if (client is null || !Enum.TryParse<WorkbookKind>(kind, out var k) || !Guard()) return;
        var path = Shell.SaveFile(Shell.ExcelFilter, ClientWorkbooks.FileName(k, client), Loc.Get("SaMap_Export"), client.Options.LastFolder);
        if (path is null) return;
        try
        {
            var data = ClientState.Current.Db.Load(client.Id);
            var r = ReferenceData.Current;
            switch (k)
            {
                case WorkbookKind.Accounts:
                    ClientWorkbooks.ExportAccounts(path, data.Client, data.Accounts, r);
                    break;
                case WorkbookKind.Parties:
                    ClientWorkbooks.ExportParties(path, data.Client, data.Parties, data.PartyKeys, r);
                    break;
                case WorkbookKind.Products:
                    var build = SaState.Current.Build;
                    var needed = build is not null && SaState.Current.ClientId == client.Id ? build.Assembled.MissingProducts.Keys.ToList() : new List<string>();
                    ClientWorkbooks.ExportProducts(path, data.Client, data.Products, data.Accounts, needed, r);
                    break;
                default:
                    return;
            }
            Notifier.Success(Loc.Get("SaMap_Exported"), Path.GetFileName(path));
            await ClientArchive.KeepWorkbooksAsync(client, new[] { path });
            Shell.Open(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null || !Guard()) return;
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Shell.ExcelFilter,
            Multiselect = true,
            Title = Loc.Get("SaMap_Import"),
            InitialDirectory = client.Options.LastFolder is { } f && Directory.Exists(f) ? f : null,
        };
        if (d.ShowDialog(System.Windows.Application.Current.MainWindow) != true) return;
        var accountsAi = d.FileNames.Where(AccountAiWorkbook.IsAiWorkbook).ToList();
        var ai = d.FileNames.Except(accountsAi).Where(ProductAiWorkbook.IsAiWorkbook).ToList();
        var others = d.FileNames.Except(ai).Except(accountsAi).ToList();
        if (others.Count > 0)
        {
            var report = await ImportWorkbooksAsync(client, others);
            Load();
            if (report is not null) await ShowReportAsync(Loc.Get("SaMap_ImportResult"), report);
        }
        if (ai.Count > 0) await ImportAiFilesAsync(ai);
        if (accountsAi.Count > 0) await ShowReportAsync(Loc.Get("SaAi_ImportResult"), await ApplyAccountsAiFilesAsync(accountsAi));
    }

    // ------------------------------------------------------------------ AI

    /// <summary>
    /// The workbook for an AI assistant: the products shown that lack something (all shown when none does, for a check),
    /// the CN8 list, the units and the rules; no client name. The products must be saved first, so that the answers can
    /// be matched to them even after the program is closed.
    /// </summary>
    [RelayCommand]
    private async Task ExportAiAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null || !Guard()) return;
        EndProductEdit();
        var shown = ProductsView.OfType<ProductRow>().Where(r => r.ProductCode.Trim().Length > 0).ToList();
        if (shown.Count == 0)
        {
            Notifier.Info(Loc.Get("SaAi_ExportNone"), Loc.Get("SaAi_ExportNoneText"));
            return;
        }
        var toFill = shown.Where(r => r.ToFill).ToList();
        var check = toFill.Count == 0;
        var rows = check ? shown : toFill;
        var path = Shell.SaveFile(Shell.ExcelFilter, ProductAiWorkbook.FileName(DateTime.Now), Loc.Get("SaAi_Export"), client.Options.LastFolder);
        if (path is null) return;
        try
        {
            var products = rows.Select(r => r.P).ToList();
            var accounts = AccountMaps;
            var key = FileStamps.EnsureFileKey(ClientState.Current.Db, client);
            await Task.Run(() => ProductAiWorkbook.Export(path, products, accounts, ReferenceData.Current, key));
            Notifier.Success(Loc.Get("SaAi_Exported"), Loc.Format(check ? "SaAi_ExportedCheckText" : "SaAi_ExportedText", rows.Count, Path.GetFileName(path)));
            await ClientArchive.KeepWorkbooksAsync(client, new[] { path });
            Shell.ShowInFolder(path);
        }
        catch (Exception ex)
        {
            await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message);
        }
    }

    /// <summary>The prompts for the assistant: the built-in ones and the user's own (in the data folder).</summary>
    [RelayCommand]
    private async Task ShowAiTemplatesAsync() => await Views.SoftwareA.AiTemplatesDialog.ShowAsync();

    [RelayCommand]
    private async Task ImportAiAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null) return;
        var path = Shell.PickFile(Shell.ExcelFilter, Loc.Get("SaAi_ImportTitle"), client.Options.LastFolder);
        if (path is null) return;
        await ImportAiFilesAsync(new[] { path });
    }

    /// <summary>
    /// Puts the AI's answers into the table for review: the rows of high and medium certainty with a valid code are
    /// applied, the others only shown (with the AI's question); nothing is stored until the user saves.
    /// </summary>
    private async Task ImportAiFilesAsync(IReadOnlyList<string> paths)
    {
        var text = await ApplyAiFilesAsync(paths);
        await ShowReportAsync(Loc.Get("SaAi_ImportResult"), text);
    }

    /// <summary>Applies the AI's answers to the table (see <see cref="ImportAiFilesAsync"/>); returns the report.</summary>
    internal async Task<string> ApplyAiFilesAsync(IReadOnlyList<string> paths)
    {
        EndProductEdit();
        var text = new StringBuilder();
        var changedAny = false;
        foreach (var path in paths)
        {
            // Made for another client: its answers are about that client's products.
            if (ClientState.Current.Client is { } owner && !await FileGuard.AiFileAsync(path, owner))
            {
                text.AppendLine($"{Path.GetFileName(path)}: {Loc.Get("Guard_NotImported")}");
                continue;
            }
            AiWorkbookResult result;
            try
            {
                result = await Task.Run(() => ProductAiWorkbook.Read(path, ReferenceData.Current));
                if (ClientState.Current.Client is { } keeper) await ClientArchive.KeepWorkbooksAsync(keeper, new[] { path });
            }
            catch (Exception ex)
            {
                text.AppendLine($"{Path.GetFileName(path)}: {(ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message)}");
                continue;
            }
            var match = ProductAiWorkbook.Matcher(Products, r => r.ProductCode);
            int applied = 0, changed = 0, undecided = 0, unanswered = 0;
            var notFound = new List<string>();
            foreach (var proposal in result.Rows)
            {
                if (match(proposal.ProductCode) is not { } row)
                {
                    notFound.Add(proposal.ProductCode);
                    continue;
                }
                var changedRow = ProductAiWorkbook.Apply(row.P, proposal);
                // A row the assistant has not come to yet (and nobody changed): counted apart and left unmarked.
                if (!changedRow && !proposal.Answered)
                {
                    unanswered++;
                    continue;
                }
                if (changedRow) changed++;
                if (proposal.Apply) applied++;
                else undecided++;
                _ai[row.ProductCode.Trim()] = proposal;
                row.SetAi(proposal);
            }
            changedAny |= changed > 0;
            text.AppendLine(Loc.Format("SaAi_ImportCounts", Path.GetFileName(path), result.Rows.Count, applied, changed, undecided, unanswered, notFound.Count));
            foreach (var i in result.Issues.OrderBy(i => i.Severity).Take(60))
                text.AppendLine($"   {(i.Severity == Severity.Error ? "✖" : i.Severity == Severity.Warning ? "⚠" : "ℹ")} {i.Location}  {i.Message(Loc.Instance.IsBulgarian)}");
            if (result.Issues.Count > 60) text.AppendLine($"   … (+{result.Issues.Count - 60})");
            foreach (var code in notFound.Take(20)) text.AppendLine("   ⚠ " + Loc.Format("SaAi_NotFound", code));
            if (notFound.Count > 20) text.AppendLine($"   … (+{notFound.Count - 20})");
        }
        _aiClient = ClientState.Current.Client?.Id;
        if (changedAny) HasChanges = true;
        HasAiNotes = _ai.Count > 0;
        if (HasAiNotes)
        {
            ProductSearch = "";
            ProductsFromAi = true;
        }
        RefreshProducts();
        UpdateSummaries();
        text.AppendLine().AppendLine(Loc.Get("SaAi_ImportNext"));
        return text.ToString();
    }

    /// <summary>Imports filled mini workbooks into the client; returns the report text (null when there is nothing to say).</summary>
    public static async Task<string?> ImportWorkbooksAsync(ClientRecord client, IReadOnlyList<string> paths)
    {
        var text = new StringBuilder();
        var anyIssue = false;
        foreach (var path in paths)
        {
            // Whose the file is (and for the invoice lines, which month): another client's is not mixed in.
            var (target, force) = await FileGuard.WorkbookAsync(path, client, FileGuard.BuiltMonth(client));
            if (target is null)
            {
                anyIssue = true;
                text.AppendLine($"{Path.GetFileName(path)}: {Loc.Get("Guard_NotImported")}");
                continue;
            }
            client = target;
            try
            {
                var db = ClientState.Current.Db;
                var into = client;
                var (kind, result) = await Task.Run(() => ClientWorkbooks.Import(path, db, into.Id, ReferenceData.Current, force));
                text.AppendLine($"{Path.GetFileName(path)} — {Loc.Get("SaWb_" + kind)}: {Loc.Format("SaMap_ImportCounts", result.Read, result.Added, result.Changed, result.Removed)}");
                // A copy in the client's folder: what was read back, next to what was written.
                await ClientArchive.KeepWorkbooksAsync(into, new[] { path });
                foreach (var i in result.Issues.OrderBy(i => i.Severity).Take(40))
                {
                    anyIssue = true;
                    text.AppendLine($"   {(i.Severity == Severity.Error ? "✖" : i.Severity == Severity.Warning ? "⚠" : "ℹ")} {i.Location}  {i.Message(Loc.Instance.IsBulgarian)}");
                }
                if (result.Issues.Count > 40) text.AppendLine($"   … (+{result.Issues.Count - 40})");
            }
            catch (Exception ex)
            {
                anyIssue = true;
                text.AppendLine($"{Path.GetFileName(path)}: {(ex is IOException ? Loc.Format("Common_FileLocked", ex.Message) : ex.Message)}");
            }
        }
        ClientState.Current.NotifyDataChanged();
        if (!anyIssue)
        {
            Notifier.Success(Loc.Get("SaMap_Imported"), text.ToString().Trim());
            return null;
        }
        return text.ToString();
    }

    public static async Task ShowReportAsync(string title, string text)
    {
        var box = new MessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBox
            {
                Text = text,
                IsReadOnly = true,
                TextWrapping = System.Windows.TextWrapping.Wrap,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
                MaxHeight = 420,
                MinWidth = 560,
                MaxWidth = 760,
            },
            CloseButtonText = Loc.Get("Common_Close"),
            IsPrimaryButtonEnabled = false,
            IsSecondaryButtonEnabled = false,
        };
        await box.ShowDialogAsync();
    }

    public static async Task<bool> ConfirmAsync(string title, string text, string action)
    {
        var box = new MessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock { Text = text, TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 520 },
            PrimaryButtonText = action,
            CloseButtonText = Loc.Get("Common_Cancel"),
            IsSecondaryButtonEnabled = false,
        };
        return await box.ShowDialogAsync() == MessageBoxResult.Primary;
    }
}
