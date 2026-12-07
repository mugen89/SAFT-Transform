using SaftTransform.Core.Building;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>What importing a set of reports for a client did.</summary>
public sealed class SourceImportResult
{
    public required ClientRecord Client { get; init; }
    public bool ClientCreated { get; init; }
    public required MappingSuggester.LearnResult Learned { get; init; }
    /// <summary>IBANs found in the reports and put into the client's empty header.</summary>
    public List<string> IbansAdded { get; } = new();
    /// <summary>Parties that took a country, city or street from the shared counterparty register.</summary>
    public int AddressesFromRegistry { get; set; }
}

/// <summary>A month built from the reports: the assembled file and the result of preparation, validation and XML.</summary>
public sealed class MonthBuildResult
{
    public required AssembleResult Assembled { get; init; }
    public required BuildResult Build { get; init; }
    public required ClientData Data { get; init; }
    /// <summary>The reports the month was built from (the issue log hides the names they give people and firms).</summary>
    public SourceSet? Sources { get; init; }
}

/// <summary>
/// The steps shared by the program and the command line: find or create the client, learn from the reports
/// (accounts, parties, IBANs) and build a month.
/// </summary>
public static class SourceWorkflow
{
    public const string Profile = "software-a";

    /// <summary>The client with the given EIK (else the EIK in the chart of accounts); created when it is not stored yet.</summary>
    public static (ClientRecord Client, bool Created) FindOrCreateClient(ClientDb db, SourceSet set, string? eik = null)
    {
        eik = (eik ?? set.CompanyEik)?.Trim();
        if (string.IsNullOrWhiteSpace(eik))
            throw new InvalidOperationException("Отчетите не съдържат ЕИК на фирмата — изберете клиента. / The reports do not contain the company's EIK — choose the client.");
        var client = db.Clients().FirstOrDefault(c => c.Eik == eik);
        if (client is not null) return (client, false);
        client = new ClientRecord { Name = set.CompanyNames.FirstOrDefault() ?? eik, Eik = eik, Profile = Profile };
        client.Header.Company.RegistrationNumber = eik;
        client.Header.Company.Name = client.Name;
        db.SaveClient(client);
        return (client, true);
    }

    /// <summary>
    /// Stores what the reports say about the client: accounts, parties and their keys (confirmed rows are never
    /// changed), the import history, the folder, and the IBANs when the header has no bank account yet.
    /// </summary>
    public static SourceImportResult Import(ClientDb db, ClientRecord client, SourceSet set, ReferenceData? reference = null, bool created = false)
    {
        var r = reference ?? ReferenceData.Current;
        var learned = MappingSuggester.Learn(db, client.Id, set, r);
        var fromRegistry = db.FillFromRegistry(client.Id);
        db.AddImports(client.Id, set.Files.Select(f => new ImportRecord
        {
            FileName = f.FileName, FilePath = f.Path, Kind = f.Kind.ToString(), Period = f.Period ?? "", Sha256 = f.Sha256,
            Records = f.Records, Errors = f.Errors, Warnings = f.Warnings,
        }));
        var stored = db.Client(client.Id) ?? client;
        var result = new SourceImportResult { Client = stored, ClientCreated = created, Learned = learned, AddressesFromRegistry = fromRegistry.Filled.Count };
        if (stored.Header.Company.BankAccounts.Count == 0 && learned.Ibans.Count > 0)
        {
            foreach (var iban in learned.Ibans)
            {
                stored.Header.Company.BankAccounts.Add(new BankAccount { IBANNumber = iban });
                result.IbansAdded.Add(iban);
            }
        }
        var folder = set.Files.Select(f => Path.GetDirectoryName(f.Path)).FirstOrDefault(d => !string.IsNullOrEmpty(d));
        if (folder is not null) stored.Options.LastFolder = folder;
        db.SaveClient(stored);
        return result;
    }

