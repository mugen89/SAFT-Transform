namespace SaftTransform.Core.Model;

/// <summary>
/// In-memory Bulgarian SAF-T file. One class covers all three report types; the XML writer emits only
/// the parts that belong to <see cref="ReportType"/>.
/// </summary>
public sealed class AuditFile
{
    public ReportType ReportType { get; set; } = ReportType.Monthly;
    public Header Header { get; set; } = new();
    public MasterFiles MasterFiles { get; set; } = new();
    /// <summary>Optional monthly CorrespondingAccountsReport.</summary>
    public List<CorrespondingAccountReport> CorrespondingAccounts { get; set; } = new();
    public GeneralLedgerEntries GeneralLedgerEntries { get; set; } = new();
    public SourceDocuments SourceDocuments { get; set; } = new();

    /// <summary>Cell positions of the workbook the file was imported from (messages only; not written to XML).</summary>
    public SourceLayout? Layout { get; set; }

    /// <summary>The submitting company's party ID in NRA form (e.g. "10" + EIK), used when a line has no counterparty.</summary>
    public string? OwnPartyId =>
        string.IsNullOrWhiteSpace(Header.Company.RegistrationNumber) ? null
        : Identifiers.PartyId.FromEik(Header.Company.RegistrationNumber!);
}
