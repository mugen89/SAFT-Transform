using System.Collections;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SaftTransform.App.ViewModels;
using SaftTransform.App.ViewModels.SoftwareA;
using SaftTransform.App.Views;
using SaftTransform.App.Views.SoftwareA;
using MappingParty = SaftTransform.App.ViewModels.SoftwareA.PartyRow;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// For the screenshots: the grids filled in like a spreadsheet (<see cref="GridSheet"/>) tried in the demo client's pages.
/// An area is pasted, one value goes into several cells, rows come in another order, a value is not in a column's list,
/// rows are added; cells are copied, cleared and filled down, and every change is undone and redone; Tab, Enter, Space and
/// a letter typed in a list cell are pressed. What came out goes to grid_check.txt, a line for each ("ok" or "FAIL").
/// Every change is taken back: the pages are left as they were.
/// </summary>
internal static class SheetCheck
{
    private delegate void Line(string name, bool ok, string detail = "");

    public static async Task RunAsync(MainWindow w, string folder)
    {
        var report = new StringBuilder();
        void Add(string name, bool ok, string detail = "") =>
            report.AppendLine($"{(ok ? "ok  " : "FAIL")} {name}{(detail.Length > 0 ? " — " + detail : "")}");
        foreach (var (name, check) in new (string, Func<Task>)[]
                 {
                     ("invoice lines", () => LinesAsync(w, folder, Add)),
                     ("mapping", () => MappingAsync(w, folder, Add)),
                     ("bank accounts", () => BankAsync(w, Add)),
                     ("register", () => RegisterAsync(w, Add)),
                     ("menu", () => MenuAsync(w, Add)),
                 })
        {
            try
            {
                await check();
            }
            catch (Exception ex)
            {
                Add(name, false, ex.ToString());
            }
        }
        File.WriteAllText(Path.Combine(folder, "grid_check.txt"), report.ToString());
    }

    /// <summary>The invoice lines with an area selected (the current cell framed), for a picture.</summary>
    public static async Task LinesShotAsync(MainWindow w, string folder, string name)
    {
        var month = (SaMonthPage)w.Pages.GetService(typeof(SaMonthPage))!;
        var tab = month.ViewModel.SelectedTab;
        month.ViewModel.SelectedTab = SaMonthViewModel.TabLines;
        Navigator.Go(typeof(SaMonthPage));
        await Settle();
        var grid = month.LinesGrid;
        var rows = grid.Items.OfType<InvoiceLineRow>().Take(3).ToList();
        if (rows.Count > 0)
        {
            var quantity = Column(grid, "QuantityText");
            var unit = Column(grid, "Uom");
            Select(grid, rows.SelectMany(r => new (object, DataGridColumn)[] { (r, quantity), (r, unit) }).ToArray());
        }
        await Screenshots.Shot(w, typeof(SaMonthPage), folder, name);
        grid.UnselectAllCells();
        month.ViewModel.SelectedTab = tab;
    }

    // ------------------------------------------------------------------ the monthly file's invoice lines

