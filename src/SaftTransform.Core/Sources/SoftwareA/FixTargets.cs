using SaftTransform.Core.Excel;
using SaftTransform.Core.Model;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>Where in the program a finding of the monthly file is fixed.</summary>
public enum FixPlace
{
    /// <summary>Nothing to fill in: the finding's text says what it is about.</summary>
    None,
    /// <summary>The counterparty register, "To fill in": a party's city and country.</summary>
    PartyAddress,
    /// <summary>Mapping › Parties: a party's identification, or an address already filled in that is wrong.</summary>
    Party,
    /// <summary>Mapping › Accounts: the NRA account of an account.</summary>
    Account,
    /// <summary>Mapping › Products: the default product of an account, or a product's data.</summary>
    Product,
    /// <summary>The month's invoice lines: quantity, unit, unit price, product.</summary>
    InvoiceLine,
    /// <summary>Clients: the company's own data (<see cref="FixTarget.Field"/> says which).</summary>
    Client,
    /// <summary>A decision in the finding's review: acknowledge it, or give the value to use.</summary>
    Decision,
    /// <summary>The reports: fixed in the accounting program, then exported again.</summary>
    Report,
}

/// <summary>The place, record and field where a finding is fixed (<see cref="FixTargets.Of"/>).</summary>
public sealed record FixTarget(FixPlace Place)
{
    /// <summary>
    /// The field to put the cursor in. Parties: City, Country, SaftId, Vat. Accounts: NraAccount. Products: ProductCode,
    /// CnCode, Uom, GoodsServices, Description. Invoice lines: Quantity, UnitPrice. Client: the template's column keys
    /// (City, ContactFirstName, IsPartOfGroup …) or BankAccounts, BeneficialOwners, UltimateOwners; null = where data is missing.
    /// </summary>
    public string? Field { get; init; }

    /// <summary>A summary of the month: all findings of the kind are fixed there, not one record.</summary>
    public bool All { get; init; }

    /// <summary>The stored parties the finding is about (several when names repeat); empty when unknown.</summary>
    public IReadOnlyList<long> PartyIds { get; init; } = Array.Empty<long>();

    /// <summary>The party's name, to search for when it is not stored.</summary>
    public string? PartyName { get; init; }

    /// <summary>The client's account ("602" or "602/3").</summary>
    public string? Account { get; init; }

    public string? ProductCode { get; init; }

    /// <summary>The invoice line, as the month's invoice lines list it.</summary>
    public InvoiceLineExport? Line { get; init; }

    /// <summary>The report the finding is in (its full path) and the row, for <see cref="FixPlace.Report"/>.</summary>
    public string? File { get; init; }

    public int? Row { get; init; }
}

/// <summary>
/// Leads from a finding of the monthly file to the form where it is fixed: the register for a party's address, the
/// mapping for accounts, parties and products, the invoice lines for quantities, the client for the company's data.
/// The findings point at their record by its location: a party's name, an account, a product code or a report row.
/// </summary>
public static class FixTargets
{
    public static FixTarget Of(Issue issue, MonthBuildResult month)
    {
        var at = issue.Sheet is null ? null : issue.Row is { } row ? $"{issue.Sheet}!{row}" : issue.Sheet;
        switch (IssueGroups.Of(issue))
        {
            case IssueGroups.PartyAddress:
                return PartyAddress(issue, at, month);
            case IssueGroups.PartyId:
                return PartyData(issue, at, month);
            case IssueGroups.NraAccount:
                return AccountOf(issue, at, month);
            case IssueGroups.Products:
                return ProductOf(issue, at, month);
            case IssueGroups.Quantities:
                return LineOf(issue, at, month);
            case IssueGroups.Header:
                return new FixTarget(FixPlace.Client) { Field = ClientField(issue), All = issue.Code == "SA-B-HDR" };
            case IssueGroups.TaxCodes:
                return new FixTarget(FixPlace.Decision);
        }
        // A finding that waits for a decision (an open question, say) is settled in the panel next to the list.
        if (issue.Key is not null && issue.Severity != Severity.Info) return new FixTarget(FixPlace.Decision);
        if (issue.Sheet is not null && month.Sources?.Files.FirstOrDefault(f => string.Equals(f.FileName, issue.Sheet, StringComparison.OrdinalIgnoreCase)) is { } file)
            return new FixTarget(FixPlace.Report) { File = file.Path, Row = issue.Row };
        return new FixTarget(FixPlace.None);
    }

    // ------------------------------------------------------------------ parties

    private static FixTarget PartyAddress(Issue issue, string? at, MonthBuildResult month)
    {
        var field = issue.Field is "Country" or "BillingCountry" ? "Country" : "City";
        if (issue.Code.StartsWith("SA-B-", StringComparison.Ordinal) || issue.Code.StartsWith("WB-", StringComparison.Ordinal))
            return new FixTarget(FixPlace.PartyAddress) { Field = field, All = true };
        var (ids, name) = PartiesAt(issue, at, month);
        var parties = month.Data.Parties.Where(p => ids.Contains(p.Id)).ToList();
        // A party with a city and a country (a wrong country code, say) is not in the register's list to fill in.
        var place = parties.Count > 0 && parties.All(p => p.HasAddress && !TestValues.Has(p)) ? FixPlace.Party : FixPlace.PartyAddress;
        return new FixTarget(place) { Field = field, PartyIds = ids, PartyName = name };
    }

