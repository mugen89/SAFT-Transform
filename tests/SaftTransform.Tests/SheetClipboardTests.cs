using SaftTransform.Core.Excel;

namespace SaftTransform.Tests;

/// <summary>The grids filled in like a spreadsheet: cells copied to and from Excel, where a paste goes, list values and tick boxes as text.</summary>
public sealed class SheetClipboardTests
{
    private static string[][] Rows(string text) => ClipboardTable.Parse(text).Select(r => r.ToArray()).ToArray();

    [Fact]
    public void Excel_text_is_read_as_rows_of_cells_and_its_closing_new_line_makes_no_row()
    {
        var rows = Rows("A1\tB1\tC1\r\nA2\t\tC2\r\n");
        Assert.Equal(2, rows.Length);
        Assert.Equal(new[] { "A1", "B1", "C1" }, rows[0]);
        Assert.Equal(new[] { "A2", "", "C2" }, rows[1]);
        Assert.Equal(new[] { new[] { "x", "y" } }, Rows("x\ty"));
        Assert.Equal(new[] { new[] { "a" }, new[] { "b" } }, Rows("a\nb\n"));
        Assert.Equal(new[] { new[] { "a", "" } }, Rows("a\t"));
        Assert.Empty(Rows(""));
        // One empty cell copied: a value that clears.
        Assert.Equal(new[] { new[] { "" } }, Rows("\r\n"));
        Assert.Equal(new[] { new[] { "a" }, new[] { "" } }, Rows("a\r\n\r\n"));
    }

    [Fact]
    public void A_cell_in_quotes_keeps_its_new_lines_tabs_and_quotes()
    {
        var rows = Rows("\"line 1\r\nline 2\"\tplain\r\n\"with \"\"quotes\"\"\"\t\"tab\there\"\r\n");
        Assert.Equal(new[] { "line 1\r\nline 2", "plain" }, rows[0]);
        Assert.Equal(new[] { "with \"quotes\"", "tab\there" }, rows[1]);
        // Quotes that do not close the cell are text.
        Assert.Equal(new[] { new[] { "\"Name\" Ltd", "x" } }, Rows("\"Name\" Ltd\tx"));
        Assert.Equal(new[] { new[] { "\"open" } }, Rows("\"open"));
    }

    [Fact]
    public void Cells_are_written_as_Excel_reads_them_back()
    {
        var rows = new[]
        {
            new[] { "plain", "two\nlines", "a\tb" },
            new[] { "\"starts with a quote", "has \"inner\" quotes", "" },
        };
        var text = ClipboardTable.Format(rows);
        Assert.Equal("plain\t\"two\nlines\"\t\"a\tb\"\r\n\"\"\"starts with a quote\"\thas \"inner\" quotes\t\r\n", text);
        Assert.Equal(rows, Rows(text));
    }

    [Fact]
    public void Cells_go_to_Excel_also_as_HTML_with_codes_that_would_lose_their_zeros_kept_as_text()
    {
        var html = ClipboardTable.Html(new[]
        {
            new[] { "00123", "123", "Мляко <1 л> & сирене" },
            new[] { "+359 2 000", "two\r\nlines", "12345678901234567" },
        });
        int Offset(string name) => int.Parse(html.Split("\r\n").Single(l => l.StartsWith(name + ":")).Split(':')[1]);
        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
        string At(int from, int to) => System.Text.Encoding.UTF8.GetString(bytes, from, to - from);

        Assert.Equal(bytes.Length, Offset("EndHTML"));
        Assert.StartsWith("<html>", At(Offset("StartHTML"), Offset("EndHTML")));
        var fragment = At(Offset("StartFragment"), Offset("EndFragment"));
        Assert.StartsWith("<table><tr>", fragment);
        Assert.EndsWith("</tr></table>", fragment);
        Assert.Contains("<td style=\"mso-number-format:'\\@'\">00123</td><td>123</td>", fragment);
        Assert.Contains("<td>Мляко &lt;1 л&gt; &amp; сирене</td>", fragment);
        Assert.Contains("<td style=\"mso-number-format:'\\@'\">+359 2 000</td>", fragment);
        Assert.Contains("two<br style=\"mso-data-placement:same-cell\">lines", fragment);
        Assert.Contains("<td style=\"mso-number-format:'\\@'\">12345678901234567</td>", fragment);
        Assert.False(ClipboardTable.KeepsText("0"));
        Assert.False(ClipboardTable.KeepsText("0,50"));
        Assert.False(ClipboardTable.KeepsText("H87"));
    }

    private static List<PasteCell> Plan(string text, (int, int)[] selected, int columns, out int cut)
    {
        var plan = PasteLayout.Plan(ClipboardTable.Parse(text), selected, columns);
        cut = plan.CutColumns;
        return plan.Cells.ToList();
    }

    [Fact]
    public void One_value_goes_into_every_selected_cell()
    {
        var cells = Plan("H87\r\n", new[] { (5, 2), (1, 2), (3, 4) }, 6, out var cut);
        Assert.Equal(new[] { new PasteCell(1, 2, "H87"), new PasteCell(3, 4, "H87"), new PasteCell(5, 2, "H87") }, cells);
        Assert.Equal(0, cut);
    }

    [Fact]
    public void A_block_goes_once_from_the_top_left_selected_cell_and_what_passes_the_last_column_is_cut()
    {
        var cells = Plan("1\t2\t3\r\n4\t5\t6\r\n", new[] { (7, 4), (8, 5) }, 6, out var cut);
        Assert.Equal(new[] { new PasteCell(7, 4, "1"), new PasteCell(7, 5, "2"), new PasteCell(8, 4, "4"), new PasteCell(8, 5, "5") }, cells);
        Assert.Equal(1, cut);
        // Rows past the grid's end stay in the plan: the grid adds rows or reports them.
        Assert.Equal(new[] { 20, 21 }, Plan("a\r\nb\r\n", new[] { (20, 0) }, 3, out _).Select(c => c.Row));
    }