    private static async Task LinesAsync(MainWindow w, string folder, Line line)
    {
        var month = (SaMonthPage)w.Pages.GetService(typeof(SaMonthPage))!;
        var lines = month.ViewModel.Lines;
        var (search, onlyMissing, tab) = (lines.Search, lines.OnlyMissing, month.ViewModel.SelectedTab);
        lines.Search = "";
        lines.OnlyMissing = false;
        month.ViewModel.SelectedTab = SaMonthViewModel.TabLines;
        Navigator.Go(typeof(SaMonthPage));
        await Settle();
        try
        {
            var grid = month.LinesGrid;
            var rows = grid.Items.OfType<InvoiceLineRow>().Take(3).ToList();
            if (rows.Count < 3)
            {
                line("invoice lines", false, $"{rows.Count} lines shown, 3 needed");
                return;
            }
            var (r0, r1, r2) = (rows[0], rows[1], rows[2]);
            var quantity = Column(grid, "QuantityText");
            var unit = Column(grid, "Uom");
            var price = Column(grid, "UnitPriceText");
            var description = Column(grid, "Description");
            var number = Column(grid, "DocNumber");
            static string State(InvoiceLineRow r) => $"{r.QuantityText}|{r.Uom}|{r.UnitPriceText}|{r.ProductCode}|{r.Description}";
            var before = rows.Select(State).ToList();
            bool Unchanged() => rows.Select(State).SequenceEqual(before);
            string Now() => string.Join(" / ", rows.Select(State));
            var units = Picklists.Units.Where(u => u.Code.Length > 0).ToList();
            var u0 = units.First(u => u.Code != r0.Uom);
            var u1 = units.First(u => u.Code != r1.Uom);

            // An area from Excel: from the selected cell, to the right and down; the price worked out from the quantity
            // goes back with the undo.
            Select(grid, (r0, quantity));
            var r = GridSheet.Paste(grid, $"7,25\t{u0.Code}\r\n13\t{u1.Display}\r\n", report: false);
            line("an area pasted", r0.QuantityText == "7,25" && r0.Uom == u0.Code && r1.QuantityText == "13" && r1.Uom == u1.Code
                                   && grid.SelectedCells.Count == 4 && r.Refused.Count == 0, Describe(r));
            line("its undo", GridSheet.Undo(grid) && Unchanged(), Now());
            line("its redo", GridSheet.Redo(grid) && r0.QuantityText == "7,25" && r1.Uom == u1.Code, Now());
            GridSheet.Undo(grid);
            line("undone again", Unchanged(), Now());

            // Rows in another order: the frozen columns that cannot be edited (the document's number and date) differ.
            Select(grid, (r0, number));
            r = GridSheet.Paste(grid, "X-1\t01.01.2000\t\t\t5\r\nX-2\t01.01.2000\t\t\t6\r\n", report: false);
            line("rows in another order are noticed", r.Misaligned == 2 && r.KeyColumn == Header(number) && r0.QuantityText == "5", Describe(r));
            GridSheet.Undo(grid);
            Select(grid, (r0, number));
            r = GridSheet.Paste(grid, $"{r0.DocNumber}\t{r0.DocDate}\t\t\t5\r\n{r1.DocNumber}\t{r1.DocDate}\t\t\t6\r\n", report: false);
            line("rows in the same order are not", r.Misaligned == 0 && r1.QuantityText == "6", Describe(r));
            GridSheet.Undo(grid);
            line("both undone", Unchanged(), Now());

            // A copy pasted back where it came from changes nothing (a unit copied as its code and name).
            Select(grid, (r0, quantity), (r0, unit), (r1, quantity), (r1, unit));
            var text = GridSheet.CopyText(grid);
            r = GridSheet.Paste(grid, text, report: false);
            line("a copy pasted back changes nothing", r.Changed == 0 && r.Refused.Count == 0 && Unchanged() && text.StartsWith(r0.QuantityText + "\t"),
                text.Replace("\t", "→").Replace("\r\n", " ¶ "));
            var headed = GridSheet.CopyText(grid, headers: true);
            line("a copy with the column names", headed.StartsWith($"{Header(quantity)}\t{Header(unit)}\r\n"), headed.Split("\r\n")[0].Replace("\t", "→"));

            // One value into every selected cell; fill down; clear.
            Select(grid, (r0, description), (r1, description), (r2, description));
            r = GridSheet.Paste(grid, "Made-up description\r\n", report: false);
            line("one value into the selected cells", rows.All(x => x.Description == "Made-up description"), Describe(r));
            if (r.Changed > 0) GridSheet.Undo(grid);
            var filled = GridSheet.FillDown(grid);
            line("fill down", r1.Description == r0.Description && r2.Description == r0.Description, $"{filled} cells");
            if (filled > 0) GridSheet.Undo(grid);
            Select(grid, (r0, description));
            var cleared = GridSheet.Clear(grid);
            line("clear", r0.Description.Length == 0 && cleared == (before[0].EndsWith('|') ? 0 : 1), $"{cleared} cells");
            if (cleared > 0) GridSheet.Undo(grid);
            line("all undone", Unchanged(), Now());

            // Tab to the next cell that can be edited, Enter back to where the Tabs started, a row down; Tab at the
            // row's last such cell goes on to the next row.
            Select(grid, (r0, quantity));
            await Settle();
            Press(grid, Key.Tab);
            var afterTab = grid.CurrentCell.Column;
            Press(grid, Key.Tab);
            var afterTabs = grid.CurrentCell.Column;
            Press(grid, Key.Enter);
            line("Tab, Tab, Enter", afterTab == unit && afterTabs == price && grid.CurrentCell.Item == r1 && grid.CurrentCell.Column == quantity,
                $"{Header(afterTab)}, {Header(afterTabs)}, row {grid.Items.IndexOf(grid.CurrentCell.Item) + 1} {Header(grid.CurrentCell.Column)}");
            Select(grid, (r0, description));
            Press(grid, Key.Tab);
            line("Tab at the row's end", grid.CurrentCell.Item == r1 && grid.CurrentCell.Column == quantity,
                $"row {grid.Items.IndexOf(grid.CurrentCell.Item) + 1} {Header(grid.CurrentCell.Column)}");

            // A letter typed in a list cell opens it at the first choice starting with it; Enter takes it and goes down.
            var letter = units.First(u => char.IsLetter(u.Code[0]) && !r0.Uom.StartsWith(u.Code[0])).Code[..1];
            Select(grid, (r0, unit));
            await Settle();
            var editing = await TypeAsync(grid, letter);
            Press(grid, Key.Enter);
            await Settle();
            line("a letter typed in a list cell, then Enter", editing && r0.Uom.StartsWith(letter, StringComparison.OrdinalIgnoreCase) && grid.CurrentCell.Item == r1,
                $"\"{letter}\" → {r0.Uom}, row {grid.Items.IndexOf(grid.CurrentCell.Item) + 1}");
            line("its undo", GridSheet.Undo(grid) && Unchanged(), Now());

            // A number typed in a text cell: Tab takes it (with the price worked out from it), one undo takes both back.
            Select(grid, (r1, quantity));
            await Settle();
            editing = await TypeAsync(grid, "3");
            Press(grid, Key.Tab);
            await Settle();
            line("a number typed, then Tab", editing && r1.QuantityText == "3" && grid.CurrentCell.Column == unit, $"{State(r1)}, {Header(grid.CurrentCell.Column)}");
            line("its undo", GridSheet.Undo(grid) && Unchanged(), Now());

            Select(grid, (r0, quantity), (r1, quantity), (r2, quantity), (r0, unit), (r1, unit), (r2, unit));
            await Screenshots.Shot(w, typeof(SaMonthPage), folder, "en_14g_lines_cells");
            grid.UnselectAllCells();
        }
        finally
        {
            lines.Search = search;
            lines.OnlyMissing = onlyMissing;
            month.ViewModel.SelectedTab = tab;
        }
    }