    /// <summary>
    /// Assembles a month from the reports and the client's data, keeps the new journal IDs, applies the decisions to
    /// the report findings and prepares, validates and writes the file (not saved to disk). Parties without an address
    /// first take what the shared counterparty register knows about them.
    /// </summary>
    public static MonthBuildResult BuildMonth(ClientDb db, long clientId, SourceSet set, int year, int month, BuildOptions? options = null, ReferenceData? reference = null)
    {
        var r = reference ?? ReferenceData.Current;
        var fromRegistry = db.FillFromRegistry(clientId);
        var data = db.Load(clientId);
        var assembled = Assembler.Assemble(set, data, year, month, r);
        if (fromRegistry.Filled.Count > 0)
        {
            var names = fromRegistry.Filled.Select(p => p.Name).ToList();
            assembled.Issues.Info("SA-B-PARTY-REG",
                $"{names.Count} контрагенти получиха адрес от регистъра на контрагенти (по ЕИК, ДДС номер или рег. номер): {ReportReader.Examples(names, 10)}.",
                $"{names.Count} parties took their address from the counterparty register (by EIK, VAT or registration number): {ReportReader.Examples(names, 10)}.");
        }
        if (assembled.NewJournalIds.Count > 0)
        {
            foreach (var (folder, id) in assembled.NewJournalIds) data.Client.Options.JournalIds[folder] = id;
            db.SaveClient(data.Client);
        }
        var maps = new ClientMaps(data);
        var earlier = Resolutions.Apply(set.Issues, maps).Concat(assembled.Issues).ToList();
        var build = ReportBuilder.Build(assembled.File, options ?? new BuildOptions { AllowErrors = true }, r, earlier);
        return new MonthBuildResult { Assembled = assembled, Build = build, Data = data, Sources = set };
    }

    /// <summary>The months the reports cover (journal postings and VAT ledgers), newest first.</summary>
    public static List<(int Year, int Month)> Months(SourceSet set)
    {
        var months = new HashSet<(int, int)>();
        foreach (var a in set.Articles)
            if (a.Posted is { } p) months.Add((p.Year, p.Month));
        foreach (var l in set.SalesLedgers.Concat(set.PurchaseLedgers))
            if (l.Year is { } y && l.Month is { } m) months.Add((y, m));
        return months.OrderByDescending(m => m.Item1).ThenByDescending(m => m.Item2).ToList();
    }

    /// <summary>Writes the four mini workbooks of a client (invoice lines for the built month) into a folder; returns the paths.</summary>
    public static List<string> ExportWorkbooks(ClientDb db, long clientId, MonthBuildResult month, string folder, ReferenceData? reference = null)
    {
        var r = reference ?? ReferenceData.Current;
        Directory.CreateDirectory(folder);
        var data = db.Load(clientId);
        var client = data.Client;
        var period = $"{month.Assembled.Year}-{month.Assembled.Month:00}";
        var paths = new List<string>();
        string PathOf(WorkbookKind kind) => Path.Combine(folder, ClientWorkbooks.FileName(kind, client, period));

        var accounts = PathOf(WorkbookKind.Accounts);
        ClientWorkbooks.ExportAccounts(accounts, client, data.Accounts, r);
        paths.Add(accounts);
        var parties = PathOf(WorkbookKind.Parties);
        ClientWorkbooks.ExportParties(parties, client, data.Parties, data.PartyKeys, r);
        paths.Add(parties);
        var products = PathOf(WorkbookKind.Products);
        ClientWorkbooks.ExportProducts(products, client, data.Products, data.Accounts, month.Assembled.MissingProducts.Keys, r);
        paths.Add(products);
        var lines = PathOf(WorkbookKind.InvoiceLines);
        ClientWorkbooks.ExportInvoiceLines(lines, client, period, month.Assembled.InvoiceLines, data.Accounts, data.Products, r);
        paths.Add(lines);
        return paths;
    }
}
