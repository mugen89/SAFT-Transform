using System.Security.Cryptography;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>One imported file: what it is and what was found in it.</summary>
public sealed class SourceFileInfo
{
    public required string Path { get; init; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public ReportKind Kind { get; init; }
    public string Sha256 { get; init; } = "";
    public long Size { get; init; }
    /// <summary>Documents / rows / accounts read, depending on the report.</summary>
    public int Records { get; init; }
    /// <summary>Human-readable period or date of the report, e.g. "01.01.2026 – 31.01.2026".</summary>
    public string? Period { get; init; }
    public int Errors { get; init; }
    public int Warnings { get; init; }
    public SourceReport? Report { get; init; }
}

/// <summary>
/// The reports imported together for one client (normally a folder of exports): parsed, checked one by one and
/// then against each other (<see cref="SourceChecks"/>). The assembler builds the SAF-T file from this set.
/// </summary>
public sealed class SourceSet
{
    public List<SourceFileInfo> Files { get; } = new();
    public List<ChartReport> Charts { get; } = new();
    public List<TrialBalanceReport> TrialBalances { get; } = new();
    public List<VatLedgerReport> SalesLedgers { get; } = new();
    public List<VatLedgerReport> PurchaseLedgers { get; } = new();
    public List<JournalReport> Journals { get; } = new();
    public IssueList Issues { get; } = new();

    public ChartReport? ChartList => Charts.FirstOrDefault(c => c.Kind == ReportKind.ChartList);
    public ChartReport? ChartIndividual => Charts.FirstOrDefault(c => c.Kind == ReportKind.ChartIndividual);

    /// <summary>All journal articles of all imported journals, in file order (duplicates removed).</summary>
    public List<JournalArticle> Articles { get; } = new();

    public IEnumerable<JournalLine> JournalLines => Articles.SelectMany(a => a.Lines);

    /// <summary>The company names printed in the reports (should all be the same client).</summary>
    public IEnumerable<string> CompanyNames => Files.Select(f => f.Report?.CompanyName).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase);

    public string? CompanyEik => ChartList?.CompanyEik;

    /// <summary>Folders and files: every supported spreadsheet in a folder (not its sub-folders).</summary>
    public static IEnumerable<string> FilesIn(string folder) =>
        Directory.EnumerateFiles(folder).Where(SourceTableReader.IsSupported).Where(f => !System.IO.Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

    public static SourceSet Load(IEnumerable<string> paths)
    {
        var set = new SourceSet();
        foreach (var path in paths)
        {
            var issues = new IssueList();
            var report = ReportReader.Read(path, issues);
            set.Add(path, report, issues);
        }
        set.Finish();
        return set;
    }

    /// <summary>Adds an already parsed report (tests build them in memory).</summary>
    public void Add(string path, SourceReport? report, IssueList issues)
    {
        string sha = "";
        long size = 0;
        try
        {
            if (File.Exists(path))
            {
                using var s = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                size = s.Length;
                sha = Convert.ToHexString(SHA256.HashData(s));
            }
        }
        catch (IOException)
        {
            // The hash is only for the import history.
        }
        var (records, period) = report switch
        {
            ChartReport c => (c.Accounts.Count + c.SubAccounts.Count, c.AsOf is { } d ? d.ToString("dd.MM.yyyy") : null),
            TrialBalanceReport tb => (tb.Rows.Count, tb.From is { } f && tb.To is { } t ? $"{f:dd.MM.yyyy} – {t:dd.MM.yyyy}" : null),
            JournalReport j => (j.Articles.Count, j.FirstPosting is { } f && j.LastPosting is { } l ? $"{f:dd.MM.yyyy} – {l:dd.MM.yyyy}" : null),
            VatLedgerReport v => (v.Rows.Count, v.Month is { } m && v.Year is { } y ? $"{m:00}.{y}" : null),
            _ => (0, null),
        };
        Files.Add(new SourceFileInfo
        {
            Path = path,
            Kind = report?.Kind ?? ReportKind.Unknown,
            Sha256 = sha,
            Size = size,
            Records = records,
            Period = period,
            Errors = issues.ErrorCount,
            Warnings = issues.WarningCount,
            Report = report,
        });
        Issues.AddRange(issues);
        switch (report)
        {
            case ChartReport c: Charts.Add(c); break;
            case TrialBalanceReport tb: TrialBalances.Add(tb); break;
            case JournalReport j: Journals.Add(j); break;
            case VatLedgerReport v when v.IsSales: SalesLedgers.Add(v); break;
            case VatLedgerReport v: PurchaseLedgers.Add(v); break;
        }
    }

    /// <summary>Merges the journals and runs the checks between the reports.</summary>
    public void Finish()
    {
        Articles.Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var j in Journals)
            foreach (var a in j.Articles)
            {
                if (seen.Add(a.Key)) Articles.Add(a);
                else
                    Issues.Warning("SA-X-JDUP", $"Статия {a.Key} е в повече от една хронология — взема се веднъж.", $"Article {a.Key} is in more than one journal — it is taken once.",
                        a.SourceRef, null, a.Key);
            }
        foreach (var kind in new[] { ReportKind.ChartList, ReportKind.ChartIndividual })
            if (Charts.Count(c => c.Kind == kind) > 1)
                Issues.Warning("SA-X-TWICE", "Сметкопланът е импортиран повече от веднъж — използва се първият файл.", "The chart of accounts was imported more than once — the first file is used.",
                    Charts.Where(c => c.Kind == kind).Skip(1).First().FileName);
        SourceChecks.Run(this);
    }

    /// <summary>The trial balance that covers exactly the given month, if any.</summary>
    public TrialBalanceReport? TrialBalanceFor(int year, int month) =>
        TrialBalances.FirstOrDefault(t => t.From == new DateOnly(year, month, 1) && t.To == new DateOnly(year, month, DateTime.DaysInMonth(year, month)));

    /// <summary>The trial balance with the latest start not after the given month — its opening balances plus the journal give any later month.</summary>
    public TrialBalanceReport? TrialBalanceBefore(int year, int month)
    {
        var start = new DateOnly(year, month, 1);
        return TrialBalances.Where(t => t.From is { } f && f <= start).OrderByDescending(t => t.From).FirstOrDefault();
    }

    public VatLedgerReport? SalesLedgerFor(int year, int month) => SalesLedgers.FirstOrDefault(l => l.Year == year && l.Month == month);

    public VatLedgerReport? PurchaseLedgerFor(int year, int month) => PurchaseLedgers.FirstOrDefault(l => l.Year == year && l.Month == month);

    /// <summary>The months the set can produce a SAF-T file for: months with postings in the journal (newest first).</summary>
    public IReadOnlyList<(int Year, int Month)> Months() =>
        Articles.Where(a => a.Posted is not null).Select(a => (a.Posted!.Value.Year, a.Posted!.Value.Month)).Distinct().OrderByDescending(m => m).ToList();
}
