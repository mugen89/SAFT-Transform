using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>
/// The program's own copy of each client's files, a folder per client and month: the reports a month was built from,
/// the versions they replaced, and what changed between two versions of a report or two XML files.
/// </summary>
public sealed class ClientFilesTests
{
    private sealed record Setup(ClientDb Db, ClientRecord Client, SourceSet Set, ClientFiles Files);

    private static Setup Imported(SoftwareAWorkspace w)
    {
        var set = w.Load();
        var db = w.NewDb();
        var (client, created) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set, created: created);
        return new Setup(db, db.Client(client.Id)!, set, new ClientFiles(Path.Combine(w.Root, "Клиенти")));
    }

    /// <summary>A corrected export: the copy of a report in another folder, with one cell changed.</summary>
    private static string Corrected(SoftwareAWorkspace w, string file, Action<ClosedXML.Excel.IXLWorksheet> change)
    {
        var folder = Path.Combine(w.Root, "corrected");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file);
        File.Copy(w.PathOf(file), path, overwrite: true);
        SoftwareAWorkspace.Edit(path, change);
        return path;
    }

    private static List<ArchivedFile> Month(Setup s, string month = "2026-01") => s.Files.Groups(s.Db, s.Client).Single(g => g.Key == month).Files;

    [Fact]
    public void The_month_keeps_the_reports_it_was_built_from_once()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);

        var first = s.Files.KeepReports(s.Db, s.Client, s.Set, 2026, 1);
        Assert.Equal(6, first.Added.Count);
        Assert.Empty(first.Replaced);
        var dir = s.Files.Folder(s.Db, s.Client, "2026-01");
        Assert.All(Month(s), f => Assert.True(File.Exists(Path.Combine(dir, ClientFiles.ReportsFolder, f.Name))));
        Assert.All(Month(s), f => Assert.StartsWith(w.Reports, f.From));

        // The same reports again (a second build): nothing copied, nothing replaced.
        var again = s.Files.KeepReports(s.Db, s.Client, s.Set, 2026, 1);
        Assert.Empty(again.Added);
        Assert.Empty(again.Replaced);
        Assert.Equal(6, Month(s).Count);
    }

    [Fact]
    public void A_corrected_export_replaces_the_old_one_which_is_kept_apart()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);
        s.Files.KeepReports(s.Db, s.Client, s.Set, 2026, 1);

        // The sales ledger exported again with one amount corrected; the month built from it.
        var corrected = Corrected(w, SoftwareADemo.SalesLedgerFile, ws => ws.Cell(5, 11).Value = ws.Cell(5, 11).GetDouble() + 100);
        var set = SourceSet.Load(w.Files.Where(p => Path.GetFileName(p) != SoftwareADemo.SalesLedgerFile).Append(corrected));
        var kept = s.Files.KeepReports(s.Db, s.Client, set, 2026, 1);

        var added = Assert.Single(kept.Added);
        Assert.Equal(corrected, added.From);
        var replaced = Assert.Single(kept.Replaced);
        Assert.Equal(nameof(ReportKind.SalesLedger), replaced.Kind);
        Assert.True(replaced.Replaced);
        Assert.StartsWith(ClientFiles.ReplacedFolder, replaced.Folder);
        var files = Month(s);
        Assert.Equal(6, files.Count(f => !f.Replaced));
        var dir = s.Files.Folder(s.Db, s.Client, "2026-01");
        Assert.True(File.Exists(Path.Combine(dir, replaced.Folder, replaced.Name)));

        // What changed: the one amount of the one document.
        var diff = ReportCompare.Compare(ReportReader.Read(Path.Combine(dir, replaced.Folder, replaced.Name), new IssueList())!,
            ReportReader.Read(Path.Combine(dir, ClientFiles.ReportsFolder, added.Name), new IssueList())!);
        Assert.Equal(0, diff.Added);
        Assert.Equal(0, diff.Removed);
        Assert.Contains(diff.Lines, l => l.Bg.StartsWith("≠", StringComparison.Ordinal));
        Assert.False(diff.Same);
    }

    [Fact]
    public void A_report_the_month_no_longer_uses_moves_to_the_replaced_ones()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);
        s.Files.KeepReports(s.Db, s.Client, s.Set, 2026, 1);
        var set = SourceSet.Load(w.Files.Where(p => Path.GetFileName(p) != SoftwareADemo.PurchaseLedgerFile));
        var kept = s.Files.KeepReports(s.Db, s.Client, set, 2026, 1);
        Assert.Empty(kept.Added);
        Assert.Equal(nameof(ReportKind.PurchaseLedger), Assert.Single(kept.Replaced).Kind);
        Assert.Equal(5, Month(s).Count(f => !f.Replaced));
    }

    [Fact]
    public void A_report_changed_on_disk_after_it_was_read_is_not_kept_as_the_months()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);
        s.Files.KeepReports(s.Db, s.Client, s.Set, 2026, 1);
        // Exported again over the same file, but not read again: the month was built from what was read.
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws => ws.Cell(5, 11).Value = ws.Cell(5, 11).GetDouble() + 1);
        var kept = s.Files.KeepReports(s.Db, s.Client, s.Set, 2026, 1);
        Assert.Equal(w.PathOf(SoftwareADemo.SalesLedgerFile), Assert.Single(kept.Skipped));
        Assert.Empty(kept.Added);
        Assert.Empty(kept.Replaced);
    }

    [Fact]
    public void An_XML_saved_again_replaces_the_one_before()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);
        var xml = Path.Combine(w.Root, "out", "999000009_01_2026.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(xml)!);
        File.WriteAllText(xml, "<a>1</a>");
        var (first, none) = s.Files.Keep(s.Db, s.Client, "2026-01", ClientFiles.XmlFolder, xml, ClientFiles.XmlKind, "01.2026");
        Assert.Null(none);
        // Saved again with the same content: the same entry.
        Assert.Null(s.Files.Keep(s.Db, s.Client, "2026-01", ClientFiles.XmlFolder, xml, ClientFiles.XmlKind, "01.2026").Replaced);
        File.WriteAllText(xml, "<a>2</a>");
        var (second, replaced) = s.Files.Keep(s.Db, s.Client, "2026-01", ClientFiles.XmlFolder, xml, ClientFiles.XmlKind, "01.2026");
        Assert.NotNull(replaced);
        Assert.Equal(first.Sha256, replaced!.Sha256);
        var files = Month(s);
        Assert.Equal(2, files.Count);
        Assert.Equal(second.Sha256, files.Single(f => !f.Replaced).Sha256);
    }

    [Fact]
    public void The_clients_folder_is_named_once_and_stays_when_the_client_is_renamed()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);
        var folder = s.Files.ClientFolder(s.Db, s.Client);
        Assert.Equal($"{s.Client.Name} ({s.Client.Eik})", Path.GetFileName(folder));
        Assert.Equal(Path.GetFileName(folder), s.Db.Client(s.Client.Id)!.Options.FilesFolder);

        var renamed = s.Db.Client(s.Client.Id)!;
        renamed.Name = "Ново Име ЕООД";
        s.Db.SaveClient(renamed);
        Assert.Equal(folder, s.Files.ClientFolder(s.Db, s.Db.Client(s.Client.Id)!));
    }

    [Theory]
    [InlineData("Фирма \"Звезда\" ООД", "999000009", "Фирма _Звезда_ ООД (999000009)")]
    [InlineData("A/B: C*D?", "999000009", "A_B_ C_D_ (999000009)")]
    [InlineData("", "999000009", "999000009")]
    public void A_folder_name_has_no_characters_a_folder_cannot_have(string name, string eik, string expected) =>
        Assert.Equal(expected, ClientFiles.FolderName(new ClientRecord { Name = name, Eik = eik }));

    [Fact]
    public void The_months_are_listed_newest_first_then_the_clients_own_files()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);
        var book = Path.Combine(w.Root, "book.xlsx");
        File.Copy(w.Files[0], book);
        s.Files.Keep(s.Db, s.Client, "2025-12", ClientFiles.WorkbooksFolder, book, FileKinds.InvoiceLines, "12.2025");
        s.Files.Keep(s.Db, s.Client, "2026-01", ClientFiles.WorkbooksFolder, book, FileKinds.InvoiceLines, "01.2026");
        s.Files.Keep(s.Db, s.Client, null, ClientFiles.WorkbooksFolder, book, FileKinds.Accounts, null);
        Assert.Equal(new[] { "2026-01", "2025-12", "" }, s.Files.Groups(s.Db, s.Client).Select(g => g.Key));
    }

    [Fact]
    public void The_reports_of_a_month_are_the_charts_its_trial_balance_journal_and_ledgers()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        Assert.Equal(6, SourceWorkflow.FilesForMonth(set, 2026, 1).Count);
        // A later month without its own reports: the charts, and January's trial balance, whose opening balances it starts from.
        Assert.Equal(new[] { ReportKind.ChartIndividual, ReportKind.ChartList, ReportKind.TrialBalance },
            SourceWorkflow.FilesForMonth(set, 2026, 3).Select(f => f.Kind).OrderBy(k => k.ToString()));
    }

    [Fact]
    public void Reports_built_again_from_the_clients_folder_leave_its_export_folder_as_it_was()
    {
        using var w = new SoftwareAWorkspace();
        var s = Imported(w);
        var before = s.Db.Client(s.Client.Id)!.Options.LastFolder;
        s.Files.KeepReports(s.Db, s.Client, s.Set, 2026, 1);
        var dir = Path.Combine(s.Files.Folder(s.Db, s.Client, "2026-01"), ClientFiles.ReportsFolder);
        var copies = SourceSet.Load(Directory.GetFiles(dir));
        SourceWorkflow.Import(s.Db, s.Db.Client(s.Client.Id)!, copies, rememberFolder: false);
        Assert.Equal(before, s.Db.Client(s.Client.Id)!.Options.LastFolder);
    }

    [Fact]
    public void The_same_report_read_twice_has_no_differences()
    {
        using var w = new SoftwareAWorkspace();
        var a = w.Load();
        var b = w.Load();
        foreach (var (x, y) in a.Files.Zip(b.Files))
        {
            var diff = ReportCompare.Compare(x.Report!, y.Report!);
            Assert.True(diff.Same, $"{x.Kind}: {diff.Text(false)}");
        }
    }

    [Fact]
    public void Two_XML_files_show_the_invoices_and_balances_that_differ()
    {
        Assert.True(XmlCompare.Compare(DemoData.Monthly(), DemoData.Monthly()).Same);

        var before = DemoData.Monthly();
        var after = DemoData.Monthly();
        var gone = after.SourceDocuments.SalesInvoices.Invoices[0];
        after.SourceDocuments.SalesInvoices.Invoices.RemoveAt(0);
        after.MasterFiles.Customers[0].ClosingDebitBalance = (after.MasterFiles.Customers[0].ClosingDebitBalance ?? 0) + 10m;
        var diff = XmlCompare.Compare(before, after);
        Assert.Equal(1, diff.Removed);
        Assert.Equal(1, diff.Changed);
        Assert.Contains(diff.Lines, l => l.En.StartsWith("− Sales invoice", StringComparison.Ordinal) && l.En.Contains(gone.InvoiceNo!, StringComparison.Ordinal));

        // Another company's file is told.
        after.Header.Company.RegistrationNumber = "999000070";
        Assert.Contains(XmlCompare.Compare(before, after).Lines, l => l.En.Contains("different companies", StringComparison.Ordinal));
    }
}