    [Fact]
    public void A_block_repeats_over_an_area_that_holds_it_a_whole_number_of_times()
    {
        var area = (from r in Enumerable.Range(0, 4) from c in Enumerable.Range(1, 3) select (r, c)).ToArray();
        var cells = Plan("a\tb\tc\r\n", area, 5, out _);
        Assert.Equal(12, cells.Count);
        Assert.All(cells.Where(c => c.Column == 1), c => Assert.Equal("a", c.Text));
        Assert.All(cells.Where(c => c.Column == 3), c => Assert.Equal("c", c.Text));

        var square = (from r in Enumerable.Range(0, 4) from c in Enumerable.Range(0, 4) select (r, c)).ToArray();
        var tiles = Plan("1\t2\r\n3\t4\r\n", square, 4, out _);
        Assert.Equal(16, tiles.Count);
        Assert.All(tiles, t => Assert.Equal(((t.Row % 2) * 2 + t.Column % 2 + 1).ToString(), t.Text));

        // Three rows do not hold a block of two: it goes once.
        var three = (from r in Enumerable.Range(0, 3) select (r, 0)).ToArray();
        Assert.Equal(2, Plan("x\r\ny\r\n", three, 1, out _).Count);
    }

    [Fact]
    public void A_short_row_of_the_block_leaves_the_cells_after_it_as_they_are()
    {
        var cells = Plan("a\tb\tc\nd\n", new[] { (0, 0) }, 5, out _);
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (1, 0) }, cells.Select(c => (c.Row, c.Column)));
    }

    [Theory]
    [InlineData("1 234,50", "1234.5", true)]
    [InlineData("1,234.50", "1234,5", true)]
    [InlineData("0012", "12", true)]
    [InlineData("05.01.2026", "5.1.2026", true)]
    [InlineData("2026-01-05", "05.01.2026", true)]
    [InlineData("  Some   Name ", "some name", true)]
    [InlineData("12", "12.4", false)]
    [InlineData("05.01.2026", "06.01.2026", false)]
    [InlineData("", "0", false)]
    [InlineData("A-100", "A-101", false)]
    public void A_pasted_value_is_the_one_shown_as_Excel_may_give_it_back(string pasted, string shown, bool same) =>
        Assert.Equal(same, PasteLayout.SameValue(pasted, shown));

    private static readonly PickOption[] Countries =
    {
        new("", "", Array.Empty<string>()),
        new("BG", "BG — България", new[] { "България", "Bulgaria" }),
        new("DE", "DE — Германия", new[] { "Германия", "Germany" }),
        new("AT", "AT — Австрия", new[] { "Австрия", "Austria" }),
    };

    private static readonly PickOption[] Kinds =
    {
        new("", "", Array.Empty<string>()),
        new("01", "01 — стока", new[] { "стока", "goods" }),
        new("02", "02 — услуга", new[] { "услуга", "services" }),
        new("03", "03 — стока", new[] { "стока", "goods" }),
    };

    [Theory]
    [InlineData("bg", 1)]
    [InlineData(" DE ", 2)]
    [InlineData("BG — България", 1)]
    [InlineData("AT - Austria", 3)]
    [InlineData("DE – whatever follows", 2)]
    [InlineData("Германия", 2)]
    [InlineData("austria", 3)]
    [InlineData("", 0)]
    [InlineData("XX", -1)]
    [InlineData("Франция", -1)]
    public void A_pasted_text_finds_its_choice_by_value_shown_text_or_name(string text, int index) =>
        Assert.Equal(index, PickMatch.Find(text, Countries));

    [Fact]
    public void A_code_Excel_turned_into_a_number_still_finds_its_choice_and_a_name_two_choices_share_finds_none()
    {
        Assert.Equal(1, PickMatch.Find("1", Kinds));
        Assert.Equal(2, PickMatch.Find("2", Kinds));
        Assert.Equal(2, PickMatch.Find("услуга", Kinds));
        Assert.Equal(-1, PickMatch.Find("стока", Kinds));
        Assert.Equal(-1, PickMatch.Find("4", Kinds));
        // No empty choice in the list: an empty text finds none.
        Assert.Equal(-1, PickMatch.Find("", Countries.Skip(1).ToArray()));
    }

    [Theory]
    [InlineData("да", true)]
    [InlineData("Yes", true)]
    [InlineData("1", true)]
    [InlineData("x", true)]
    [InlineData("ИСТИНА", true)]
    [InlineData("не", false)]
    [InlineData("FALSE", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData("maybe", null)]
    [InlineData("2", null)]
    public void A_tick_box_reads_most_ways_of_saying_yes_or_no(string text, bool? value) => Assert.Equal(value, CellFlag.Parse(text));

    [Fact]
    public void A_tick_box_is_copied_as_a_word_of_the_language()
    {
        Assert.Equal("да", CellFlag.Text(true, bulgarian: true));
        Assert.Equal("не", CellFlag.Text(false, bulgarian: true));
        Assert.Equal("yes", CellFlag.Text(true, bulgarian: false));
        Assert.Equal(true, CellFlag.Parse(CellFlag.Text(true, bulgarian: true)));
        Assert.Equal(false, CellFlag.Parse(CellFlag.Text(false, bulgarian: false)));
    }
}
