using ClosedXML.Excel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;

namespace SaftTransform.Tests;

/// <summary>Workbooks know whose they are: the stamp the program writes, the check before an import, the names of a client's reports.</summary>
public sealed class FileStampTests
{
    private sealed record Setup(ClientDb Db, ClientRecord Client, ClientRecord Other, SourceSet Set, List<string> Paths);

    private static Setup Export(SoftwareAWorkspace w)
    {
        var set = w.Load();
        var db = w.NewDb();
        var (client, created) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set, created: created);
        var other = new ClientRecord { Name = "Друга Фирма ООД", Eik = "999000070", Profile = SourceWorkflow.Profile };
        db.SaveClient(other);
        var month = SourceWorkflow.BuildMonth(db, client.Id, set, 2026, 1);
        var paths = SourceWorkflow.ExportWorkbooks(db, client.Id, month, Path.Combine(w.Root, "workbooks"));
        return new Setup(db, db.Client(client.Id)!, other, set, paths);
    }

    [Fact]
    public void The_workbooks_to_fill_in_carry_the_clients_EIK_and_the_invoice_lines_their_month()
    {
        using var w = new SoftwareAWorkspace();
        var s = Export(w);
        var stamps = s.Paths.Select(FileStamps.Read).ToList();
        Assert.All(stamps, st => Assert.Equal(s.Client.Eik, st!.Eik));
        Assert.Equal(new[] { FileKinds.Accounts, FileKinds.Parties, FileKinds.Products, FileKinds.InvoiceLines }.OrderBy(k => k), stamps.Select(st => st!.Kind).OrderBy(k => k));
        Assert.Equal("2026-01", stamps.Single(st => st!.Kind == FileKinds.InvoiceLines)!.Period);
        Assert.All(s.Paths, p => Assert.Equal(FileOwnership.Same, FileOwner.Check(p, s.Client).Ownership));
    }

    [Fact]
    public void Another_clients_workbook_is_refused_and_an_old_one_only_with_force()
    {
        using var w = new SoftwareAWorkspace();
        var s = Export(w);
        var accounts = s.Paths.Single(p => FileStamps.Read(p)!.Kind == FileKinds.Accounts);
        var refused = Assert.Throws<FileOwnerException>(() => ClientWorkbooks.Import(accounts, s.Db, s.Other.Id, ReferenceData.Current, force: true));
        Assert.Equal(s.Client.Eik, refused.Owner.Eik);
        Assert.Equal(s.Client.Id, refused.Owner.Find(s.Db.Clients())!.Id);

        // A workbook of an older version: no stamp; its file name still starts with the EIK.
        using (var wb = new XLWorkbook(accounts))
        {
            wb.CustomProperties.Delete(FileStamps.Property);
            wb.Save();
        }
        Assert.Null(FileStamps.Read(accounts));
        var old = Assert.Throws<FileOwnerException>(() => ClientWorkbooks.Import(accounts, s.Db, s.Other.Id, ReferenceData.Current));
        Assert.False(old.Owner.Stamped);
        var (kind, _) = ClientWorkbooks.Import(accounts, s.Db, s.Other.Id, ReferenceData.Current, force: true);
        Assert.Equal(WorkbookKind.Accounts, kind);

        // Renamed: the client name in the title still tells.
        var renamed = Path.Combine(Path.GetDirectoryName(accounts)!, "accounts.xlsx");
        File.Move(accounts, renamed);
        var byTitle = FileOwner.Check(renamed, s.Other);
        Assert.Equal((FileOwnership.Other, s.Client.Name), (byTitle.Ownership, byTitle.Name));
        Assert.Equal(FileOwnership.Same, FileOwner.Check(renamed, s.Client).Ownership);
    }

    [Fact]
    public void An_AI_workbook_carries_only_a_code_of_the_client()
    {
        using var w = new SoftwareAWorkspace();
        var s = Export(w);
        var key = FileStamps.EnsureFileKey(s.Db, s.Client);
        Assert.Equal(12, key.Length);
        Assert.Equal(key, FileStamps.EnsureFileKey(s.Db, s.Db.Client(s.Client.Id)!));

        var path = Path.Combine(w.Root, "parties-ai.xlsx");
        PartyAiWorkbook.Export(path, s.Db.Parties(s.Client.Id), s.Db.PartyKeys(s.Client.Id), s.Db.Load(s.Client.Id).Accounts, ReferenceData.Current, key);
        var stamp = FileStamps.Read(path)!;
        Assert.Equal((FileKinds.PartiesAi, key, null, null), (stamp.Kind, stamp.ClientKey, stamp.Eik, stamp.Period));
        // Nothing in the file names the client.
        var text = string.Join("\n", new XLWorkbook(path).Worksheets.SelectMany(ws => ws.CellsUsed()).Select(c => c.GetString()));
        Assert.DoesNotContain(s.Client.Eik, text);
        Assert.DoesNotContain("Демо Търговия", text);

        Assert.Equal(FileOwnership.Same, FileOwner.Check(path, s.Db.Client(s.Client.Id)!).Ownership);
        // A client without a code did not make the file; one with another code neither.
        Assert.Equal(FileOwnership.Other, FileOwner.Check(path, s.Other).Ownership);
        FileStamps.EnsureFileKey(s.Db, s.Other);
        var check = FileOwner.Check(path, s.Other);
        Assert.Equal(FileOwnership.Other, check.Ownership);
        Assert.Equal(s.Client.Id, check.Find(s.Db.Clients())!.Id);
    }

    [Theory]
    [InlineData("Демо Търговия ЕООД", "ДЕМО ТЪРГОВИЯ ЕООД", true)]
    [InlineData("Демо Търговия ЕООД", "„Демо Търговия“", true)]
    [InlineData("Демо Търговия ЕООД", "Демо Търговия АД", true)]
    [InlineData("Демо Търговия ЕООД", "Друга Фирма ООД", false)]
    public void Company_names_are_compared_without_the_legal_form_case_and_quotes(string a, string b, bool same) => Assert.Equal(same, FileOwner.SameName(a, b));

    [Fact]
    public void The_reports_names_are_remembered_and_reports_of_another_client_are_reported_in_the_build()
    {
        using var w = new SoftwareAWorkspace();
        var s = Export(w);
        Assert.True(SourceWorkflow.NamesMatch(s.Set, s.Client));
        Assert.False(SourceWorkflow.NamesMatch(s.Set, s.Other));
        Assert.True(SourceWorkflow.RememberNames(s.Other, s.Set));
        Assert.True(SourceWorkflow.NamesMatch(s.Set, s.Other));
        Assert.False(SourceWorkflow.RememberNames(s.Other, s.Set));

        // The chart's EIK is another client's: one error in the month built for the wrong client, and the name told once.
        var month = SourceWorkflow.BuildMonth(s.Db, s.Other.Id, s.Set, 2026, 1);
        Assert.Single(month.Assembled.Issues, i => i.Code == "SA-B-EIK" && i.Severity == Core.Validation.Severity.Error);
        Assert.Single(month.Assembled.Issues, i => i.Code == "SA-B-CLIENT");
        Assert.DoesNotContain(SourceWorkflow.BuildMonth(s.Db, s.Client.Id, s.Set, 2026, 1).Assembled.Issues, i => i.Code is "SA-B-CLIENT" or "SA-B-EIK");

        // Once the reports' name is the client's (remembered when they were imported for it), it is not asked about again.
        var other = s.Db.Client(s.Other.Id)!;
        SourceWorkflow.RememberNames(other, s.Set);
        s.Db.SaveClient(other);
        Assert.DoesNotContain(SourceWorkflow.BuildMonth(s.Db, s.Other.Id, s.Set, 2026, 1).Assembled.Issues, i => i.Code == "SA-B-CLIENT");
    }
}
