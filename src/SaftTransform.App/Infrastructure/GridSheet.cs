using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using SaftTransform.Core.Excel;
using MenuItem = Wpf.Ui.Controls.MenuItem;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// A row of a grid kept like a spreadsheet (<see cref="GridSheet"/>) that holds more than its cells show and changes it
/// with them (who chose a value, say): an undo puts that back after the cells, so that the row is as it was.
/// </summary>
public interface ISheetRow
{
    /// <summary>What the cells do not show, as it is now.</summary>
    object? State { get; }

    /// <summary>Puts back what <see cref="State"/> gave, after the cells were put back.</summary>
    void Restore(object? state);
}

/// <summary>
/// The grids where data is filled in by hand, kept like a spreadsheet: cells are selected one at a time or as an area,
/// copied to Excel and pasted from it (an area, or one value into every selected cell), cleared, filled down and undone;
/// Tab, Enter and the arrows move as in Excel, and typing in a list cell picks from the list.
/// </summary>
/// <remarks>
/// <para>Keys, when no cell is being edited: Ctrl+C copies (Ctrl+Shift+C with the column names), Ctrl+X cuts, Ctrl+V
/// pastes, Delete clears, Ctrl+D fills down, Ctrl+Z and Ctrl+Y undo and redo, Space ticks or clears the tick boxes
/// selected, Shift+Space selects the rows, Tab and Shift+Tab go to the next or previous cell that can be edited (on to the
/// next row at the end), Enter and Shift+Enter go down or up (back to the column a run of Tabs started from).</para>
/// <para>An edit begun by typing ends with an arrow, which moves on; one begun with F2, a click or a double click keeps the
/// arrows in the text (F2 during an edit switches). Ctrl+Enter puts the value typed into every selected cell.</para>
/// <para>A paste takes for a list column the value, the text shown or a name of the choice, and for a tick box most ways of
/// saying yes or no. A paste that carries the grid's frozen columns that cannot be edited (the account, the document
/// number) checks them against the rows it lands on and warns when they differ: the rows may be in another order.</para>
/// <para>Values are read and written through the columns' binding paths, so a row without change notification is redrawn
/// after a change; the page hears of changes through the callback given to <see cref="Enable"/>.</para>
/// </remarks>
public static class GridSheet
{
    private const int UndoDepth = 100;
    private const int SelectLimit = 3000;

    private static readonly DependencyProperty SheetProperty =
        DependencyProperty.RegisterAttached("Sheet", typeof(Sheet), typeof(GridSheet), new PropertyMetadata(null));

    private static readonly DependencyPropertyKey SelectedRowsKey =
        DependencyProperty.RegisterAttachedReadOnly("SelectedRows", typeof(IList), typeof(GridSheet), new PropertyMetadata(null));

    /// <summary>The rows with a selected cell, in the order shown: what the buttons over a grid act on.</summary>
    public static readonly DependencyProperty SelectedRowsProperty = SelectedRowsKey.DependencyProperty;

    public static IList? GetSelectedRows(DependencyObject d) => (IList?)d.GetValue(SelectedRowsProperty);