    // ------------------------------------------------------------------ the mapping: a list column, tick boxes

    private static async Task MappingAsync(MainWindow w, string folder, Line line)
    {
        var mapping = (SaMappingsPage)w.Pages.GetService(typeof(SaMappingsPage))!;
        mapping.ViewModel.SelectedTab = 0;
        Navigator.Go(typeof(SaMappingsPage));
        await Settle();
        try
        {
            var accounts = mapping.AccountsGrid;
            var rows = accounts.Items.OfType<AccountRow>().Take(2).ToList();
            if (rows.Count < 2)
            {
                line("accounts", false, $"{rows.Count} accounts shown, 2 needed");
                return;
            }
            var nra = Column(accounts, "NraAccount");
            var before = rows.Select(a => a.NraAccount).ToList();
            var why = rows.Select(a => a.WhyLine).ToList();
            var options = Picklists.NraAccounts.Where(o => o.Code.Length > 0).ToList();
            var byCode = options.First(o => o.Code != before[0]);
            var byDisplay = options.First(o => o.Code != before[1]);
            var byName = options.Where(o => o.Code != before[0] && options.Count(x => x.Name == o.Name) == 1).Skip(3).First();

            // A list column takes the code, the text shown or the name; anything else is reported, not taken.
            Select(accounts, (rows[0], nra));
            var r = GridSheet.Paste(accounts, $"{byCode.Code}\r\n{byDisplay.Display}\r\n", report: false);
            line("a list column takes a code and the text shown", rows[0].NraAccount == byCode.Code && rows[1].NraAccount == byDisplay.Code, Describe(r));
            GridSheet.Undo(accounts);
            Select(accounts, (rows[0], nra));
            r = GridSheet.Paste(accounts, byName.Name, report: false);
            line("… and a name", rows[0].NraAccount == byName.Code, $"{byName.Name} → {rows[0].NraAccount}");
            if (r.Changed > 0) GridSheet.Undo(accounts);
            r = GridSheet.Paste(accounts, "no such account", report: false);
            line("a value not in the list is not taken", r.Changed == 0 && r.Refused.SequenceEqual(new[] { "no such account" }) && rows[0].NraAccount == before[0], Describe(r));
            line("the accounts undone, who chose them too", rows.Select(a => a.NraAccount).SequenceEqual(before) && rows.Select(a => a.WhyLine).SequenceEqual(why),
                string.Join(", ", rows.Select(a => $"{a.NraAccount} ({a.WhyLine})")));
            Select(accounts, (rows[0], nra), (rows[1], nra), (rows[0], Column(accounts, "AccountType")), (rows[1], Column(accounts, "AccountType")));
            line("the buttons act on the rows of the selected cells (Confirm)", RowsOf(mapping, mapping.ViewModel.ConfirmAccountsCommand) == 2,
                $"{RowsOf(mapping, mapping.ViewModel.ConfirmAccountsCommand)} rows");
            await Screenshots.Shot(w, typeof(SaMappingsPage), folder, "en_12c_sa_accounts_cells");
            accounts.UnselectAllCells();

            // Tick boxes: Space ticks (or clears) the selected ones; a paste reads yes and no in the ways people write them.
            mapping.ViewModel.SelectedTab = 1;
            await Settle();
            var parties = mapping.PartiesGrid;
            var people = parties.Items.OfType<MappingParty>().Take(2).ToList();
            if (people.Count < 2)
            {
                line("parties", false, $"{people.Count} parties shown, 2 needed");
                return;
            }
            var related = Column(parties, "Related");
            var was = people.Select(p => p.Related).ToList();
            Select(parties, (people[0], related), (people[1], related));
            await Settle();
            Press(parties, Key.Space);
            line("Space ticks the selected boxes", people.All(p => p.Related == !was[0]), string.Join(", ", people.Select(p => p.Related)));
            GridSheet.Undo(parties);
            line("its undo", people.Select(p => p.Related).SequenceEqual(was), string.Join(", ", people.Select(p => p.Related)));
            Select(parties, (people[0], related));
            GridSheet.Paste(parties, "да", report: false);
            var yes = people[0].Related;
            GridSheet.Paste(parties, "x", report: false);
            var x = people[0].Related;
            GridSheet.Paste(parties, "no", report: false);
            line("a tick box pasted as words", yes && x && !people[0].Related, $"да {yes}, x {x}, no {people[0].Related}");
            while (GridSheet.Undo(parties)) { }
            line("the boxes undone", people.Select(p => p.Related).SequenceEqual(was), string.Join(", ", people.Select(p => p.Related)));
        }
        finally
        {
            // What was changed and undone is dropped with the unsaved-changes mark.
            mapping.ViewModel.Load();
            mapping.ViewModel.SelectedTab = 0;
        }
    }

