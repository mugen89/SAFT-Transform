using SaftTransform.Core.Excel;

namespace SaftTransform.Core.Validation;

/// <summary>
/// The kinds of findings that keep coming back and have a place of their own to be fixed: the monthly file groups its
/// findings by them, so a whole kind is dealt with at once (e.g. every party without a city, in the counterparty register).
/// </summary>
public static class IssueGroups
{
    /// <summary>Customers and suppliers without a city or country.</summary>
    public const string PartyAddress = "party-address";
    /// <summary>Accounts without an NRA account, or mapped by a suggestion only.</summary>
    public const string NraAccount = "nra-account";
    /// <summary>The company's own data: address, contact, bank accounts, group, owners.</summary>
    public const string Header = "header";
    /// <summary>Identification of the parties: IDs, internal codes, parties not stored.</summary>
    public const string PartyId = "party-id";
    /// <summary>Products, units of measure and CN codes.</summary>
    public const string Products = "products";
    /// <summary>Invoice lines without quantity and unit price.</summary>
    public const string Quantities = "quantities";
    /// <summary>VAT ledger documents whose tax code needs a decision.</summary>
    public const string TaxCodes = "tax-codes";
    /// <summary>Everything else.</summary>
    public const string Other = "";

    /// <summary>The groups in the order they are offered.</summary>
    public static readonly IReadOnlyList<string> All = new[] { PartyAddress, NraAccount, Header, PartyId, Products, Quantities, TaxCodes };

    private static readonly HashSet<string> AddressFields = new(StringComparer.Ordinal) { "City", "Country", "BillingCity", "BillingCountry" };
    private static readonly HashSet<string> HeaderSheets = new(StringComparer.Ordinal) { "Header", "BankAccounts", "BeneficialOwners", "UltimateOwners" };
    private static readonly HashSet<string> BankFields = new(StringComparer.Ordinal) { "IBANNumber", "AccountNumber", "BankRegistrationNumber" };
    private static readonly HashSet<string> PartySheets = new(StringComparer.Ordinal) { "Customers", "Suppliers" };
    private static readonly HashSet<string> ProductFields = new(StringComparer.Ordinal) { "ProductCode", "ProductCommodityCode", "UOMBase", "UOMStandard", "UnitOfMeasure" };
    private static readonly HashSet<string> QuantityFields = new(StringComparer.Ordinal) { "Quantity", "UnitPrice" };

    /// <summary>The kind's name, as the monthly file shows it.</summary>
    public static (string Bg, string En) Title(string group) => group switch
    {
        PartyAddress => ("Адреси на контрагенти", "Party addresses"),
        NraAccount => ("Сметки по сметкоплана на НАП", "NRA chart accounts"),
        Header => ("Данни на фирмата", "Company data"),
        PartyId => ("Идентификация на контрагенти", "Party identification"),
        Products => ("Продукти и мерни единици", "Products and units"),
        Quantities => ("Количества във фактурите", "Invoice quantities"),
        TaxCodes => ("Данъчни кодове на документи", "Document tax codes"),
        _ => ("Други", "Other"),
    };

    /// <summary>Where all findings of the kind are fixed.</summary>
    public static (string Bg, string En) FixedIn(string group) => group switch
    {
        PartyAddress => ("Регистър на контрагенти", "Counterparty register"),
        NraAccount => ("Съпоставяне › Сметки", "Mapping › Accounts"),
        Header => ("Клиенти — данни на фирмата", "Clients — company data"),
        PartyId => ("Съпоставяне › Контрагенти", "Mapping › Parties"),
        Products => ("Съпоставяне › Продукти", "Mapping › Products"),
        Quantities => ("Месечен файл › Редове на фактурите", "Monthly file › Invoice lines"),
        TaxCodes => ("Решение по всеки документ", "A decision per document"),
        _ => ("По бележката", "Per finding"),
    };