    /// <summary>
    /// Makes <paramref name="grid"/> a sheet. <paramref name="changed"/> runs after cells were changed together (a paste, a
    /// clear, an undo …; an edit in a cell is reported by the grid itself). <paramref name="addRows"/> lets a paste add the
    /// rows it needs, as a grid with <see cref="DataGrid.CanUserAddRows"/> does.
    /// </summary>
    public static void Enable(DataGrid grid, Action? changed = null, bool addRows = false)
    {
        if (grid.GetValue(SheetProperty) is Sheet) return;
        var sheet = new Sheet(grid, changed, addRows);
        grid.SetValue(SheetProperty, sheet);
        grid.SetValue(SelectedRowsKey, Array.Empty<object>());
        grid.SelectionUnit = DataGridSelectionUnit.Cell;
        if (Application.Current?.TryFindResource("SheetCell") is Style cell) grid.CellStyle = cell;
        grid.PreviewKeyDown += OnPreviewKeyDown;
        grid.PreviewTextInput += OnPreviewTextInput;
        grid.BeginningEdit += OnBeginningEdit;
        grid.PreparingCellForEdit += OnPreparingCellForEdit;
        grid.CellEditEnding += OnCellEditEnding;
        grid.RowEditEnding += OnRowEditEnding;
        grid.SelectedCellsChanged += (_, _) => UpdateSelectedRows(sheet);
        grid.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, grid)) UpdateSelectedRows(sheet);
        };
        grid.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
        grid.PreviewMouseLeftButtonDown += (_, _) => sheet.TabStart = null;
        grid.CurrentCellChanged += (_, _) =>
        {
            if (!sheet.Tabbing) sheet.TabStart = null;
        };
        grid.PreviewMouseRightButtonDown += OnRightButtonDown;
        grid.ContextMenu ??= new ContextMenu();
        grid.ContextMenuOpening += OnContextMenuOpening;
    }

    // ------------------------------------------------------------------ the operations (keys, menu, screenshot checks)

    /// <summary>Puts the selected cells on the clipboard as Excel takes them (with the column names first); returns the text.</summary>
    public static string Copy(DataGrid grid, bool headers = false)
    {
        if (Table(grid, headers) is not { } table) return "";
        var text = ClipboardTable.Format(table);
        SetClipboard(text, ClipboardTable.Html(table));
        return text;
    }

    /// <summary>The text <see cref="Copy"/> puts on the clipboard, the clipboard left alone.</summary>
    internal static string CopyText(DataGrid grid, bool headers = false) =>
        Table(grid, headers) is { } table ? ClipboardTable.Format(table) : "";

    /// <summary>The selected cells as the cells show them, a row for each row with a selected cell (the others empty).</summary>
    private static List<IReadOnlyList<string>>? Table(DataGrid grid, bool headers)
    {
        if (StateOf(grid) is not { } sheet) return null;
        var area = Selection(sheet);
        if (area.Rows.Count == 0) return null;
        var table = new List<IReadOnlyList<string>>();
        if (headers) table.Add(area.Columns.Select(HeaderText).ToList());
        foreach (var item in area.Rows)
            table.Add(area.Columns.Select(c => area.Cells.Contains((item, c)) ? sheet.FieldOf(c).Show(item) : "").ToList());
        return table;
    }

    /// <summary>Copies the selected cells and clears those that can be edited.</summary>
    public static void Cut(DataGrid grid)
    {
        if (Copy(grid).Length > 0) Clear(grid);
    }

    /// <summary>Pastes the text on the clipboard (Ctrl+V).</summary>
    public static PasteResult PasteClipboard(DataGrid grid) =>
        GetClipboard() is { } text ? Paste(grid, text) : PasteResult.None;

    /// <summary>
    /// Pastes cells copied from Excel or from a grid: one value into every selected cell, a block from the selection's top
    /// left cell (repeated over an area that holds it a whole number of times). Columns that cannot be edited are passed
    /// over; what cannot be taken is reported when <paramref name="report"/>.
    /// </summary>
    public static PasteResult Paste(DataGrid grid, string text, bool report = true)
    {
        if (StateOf(grid) is not { } sheet) return PasteResult.None;
        var block = ClipboardTable.Parse(text);
        if (block.Count == 0 || !Commit(sheet)) return PasteResult.None;
        var columns = Shown(grid);
        var items = DataItems(grid);
        var index = IndexOf(items);
        var selected = new HashSet<(int, int)>();
        foreach (var c in grid.SelectedCells) Add(c.Item, c.Column);
        if (selected.Count == 0) Add(grid.CurrentCell.Item, grid.CurrentCell.Column);
        // An empty grid has no cell to select: what is pasted (from its right-click menu) starts at its first one.
        if (selected.Count == 0 && items.Count == 0 && columns.Count > 0) selected.Add((0, 0));
        if (selected.Count == 0) return PasteResult.None;

        var plan = PasteLayout.Plan(block, selected, columns.Count);
        var keys = KeyColumns(sheet, columns);
        // New rows go straight into the list the grid shows, as the pages' Add buttons put them.
        var source = SourceList(grid);
        var rowType = sheet.ItemType;
        var canAdd = (sheet.AddRows || grid.CanUserAddRows) && source is { IsReadOnly: false, IsFixedSize: false } &&
                     rowType?.GetConstructor(Type.EmptyTypes) is not null;
        var snap = new Snap(sheet);
        var pasted = 0;
        var added = new List<object>();
        var refused = new List<string>();
        var misaligned = new HashSet<int>();
        var rowsLeft = 0;
        foreach (var row in plan.Cells.GroupBy(c => c.Row).OrderBy(g => g.Key))
        {
            var adding = false;
            if (row.Key >= items.Count)
            {
                if (!canAdd)
                {
                    rowsLeft++;
                    continue;
                }
                while (items.Count <= row.Key)
                {
                    var fresh = Activator.CreateInstance(rowType!)!;
                    source!.Add(fresh);
                    items.Add(fresh);
                    added.Add(fresh);
                    adding = true;
                }
            }
            var item = items[row.Key];
            snap.Take(item);
            foreach (var cell in row)
            {
                var field = sheet.FieldOf(columns[cell.Column]);
                if (keys.Contains(cell.Column))
                {
                    if (!adding && !PasteLayout.SameValue(cell.Text, field.Show(item))) misaligned.Add(row.Key);
                    continue;
                }
                if (!field.CanEdit) continue;
                if (!field.TryRead(item, cell.Text, out var value))
                {
                    refused.Add(cell.Text.Trim());
                    continue;
                }
                if (Same(field.Get(item), value) || !field.Set(item, value)) continue;
                pasted++;
            }
        }
        Apply(sheet, snap.Changes(), added);
        Select(sheet, plan.Cells.Where(c => c.Row < items.Count).Select(c => (items[c.Row], columns[c.Column])));

        var key = keys.Count > 0 ? HeaderText(columns[keys.Min()]) : null;
        var result = new PasteResult(pasted, added.Count, rowsLeft, plan.CutColumns, refused, misaligned.Count, key);
        if (report) Report(result);
        return result;

        void Add(object? item, DataGridColumn? column)
        {
            if (item is null || column is null) return;
            var col = columns.IndexOf(column);
            var row = ReferenceEquals(item, CollectionView.NewItemPlaceholder) ? items.Count : index.TryGetValue(item, out var r) ? r : -1;
            if (row >= 0 && col >= 0) selected.Add((row, col));
        }
    }

    /// <summary>Clears the selected cells that can be edited (an empty text, the list's empty choice, a cleared tick box).</summary>
    public static int Clear(DataGrid grid)
    {
        if (StateOf(grid) is not { } sheet || !Commit(sheet)) return 0;
        var snap = new Snap(sheet);
        var cleared = 0;
        foreach (var (item, column) in Selection(sheet).Cells)
        {
            var field = sheet.FieldOf(column);
            if (!field.CanEdit || !field.TryRead(item, "", out var value)) continue;
            snap.Take(item);
            if (Same(field.Get(item), value) || !field.Set(item, value)) continue;
            cleared++;
        }
        Apply(sheet, snap.Changes());
        return cleared;
    }

    /// <summary>
    /// Fills down (Ctrl+D): in each column the top selected cell's value goes into the selected cells below it; one cell
    /// selected in a column takes the value of the cell above.
    /// </summary>
    public static int FillDown(DataGrid grid)
    {
        if (StateOf(grid) is not { } sheet || !Commit(sheet)) return 0;
        var area = Selection(sheet);
        var items = DataItems(grid);
        var index = IndexOf(items);
        var snap = new Snap(sheet);
        var filled = 0;
        foreach (var column in area.Columns)
        {
            var field = sheet.FieldOf(column);
            if (!field.CanEdit) continue;
            var rows = area.Rows.Where(r => area.Cells.Contains((r, column))).ToList();
            object source;
            if (rows.Count >= 2) source = rows[0];
            else if (rows.Count == 1 && index[rows[0]] > 0) source = items[index[rows[0]] - 1];
            else continue;
            var value = field.Get(source);
            foreach (var target in rows.Where(r => !ReferenceEquals(r, source)))
            {
                snap.Take(target);
                if (Same(field.Get(target), value) || !field.Set(target, value)) continue;
                filled++;
            }
        }
        Apply(sheet, snap.Changes());
        return filled;
    }

    /// <summary>Takes back the last change of the grid's cells (Ctrl+Z); false when there is none.</summary>
    public static bool Undo(DataGrid grid) => Replay(grid, back: true);

    /// <summary>Makes again the change last taken back (Ctrl+Y).</summary>
    public static bool Redo(DataGrid grid) => Replay(grid, back: false);

    /// <summary>What a paste did and what it could not take.</summary>
    /// <param name="Changed">Cells changed.</param>
    /// <param name="Added">Rows added at the end.</param>
    /// <param name="RowsLeft">Copied rows past the grid's last one (it takes no new rows).</param>
    /// <param name="ColumnsLeft">Copied columns past the grid's last one.</param>
    /// <param name="Refused">Values not in a column's list, or not read as a tick box.</param>
    /// <param name="Misaligned">Rows where a frozen column that cannot be edited differs from what was pasted over it.</param>
    /// <param name="KeyColumn">The name of the first such column.</param>
    public sealed record PasteResult(int Changed, int Added, int RowsLeft, int ColumnsLeft, IReadOnlyList<string> Refused, int Misaligned, string? KeyColumn)
    {
        public static PasteResult None { get; } = new(0, 0, 0, 0, Array.Empty<string>(), 0, null);
    }

    // ------------------------------------------------------------------ keys

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var grid = (DataGrid)sender;
        if (StateOf(grid) is not { } sheet) return;
        var cell = CellOf(e.OriginalSource as DependencyObject, grid);
        if (cell is null && !ReferenceEquals(e.OriginalSource, grid)) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (cell?.IsEditing == true)
        {
            OnEditingKey(sheet, cell, key, mods, e);
            return;
        }
        bool none = mods == ModifierKeys.None, shift = mods == ModifierKeys.Shift, ctrl = mods == ModifierKeys.Control;
        var ctrlShift = mods == (ModifierKeys.Control | ModifierKeys.Shift);
        switch (key)
        {
            case Key.C when ctrl:
            case Key.Insert when ctrl:
                Copy(grid);
                break;
            case Key.C when ctrlShift:
                Copy(grid, headers: true);
                break;
            case Key.X when ctrl:
                Cut(grid);
                break;
            case Key.V when ctrl:
            case Key.Insert when shift:
                PasteClipboard(grid);
                break;
            case Key.Delete when none:
                Clear(grid);
                break;
            case Key.D when ctrl:
                FillDown(grid);
                break;
            case Key.Z when ctrl:
                Undo(grid);
                break;
            case Key.Y when ctrl:
            case Key.Z when ctrlShift:
                Redo(grid);
                break;
            case Key.Tab when none || shift:
                // At the grid's first or last cell the focus leaves the grid, as without a sheet.
                if (!Tab(sheet, back: shift)) return;
                break;
            case Key.Enter when none || shift:
                Enter(sheet, up: shift);
                break;
            case Key.Space when none && grid.CurrentCell.Column is { } column && sheet.FieldOf(column) is { Kind: Kind.Flag, CanEdit: true }:
                Toggle(sheet);
                break;
            case Key.Space when shift:
                SelectRows(sheet);
                break;
            default:
                if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) sheet.TabStart = null;
                return;
        }
        e.Handled = true;
    }

    private static void OnEditingKey(Sheet sheet, DataGridCell cell, Key key, ModifierKeys mods, KeyEventArgs e)
    {
        var grid = sheet.Grid;
        // An open list takes its own keys.
        if (cell.Content is ComboBox { IsDropDownOpen: true }) return;
        bool none = mods == ModifierKeys.None, shift = mods == ModifierKeys.Shift;
        switch (key)
        {
            case Key.Tab when none || shift:
                if (Commit(sheet)) Tab(sheet, back: shift);
                break;
            case Key.Enter when none || shift:
                if (Commit(sheet)) Enter(sheet, up: shift);
                break;
            case Key.Enter when mods == ModifierKeys.Control:
                // As in Excel: the value typed goes into every selected cell.
                if (Commit(sheet) && grid.CurrentCell is { Item: { } item, Column: { } column })
                    Paste(grid, ClipboardTable.Format(new[] { new[] { sheet.FieldOf(column).Show(item) } }));
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down when none && sheet.Typed:
                if (Commit(sheet)) Arrow(sheet, key);
                break;
            case Key.F2 when none:
                sheet.Typed = false;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Typing in a list cell opens it for editing with the letter typed (the grid leaves list cells alone).</summary>
    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        var grid = (DataGrid)sender;
        if (StateOf(grid) is not { } sheet || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        if (e.OriginalSource is not DataGridCell { IsEditing: false, Column: DataGridComboBoxColumn column }) return;
        if (!sheet.FieldOf(column).CanEdit) return;
        if (grid.BeginEdit(e)) e.Handled = true;
    }

    /// <summary>
    /// The row as it was before its edit began, for an undo. Taken before the cell opens: a letter typed in a text cell
    /// whose value follows the typing reaches the row as the cell opens with it.
    /// </summary>
    private static void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (sender is not DataGrid grid || StateOf(grid) is not { } sheet) return;
        var item = e.Row.Item;
        if (sheet.Editing is { } open && !open.Has(item)) Finish(sheet, open);
        if (sheet.Editing is null && !ReferenceEquals(item, CollectionView.NewItemPlaceholder))
        {
            sheet.Editing = new Snap(sheet);
            sheet.Editing.Take(item);
        }
    }

    private static void OnPreparingCellForEdit(object? sender, DataGridPreparingCellForEditEventArgs e)
    {
        if (sender is not DataGrid grid || StateOf(grid) is not { } sheet) return;
        sheet.Typed = e.EditingEventArgs is TextCompositionEventArgs;
        if (e.EditingEventArgs is TextCompositionEventArgs typed && e.EditingElement is ComboBox combo)
        {
            // The list picks the first choice starting with what is typed; the next letters follow it there.
            var text = typed.Text;
            combo.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!combo.IsKeyboardFocusWithin) combo.Focus();
                combo.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, combo, text))
                {
                    RoutedEvent = TextCompositionManager.TextInputEvent,
                });
            });
        }
    }

    private static void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (sender is DataGrid grid && StateOf(grid) is { } sheet) sheet.Typed = false;
    }

    /// <summary>
    /// An edit can be undone: the grid gives a row its cells' new values only as the row's edit ends (Esc, Esc takes
    /// back the row), so the row is compared with how it was once that is done.
    /// </summary>
    private static void OnRowEditEnding(object? sender, DataGridRowEditEndingEventArgs e)
    {
        if (sender is not DataGrid grid || StateOf(grid) is not { } sheet || sheet.Editing is not { } snap) return;
        grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Finish(sheet, snap));
    }

    /// <summary>The changes of a row's edit, kept for an undo (once: the edit that ended is no longer open).</summary>
    private static void Finish(Sheet sheet, Snap snap)
    {
        if (!ReferenceEquals(sheet.Editing, snap)) return;
        sheet.Editing = null;
        var changes = snap.Changes();
        if (changes.Count > 0) Push(sheet, new Step(changes, Array.Empty<object>()));
    }

    /// <summary>Ends the edit of the current cell and its row: the values reach the row now, and the edit's undo is kept.</summary>
    private static bool Commit(Sheet sheet)
    {
        if (!sheet.Grid.CommitEdit(DataGridEditingUnit.Row, true)) return false;
        if (sheet.Editing is { } snap) Finish(sheet, snap);
        return true;
    }

    /// <summary>A tick box clicked in a cell can be undone too (in a row being edited, with the row's other changes).</summary>
    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid || StateOf(grid) is not { } sheet || e.OriginalSource is not ToggleButton box) return;
        if (CellOf(box, grid) is not { Column: { } column } || box.DataContext is not { } item) return;
        if (sheet.Editing?.Has(item) == true) return;
        var field = sheet.FieldOf(column);
        if (field.Kind == Kind.Flag && field.Get(item) is bool now)
            Push(sheet, new Step(new[] { new Change(item, field, !now, now) }, Array.Empty<object>()));
    }

    // ------------------------------------------------------------------ moving

    /// <summary>To the next (previous) cell that can be edited, on to the next (previous) row; false at the grid's end.</summary>
    private static bool Tab(Sheet sheet, bool back)
    {
        var grid = sheet.Grid;
        var columns = Shown(grid);
        var stops = columns.Where(c => sheet.FieldOf(c).CanEdit).ToList();
        if (stops.Count == 0) stops = columns;
        var items = grid.Items;
        if (stops.Count == 0 || items.Count == 0) return false;
        var current = grid.CurrentCell;
        var row = current.Item is { } it ? items.IndexOf(it) : 0;
        var at = current.Column?.DisplayIndex ?? -1;
        var next = back ? stops.LastOrDefault(c => c.DisplayIndex < at) : stops.FirstOrDefault(c => c.DisplayIndex > at);
        if (next is null)
        {
            row += back ? -1 : 1;
            if (row < 0 || row >= items.Count) return false;
            next = back ? stops[^1] : stops[0];
        }
        sheet.TabStart ??= current.Column ?? next;
        sheet.Tabbing = true;
        try
        {
            MoveTo(grid, items[Math.Max(0, row)], next);
        }
        finally
        {
            sheet.Tabbing = false;
        }
        return true;
    }

    /// <summary>Down (up) a row, to the column a run of Tabs started from.</summary>
    private static void Enter(Sheet sheet, bool up)
    {
        var grid = sheet.Grid;
        var current = grid.CurrentCell;
        var column = sheet.TabStart ?? current.Column;
        sheet.TabStart = null;
        if (current.Item is null || column is null || grid.Items.Count == 0) return;
        var row = Math.Clamp(grid.Items.IndexOf(current.Item) + (up ? -1 : 1), 0, grid.Items.Count - 1);
        MoveTo(grid, grid.Items[row], column);
    }

    /// <summary>An arrow at the end of an edit begun by typing: to the next cell that way.</summary>
    private static void Arrow(Sheet sheet, Key key)
    {
        sheet.TabStart = null;
        var grid = sheet.Grid;
        var current = grid.CurrentCell;
        var columns = Shown(grid);
        if (current.Item is null || current.Column is null || columns.Count == 0) return;
        var row = grid.Items.IndexOf(current.Item);
        var col = columns.IndexOf(current.Column);
        switch (key)
        {
            case Key.Up: row--; break;
            case Key.Down: row++; break;
            case Key.Left: col--; break;
            case Key.Right: col++; break;
        }
        MoveTo(grid, grid.Items[Math.Clamp(row, 0, grid.Items.Count - 1)], columns[Math.Clamp(col, 0, columns.Count - 1)]);
    }

    private static void MoveTo(DataGrid grid, object item, DataGridColumn column)
    {
        grid.ScrollIntoView(item, column);
        var info = new DataGridCellInfo(item, column);
        grid.CurrentCell = info;
        if (grid.SelectedItems.Count > 0) grid.UnselectAll();
        grid.UnselectAllCells();
        grid.SelectedCells.Add(info);
        // The grid moves the focus with the current cell when it has the focus; after an edit it may not.
        if (TryCell(grid, item, column) is { IsKeyboardFocusWithin: false } cell) cell.Focus();
    }

    // ------------------------------------------------------------------ selection

    private sealed record Area(List<object> Rows, List<DataGridColumn> Columns, HashSet<(object, DataGridColumn)> Cells);

    /// <summary>The selected cells (else the current one) of data rows and shown columns, with their rows and columns in order.</summary>
    private static Area Selection(Sheet sheet)
    {
        var grid = sheet.Grid;
        var cells = new HashSet<(object, DataGridColumn)>(CellComparer.Instance);
        foreach (var c in grid.SelectedCells) Add(c.Item, c.Column);
        if (cells.Count == 0) Add(grid.CurrentCell.Item, grid.CurrentCell.Column);
        var rowSet = new HashSet<object>(cells.Select(c => c.Item1), ReferenceEqualityComparer.Instance);
        var columnSet = cells.Select(c => c.Item2).ToHashSet();
        var rows = rowSet.Count == 0 ? new List<object>() : grid.Items.Cast<object>().Where(rowSet.Contains).ToList();
        return new Area(rows, Shown(grid).Where(columnSet.Contains).ToList(), cells);

        void Add(object? item, DataGridColumn? column)
        {
            if (item is null || column is null || ReferenceEquals(item, CollectionView.NewItemPlaceholder) || column.Visibility != Visibility.Visible) return;
            cells.Add((item, column));
        }
    }

    /// <summary>
    /// Selects cells (Excel selects what was pasted or undone); a very large area only its first cell. Rows the grid does
    /// not show (its filter hides a row added, say) are left out: the grid refuses their cells.
    /// </summary>
    private static void Select(Sheet sheet, IEnumerable<(object Item, DataGridColumn Column)> cells)
    {
        var grid = sheet.Grid;
        var shown = new HashSet<object>(grid.Items.Cast<object>(), ReferenceEqualityComparer.Instance);
        var list = cells.Distinct(CellComparer.Instance).Where(c => shown.Contains(c.Item1)).ToList();
        if (list.Count == 0) return;
        sheet.Bulk = true;
        try
        {
            if (grid.SelectedItems.Count > 0) grid.UnselectAll();
            grid.UnselectAllCells();
            grid.CurrentCell = new DataGridCellInfo(list[0].Item1, list[0].Item2);
            foreach (var (item, column) in list.Count <= SelectLimit ? list : list.Take(1))
                grid.SelectedCells.Add(new DataGridCellInfo(item, column));
        }
        finally
        {
            sheet.Bulk = false;
        }
        UpdateSelectedRows(sheet);
    }

    /// <summary>Shift+Space: the whole rows of the selected cells.</summary>
    private static void SelectRows(Sheet sheet)
    {
        var grid = sheet.Grid;
        var rows = Selection(sheet).Rows;
        sheet.Bulk = true;
        try
        {
            foreach (var row in rows)
                if (!grid.SelectedItems.Contains(row)) grid.SelectedItems.Add(row);
        }
        finally
        {
            sheet.Bulk = false;
        }
        UpdateSelectedRows(sheet);
    }

    private static void UpdateSelectedRows(Sheet sheet)
    {
        if (sheet.Bulk) return;
        var grid = sheet.Grid;
        var set = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var c in grid.SelectedCells)
            if (c.Item is { } item && !ReferenceEquals(item, CollectionView.NewItemPlaceholder)) set.Add(item);
        foreach (var item in grid.SelectedItems)
            if (item is not null && !ReferenceEquals(item, CollectionView.NewItemPlaceholder)) set.Add(item);
        var rows = new List<object>(set.Count);
        if (set.Count > 0)
            foreach (var item in grid.Items)
                if (set.Contains(item)) rows.Add(item);
        grid.SetValue(SelectedRowsKey, rows);
    }

    // ------------------------------------------------------------------ mouse and menu

    /// <summary>A right click on a cell outside the selection selects it, as in Excel.</summary>
    private static void OnRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var grid = (DataGrid)sender;
        if (CellOf(e.OriginalSource as DependencyObject, grid) is not { IsEditing: false, IsSelected: false, Column: { } column } cell) return;
        if (cell.DataContext is not { } item || ReferenceEquals(item, CollectionView.NewItemPlaceholder)) return;
        var info = new DataGridCellInfo(item, column);
        if (grid.SelectedItems.Count > 0) grid.UnselectAll();
        grid.UnselectAllCells();
        grid.CurrentCell = info;
        grid.SelectedCells.Add(info);
        cell.Focus();
    }

    private static void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var grid = (DataGrid)sender;
        // A text being edited keeps its own menu.
        if (CellOf(e.OriginalSource as DependencyObject, grid) is { IsEditing: true }) return;
        FillMenu(grid);
    }

    /// <summary>The menu of a right click, built as it opens (in the language shown, undo only when there is something to undo).</summary>
    private static void FillMenu(DataGrid grid)
    {
        if (StateOf(grid) is not { } sheet || grid.ContextMenu is not { } menu) return;
        menu.Items.Clear();
        menu.Items.Add(Item("Sheet_Copy", "Ctrl+C", SymbolRegular.Copy24, () => Copy(grid)));
        menu.Items.Add(Item("Sheet_CopyHeaders", "Ctrl+Shift+C", SymbolRegular.TableCopy20, () => Copy(grid, headers: true)));
        menu.Items.Add(Item("Sheet_Paste", "Ctrl+V", SymbolRegular.ClipboardPaste24, () => PasteClipboard(grid), HasClipboardText()));
        menu.Items.Add(Item("Sheet_Clear", "Del", SymbolRegular.Eraser24, () => Clear(grid)));
        menu.Items.Add(Item("Sheet_FillDown", "Ctrl+D", SymbolRegular.ArrowDown24, () => FillDown(grid)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Sheet_Undo", "Ctrl+Z", SymbolRegular.ArrowUndo24, () => Undo(grid), sheet.Undo.Count > 0));
        menu.Items.Add(Item("Sheet_Redo", "Ctrl+Y", SymbolRegular.ArrowRedo24, () => Redo(grid), sheet.Redo.Count > 0));
    }

    private static MenuItem Item(string text, string keys, SymbolRegular icon, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = Loc.Get(text), InputGestureText = keys, Icon = new SymbolIcon { Symbol = icon }, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>The menu's items as built for a right click (for the screenshots).</summary>
    internal static IReadOnlyList<object> MenuOf(DataGrid grid)
    {
        FillMenu(grid);
        return grid.ContextMenu?.Items.Cast<object>().ToList() ?? new List<object>();
    }

    // ------------------------------------------------------------------ changes

    private static void Toggle(Sheet sheet)
    {
        var grid = sheet.Grid;
        if (grid.CurrentCell is not { Item: { } current, Column: { } column }) return;
        var value = sheet.FieldOf(column).Get(current) is not true;
        var snap = new Snap(sheet);
        foreach (var (item, col) in Selection(sheet).Cells)
        {
            var field = sheet.FieldOf(col);
            if (field.Kind != Kind.Flag || !field.CanEdit) continue;
            snap.Take(item);
            if (!Same(field.Get(item), value)) field.Set(item, value);
        }
        Apply(sheet, snap.Changes());
    }

    private static void Apply(Sheet sheet, List<Change> changes, List<object>? added = null)
    {
        if (changes.Count == 0 && (added is null || added.Count == 0)) return;
        Push(sheet, new Step(changes, (IReadOnlyList<object>?)added ?? Array.Empty<object>()));
        Redraw(sheet.Grid, changes.Select(c => c.Item));
        sheet.Changed?.Invoke();
    }

    private static void Push(Sheet sheet, Step step)
    {
        sheet.Undo.Add(step);
        if (sheet.Undo.Count > UndoDepth) sheet.Undo.RemoveAt(0);
        sheet.Redo.Clear();
    }

    private static bool Replay(DataGrid grid, bool back)
    {
        if (StateOf(grid) is not { } sheet || !Commit(sheet)) return false;
        var from = back ? sheet.Undo : sheet.Redo;
        var source = SourceList(grid);
        while (from.Count > 0)
        {
            var step = from[^1];
            from.RemoveAt(from.Count - 1);
            // Rows the grid no longer has (another client, the rows read again) are left alone; a step with none left is
            // dropped, and the one before it is taken.
            var present = new HashSet<object>((IEnumerable<object>?)source?.Cast<object>() ?? grid.Items.Cast<object>(), ReferenceEqualityComparer.Instance);
            var touched = 0;
            if (!back && source is not null)
                foreach (var item in step.Added.Where(i => !present.Contains(i)))
                    if (Try(() => source.Add(item)))
                    {
                        present.Add(item);
                        touched++;
                    }
            var done = new List<(object, DataGridColumn)>();
            // Backwards, the rows' cells go back before the rows' state (a row's state comes first in its changes).
            foreach (var c in back ? step.Changes.Reverse() : step.Changes)
            {
                if (!present.Contains(c.Item)) continue;
                touched++;
                // A value already there is left alone: a price worked out from the quantity set just before, say.
                var value = back ? c.Old : c.New;
                if (!Same(c.Now, value) && !c.Put(value)) continue;
                if (c.Field is not null) done.Add((c.Item, c.Field.Column));
            }
            if (back && source is not null)
                foreach (var item in step.Added.Where(present.Contains).ToList())
                    if (Try(() => source.Remove(item)))
                    {
                        present.Remove(item);
                        touched++;
                    }
            if (touched == 0) continue;
            (back ? sheet.Redo : sheet.Undo).Add(step);
            Redraw(grid, step.Changes.Select(c => c.Item));
            Select(sheet, done.Where(d => present.Contains(d.Item1)));
            sheet.Changed?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>The cells of rows that tell nobody of a change show the new values.</summary>
    private static void Redraw(DataGrid grid, IEnumerable<object> items)
    {
        foreach (var item in items.Distinct(ReferenceEqualityComparer.Instance))
            if (item is not null && grid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row) Retarget(row);
    }

    private static readonly DependencyProperty[] Displayed =
    {
        TextBlock.TextProperty, ToggleButton.IsCheckedProperty, Selector.SelectedValueProperty, Selector.SelectedItemProperty,
        TextBox.TextProperty, ContentControl.ContentProperty, FrameworkElement.ToolTipProperty, UIElement.VisibilityProperty,
    };

    private static void Retarget(DependencyObject d)
    {
        var done = new HashSet<DependencyProperty>();
        var local = d.GetLocalValueEnumerator();
        while (local.MoveNext())
        {
            done.Add(local.Current.Property);
            BindingOperations.GetBindingExpressionBase(d, local.Current.Property)?.UpdateTarget();
        }
        foreach (var p in Displayed)
            if (!done.Contains(p)) BindingOperations.GetBindingExpressionBase(d, p)?.UpdateTarget();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Retarget(VisualTreeHelper.GetChild(d, i));
    }

    private static void Report(PasteResult r)
    {
        var parts = new List<string>();
        if (r.Misaligned > 0) parts.Add(Loc.Format("Sheet_Misaligned", r.Misaligned, r.KeyColumn));
        if (r.Refused.Count > 0) parts.Add(Loc.Format("Sheet_Refused", r.Refused.Count, string.Join(", ", r.Refused.Distinct().Take(3).Select(v => $"„{v}“"))));
        if (r.RowsLeft > 0) parts.Add(Loc.Format("Sheet_RowsLeft", r.RowsLeft));
        if (r.ColumnsLeft > 0) parts.Add(Loc.Format("Sheet_ColumnsLeft", r.ColumnsLeft));
        var done = Loc.Format("Sheet_Pasted", r.Changed) + (r.Added > 0 ? " " + Loc.Format("Sheet_RowsAdded", r.Added) : "");
        if (parts.Count > 0) Notifier.Warning(Loc.Get("Sheet_PasteTitle"), $"{done} {string.Join(" ", parts)} {Loc.Get("Sheet_UndoHint")}");
        else if (r.Added > 0) Notifier.Info(Loc.Get("Sheet_PasteTitle"), done);
    }

    // ------------------------------------------------------------------ the grid

    private static Sheet? StateOf(DataGrid grid) => grid.GetValue(SheetProperty) as Sheet;

    /// <summary>The columns shown, left to right.</summary>
    private static List<DataGridColumn> Shown(DataGrid grid) =>
        grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).ToList();

    /// <summary>The rows in the order shown, without the row for a new one.</summary>
    private static List<object> DataItems(DataGrid grid) =>
        grid.Items.Cast<object>().Where(i => !ReferenceEquals(i, CollectionView.NewItemPlaceholder)).ToList();

    private static Dictionary<object, int> IndexOf(List<object> items)
    {
        var index = new Dictionary<object, int>(items.Count, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < items.Count; i++) index.TryAdd(items[i], i);
        return index;
    }

    /// <summary>The list the grid shows (under its view), for rows to be added and taken out again.</summary>
    private static IList? SourceList(DataGrid grid) =>
        grid.ItemsSource is ICollectionView view ? view.SourceCollection as IList : grid.ItemsSource as IList;

    /// <summary>The frozen columns that cannot be edited: what tells the rows apart when a paste is checked.</summary>
    private static HashSet<int> KeyColumns(Sheet sheet, List<DataGridColumn> columns)
    {
        var keys = new HashSet<int>();
        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            if (c.DisplayIndex < sheet.Grid.FrozenColumnCount && c is DataGridBoundColumn && sheet.FieldOf(c) is { CanEdit: false, Path: not null })
                keys.Add(i);
        }
        return keys;
    }

    /// <summary>The cell an element is in, up to the grid, or null.</summary>
    private static DataGridCell? CellOf(DependencyObject? d, DataGrid grid)
    {
        while (d is not null && !ReferenceEquals(d, grid))
        {
            if (d is DataGridCell cell) return cell;
            d = d is Visual or Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private static DataGridCell? TryCell(DataGrid grid, object item, DataGridColumn column) =>
        grid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row ? column.GetCellContent(row)?.Parent as DataGridCell : null;

    private static string HeaderText(DataGridColumn column) => column.Header switch
    {
        null => "",
        string s => s,
        TextBlock t => t.Text,
        var h => h.ToString() ?? "",
    };

    private static bool Same(object? a, object? b) => Equals(a, b) || (a is null or "" && b is null or "");

    /// <summary>A change to a list the grid shows; false when the list takes none (read-only, fixed size).</summary>
    private static bool Try(Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ the clipboard

    private static void SetClipboard(string text, string html)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);
        data.SetData(DataFormats.Html, html);
        // Another program may hold the clipboard for a moment.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return;
            }
            catch (ExternalException)
            {
                Thread.Sleep(40);
            }
        }
    }

    private static string? GetClipboard()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (ExternalException)
            {
                Thread.Sleep(40);
            }
        }
        return null;
    }

    private static bool HasClipboardText()
    {
        try
        {
            return Clipboard.ContainsText();
        }
        catch (ExternalException)
        {
            return true;
        }
    }

    // ------------------------------------------------------------------ state

    private sealed class Sheet
    {
        private readonly Dictionary<DataGridColumn, Field> _fields = new();

        public Sheet(DataGrid grid, Action? changed, bool addRows)
        {
            Grid = grid;
            Changed = changed;
            AddRows = addRows;
        }

        public DataGrid Grid { get; }
        public Action? Changed { get; }
        public bool AddRows { get; }
        public List<Step> Undo { get; } = new();
        public List<Step> Redo { get; } = new();

        /// <summary>The row being edited, as it was before its edit began.</summary>
        public Snap? Editing { get; set; }

        /// <summary>The edit was begun by typing: an arrow ends it.</summary>
        public bool Typed { get; set; }

        /// <summary>The column a run of Tabs started from: Enter goes back to it.</summary>
        public DataGridColumn? TabStart { get; set; }

        /// <summary>A Tab is moving the current cell (any other move forgets <see cref="TabStart"/>).</summary>
        public bool Tabbing { get; set; }

        /// <summary>The type of the grid's rows, for the rows a paste adds.</summary>
        public Type? ItemType => RowType(Grid);

        /// <summary>Many cells are being selected: the selected rows are worked out once at the end.</summary>
        public bool Bulk { get; set; }

        /// <summary>How a column's values are read and written (worked out once the grid knows its rows' type).</summary>
        public Field FieldOf(DataGridColumn column)
        {
            if (_fields.TryGetValue(column, out var field)) return field;
            var type = RowType(Grid);
            field = Field.Of(column, type);
            if (type is not null) _fields[column] = field;
            return field;
        }

        private static Type? RowType(DataGrid grid)
        {
            var source = grid.ItemsSource is ICollectionView view ? view.SourceCollection : grid.ItemsSource;
            for (var t = source?.GetType(); t is not null; t = t.BaseType)
            {
                var list = t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
                if (list is not null) return list.GetGenericArguments()[0];
            }
            return DataItemsType(grid);
        }

        private static Type? DataItemsType(DataGrid grid) =>
            grid.Items.Cast<object>().FirstOrDefault(i => !ReferenceEquals(i, CollectionView.NewItemPlaceholder))?.GetType();
    }

    /// <summary>
    /// The cells that can be edited of rows about to change, as they were: what a change did to them, its knock-on effects
    /// included (a quantity also works out the unit price), is what an undo takes back.
    /// </summary>
    private sealed class Snap
    {
        private readonly List<Field> _fields;
        private readonly Dictionary<object, (object?[] Values, object? State)> _before = new(ReferenceEqualityComparer.Instance);
        private readonly List<object> _items = new();

        public Snap(Sheet sheet) => _fields = sheet.Grid.Columns.Select(sheet.FieldOf).Where(f => f.CanEdit).ToList();

        public bool Has(object item) => _before.ContainsKey(item);

        /// <summary>Keeps the row's values as they are now (a row kept already keeps its first ones).</summary>
        public void Take(object item)
        {
            if (_before.ContainsKey(item)) return;
            _before[item] = (_fields.Select(f => f.Get(item)).ToArray(), (item as ISheetRow)?.State);
            _items.Add(item);
        }

        /// <summary>What is not as it was, row by row: the row's state (<see cref="ISheetRow"/>), then the cells left to right.</summary>
        public List<Change> Changes()
        {
            var changes = new List<Change>();
            foreach (var item in _items)
            {
                var (values, state) = _before[item];
                if (item is ISheetRow row && !Equals(state, row.State)) changes.Add(new Change(item, null, state, row.State));
                for (var i = 0; i < _fields.Count; i++)
                {
                    var now = _fields[i].Get(item);
                    if (!Same(values[i], now)) changes.Add(new Change(item, _fields[i], values[i], now));
                }
            }
            return changes;
        }
    }

    /// <summary>A cell's value before and after; with no field, the row's state (<see cref="ISheetRow"/>).</summary>
    private sealed record Change(object Item, Field? Field, object? Old, object? New)
    {
        public object? Now => Field is null ? ((ISheetRow)Item).State : Field.Get(Item);

        public bool Put(object? value)
        {
            if (Field is not null) return Field.Set(Item, value);
            ((ISheetRow)Item).Restore(value);
            return true;
        }
    }

    private sealed record Step(IReadOnlyList<Change> Changes, IReadOnlyList<object> Added);

    private sealed class CellComparer : IEqualityComparer<(object, DataGridColumn)>
    {
        public static CellComparer Instance { get; } = new();

        public bool Equals((object, DataGridColumn) x, (object, DataGridColumn) y) =>
            ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);

        public int GetHashCode((object, DataGridColumn) c) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(c.Item1), RuntimeHelpers.GetHashCode(c.Item2));
    }

    // ------------------------------------------------------------------ a column's values

    private enum Kind
    {
        Text,
        Pick,
        Flag,
    }

    /// <summary>A column's value in a row: read and written through its binding path, shown as the cell shows it.</summary>
    private sealed class Field
    {
        private readonly DataGridColumn _column;
        private readonly bool _writable;
        private readonly Binding? _binding;
        private readonly DataGridComboBoxColumn? _combo;
        private (bool Bulgarian, List<(object? Value, PickOption Pick)> Options)? _options;

        private Field(DataGridColumn column, Kind kind, string? path, bool writable, Binding? binding = null, DataGridComboBoxColumn? combo = null)
        {
            _column = column;
            Kind = kind;
            Path = string.IsNullOrEmpty(path) ? null : path;
            _writable = writable;
            _binding = binding;
            _combo = combo;
        }

        public DataGridColumn Column => _column;

        public Kind Kind { get; }

        /// <summary>The value's path from the row ("P.City"), or null when the column shows no value of its own.</summary>
        public string? Path { get; }

        /// <summary>The cells take values: the column is not read-only and is bound both ways.</summary>
        public bool CanEdit => _writable && Path is not null && !_column.IsReadOnly;

        public static Field Of(DataGridColumn column, Type? rowType)
        {
            switch (column)
            {
                case DataGridComboBoxColumn combo:
                    var pick = combo.SelectedValueBinding as Binding;
                    return new Field(column, Kind.Pick, pick?.Path?.Path, TwoWay(pick), pick, combo);
                case DataGridCheckBoxColumn check:
                    var flag = check.Binding as Binding;
                    return new Field(column, Kind.Flag, flag?.Path?.Path, TwoWay(flag), flag);
                case DataGridBoundColumn bound:
                    var text = bound.Binding as Binding;
                    return new Field(column, Kind.Text, text?.Path?.Path, TwoWay(text), text);
            }
            // A template column: what it copies, or the value it sorts by when that is a text or a tick box (the tick
            // boxes of the grids are template columns).
            if (column.ClipboardContentBinding is Binding copied) return new Field(column, Kind.Text, copied.Path?.Path, false, copied);
            var sort = column.SortMemberPath;
            var type = PathType(rowType, sort);
            if (type == typeof(bool)) return new Field(column, Kind.Flag, sort, true);
            return new Field(column, Kind.Text, type == typeof(string) ? sort : null, false);
        }

        private static bool TwoWay(Binding? b) => b is not null && b.Mode is not (BindingMode.OneWay or BindingMode.OneTime);

        private static Type? PathType(Type? type, string? path)
        {
            if (type is null || string.IsNullOrEmpty(path)) return null;
            foreach (var part in path.Split('.'))
            {
                type = Property(type, part)?.PropertyType;
                if (type is null) return null;
            }
            return type;
        }

        public object? Get(object item)
        {
            if (Path is null) return null;
            var (target, property) = Resolve(item, Path);
            try
            {
                return property?.CanRead == true ? property.GetValue(target) : null;
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        public bool Set(object item, object? value)
        {
            if (Path is null) return false;
            var (target, property) = Resolve(item, Path);
            if (target is null || property?.SetMethod is not { IsPublic: true }) return false;
            try
            {
                property.SetValue(target, value);
                return true;
            }
            catch (Exception ex) when (ex is TargetInvocationException or ArgumentException)
            {
                return false;
            }
        }

        /// <summary>The value as the cell shows it (a list's choice by its text, a tick box as yes or no).</summary>
        public string Show(object item)
        {
            var value = Get(item);
            switch (Kind)
            {
                case Kind.Flag:
                    return value is bool b ? CellFlag.Text(b, Loc.Instance.IsBulgarian) : "";
                case Kind.Pick:
                    foreach (var (v, pick) in Options())
                        if (Equals(v, value) || (v is null or "" && value is null or "")) return pick.Display;
                    return value?.ToString() ?? "";
            }
            var culture = _binding?.ConverterCulture ?? CultureInfo.CurrentCulture;
            if (_binding?.Converter is { } converter) value = converter.Convert(value, typeof(string), _binding.ConverterParameter, culture);
            if (_binding?.StringFormat is { Length: > 0 } format)
                return string.Format(culture, format.Contains('{') ? format : "{0:" + format + "}", value);
            return value switch
            {
                null => "",
                string s => s,
                bool b => CellFlag.Text(b, Loc.Instance.IsBulgarian),
                IFormattable f => f.ToString(null, CultureInfo.CurrentCulture),
                _ => value.ToString() ?? "",
            };
        }

        /// <summary>The value a pasted text stands for in this column; false when it cannot be read.</summary>
        public bool TryRead(object item, string text, out object? value)
        {
            value = null;
            switch (Kind)
            {
                case Kind.Flag:
                    var flag = CellFlag.Parse(text);
                    value = flag;
                    return flag is not null;
                case Kind.Pick:
                    var options = Options();
                    var i = PickMatch.Find(text, options.Select(o => o.Pick).ToList());
                    if (i < 0) return false;
                    value = options[i].Value;
                    return true;
            }
            // A cell holds one line.
            var t = string.Join(' ', text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            var type = Path is null ? null : Resolve(item, Path).Property?.PropertyType;
            if (type is null || type == typeof(string) || type == typeof(object))
            {
                value = _binding?.Converter is { } back ? back.ConvertBack(t, type ?? typeof(string), _binding.ConverterParameter, _binding.ConverterCulture ?? CultureInfo.CurrentCulture) : t;
                return true;
            }
            var core = Nullable.GetUnderlyingType(type) ?? type;
            if (t.Length == 0) return !type.IsValueType || core != type;
            if (core == typeof(bool))
            {
                value = CellFlag.Parse(t);
                return value is not null;
            }
            if (core == typeof(decimal) || core == typeof(double) || core == typeof(float) || core == typeof(int) || core == typeof(long))
            {
                if (!CellParser.TryParseNumber(t, out var number)) return false;
                try
                {
                    value = Convert.ChangeType(number, core, CultureInfo.InvariantCulture);
                    return true;
                }
                catch (OverflowException)
                {
                    return false;
                }
            }
            try
            {
                value = TypeDescriptor.GetConverter(core).ConvertFromString(null, CultureInfo.CurrentCulture, t);
                return true;
            }
            catch (Exception ex) when (ex is NotSupportedException or FormatException or ArgumentException)
            {
                return false;
            }
        }

        /// <summary>The list's choices: their values and how a text finds them (in the language shown).</summary>
        private List<(object? Value, PickOption Pick)> Options()
        {
            var bulgarian = Loc.Instance.IsBulgarian;
            if (_options is { } known && known.Bulgarian == bulgarian) return known.Options;
            var list = new List<(object?, PickOption)>();
            if (_combo?.ItemsSource is { } source)
                foreach (var o in source)
                {
                    if (o is null) continue;
                    var value = string.IsNullOrEmpty(_combo.SelectedValuePath) ? o : Read(o, _combo.SelectedValuePath);
                    var display = string.IsNullOrEmpty(_combo.DisplayMemberPath) ? o.ToString() : Read(o, _combo.DisplayMemberPath)?.ToString();
                    var names = o is CodeName c ? new[] { c.Name, c.NameEn ?? "", c.Text }.Where(n => n.Length > 0).ToArray() : Array.Empty<string>();
                    list.Add((value, new PickOption(value?.ToString() ?? "", display ?? "", names)));
                }
            _options = (bulgarian, list);
            return list;
        }

        private static object? Read(object o, string path)
        {
            var (target, property) = Resolve(o, path);
            return property?.CanRead == true ? property.GetValue(target) : null;
        }

        private static (object? Target, PropertyInfo? Property) Resolve(object item, string path)
        {
            object? target = item;
            var parts = path.Split('.');
            for (var i = 0; i < parts.Length - 1 && target is not null; i++)
                target = Property(target.GetType(), parts[i])?.GetValue(target);
            return target is null ? (null, null) : (target, Property(target.GetType(), parts[^1]));
        }

        private static PropertyInfo? Property(Type type, string name)
        {
            try
            {
                return type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            }
            catch (AmbiguousMatchException)
            {
                return type.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(p => p.Name == name && p.DeclaringType == type);
            }
        }
    }
}
