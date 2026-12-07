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
    private bool _saving;

    public SaMappingsViewModel()
    {
        ClientState.Current.EnsureLoaded(out _);
        AccountsView = new ListCollectionView(Accounts) { Filter = AccountFilter };
        PartiesView = new ListCollectionView(Parties) { Filter = PartyFilter };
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
        Loc.Instance.LanguageChanged += (_, _) => Load();
        Load();
    }

    public IReadOnlyList<CodeName> NraAccounts => Picklists.NraAccounts;
    public IReadOnlyList<CodeName> AccountTypes => Picklists.AccountTypes;
    public IReadOnlyList<CodeName> AnalyticsList => Picklists.Analytics;
    public IReadOnlyList<CodeName> QuantityMeanings => Picklists.QuantityMeanings;
    public IReadOnlyList<CodeName> Countries => Picklists.Countries;
    public IReadOnlyList<CodeName> Units => Picklists.Units;
    public IReadOnlyList<CodeName> GoodsServices => Picklists.GoodsServices;
    public IReadOnlyList<CodeName> VatCodes => Picklists.VatCodes;

    public ObservableCollection<AccountMap> Accounts { get; } = new();
    public ObservableCollection<PartyRow> Parties { get; } = new();
    public ObservableCollection<ProductMap> Products { get; } = new();
    public ObservableCollection<VatColumnRow> VatColumns { get; } = new();
    public ObservableCollection<Resolution> Decisions { get; } = new();

    public ICollectionView AccountsView { get; }
    public ICollectionView PartiesView { get; }

    [ObservableProperty] private bool _hasClient;
    [ObservableProperty] private string? _clientText;
    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string? _dbError;

    [ObservableProperty] private string _accountSearch = "";
    [ObservableProperty] private bool _accountsToReview;
    [ObservableProperty] private string? _accountsSummary;
    [ObservableProperty] private string _partySearch = "";
    [ObservableProperty] private bool _partiesIncomplete;
    [ObservableProperty] private string? _partiesSummary;
    [ObservableProperty] private string? _productsSummary;

    partial void OnAccountSearchChanged(string value) => AccountsView.Refresh();
    partial void OnAccountsToReviewChanged(bool value) => AccountsView.Refresh();
    partial void OnPartySearchChanged(string value) => PartiesView.Refresh();
    partial void OnPartiesIncompleteChanged(bool value) => PartiesView.Refresh();

    /// <summary>Called by the page when a cell was edited.</summary>
    public void MarkChanged() => HasChanges = true;

    private bool AccountFilter(object o)
    {
        var a = (AccountMap)o;
        if (AccountsToReview && a.Confirmed && a.NraAccount.Length > 0) return false;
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

    private static string Snap<T>(T value) => JsonSerializer.Serialize(value, Json);

    /// <summary>Reads the current client's data again (unsaved edits are dropped).</summary>
    public void Load()
    {
        Accounts.Clear();
        Parties.Clear();
        Products.Clear();
        VatColumns.Clear();
        Decisions.Clear();
        _accountSnapshot.Clear();
        _partySnapshot.Clear();
        _productSnapshot.Clear();
        HasChanges = false;
        var client = ClientState.Current.Client;
        HasClient = client is not null;
        ClientText = client?.ToString();
        if (client is null) return;
        if (!ClientState.Current.TryOpen(out var error))
        {
            DbError = error;
            return;
        }
        var data = ClientState.Current.Db.Load(client.Id);
        foreach (var a in data.Accounts)
        {
            Accounts.Add(a);
            _accountSnapshot[a.Account] = Snap(a);
        }
        var keys = data.PartyKeys.ToLookup(k => k.PartyId);
        foreach (var p in data.Parties.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var shown = string.Join("; ", keys[p.Id].Where(k => k.Kind != PartyKinds.Name).Select(k => k.Kind == PartyKinds.Sub ? k.Key : $"ID {k.Key}"));
            Parties.Add(new PartyRow(p, shown));
            _partySnapshot[p.Id] = Snap(p);
        }
        foreach (var p in data.Products)
        {
            Products.Add(p);
            _productSnapshot[p.ProductCode] = Snap(p);
        }
        foreach (var sales in new[] { true, false })
            foreach (var c in VatColumnsFor(sales))
                VatColumns.Add(new VatColumnRow(sales, c, data.Client.Options.TaxCodes.GetValueOrDefault($"{(sales ? "sales" : "purchases")}:{c.Column}") ?? ""));
        foreach (var r in data.Resolutions.OrderByDescending(r => r.CreatedUtc)) Decisions.Add(r);
        AccountsView.Refresh();
        PartiesView.Refresh();
        UpdateSummaries();
        HasChanges = false;
    }

    /// <summary>The ledger columns that carry amounts with a tax meaning (totals are left out).</summary>
    private static IEnumerable<VatColumn> VatColumnsFor(bool sales) => Core.Sources.SoftwareA.VatColumns.Defaults(sales).Where(c => c.Role != VatColumnRole.Vat);

    private void UpdateSummaries()
    {
        AccountsSummary = Loc.Format("SaMap_AccountsSummary", Accounts.Count, Accounts.Count(a => !a.Confirmed), Accounts.Count(a => a.NraAccount.Length == 0));
        PartiesSummary = Loc.Format("SaMap_PartiesSummary", Parties.Count, Parties.Count(p => p.Incomplete), Parties.Count(p => ClientMaps.SaftId(p.P) is null));
        ProductsSummary = Loc.Format("SaMap_ProductsSummary", Products.Count(p => p.ProductCode.Length > 0));
    }

    [RelayCommand]
    private void Undo() => Load();

    [RelayCommand]
    private async Task SaveAsync()
    {
        var client = ClientState.Current.Client;
        if (client is null) return;
        var problems = new List<string>();
        var db = ClientState.Current.Db;
        try
        {
            _saving = true;
            // Accounts: a changed row is the user's choice.
            var accounts = Accounts.Where(a => !_accountSnapshot.TryGetValue(a.Account, out var old) || old != Snap(a)).ToList();
            foreach (var a in accounts) a.Origin = "user";
            db.SaveAccounts(client.Id, accounts);

            // Parties.
            var parties = Parties.Select(r => r.P).Where(p => !_partySnapshot.TryGetValue(p.Id, out var old) || old != Snap(p)).ToList();
            foreach (var p in parties)
            {
                p.Country = p.Country.Trim().ToUpperInvariant();
                if (p.SaftId.Length > 0 && Core.Identifiers.PartyId.Check(p.SaftId) is { IsValid: false } bad)
                    problems.Add($"{p.Name}: SAF-T ID „{p.SaftId}“ — {Loc.Pick(bad.ProblemBg, bad.ProblemEn)}");
            }
            db.SaveParties(client.Id, parties);

            // Products: rows without a code are dropped; a code that disappeared is deleted.
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var products = new List<ProductMap>();
            foreach (var p in Products)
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
            Notifier.Success(Loc.Get("SaMap_Saved"), Loc.Format("SaMap_SavedText", accounts.Count, parties.Count, products.Count));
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
        var rows = selected?.OfType<AccountMap>().ToList() ?? new List<AccountMap>();
        if (rows.Count == 0) rows = AccountsView.Cast<AccountMap>().ToList();
        foreach (var a in rows.Where(a => a.NraAccount.Length > 0)) a.Confirmed = true;
        AccountsView.Refresh();
        HasChanges = true;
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
        foreach (var p in selected?.OfType<ProductMap>().ToList() ?? new List<ProductMap>()) Products.Remove(p);
        HasChanges = true;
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
    public AccountMap? RevealAccount(string? account, bool all)
    {
        SelectedTab = 0;
        AccountSearch = "";
        if (all || string.IsNullOrWhiteSpace(account))
        {
            AccountsToReview = true;
            var shown = AccountsView.Cast<AccountMap>().ToList();
            return shown.FirstOrDefault(a => a.NraAccount.Length == 0) ?? shown.FirstOrDefault();
        }
        var key = account.Trim();
        var slash = key.IndexOf('/');
        var row = Accounts.FirstOrDefault(a => a.Account == key) ?? (slash > 0 ? Accounts.FirstOrDefault(a => a.Account == key[..slash]) : null);
        if (row is null)
        {
            AccountSearch = slash > 0 ? key[..slash] : key;
            return null;
        }
        if (!AccountsView.Contains(row)) AccountsToReview = false;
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
    /// account without a product gets a new row with defaults (the account's name, goods or services by the account),
    /// to be checked and saved. No product (all of them): a default product for every account of the month without one.
    /// </summary>
    public ProductMap? RevealProduct(string? code, string? account, bool all)
    {
        SelectedTab = 2;
        var build = SaState.Current.Build;
        var monthAccounts = build is not null && SaState.Current.ClientId == ClientState.Current.Client?.Id
            ? build.Assembled.MissingProducts.Keys.ToList()
            : new List<string>();
        if (!string.IsNullOrWhiteSpace(code))
        {
            var key = code.Trim();
            var row = Products.FirstOrDefault(p => string.Equals(p.ProductCode.Trim(), key, StringComparison.OrdinalIgnoreCase));
            if (row is not null) return row;
            // A line names a code the products do not have: the code is added, with the line's account's defaults.
            var made = account is null ? null : ClientWorkbooks.NewProducts(new[] { account }, Array.Empty<ProductMap>(), Accounts).FirstOrDefault();
            row = new ProductMap
            {
                ProductCode = key, Account = account ?? "", Description = made?.Description ?? "", GoodsServices = made?.GoodsServices ?? "",
            };
            return Added(new List<ProductMap> { row });
        }
        if (!string.IsNullOrWhiteSpace(account))
        {
            var key = account.Trim();
            var row = Products.FirstOrDefault(p => p.Account.Trim() == key);
            if (row is not null) return row;
            return Added(ClientWorkbooks.NewProducts(new[] { key }, Products, Accounts)) ?? Products.FirstOrDefault(p => p.ProductCode == key);
        }
        if (all && monthAccounts.Count > 0)
            return Added(ClientWorkbooks.NewProducts(monthAccounts, Products, Accounts)) ?? Products.FirstOrDefault();
        return Products.FirstOrDefault(p => p.CnCode.Length == 0 || p.Uom.Length == 0) ?? Products.FirstOrDefault();
    }

    /// <summary>Puts proposed products at the top of the list, unsaved; returns the first (null for none).</summary>
    private ProductMap? Added(List<ProductMap> rows)
    {
        if (rows.Count == 0) return null;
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
        var report = await ImportWorkbooksAsync(client, d.FileNames);
        Load();
        if (report is not null) await ShowReportAsync(Loc.Get("SaMap_ImportResult"), report);
    }

    /// <summary>Imports filled mini workbooks into the client; returns the report text (null when there is nothing to say).</summary>
    public static async Task<string?> ImportWorkbooksAsync(ClientRecord client, IReadOnlyList<string> paths)
    {
        var text = new StringBuilder();
        var anyIssue = false;
        foreach (var path in paths)
        {
            try
            {
                var db = ClientState.Current.Db;
                var (kind, result) = await Task.Run(() => ClientWorkbooks.Import(path, db, client.Id, ReferenceData.Current));
                text.AppendLine($"{Path.GetFileName(path)} — {Loc.Get("SaWb_" + kind)}: {Loc.Format("SaMap_ImportCounts", result.Read, result.Added, result.Changed, result.Removed)}");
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
