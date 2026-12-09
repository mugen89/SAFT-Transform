using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>The review of a finding of the monthly file shows the report rows behind it, read again from the file.</summary>
public sealed class FindingEvidenceTests
{
    /// <summary>Sets a column of every journal row of a document (ID in column 1).</summary>
    private static void SetJournal(SoftwareAWorkspace w, string docId, int column, object value) =>
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.JournalFile), ws =>
        {
            for (var r = 4; r <= ws.LastRowUsed()!.RowNumber(); r++)
                if (SoftwareAWorkspace.Text(ws.Cell(r, 1)) == docId)
                    ws.Cell(r, column).Value = value switch
                    {
                        double d => d,
                        _ => value.ToString(),
                    };
        });

    private static int Index(Evidence e, Func<EvidenceColumn, bool> which) => e.Columns.ToList().FindIndex(c => which(c));

    [Fact]
    public void A_journal_finding_shows_its_whole_document_with_the_reports_own_labels()
    {
        using var w = new SoftwareAWorkspace();
        SetJournal(w, "1002", 6, "05/207"); // Номер: a three-digit year
        var set = w.Load();
        var issue = Assert.Single(set.Issues, i => i.Code == "SA-J-NUMYEAR");

        var e = FindingEvidence.For(issue, set, bulgarian: true)!;

        Assert.Null(e.Error);
        Assert.False(e.Changed);
        Assert.False(e.Top);
        Assert.Equal(0, e.More);
        // The document's three rows, the finding's one marked.
        var expected = set.JournalLines.Where(l => l.DocId == 1002).Select(l => l.Row + 1).Distinct().Order().ToList();
        Assert.Equal(3, expected.Count);
        Assert.Equal(expected, e.Rows.Select(r => r.Row));
        Assert.Equal(issue.Row, Assert.Single(e.Rows, r => r.Highlight).Row);
        var id = Index(e, c => c.Title == "ID");
        Assert.All(e.Rows, r => Assert.Equal("1002", r.Cells[id]));
        // The column the finding is about, with the report's label.
        var number = Assert.Single(e.Columns, c => c.Highlight);
        Assert.Equal("Номер", number.Title);
        Assert.All(e.Rows, r => Assert.Equal("05/207", r.Cells[Index(e, c => c.Highlight)]));
        Assert.Contains(e.Columns, c => c.Title == "Контрагент");
        // Columns that are empty in these rows are left out (the quantity of the credit side, say).
        Assert.All(e.Columns.Where(c => !c.Highlight), c => Assert.Contains(e.Rows, r => r.Cells[Index(e, x => x == c)] is not null));
    }

    [Fact]
    public void A_document_under_two_ids_shows_the_rows_of_both()
    {
        using var w = new SoftwareAWorkspace();
        // Document 1003 gets the code, number and date of 1002.
        SetJournal(w, "1003", 6, "0000000102");
        SetJournal(w, "1003", 7, "14.01.2026");
        var set = w.Load();
        var issue = Assert.Single(set.Issues, i => i.Code == "SA-J-DOCDUP");

        var e = FindingEvidence.For(issue, set, bulgarian: true)!;

        var id = Index(e, c => c.Title == "ID");
        Assert.Equal(new[] { "1002", "1003" }, e.Rows.Select(r => r.Cells[id]).Distinct());
        Assert.Equal(5, e.Rows.Count);
        Assert.Equal("Номер", Assert.Single(e.Columns, c => c.Highlight).Title);
    }

    [Fact]
    public void A_placeholder_party_id_shows_every_row_that_has_it()
    {
        using var w = new SoftwareAWorkspace();
        // Two parties typed with the same placeholder number.
        SetJournal(w, "1001", 8, 1111111111d);
        SetJournal(w, "2001", 8, 1111111111d);
        var set = w.Load();
        var issue = Assert.Single(set.Issues, i => i.Code == "SA-J-NUMID" && i.Value == "1111111111");
        Assert.Equal(Severity.Warning, issue.Severity);

        var e = FindingEvidence.For(issue, set, bulgarian: false)!;

        var party = Index(e, c => c.Highlight);
        Assert.Equal("ИН ЗДДС", e.Columns[party].Title);
        Assert.Equal(4, e.Rows.Count);
        Assert.All(e.Rows, r => Assert.Equal("1111111111", r.Cells[party]));
        Assert.Equal(new[] { "1001", "2001" }, e.Rows.Select(r => r.Cells[Index(e, c => c.Title == "ID")]).Distinct());
    }

    [Fact]
    public void A_ledger_finding_shows_its_row_with_the_meaning_of_the_numbered_columns()
    {
        using var w = new SoftwareAWorkspace();
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws =>
            ws.Cell(SoftwareAWorkspace.FindRow(ws, 1, (4, "0000000102")), SoftwareAWorkspace.LedgerColumn(ws, "12")).Value = 310);
        var set = w.Load();
        var issue = Assert.Single(set.Issues, i => i.Code == "SA-L-RATE");

        var bg = FindingEvidence.For(issue, set, bulgarian: true)!;
        var en = FindingEvidence.For(issue, set, bulgarian: false)!;

        var row = Assert.Single(bg.Rows);
        Assert.True(row.Highlight);
        Assert.Equal(issue.Row, row.Row);
        var vat = Assert.Single(bg.Columns, c => c.Highlight);
        Assert.Equal("12 · Начислен ДДС 20%", vat.Title);
        Assert.Equal("310", row.Cells[Index(bg, c => c.Highlight)]);
        Assert.Equal("0000000102", row.Cells[Index(bg, c => c.Title == "4 · Номер на документа")]);
        Assert.Equal("12 · VAT charged at 20%", Assert.Single(en.Columns, c => c.Highlight).Title);
        Assert.Contains(en.Columns, c => c.Title == "7 · Party name");
    }

    [Fact]
    public void A_trial_balance_row_shows_the_account_with_its_sub_accounts()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var tb = set.TrialBalances.Single();
        var account = tb.Rows.First(r => r.Account == "411" && r.SubCode is null);
        var issue = new Issue(Severity.Error, "SA-TB-SUM", "", "") { Sheet = SoftwareADemo.TrialBalanceFile, Row = RowOf(account.SourceRef) };

        var e = FindingEvidence.For(issue, set, bulgarian: true)!;

        Assert.Equal(tb.Rows.Count(r => r.Account == "411"), e.Rows.Count);
        Assert.True(e.Rows.Count >= 3); // 411 and its two sub-accounts
        Assert.True(e.Rows[0].Highlight);
        Assert.All(e.Rows, r => Assert.Equal("411", r.Cells[Index(e, c => c.Title == "Сметка")]));
        Assert.Contains(e.Columns, c => c.Title == "Крайно салдо Дт");
    }

    private static int RowOf(string sourceRef) => int.Parse(sourceRef[(sourceRef.LastIndexOf('!') + 1)..]);

    [Fact]
    public void A_finding_about_the_whole_file_shows_its_top_and_a_changed_or_missing_file_is_said()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var issue = set.Issues.First(i => i.Code == "SA-X-VAT-OK" && i.Sheet == SoftwareADemo.SalesLedgerFile);
        Assert.Null(issue.Row);

        var e = FindingEvidence.For(issue, set, bulgarian: true)!;
        Assert.True(e.Top);
        Assert.Contains(e.Rows, r => r.Cells.Any(c => c?.Contains("ДНЕВНИК", StringComparison.OrdinalIgnoreCase) == true));
        Assert.All(e.Columns, c => Assert.Equal(c.Letter, c.Display));
        Assert.False(e.Changed);

        // Exported again after the import: the rows may have moved.
        SoftwareAWorkspace.Edit(w.PathOf(SoftwareADemo.SalesLedgerFile), ws => ws.Cell(1, 20).Value = "x");
        Assert.True(FindingEvidence.For(issue, set, bulgarian: true)!.Changed);

        File.Delete(w.PathOf(SoftwareADemo.SalesLedgerFile));
        var missing = FindingEvidence.For(issue, set, bulgarian: true)!;
        Assert.NotNull(missing.Error);
        Assert.Empty(missing.Rows);

        // Not about a report: nothing to show.
        Assert.Null(FindingEvidence.For(new Issue(Severity.Error, "REQ", "", "") { Sheet = "Customers", Row = 3 }, set, bulgarian: true));
    }

    [Fact]
    public void A_finding_of_the_monthly_file_on_a_journal_row_shows_that_document()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var db = w.NewDb();
        var (client, _) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set);
        var b = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        var issue = b.Build.Issues.First(i => i.Code == "REQ" && i.Field == "Quantity" && i.Sheet == SoftwareADemo.JournalFile);

        var e = FindingEvidence.For(issue, b.Sources, bulgarian: true)!;

        Assert.Equal(issue.Row, Assert.Single(e.Rows, r => r.Highlight).Row);
        var id = Index(e, c => c.Title == "ID");
        Assert.Single(e.Rows.Select(r => r.Cells[id]).Distinct());
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Column_letters(int index, string letter) => Assert.Equal(letter, FindingEvidence.Letter(index));
}