    private static FixTarget PartyData(Issue issue, string? at, MonthBuildResult month)
    {
        if (issue.Code.StartsWith("SA-B-", StringComparison.Ordinal)) return new FixTarget(FixPlace.Party) { All = true, Field = "SaftId" };
        var (ids, name) = PartiesAt(issue, at, month);
        var field = issue.Code.StartsWith("VAT-", StringComparison.Ordinal) ? "Vat" : "SaftId";
        return new FixTarget(FixPlace.Party) { Field = field, PartyIds = ids, PartyName = name };
    }

    /// <summary>
    /// The parties at a location: a customer or supplier record is named after the party (<see cref="Assembler.PartyRef"/>),
    /// a document by its VAT ledger row.
    /// </summary>
    private static (List<long> Ids, string? Name) PartiesAt(Issue issue, string? at, MonthBuildResult month)
    {
        if (at is null) return (new List<long>(), null);
        var lines = month.Assembled.InvoiceLines.Where(l => l.DocumentRef == at).ToList();
        var byDocument = lines.Select(l => l.PartyId).Where(id => id != 0).Distinct().ToList();
        if (byDocument.Count > 0) return (byDocument, lines[0].PartyName);
        var invoice = Invoices(month.Assembled.File).FirstOrDefault(i => i.Invoice.SourceRef == at).Invoice;
        var name = invoice is not null ? (invoice.CustomerInfo ?? invoice.SupplierInfo)?.Name : issue.Row is null ? issue.Sheet : null;
        if (string.IsNullOrWhiteSpace(name)) return (new List<long>(), null);
        var key = name.Replace('!', ' ').Trim();
        var ids = month.Data.Parties.Where(p => Assembler.PartyRef(p) == key).Select(p => p.Id).ToList();
        return (ids, name);
    }

    // ------------------------------------------------------------------ accounts and products

    /// <summary>The findings on a mapping that looks wrong (<see cref="AccountAdvice"/>): each names the row it is about.</summary>
    public static readonly IReadOnlySet<string> DoubtCodes = new HashSet<string>(StringComparer.Ordinal) { "SA-B-ACC-CLASS", "SA-B-ACC-PARTY", "SA-B-ACC-SIDE" };

    private static FixTarget AccountOf(Issue issue, string? at, MonthBuildResult month)
    {
        // A mapping that looks wrong names its row (the account) and the field to check.
        if (DoubtCodes.Contains(issue.Code) && issue.Sheet is { Length: > 0 } row)
            return new FixTarget(FixPlace.Account) { Account = row, Field = issue.Field ?? "NraAccount" };
        if (issue.Code.StartsWith("SA-B-", StringComparison.Ordinal)) return new FixTarget(FixPlace.Account) { All = true, Field = "NraAccount" };
        return new FixTarget(FixPlace.Account) { Account = AccountAt(issue, at, month), Field = "NraAccount" };
    }

    /// <summary>
    /// The client's account at a location: an account of the chart, or the account of a journal or invoice line. A journal
    /// row holds a debit and a credit line: the one with the NRA account the finding names (none, for a missing one).
    /// </summary>
    private static string? AccountAt(Issue issue, string? at, MonthBuildResult month)
    {
        if (at is null) return null;
        var f = month.Assembled.File;
        if (f.MasterFiles.GeneralLedgerAccounts.FirstOrDefault(a => a.SourceRef == at) is { } account) return account.TaxpayerAccountID;
        var named = issue.Value?.Trim() ?? "";
        var lines = f.GeneralLedgerEntries.AllTransactions.SelectMany(t => t.Lines)
            .Where(l => l.SourceRef == at && !string.IsNullOrWhiteSpace(l.TaxpayerAccountID)).Select(l => (Local: l.TaxpayerAccountID!, Nra: l.AccountID))
            .Concat(Invoices(f).SelectMany(i => i.Invoice.Lines).Where(l => l.SourceRef == at).Select(l => (Local: "", Nra: l.AccountID)))
            .ToList();
        var line = lines.FirstOrDefault(l => (l.Nra?.Trim() ?? "") == named);
        if (line.Local is { Length: > 0 }) return line.Local;
        if (line.Local is not null || lines.Count == 0)
            return month.Assembled.InvoiceLines.FirstOrDefault(l => l.SourceRef == at && l.Line.Account.Length > 0)?.Line.Account;
        return lines.Select(l => l.Local).Distinct().Count() == 1 ? lines[0].Local : null;
    }

