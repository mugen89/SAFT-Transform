using SaftTransform.Core.Reference;

namespace SaftTransform.Core.Storage;

/// <summary>
/// The client's products as a month needs them: a product for every account whose invoice lines have none, a row for
/// every code the imported invoice lines name, the defaults that follow from a product's kind, and what each product
/// still lacks for the NRA file. The products are the client's own list: stored once, they serve every month.
/// </summary>
public static class ProductNeeds
{
    /// <summary>The CN code of services (NRA FAQ, pp. 39–40, and the note on the NC8_TARIC sheet of Appendix 2).</summary>
    public const string ServiceCn = "00000000";

    /// <summary>The unit a service gets when it has none: "piece" (H87), one service being one piece of work.</summary>
    public const string ServiceUnit = "H87";

    /// <summary>The units products use most (piece, kilogram, litre, metre, hour …): first in the lists of units.</summary>
    public static readonly IReadOnlyList<string> CommonUnits = new[]
    {
        "H87", "KGM", "GRM", "TNE", "LTR", "MLT", "MTQ", "MTR", "KMT", "MTK", "KWH", "MWH", "HUR", "DAY", "WEE", "MON", "ANN", "SET", "PR", "XPK", "XBX",
        "NAR", "ACT", "LS",
    };

    /// <summary>
    /// 01 goods or 02 services, by the NRA account the account is mapped to (else its base account's, else its own
    /// number): sales of products, goods, fixed assets and materials (701, 702, 705, 706) and stock (30x) are goods;
    /// the other sales accounts (703 services, 704 rent, 709 …) are services; "" when the account does not tell.
    /// </summary>
    public static string KindOf(string account, IReadOnlyCollection<AccountMap> accounts) => KindOf(account, Index(accounts));

    /// <summary>
    /// New products for what a month lacks, with their defaults (<see cref="FillDefaults"/>):
    /// <list type="bullet">
    /// <item>for every account (or "account/sub") whose invoice lines have no product: a product with the account as
    /// its code, the account's default product, named after the account;</item>
    /// <item>for every code the imported invoice lines name: a product used only by its code, named after its first line
    /// (or the line's account), its kind from that account.</item>
    /// </list>
    /// Accounts that have a product, and codes that are taken, get none.
    /// </summary>
    public static List<ProductMap> ForMonth(IEnumerable<string> accountsWithout, IReadOnlyDictionary<string, (string Account, string Description)>? unknownCodes,
        IReadOnlyCollection<ProductMap> products, IReadOnlyCollection<AccountMap> accounts)
    {
        var map = Index(accounts);
        var codes = products.Select(p => p.ProductCode.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<ProductMap>();
        foreach (var account in accountsWithout.Select(a => a.Trim()).Where(a => a.Length > 0 && a != "?").Distinct(StringComparer.Ordinal)
                     .Where(a => products.All(p => p.Account.Trim() != a)).OrderBy(a => a, AccountComparer.Instance))
        {
            if (!codes.Add(account)) continue;
            list.Add(New(account, account, map.GetValueOrDefault(account)?.Name ?? "", KindOf(account, map)));
        }
        foreach (var (code, (account, description)) in (unknownCodes ?? new Dictionary<string, (string, string)>()).OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase))
        {
            var key = code.Trim();
            if (key.Length == 0 || key == "0" || !codes.Add(key)) continue;
            var name = description.Trim().Length > 0 ? description.Trim() : map.GetValueOrDefault(account)?.Name ?? "";
            list.Add(New(key, "", name, account.Length > 0 ? KindOf(account, map) : ""));
        }
        return list;
    }

    /// <summary>
    /// Fills in what follows from the kind, where it is empty: a service gets CN code 00000000 and unit "piece" (H87);
    /// CN code 00000000 makes the kind services. True when something changed.
    /// </summary>
    public static bool FillDefaults(ProductMap p)
    {
        var changed = false;
        if (p.GoodsServices.Trim().Length == 0 && p.CnCode.Trim() == ServiceCn)
        {
            p.GoodsServices = "02";
            changed = true;
        }
        if (p.GoodsServices.Trim() != "02") return changed;
        if (p.CnCode.Trim().Length == 0)
        {
            p.CnCode = ServiceCn;
            changed = true;
        }
        if (p.Uom.Trim().Length == 0)
        {
            p.Uom = ServiceUnit;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// What a product lacks for the NRA file, as the names of its fields in the grid's order (empty: complete):
    /// <list type="bullet">
    /// <item>Description: empty;</item>
    /// <item>CnCode: empty, not 8 digits (or "0", goods outside the CN), 00000000 for goods or another code for services,
    /// or (with the reference data) a code the CN8 list does not have;</item>
    /// <item>Uom: empty, or (with the reference data) not in the NRA list of units.</item>
    /// </list>
    /// </summary>
    public static List<string> Missing(ProductMap p, ReferenceData? r = null)
    {
        var list = new List<string>();
        if (p.Description.Trim().Length == 0) list.Add(nameof(ProductMap.Description));
        var cn = p.CnCode.Trim();
        var kind = p.GoodsServices.Trim();
        var badCn = cn switch
        {
            "" => true,
            "0" => false,
            ServiceCn => kind == "01",
            _ => !IsCnFormat(cn) || kind == "02" || (r is not null && !r.Contains(ListNames.CnCodes, cn)),
        };
        if (badCn) list.Add(nameof(ProductMap.CnCode));
        var unit = p.Uom.Trim();
        if (unit.Length == 0 || (r is not null && !r.Contains(ListNames.UnitsOfMeasure, unit))) list.Add(nameof(ProductMap.Uom));
        return list;
    }

    /// <summary>A CN code as the NRA takes it: 8 digits (00000000 for services), or "0" for goods outside the CN.</summary>
    public static bool IsCnFormat(string? code) => code is "0" || (code is { Length: 8 } && code.All(char.IsAsciiDigit));

    /// <summary>A CN code as typed or pasted ("2203 00 01", "2203.00.01"): the digits, when there are 8 of them; else the text trimmed.</summary>
    public static string CleanCn(string? text)
    {
        var t = (text ?? "").Trim();
        var digits = new string(t.Where(c => c is not (' ' or '.' or ' ')).ToArray());
        return digits.Length == 8 && digits.All(char.IsAsciiDigit) ? digits : t;
    }

    private static ProductMap New(string code, string account, string description, string kind)
    {
        var p = new ProductMap { ProductCode = code, Account = account, Description = description, GoodsServices = kind };
        FillDefaults(p);
        return p;
    }

    private static Dictionary<string, AccountMap> Index(IReadOnlyCollection<AccountMap> accounts) =>
        accounts.GroupBy(a => a.Account, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    private static string KindOf(string account, IReadOnlyDictionary<string, AccountMap> accounts)
    {
        var slash = account.IndexOf('/');
        var baseAccount = slash > 0 ? account[..slash] : account;
        var key = Nra(account) ?? Nra(baseAccount) ?? baseAccount;
        if (key.StartsWith("30", StringComparison.Ordinal) || key.StartsWith("701", StringComparison.Ordinal) || key.StartsWith("702", StringComparison.Ordinal) ||
            key.StartsWith("705", StringComparison.Ordinal) || key.StartsWith("706", StringComparison.Ordinal))
            return "01";
        return key.StartsWith("70", StringComparison.Ordinal) ? "02" : "";

        string? Nra(string a) => accounts.TryGetValue(a, out var m) && m.NraAccount.Trim().Length > 0 ? m.NraAccount.Trim() : null;
    }
}