    // ------------------------------------------------------------------ the client's bank accounts: rows added

    private static async Task BankAsync(MainWindow w, Line line)
    {
        var clients = (ClientsPage)w.Pages.GetService(typeof(ClientsPage))!;
        var tab = clients.ViewModel.SelectedTab;
        clients.ViewModel.SelectedTab = ClientsViewModel.TabBank;
        Navigator.Go(typeof(ClientsPage));
        await Settle();
        try
        {
            var grid = clients.BankGrid;
            var list = clients.ViewModel.BankAccounts;
            var before = list.Select(b => (b, b.Iban, b.AccountNumber)).ToList();
            var first = grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).First();
            grid.UnselectAllCells();
            if (list.Count > 0) Select(grid, (list[^1], first));
            else grid.CurrentCell = new DataGridCellInfo();
            var r = GridSheet.Paste(grid, "TEST-IBAN-1\tTEST-1\r\nTEST-IBAN-2\tTEST-2\r\nTEST-IBAN-3\tTEST-3\r\n", report: false);
            var added = before.Count > 0 ? 2 : 3;
            line("rows pasted past the last one are added", r.Added == added && list.Count == before.Count + added && list[^1].AccountNumber == "TEST-3",
                $"{before.Count} rows before; {Describe(r)}");
            line("their undo takes them out", GridSheet.Undo(grid) && list.Select(b => (b, b.Iban, b.AccountNumber)).SequenceEqual(before), $"{list.Count} rows");
            line("their redo puts them back", GridSheet.Redo(grid) && list.Count == before.Count + added, $"{list.Count} rows");
            Select(grid, (list[^1], first), (list[^2], first));
            line("Remove acts on the rows of the selected cells", RowsOf(clients, clients.ViewModel.RemoveBankAccountsCommand) == 2,
                $"{RowsOf(clients, clients.ViewModel.RemoveBankAccountsCommand)} rows");
            GridSheet.Undo(grid);
        }
        finally
        {
            // The client as saved (the changes undone leave the unsaved-changes mark).
            clients.ViewModel.UndoCommand.Execute(null);
            clients.ViewModel.SelectedTab = tab;
        }
    }

    // ------------------------------------------------------------------ the register: what "the selected" means

    private static async Task RegisterAsync(MainWindow w, Line line)
    {
        var register = (CounterpartiesPage)w.Pages.GetService(typeof(CounterpartiesPage))!;
        var tab = register.ViewModel.SelectedTab;
        register.ViewModel.SelectedTab = 0;
        Navigator.Go(typeof(CounterpartiesPage));
        await Settle();
        try
        {
            var grid = register.FillGrid;
            var rows = grid.Items.Cast<object>().Where(i => i != CollectionView.NewItemPlaceholder).Take(2).ToList();
            if (rows.Count < 2)
            {
                line("register", false, $"{rows.Count} rows to fill in shown, 2 needed");
                return;
            }
            var first = grid.Columns.OrderBy(c => c.DisplayIndex).First(c => c.Visibility == Visibility.Visible);
            Select(grid, (rows[0], first), (rows[1], first));
            // With no rows given, "Fill the selected" fills every row shown: the rows must reach it.
            line("Fill the selected acts on the rows of the selected cells", RowsOf(register, register.ViewModel.FillSelectedCommand) == 2,
                $"{RowsOf(register, register.ViewModel.FillSelectedCommand)} rows");
            grid.UnselectAllCells();
            line("… and on none when no cell is selected", RowsOf(register, register.ViewModel.FillSelectedCommand) == 0,
                $"{RowsOf(register, register.ViewModel.FillSelectedCommand)} rows");
        }
        finally
        {
            register.ViewModel.SelectedTab = tab;
        }
    }

    // ------------------------------------------------------------------ the right-click menu, in both languages

    private static Task MenuAsync(MainWindow w, Line line)
    {
        var grid = ((SaMonthPage)w.Pages.GetService(typeof(SaMonthPage))!).LinesGrid;
        var language = Loc.Instance.Code;
        try
        {
            foreach (var lang in new[] { "en", "bg" })
            {
                Loc.Instance.SetLanguage(lang);
                var items = GridSheet.MenuOf(grid);
                var texts = items.Select(i => i is MenuItem m ? $"{m.Header} ({m.InputGestureText}{(m.IsEnabled ? "" : ", off")})" : "—").ToList();
                line($"menu ({lang})", items.Count == 8 && items.OfType<MenuItem>().All(m => m.Header is string { Length: > 0 } h && !h.StartsWith("Sheet_")),
                    string.Join("; ", texts));
            }
        }
        finally
        {
            Loc.Instance.SetLanguage(language);
        }
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ helpers

    private static async Task Settle()
    {
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    /// <summary>The column bound to a path of the rows (a list column by its value, a template column by what it sorts by).</summary>
    private static DataGridColumn Column(DataGrid grid, string path) => grid.Columns.First(c => (c switch
    {
        DataGridComboBoxColumn combo => combo.SelectedValueBinding,
        DataGridBoundColumn bound => bound.Binding,
        _ => null,
    } as Binding)?.Path?.Path == path || c.SortMemberPath == path);

    private static string Header(DataGridColumn? column) => column?.Header?.ToString() ?? "(none)";

    /// <summary>Selects the cells, the first one current (as a click and Ctrl+clicks would).</summary>
    private static void Select(DataGrid grid, params (object Item, DataGridColumn Column)[] cells)
    {
        grid.UnselectAll();
        grid.UnselectAllCells();
        grid.CurrentCell = new DataGridCellInfo(cells[0].Item, cells[0].Column);
        foreach (var (item, column) in cells) grid.SelectedCells.Add(new DataGridCellInfo(item, column));
    }

    private static DataGridCell? CurrentCell(DataGrid grid)
    {
        var info = grid.CurrentCell;
        if (info.Item is null || info.Column is null) return null;
        grid.ScrollIntoView(info.Item, info.Column);
        grid.UpdateLayout();
        return grid.ItemContainerGenerator.ContainerFromItem(info.Item) is DataGridRow row ? info.Column.GetCellContent(row)?.Parent as DataGridCell : null;
    }

    /// <summary>A key pressed in the current cell (the modifiers are the keyboard's: none during the screenshots).</summary>
    private static void Press(DataGrid grid, Key key)
    {
        UIElement target = CurrentCell(grid) ?? (UIElement)grid;
        if (PresentationSource.FromVisual(grid) is not { } source) return;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    /// <summary>Text typed in the current cell; true when the cell is then being edited.</summary>
    private static async Task<bool> TypeAsync(DataGrid grid, string text)
    {
        if (CurrentCell(grid) is not { } cell) return false;
        var preview = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, cell, text))
        {
            RoutedEvent = TextCompositionManager.PreviewTextInputEvent,
        };
        cell.RaiseEvent(preview);
        if (!preview.Handled)
            cell.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, cell, text))
            {
                RoutedEvent = TextCompositionManager.TextInputEvent,
            });
        await Settle();
        return cell.IsEditing;
    }

    /// <summary>The rows a button over a grid acts on (its command's parameter); -1 when no button has the command.</summary>
    private static int RowsOf(DependencyObject root, ICommand command) =>
        Find<ButtonBase>(root, b => ReferenceEquals(b.Command, command)) is { } button ? (button.CommandParameter as IList)?.Count ?? -2 : -1;

    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t && match(t)) return t;
            if (Find(child, match) is { } found) return found;
        }
        return null;
    }

    private static string Describe(GridSheet.PasteResult r) =>
        $"changed {r.Changed}, added {r.Added}, rows left {r.RowsLeft}, columns left {r.ColumnsLeft}, refused [{string.Join(", ", r.Refused)}], " +
        $"misaligned {r.Misaligned}{(r.KeyColumn is null ? "" : $" ({r.KeyColumn})")}";
}