    private static FixTarget ProductOf(Issue issue, string? at, MonthBuildResult month)
    {
        if (issue.Code.StartsWith("SA-B-", StringComparison.Ordinal)) return new FixTarget(FixPlace.Product) { All = true, Field = "ProductCode" };
        var field = issue.Field switch
        {
            "ProductCommodityCode" => "CnCode",
            "UOMBase" or "UOMStandard" or "UnitOfMeasure" or "InvoiceUOM" => "Uom",
            "GoodsServicesID" => "GoodsServices",
            "Description" => "Description",
            _ => "ProductCode",
        };
        var f = month.Assembled.File;
        if (at is not null && f.MasterFiles.Products.FirstOrDefault(p => p.SourceRef == at) is { } product)
            return new FixTarget(FixPlace.Product) { ProductCode = product.ProductCode, Field = field };
        var line = at is null ? null : month.Assembled.InvoiceLines.FirstOrDefault(l => l.SourceRef == at);
        // A line that names a product the products do not have: that code is added (or corrected on the line).
        if (issue.Code == "INVL-PRD" && !string.IsNullOrWhiteSpace(issue.Value))
            return new FixTarget(FixPlace.Product) { ProductCode = issue.Value.Trim(), Account = line is null ? null : MissingKey(line, month), Line = line, Field = "ProductCode" };
        // A line without a product: its account gets a default product.
        if (line is not null) return new FixTarget(FixPlace.Product) { Account = MissingKey(line, month), Line = line, Field = "ProductCode" };
        return new FixTarget(FixPlace.Product) { Field = field };
    }

    /// <summary>The account a line's product is looked up by, as the month's list of accounts without a product names it.</summary>
    private static string MissingKey(InvoiceLineExport line, MonthBuildResult month)
    {
        var account = line.Line.Account;
        var slash = account.IndexOf('/');
        if (slash > 0 && !month.Assembled.MissingProducts.ContainsKey(account) && month.Assembled.MissingProducts.ContainsKey(account[..slash])) return account[..slash];
        return account;
    }

    // ------------------------------------------------------------------ invoice lines and the company

    private static FixTarget LineOf(Issue issue, string? at, MonthBuildResult month)
    {
        var field = issue.Field == "UnitPrice" ? "UnitPrice" : "Quantity";
        if (issue.Code.StartsWith("SA-B-", StringComparison.Ordinal)) return new FixTarget(FixPlace.InvoiceLine) { All = true, Field = field };
        var lines = at is null ? new List<InvoiceLineExport>() : month.Assembled.InvoiceLines.Where(l => l.SourceRef == at).ToList();
        if (lines.Count == 0 && at is not null) lines = month.Assembled.InvoiceLines.Where(l => l.DocumentRef == at).ToList();
        // Several lines of one report row: the first that lacks what the finding asks for.
        var line = lines.FirstOrDefault(l => field == "UnitPrice" ? l.Line.UnitPrice is null : l.Line.Quantity is null) ?? lines.FirstOrDefault();
        return new FixTarget(FixPlace.InvoiceLine) { Line = line, Field = field };
    }

    /// <summary>The company field (or list) a finding is about; null when it is about the company data as a whole.</summary>
    private static string? ClientField(Issue issue)
    {
        var byCode = issue.Code switch
        {
            "HDR-BANK" or "BANK-IBAN" or "BANK-SORT" or "SA-B-IBAN" or "SA-X-IBAN" => "BankAccounts",
            "HDR-ULT" or "HDR-ULT-EIK" or "PRE-ULT" => "UltimateOwners",
            "HDR-BO-NONE" or "HDR-BO-EGN" => "BeneficialOwners",
            "HDR-GROUP" => "IsPartOfGroup",
            "HDR-ADDR" => "City",
            "HDR-CONTACT" => "ContactFirstName",
            "PRE-CONTACT" => "Telephone",
            "HDR-EIK" => "RegistrationNumber",
            "HDR-BASIS" => "TaxAccountingBasis",
            "SA-B-HDR" => "",
            _ => null,
        };
        if (byCode is not null) return byCode.Length == 0 ? null : byCode;
        switch (Catalog.ByName(issue.Sheet ?? "")?.Key)
        {
            case "BankAccounts":
                return "BankAccounts";
            case "BeneficialOwners":
                return "BeneficialOwners";
            case "UltimateOwners":
                return "UltimateOwners";
        }
        return issue.Field switch
        {
            null or "" or "Company" => null,
            "IBANNumber" or "AccountNumber" or "AccountName" or "BankRegistrationNumber" => "BankAccounts",
            "EGN" => "BeneficialOwners",
            "UICBG" or "CountryForeign" => "UltimateOwners",
            var f when f.StartsWith("UltimateOwner", StringComparison.Ordinal) => "UltimateOwners",
            var f when f.StartsWith("BeneficialOwner", StringComparison.Ordinal) || f.StartsWith("Beneficial", StringComparison.Ordinal) => "BeneficialOwners",
            var f => f,
        };
    }

    private static IEnumerable<(bool Sales, Invoice Invoice)> Invoices(AuditFile f) =>
        f.SourceDocuments.SalesInvoices.Invoices.Select(i => (true, i)).Concat(f.SourceDocuments.PurchaseInvoices.Invoices.Select(i => (false, i)));
}
