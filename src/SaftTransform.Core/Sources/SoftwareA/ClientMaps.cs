using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Storage;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// Answers "how is this reported?" for one client: the SAF-T account of a posting, the party behind a sub-account or an
/// ID, the product of an account, the tax code of a VAT ledger column. Built from <see cref="ClientData"/>; stored
/// choices win over the defaults (prefix rules, NRA chart, profile VAT columns).
/// </summary>
public sealed class ClientMaps
{
    private readonly Dictionary<string, AccountMap> _accounts;
    private readonly Dictionary<long, PartyRecord> _parties;
    private readonly Dictionary<(string Kind, string Key), long> _keys;
    private readonly Dictionary<string, ProductMap> _products;
    private readonly Dictionary<string, ProductMap> _productByAccount;
    private readonly Dictionary<string, Resolution> _resolutions;
    private readonly ILookup<long, string> _subsByParty;

    public ClientMaps(ClientData data)
    {
        Data = data;
        _accounts = data.Accounts.GroupBy(a => a.Account).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _parties = data.Parties.ToDictionary(p => p.Id);
        _keys = data.PartyKeys.GroupBy(k => (k.Kind, k.Key)).ToDictionary(g => g.Key, g => g.First().PartyId);
        _products = data.Products.Where(p => p.ProductCode.Length > 0).GroupBy(p => p.ProductCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _productByAccount = data.Products.Where(p => p.Account.Length > 0).GroupBy(p => p.Account.Trim(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _resolutions = data.Resolutions.GroupBy(r => r.IssueKey).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _subsByParty = data.PartyKeys.Where(k => k.Kind == PartyKinds.Sub).ToLookup(k => k.PartyId, k => k.Key);
    }

    /// <summary>The "account/sub" keys linked to a stored party.</summary>
    public IEnumerable<string> SubKeysOf(PartyRecord party) => party.Id == 0 ? Enumerable.Empty<string>() : _subsByParty[party.Id];

    public ClientData Data { get; }

    public ClientOptions Options => Data.Client.Options;

    public AccountMap? Account(string account) => _accounts.GetValueOrDefault(account);

    /// <summary>What the sub-accounts of a synthetic account are: from the account map, else from the client's prefix rules.</summary>
    public string AnalyticsOf(string account)
    {
        if (_accounts.TryGetValue(account, out var a) && (a.Analytics.Length > 0 || a.Confirmed)) return a.Analytics;
        return DefaultAnalytics(account, Options, hasSubAccounts: true);
    }

    /// <summary>The prefix rules: customer / supplier settlement accounts; class 6 and 7 analytics are reported one by one; the rest is merged.</summary>
    public static string DefaultAnalytics(string account, ClientOptions options, bool hasSubAccounts)
    {
        if (options.CustomerAccountPrefixes.Any(p => account.StartsWith(p, StringComparison.Ordinal))) return Analytics.Customers;
        if (options.SupplierAccountPrefixes.Any(p => account.StartsWith(p, StringComparison.Ordinal))) return Analytics.Suppliers;
        if (!hasSubAccounts) return Analytics.None;
        return account.StartsWith('6') || account.StartsWith('7') ? Analytics.Split : Analytics.Merge;
    }

    public bool IsCustomerAccount(string account) => AnalyticsOf(account) == Analytics.Customers;

    public bool IsSupplierAccount(string account) => AnalyticsOf(account) == Analytics.Suppliers;

    public bool IsPartyAccount(string account) => Analytics.IsParty(AnalyticsOf(account));

    /// <summary>The SAF-T own account (TaxpayerAccountID) of a posting: "602/4" for split analytics, else the account itself.</summary>
    public string TaxpayerAccount(string account, string? sub) =>
        sub is not null && AnalyticsOf(account) == Analytics.Split ? $"{account}/{sub}" : account;

    /// <summary>The map entry of a SAF-T own account; for a split sub-account without its own entry, the parent's.</summary>
    public AccountMap? MapOf(string taxpayerAccount)
    {
        if (_accounts.TryGetValue(taxpayerAccount, out var a)) return a;
        var slash = taxpayerAccount.IndexOf('/');
        return slash > 0 ? _accounts.GetValueOrDefault(taxpayerAccount[..slash]) : null;
    }

    /// <summary>NRA account of a SAF-T own account (a split sub-account falls back to its parent), or null when it is not mapped yet.</summary>
    public string? NraAccount(string taxpayerAccount) => MapOf(taxpayerAccount) is { NraAccount.Length: > 0 } a ? a.NraAccount : null;

    public PartyRecord? Party(long id) => _parties.GetValueOrDefault(id);

    public PartyRecord? Party(string kind, string? key)
    {
        if (kind == PartyKinds.Id) key = PartyKinds.IdKey(key);
        return key is { Length: > 0 } && _keys.TryGetValue((kind, key), out var id) ? _parties.GetValueOrDefault(id) : null;
    }

    /// <summary>
    /// The party of a posting: the sub-account on a customer/supplier account, else the article's text ID (VAT/EIK),
    /// else the article's party name.
    /// </summary>
    public PartyRecord? PartyOf(JournalLine line, JournalArticle article)
    {
        if (line.SubCode is not null && IsPartyAccount(line.Account)) return Party(PartyKinds.Sub, $"{line.Account}/{line.SubCode}");
        return PartyOfArticle(article);
    }

    public PartyRecord? PartyOfArticle(JournalArticle article)
    {
        if (article.PartyIdForm == PartyIdForm.Text && Party(PartyKinds.Id, article.PartyId) is { } byId) return byId;
        return Party(PartyKinds.Name, SourceText.NameKey(article.PartyName));
    }

    /// <summary>The SAF-T party ID: chosen by the user, else derived from the VAT / registration number, else an internal ID (14/15).</summary>
    public static string? SaftId(PartyRecord p)
    {
        if (p.SaftId.Length > 0) return p.SaftId;
        if (p.Vat.Length > 0 && PartyId.Suggest(p.Vat, p.Country) is { } fromVat) return fromVat;
        if (p.Registration.Length > 0 && PartyId.Suggest(p.Registration, p.Country) is { } fromReg) return fromReg;
        return null;
    }

    /// <summary>An internal party ID for parties without any registration number: 14 + country + code, or 15 + code.</summary>
    public static string InternalId(PartyRecord p)
    {
        var code = p.InternalCode.Length > 0 ? p.InternalCode : $"P{p.Id}";
        return p.Country.Length == 2 ? $"14{p.Country}{code}" : $"15{code}";
    }

    /// <summary>The default product of an invoice line posted to "account/sub", else to "account".</summary>
    public ProductMap? Product(string account, string? sub) =>
        (sub is not null ? _productByAccount.GetValueOrDefault($"{account}/{sub}") : null) ?? _productByAccount.GetValueOrDefault(account);

    /// <summary>A stored product by its code (case is ignored).</summary>
    public ProductMap? ProductByCode(string? code) => code is { Length: > 0 } ? _products.GetValueOrDefault(code.Trim()) : null;

    public Resolution? Resolution(string? key) => key is null ? null : _resolutions.GetValueOrDefault(key);

    /// <summary>The tax code of a VAT ledger column: the client's override or the profile default.</summary>
    public VatColumn Column(bool sales, string column)
    {
        var d = VatColumns.Defaults(sales).FirstOrDefault(c => c.Column == column)
                ?? new VatColumn(column, VatColumnRole.Total, null, null, null, $"Колона {column}", $"Column {column}");
        return Options.TaxCodes.TryGetValue($"{(sales ? "sales" : "purchases")}:{column}", out var code) && code.Length > 0
            ? d with { TaxCode = code, Role = d.Role == VatColumnRole.Total ? VatColumnRole.Base : d.Role }
            : d;
    }

    public IEnumerable<VatColumn> Columns(bool sales) => VatColumns.Defaults(sales).Select(c => Column(sales, c.Column));

    /// <summary>Whether the client has its own tax code for a VAT ledger column ("sales:23").</summary>
    public bool HasColumnOverride(string key) => Options.TaxCodes.TryGetValue(key, out var code) && code.Trim().Length > 0;
}

/// <summary>Kinds of <see cref="PartyKey"/>.</summary>
public static class PartyKinds
{
    /// <summary>"account/sub-account", e.g. "4112/5".</summary>
    public const string Sub = "sub";
    /// <summary>The ID as printed in a report: a VAT number, an EIK or the program's placeholder 999…NNNNN.</summary>
    public const string Id = "id";
    /// <summary>The party name, folded with <see cref="SourceText.NameKey"/>.</summary>
    public const string Name = "name";

    /// <summary>The form an ID is stored in: no spaces, upper case.</summary>
    public static string? IdKey(string? raw) => string.IsNullOrWhiteSpace(raw) ? null : raw.Trim().Replace(" ", "").ToUpperInvariant();
}
