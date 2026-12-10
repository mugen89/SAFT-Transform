using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Excel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.App.ViewModels.SoftwareA;

/// <summary>
/// An invoice line of the month in the grid: the document and the amount as booked (read only), and what the reports
/// do not say (quantity, unit, unit price, product, description), to fill in. Numbers are typed with "," or ".".
/// </summary>
public sealed partial class InvoiceLineRow : ObservableObject
{
    private bool _autoPrice;
    private bool _settingPrice;

    public InvoiceLineRow(InvoiceLineExport source)
    {
        Source = source;
        var l = source.Line;
        _quantityText = Text(l.Quantity, "0.######");
        _uom = l.Uom;
        _unitPriceText = Text(l.UnitPrice, "0.00");
        _productCode = l.ProductCode;
        _description = l.Description;
        // A price the program worked out from the amount follows the quantity when it is changed.
        _autoPrice = l.UnitPrice is null || l.UnitPrice == InvoiceLineEdits.PriceOf(l.Amount, l.Quantity);
    }

    public InvoiceLineExport Source { get; }

    public string Side => Loc.Get(Source.Line.Side == "S" ? "SaLines_Sale" : "SaLines_Purchase");

    public string DocNumber => Source.Line.DocNumber;

    public string DocDate => Source.Line.DocDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public int LineNo => Source.Line.LineNo;

    public string Party => Source.PartyName;

    public string Account => Source.Line.Account;

    public string Amount => Text(Source.Line.Amount, "#,0.00");

    [ObservableProperty] private string _quantityText;
    [ObservableProperty] private string _uom;
    [ObservableProperty] private string _unitPriceText;
    [ObservableProperty] private string _productCode;
    [ObservableProperty] private string _description;

    public decimal? Quantity => Parse(QuantityText, out var v) ? v : null;

    public decimal? UnitPrice => Parse(UnitPriceText, out var v) ? v : null;

    /// <summary>A number that cannot be read.</summary>
    public bool Invalid => !Parse(QuantityText, out _) || !Parse(UnitPriceText, out _);

    /// <summary>The line still has no quantity or no unit price.</summary>
    public bool Missing => Quantity is null || UnitPrice is null;

    public bool Changed
    {
        get
        {
            var l = Source.Line;
            return Invalid || Quantity != l.Quantity || UnitPrice != l.UnitPrice ||
                   !string.Equals((Uom ?? "").Trim(), l.Uom.Trim(), StringComparison.OrdinalIgnoreCase) ||
                   (ProductCode ?? "").Trim() != l.ProductCode.Trim() || (Description ?? "").Trim() != l.Description.Trim();
        }
    }

    /// <summary>The mark in the first column: Invalid, Changed, Missing or empty.</summary>
    public string Status => Invalid ? "Invalid" : Changed ? "Changed" : Missing ? "Missing" : "";

    public string? StatusTip => Status.Length == 0 ? null : Loc.Get("SaLines_Status" + Status);

    public EditedLine ToEdited() => new(Source, Quantity, Uom ?? "", UnitPrice, ProductCode ?? "", Description ?? "");

    partial void OnQuantityTextChanged(string value)
    {
        if (_autoPrice && Parse(value, out var q) && q is not null && InvoiceLineEdits.PriceOf(Source.Line.Amount, q) is { } price)
        {
            _settingPrice = true;
            UnitPriceText = Text(price, "0.00");
            _settingPrice = false;
        }
        Notify();
    }

    partial void OnUnitPriceTextChanged(string value)
    {
        if (!_settingPrice) _autoPrice = value.Trim().Length == 0;
        Notify();
    }

    partial void OnUomChanged(string value) => Notify();

    partial void OnProductCodeChanged(string value) => Notify();

    partial void OnDescriptionChanged(string value) => Notify();

    private void Notify()
    {
        OnPropertyChanged(nameof(Changed));
        OnPropertyChanged(nameof(Missing));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusTip));
    }

    public void Relocalize()
    {
        OnPropertyChanged(nameof(Side));
        OnPropertyChanged(nameof(StatusTip));
    }

    private static string Text(decimal? v, string format) => v?.ToString(format, CultureInfo.CurrentCulture) ?? "";

    /// <summary>
    /// A number as typed or pasted from Excel: "," or "." for the decimals, the thousands apart or not ("1 234,50",
    /// "1.234,50", "1,234.50"); empty is no number.
    /// </summary>
    public static bool Parse(string? text, out decimal? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!CellParser.TryParseNumber(text, out var d)) return false;
        value = d;
        return true;
    }
}

/// <summary>
/// The month's invoice lines, edited in the program instead of the invoice lines workbook: quantities, units and unit
/// prices (what the reports lack most), products and descriptions. The lines of an edited document are stored together
/// and replace what the reports give for it at the next build (<see cref="InvoiceLineEdits"/>).
/// </summary>
public sealed partial class InvoiceLinesModel : ObservableObject
{
    private bool _loading;