    /// <summary>The group of a finding, or <see cref="Other"/>.</summary>
    public static string Of(Issue i)
    {
        var code = i.Code;
        var sheet = SheetKey(i.Sheet);
        if (code is "SA-B-PARTY-ADDR" or "WB-PTY-ADDR") return PartyAddress;
        if (code is ("REQ" or "XSD" or "ADDR-COUNTRY") && i.Field is { } f && AddressFields.Contains(f) && IsParty(i.Sheet, sheet)) return PartyAddress;
        if (code is "SA-B-NRA" or "SA-B-ACC-AUTO" or "SA-B-ACC-CLASS" or "SA-B-ACC-PARTY" or "SA-B-ACC-SIDE" or "ACC-NOM" or "GLA-MAP" or "GL-ACC-MAP" ||
            (code == "REQ" && i.Field == "AccountID")) return NraAccount;
        if (code.StartsWith("HDR-", StringComparison.Ordinal) || code is "SA-B-HDR" or "SA-B-IBAN" or "SA-X-IBAN" or "PRE-CONTACT" or "PRE-ULT" or "BANK-IBAN" or "BANK-SORT" ||
            (code is ("REQ" or "XSD") && sheet is not null && HeaderSheets.Contains(sheet)) ||
            // The company's bank accounts have no sheet in the monthly file of a client.
            (code is ("REQ" or "XSD") && i.Sheet is null && i.Field is { } bf && BankFields.Contains(bf))) return Header;
        if (code is "SA-B-PARTY-INT" or "SA-B-PARTY-LINK" or "SA-B-INV-PARTY" or "PARTY-ID" or "PARTY-CHK" or "PARTY-MF" or "PARTY-REG" or "VAT-PREFIX" or "VAT-BG" or "VAT-EIK" or "VAT-EL")
            return PartyId;
        if (code is "SA-B-PRODUCT" or "SA-B-PRODUCT-CODE" or "INVL-PRD" or "UOM-MISSING" or "UOM-NOM" || code.StartsWith("PRD-", StringComparison.Ordinal) ||
            code.StartsWith("CN-", StringComparison.Ordinal) || (code is "REQ" or "XSD" && i.Field is { } pf && ProductFields.Contains(pf))) return Products;
        // The invoice lines' quantity and price: the reports do not have them (imported lines, or "quantity 1 when unknown").
        if (code is "SA-B-QTY" or "INVL-PRICE" || (code is "REQ" or "XSD" && i.Field is { } qf && QuantityFields.Contains(qf))) return Quantities;
        if (i.Key?.StartsWith("SA-B-TAX|", StringComparison.Ordinal) == true) return TaxCodes;
        return Other;
    }

    /// <summary>The key of a template sheet ("Header", "Customers" …), or null when the location is not a sheet (e.g. a party's name).</summary>
    private static string? SheetKey(string? sheet) => string.IsNullOrWhiteSpace(sheet) ? null : Catalog.ByName(sheet)?.Key;

    /// <summary>A finding on a customer or supplier: the monthly file points at the party's name, a template at the sheet.</summary>
    private static bool IsParty(string? sheet, string? key) =>
        !string.IsNullOrWhiteSpace(sheet) && (key is null ? !sheet.StartsWith("XML", StringComparison.Ordinal) : PartySheets.Contains(key));

    /// <summary>The findings of each group (only groups that have any), most errors first.</summary>
    public static List<(string Group, List<Issue> Issues)> Split(IEnumerable<Issue> issues) =>
        issues.GroupBy(Of).Where(g => g.Key != Other)
            .Select(g => (g.Key, g.ToList()))
            .OrderByDescending(g => g.Item2.Count(i => i.Severity == Severity.Error))
            .ThenByDescending(g => g.Item2.Count(i => i.Severity == Severity.Warning))
            .ThenBy(g => All.ToList().IndexOf(g.Key))
            .ToList();
}
