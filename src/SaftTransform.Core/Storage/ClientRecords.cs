using System.Text.Json.Serialization;
using SaftTransform.Core.Model;

namespace SaftTransform.Core.Storage;

/// <summary>A client (company) whose SAF-T files are prepared, with the data the reports do not contain.</summary>
public sealed class ClientRecord
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>EIK (9 or 13 digits) — also the start of the NRA file name.</summary>
    public string Eik { get; set; } = "";
    /// <summary>Which accounting software the client's exports come from (e.g. <c>software-a</c>).</summary>
    public string Profile { get; set; } = "";
    /// <summary>SAF-T header data: company, address, contact, bank accounts, ownership, accounting basis. The period is set per file.</summary>
    public Header Header { get; set; } = new();
    public ClientOptions Options { get; set; } = new();
    public string Notes { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }

    public override string ToString() => string.IsNullOrWhiteSpace(Eik) ? Name : $"{Name} ({Eik})";
}

/// <summary>Per-client settings stored as JSON (new settings need no database change).</summary>
public sealed class ClientOptions
{
    /// <summary>Where the client's exports were last imported from.</summary>
    public string? LastFolder { get; set; }
    /// <summary>Where the client's SAF-T files are written; empty = next to the exports.</summary>
    public string? OutputFolder { get; set; }
    /// <summary>
    /// Invoice lines without a quantity get quantity 1 and unit price = line amount. Off by default: the NRA expects
    /// real quantities for goods; the accountants decide (see the parser notes).
    /// </summary>
    public bool QuantityOneWhenUnknown { get; set; }
    /// <summary>Journal folder ("Папка") → SAF-T journal ID, kept stable between months.</summary>
    public Dictionary<string, string> JournalIds { get; set; } = new(StringComparer.Ordinal);
    /// <summary>VAT ledger column overrides: "sales:23" → "100218". Empty = the profile defaults.</summary>
    public Dictionary<string, string> TaxCodes { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Accounts whose sub-accounts are customers / suppliers when the account map does not say (prefixes, e.g. "411", "401").</summary>
    public List<string> CustomerAccountPrefixes { get; set; } = new() { "411", "412", "413" };
    public List<string> SupplierAccountPrefixes { get; set; } = new() { "401", "402", "403" };
    /// <summary>
    /// The client's folder under the clients' files folder ("Демо Търговия ЕООД (999000009)"), named once: renaming the
    /// client does not move it. Empty = not made yet.
    /// </summary>
    public string? FilesFolder { get; set; }
    /// <summary>
    /// A code that marks the workbooks for an AI assistant as this client's. It is random and means nothing outside the
    /// program, so the files still do not tell who the client is.
    /// </summary>
    public string? FileKey { get; set; }
    /// <summary>The company names the client's reports print (proved by the EIK in the chart, or confirmed by the user).</summary>
    public List<string> ReportNames { get; set; } = new();
}

/// <summary>How a client account (or sub-account) is reported.</summary>
public sealed class AccountMap
{
    /// <summary>The client's account as used in SAF-T (TaxpayerAccountID): "4112", or "602/4" for a sub-account reported on its own.</summary>
    public string Account { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>NRA account (AccountID) from the NRA chart, e.g. 411 or 60206.</summary>
    public string NraAccount { get; set; } = "";
    /// <summary>Active, Passive or Bifunctional.</summary>
    public string AccountType { get; set; } = "";
    /// <summary>What the sub-accounts are: see <see cref="Analytics"/>. Only for synthetic accounts.</summary>
    public string Analytics { get; set; } = "";
    /// <summary>Fixed currency of a currency account (USD …); empty = the account is kept in EUR or the currency varies.</summary>
    public string Currency { get; set; } = "";
    /// <summary>What "Колич." means on this account: <c>currency</c> (amount in foreign currency), <c>quantity</c>, or empty (not used).</summary>
    public string QuantityMeaning { get; set; } = "";
    /// <summary>The user has reviewed the line (suggestions are not confirmed).</summary>
    public bool Confirmed { get; set; }
    /// <summary>Where the row's values come from: see <see cref="AccountOrigins"/>.</summary>
    public string Origin { get; set; } = "";

    [JsonIgnore]
    public bool IsSubAccount => Account.Contains('/');
}

/// <summary>Values of <see cref="AccountMap.Origin"/>.</summary>
public static class AccountOrigins
{
    /// <summary>Proposed by the program on an import; replaced by a newer proposal until the user touches the row.</summary>
    public const string Auto = "auto";
    /// <summary>Changed by the user in the mapping's table.</summary>
    public const string User = "user";
    /// <summary>Read from the accounts workbook.</summary>
    public const string Import = "import";
    /// <summary>Copied from another client's mapping.</summary>
    public const string Copy = "copy";
    /// <summary>Taken from an AI assistant's answer (the accounts workbook for AI).</summary>
    public const string Ai = "ai";
}

/// <summary>Values of <see cref="AccountMap.Analytics"/>.</summary>
public static class Analytics
{
    /// <summary>No sub-accounts (or none that matter): the account is reported as it is.</summary>
    public const string None = "";
    /// <summary>Sub-accounts are customers: SAF-T account = the synthetic account, party = CustomerID.</summary>
    public const string Customers = "customers";
    /// <summary>Sub-accounts are suppliers: SAF-T account = the synthetic account, party = SupplierID.</summary>
    public const string Suppliers = "suppliers";
    /// <summary>Each sub-account is a SAF-T account of its own ("602/4"), with its own NRA account.</summary>
    public const string Split = "split";
    /// <summary>Sub-accounts are merged into the synthetic account.</summary>
    public const string Merge = "merge";

    public static readonly string[] All = { None, Customers, Suppliers, Split, Merge };