    public InvoiceLinesModel()
    {
        View = new ListCollectionView(Rows) { Filter = Filter };
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            foreach (var r in Rows) r.Relocalize();
            UpdateSummary();
        };
    }

    public ObservableCollection<InvoiceLineRow> Rows { get; } = new();

    public ICollectionView View { get; }

    public IReadOnlyList<CodeName> Units => Picklists.Units;

    /// <summary>Builds the month again (after the lines were saved).</summary>
    public Func<Task>? Rebuild { get; set; }

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _onlyMissing;
    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private bool _hasLines;
    [ObservableProperty] private string? _summary;

    /// <summary>Lines still without a quantity or a unit price (the tab's badge).</summary>
    [ObservableProperty] private int _missingCount;

    partial void OnSearchChanged(string value) => View.Refresh();

    partial void OnOnlyMissingChanged(bool value) => View.Refresh();

    private bool Filter(object o)
    {
        var r = (InvoiceLineRow)o;
        if (OnlyMissing && !r.Missing && !r.Changed) return false;
        var q = Search.Trim();
        return q.Length == 0 || r.DocNumber.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Party.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               r.Account.StartsWith(q, StringComparison.OrdinalIgnoreCase) || (r.ProductCode ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) ||
               (r.Description ?? "").Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The lines of a build (unsaved edits are dropped: save them first).</summary>
    public void Load(MonthBuildResult? b)
    {
        _loading = true;
        try
        {
            foreach (var r in Rows) r.PropertyChanged -= OnRowChanged;
            Rows.Clear();
            if (b is not null)
                foreach (var line in b.Assembled.InvoiceLines)
                {
                    var row = new InvoiceLineRow(line);
                    row.PropertyChanged += OnRowChanged;
                    Rows.Add(row);
                }
        }
        finally
        {
            _loading = false;
        }
        HasLines = Rows.Count > 0;
        HasChanges = false;
        View.Refresh();
        UpdateSummary();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName != nameof(InvoiceLineRow.Status)) return;
        HasChanges = Rows.Any(r => r.Changed);
        // The counts once for many changes: a column pasted from Excel changes every line, and each count reads them all.
        if (_summaryDue) return;
        _summaryDue = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _summaryDue = false;
            UpdateSummary();
        });
    }

    private bool _summaryDue;

    private void UpdateSummary()
    {
        MissingCount = Rows.Count(r => r.Missing);
        Summary = Rows.Count == 0 ? null
            : Loc.Format("SaLines_Summary", Rows.Count, Rows.Count(r => r.Quantity is null), Rows.Count(r => r.UnitPrice is null), Rows.Count(r => r.Changed));
    }

    /// <summary>
    /// The list showing a line of a finding (the filters that hide it are cleared); no line: the lines still missing a
    /// quantity or a unit price, from the first.
    /// </summary>
    public InvoiceLineRow? Reveal(InvoiceLineExport? line, bool all)
    {
        if (all || line is null)
        {
            Search = "";
            OnlyMissing = true;
            return View.Cast<InvoiceLineRow>().FirstOrDefault();
        }
        var row = Rows.FirstOrDefault(r => ReferenceEquals(r.Source, line));
        if (row is null) return null;
        if (!View.Contains(row))
        {
            Search = "";
            OnlyMissing = false;
        }
        return row;
    }

    [RelayCommand]
    private void Undo()
    {
        Load(SaState.Current.Build);
    }

    [RelayCommand]
    private async Task SaveAsync() => await SaveChangesAsync(rebuild: true);

    /// <summary>
    /// Stores the edited documents (every line of each, as the stored lines replace the document's lines) and builds the
    /// month again. False when nothing could be saved (a number that cannot be read).
    /// </summary>
    public async Task<bool> SaveChangesAsync(bool rebuild)
    {
        var client = ClientState.Current.Client;
        if (client is null || !HasChanges) return true;
        var invalid = Rows.Where(r => r.Invalid).ToList();
        if (invalid.Count > 0)
        {
            Notifier.Warning(Loc.Get("SaLines_Invalid"), Loc.Format("SaLines_InvalidText", string.Join(", ", invalid.Take(5).Select(r => $"№ {r.DocNumber} / {r.LineNo}"))));
            return false;
        }
        var byDocument = Rows.GroupBy(r => InvoiceLineEdits.DocumentOf(r.Source)).ToList();
        var edited = new List<EditedLine>();
        var shared = new List<string>();
        var documents = 0;
        foreach (var doc in byDocument.Where(g => g.Any(r => r.Changed)))
        {
            // Stored lines are found by side, number and date: two invoices that share them cannot be told apart.
            if (doc.Select(r => r.Source.DocumentRef).Distinct().Count() > 1)
            {
                shared.Add($"№ {doc.First().DocNumber} ({doc.First().DocDate})");
                continue;
            }
            documents++;
            edited.AddRange(doc.Select(r => r.ToEdited()));
        }
        var report = new StringBuilder();
        if (edited.Count > 0)
        {
            try
            {
                var (lines, issues) = InvoiceLineEdits.ToStore(edited, ReferenceData.Current);
                ClientState.Current.Db.SaveInvoiceLines(client.Id, lines);
                foreach (var i in issues.OrderBy(i => i.Severity))
                    report.AppendLine($"{(i.Severity == Severity.Error ? "✖" : "⚠")} {i.Message(Loc.Instance.IsBulgarian)}");
            }
            catch (Exception ex)
            {
                App.Log(ex);
                await Shell.ShowErrorAsync(Loc.Get("Common_Error"), ex.Message);
                return false;
            }
        }
        if (shared.Count > 0) report.AppendLine(Loc.Format("SaLines_Shared", string.Join(", ", shared)));
        HasChanges = false;
        if (documents > 0)
        {
            ClientState.Current.NotifyDataChanged();
            Notifier.Success(Loc.Get("SaLines_Saved"), Loc.Format("SaLines_SavedText", documents));
        }
        if (report.Length > 0) await SaMappingsViewModel.ShowReportAsync(Loc.Get("SaLines_SaveReport"), report.ToString());
        if (rebuild && documents > 0 && Rebuild is not null) await Rebuild();
        // Only edits that cannot be stored were left: the lines are shown as built again.
        else if (documents == 0) Load(SaState.Current.Build);
        return true;
    }
}