    public static bool IsParty(string? a) => a is Customers or Suppliers;
}

/// <summary>A customer or supplier with the identification the reports lack.</summary>
public sealed class PartyRecord
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Registration number: EIK, EGN or the foreign registration / VAT number.</summary>
    public string Registration { get; set; } = "";
    /// <summary>VAT number with the country prefix (BG…, RO… ).</summary>
    public string Vat { get; set; } = "";
    /// <summary>ISO 3166-1 alpha-2 (BG, RO …).</summary>
    public string Country { get; set; } = "";
    public string City { get; set; } = "";
    public string Street { get; set; } = "";
    public string PostalCode { get; set; } = "";
    /// <summary>SAF-T party ID chosen by the user (10…, 11…, 12…, 14…, 15…); empty = derived from VAT / registration.</summary>
    public string SaftId { get; set; } = "";
    /// <summary>Related party: Y or N.</summary>
    public string Related { get; set; } = "N";
    /// <summary>The program's own party number (from the placeholder ID 999…NNNNN), when known.</summary>
    public string InternalCode { get; set; } = "";
    /// <summary>Usual currency of the party's documents (USD …) when the account does not tell; empty = EUR / unknown.</summary>
    public string Currency { get; set; } = "";
    public bool Confirmed { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>The entry of the shared counterparty register the party is linked to (set when the party is saved).</summary>
    public long? RegistryId { get; set; }
    /// <summary>Where the EIK / registration number came from: one of <see cref="PartySources"/>; empty = not known (saved before 1.1.0-beta.10).</summary>
    public string RegistrationSource { get; set; } = "";
    /// <summary>Where the VAT number came from: one of <see cref="PartySources"/>.</summary>
    public string VatSource { get; set; } = "";
    /// <summary>Where the address (country, city, street, postal code) came from: one of <see cref="PartySources"/>.</summary>
    public string AddressSource { get; set; } = "";

    public bool HasAddress => Country.Trim().Length > 0 && City.Trim().Length > 0;

    public PartyRecord Copy() => (PartyRecord)MemberwiseClone();

    public override string ToString() => Name;
}

/// <summary>
/// Values of <see cref="PartyRecord.RegistrationSource"/>, <see cref="PartyRecord.VatSource"/> and <see cref="PartyRecord.AddressSource"/>:
/// how the program came to know a party's numbers and address. A step that fills a value sets its source; a value that
/// changes when the party is saved and whose source no step set was typed in by hand.
/// </summary>
public static class PartySources
{
    /// <summary>The imported reports (the party ID printed in the journal or the VAT ledgers).</summary>
    public const string Reports = "reports";
    /// <summary>The parties workbook (Excel) imported back.</summary>
    public const string Excel = "excel";
    /// <summary>Typed in by hand in the program.</summary>
    public const string User = "user";
    /// <summary>The EU VAT information exchange system (an address from a register entry VIES filled).</summary>
    public const string Vies = "vies";
    /// <summary>An AI assistant's workbook imported back.</summary>
    public const string Ai = "ai";
    /// <summary>The shared counterparty register (what another client's data or the register itself knows).</summary>
    public const string Registry = "registry";

    public static readonly string[] All = { Reports, Excel, User, Vies, Ai, Registry };
}

/// <summary>How a party appears in the reports. <see cref="Kind"/>: <c>sub</c> = "account/sub-account", <c>id</c> = ID as printed, <c>name</c> = name key.</summary>
public sealed record PartyKey(string Kind, string Key, long PartyId);

/// <summary>
/// A product (SAF-T Products), found by its code (imported invoice lines) or as the default product of an account
/// (invoice lines built from the journal). The code "0" (expenses and fixed assets that are not stock) is never stored.
/// </summary>
public sealed class ProductMap
{
    /// <summary>Product code: the key (case is ignored).</summary>
    public string ProductCode { get; set; } = "";
    /// <summary>The client's account (or "account/sub") whose invoice lines get this product by default (e.g. 7022); empty = used only by its code.</summary>
    public string Account { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>01 goods, 02 services.</summary>
    public string GoodsServices { get; set; } = "";
    /// <summary>CN8 commodity code (8 digits); 00000000 for services.</summary>
    public string CnCode { get; set; } = "";
    /// <summary>Unit of measure (NRA list).</summary>
    public string Uom { get; set; } = "";
    public string ProductGroup { get; set; } = "";
}

/// <summary>A decision about one finding: keep it as acknowledged, or use a value instead of the reported one.</summary>
public sealed class Resolution
{
    public string IssueKey { get; set; } = "";
    /// <summary><c>ignore</c> (acknowledged) or <c>value</c> (use <see cref="Value"/>).</summary>
    public string Action { get; set; } = "ignore";
    public string Value { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

public sealed class ImportRecord
{
    public long Id { get; set; }
    public DateTime ImportedUtc { get; set; }
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Period { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public int Records { get; set; }
    public int Errors { get; set; }
    public int Warnings { get; set; }
}

/// <summary>An invoice line brought in by the mini import (quantity, unit, price, product) for a document from the VAT ledgers.</summary>
public sealed class InvoiceLineData
{
    /// <summary>S = sales, P = purchases.</summary>
    public string Side { get; set; } = "S";
    /// <summary>Document number without leading zeros.</summary>
    public string DocNumber { get; set; } = "";
    public DateOnly DocDate { get; set; }
    public int LineNo { get; set; }
    /// <summary>The client's account of the line (as in the journal), when the line comes from a posting.</summary>
    public string Account { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal? Quantity { get; set; }
    public string Uom { get; set; } = "";
    public decimal? UnitPrice { get; set; }
    public decimal? Amount { get; set; }
    public string TaxCode { get; set; } = "";
}
