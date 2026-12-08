using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaftTransform.App.Infrastructure;
using SaftTransform.Core.Reference;

namespace SaftTransform.App.ViewModels;

public sealed record ListChoice(string Key, string Name, int Count);

/// <summary>A section or chapter of the CN to filter by; an empty key is "all".</summary>
public sealed record CnFilter(string Key, string Name, string Section = "");

/// <summary>A CN code as the Nomenclatures page shows it: with its heading, chapter and section.</summary>
public sealed class CnRow
{
    public CnRow(CnEntry e) => E = e;

    public CnEntry E { get; }
    public string Code => E.Code;
    public string Name => E.Name;
    public string Heading => E.Heading;

    /// <summary>The heading's name; a note when the NRA list gives none.</summary>
    public string HeadingName => E.HeadingName.Length > 0 ? E.HeadingName : Loc.Get("Ref_CnNoHeadingName");

    public bool HeadingNameMissing => E.HeadingName.Length == 0;
    public string Chapter => E.Chapter;
    public string ChapterName => E.ChapterName;
    public string Section => E.Section;
    public string SectionName => E.SectionName;
    public int Level => E.Level;
}

public sealed partial class ReferenceViewModel : ObservableObject
{
    private static readonly (string Key, string Bg, string En)[] Names =
    {
        (ListNames.Accounts, "Сметкоплан на НАП (AccountID)", "NRA chart of accounts (AccountID)"),
        (ListNames.TaxCodes, "Данъчни кодове (TaxCode)", "Tax codes (TaxCode)"),
        (ListNames.TaxTypes, "Видове данъци (TaxType)", "Tax types (TaxType)"),
        (ListNames.VatTaxTypes, "Видове данъчна регистрация", "Tax registration types"),
        (ListNames.InvoiceTypes, "Видове документи (InvoiceType)", "Document types (InvoiceType)"),
        (ListNames.PaymentMethods, "Начини на плащане", "Payment methods"),
        (ListNames.PaymentMechanisms, "Механизми на плащане", "Payment mechanisms"),
        (ListNames.StockMovementTypes, "Видове движения на стоки", "Stock movement types"),
        (ListNames.AssetMovementTypes, "Видове движения на активи", "Asset transaction types"),
        (ListNames.InventoryTypes, "Видове материални запаси", "Inventory types"),
        (ListNames.UnitsOfMeasure, "Мерни единици (UN/ECE)", "Units of measure (UN/ECE)"),
        (ListNames.CnCodes, "Комбинирана номенклатура (КН 8)", "Combined Nomenclature (CN 8)"),
        (ListNames.Countries, "Държави (ISO 3166-1)", "Countries (ISO 3166-1)"),
        (ListNames.Regions, "Области (ISO 3166-2:BG)", "Regions (ISO 3166-2:BG)"),
        (ListNames.Currencies, "Валути (ISO 4217)", "Currencies (ISO 4217)"),
        (ListNames.IbanFormats, "Формати на IBAN по държави", "IBAN formats by country"),
    };

    public ReferenceViewModel()
    {
        Loc.Instance.LanguageChanged += (_, _) => Refresh();
        Refresh();
    }

    [ObservableProperty]
    private IReadOnlyList<ListChoice> _lists = Array.Empty<ListChoice>();

    [ObservableProperty]
    private ListChoice? _selectedList;

    [ObservableProperty]
    private ICollectionView _itemsView = new ListCollectionView(new List<CodeItem>());

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private int _visibleCount;

    [ObservableProperty]
    private string? _sourceText;

    [ObservableProperty]
    private bool _usesOverride;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>The CN list is chosen: it is shown with its sections, chapters and headings.</summary>
    [ObservableProperty]
    private bool _isCn;

    [ObservableProperty]
    private ICollectionView _cnView = new ListCollectionView(new List<CnRow>());

    [ObservableProperty]
    private IReadOnlyList<CnFilter> _cnSections = Array.Empty<CnFilter>();

    [ObservableProperty]
    private CnFilter? _selectedCnSection;

    [ObservableProperty]
    private IReadOnlyList<CnFilter> _cnChapters = Array.Empty<CnFilter>();

    [ObservableProperty]
    private CnFilter? _selectedCnChapter;

    /// <summary>The codes the search found (null: no search).</summary>
    private HashSet<string>? _cnHits;

    partial void OnSelectedListChanged(ListChoice? value) => LoadItems();

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedCnSectionChanged(CnFilter? value)
    {
        var r = ReferenceData.Current;
        var keep = SelectedCnChapter?.Key ?? "";
        CnChapters = new[] { new CnFilter("", Loc.Get("Ref_CnAllChapters")) }
            .Concat(CnSearch.Chapters(r).Where(c => string.IsNullOrEmpty(value?.Key) || c.Section == value.Key)
                .Select(c => new CnFilter(c.Chapter, $"{c.Chapter} · {c.Name}", c.Section)))
            .ToList();
        SelectedCnChapter = CnChapters.FirstOrDefault(c => c.Key == keep) ?? CnChapters[0];
        ApplyFilter();
    }

    partial void OnSelectedCnChapterChanged(CnFilter? value) => ApplyFilter();

    private void Refresh()
    {
        var r = ReferenceData.Current;
        var keep = SelectedList?.Key ?? ListNames.Accounts;
        Lists = Names.Select(n => new ListChoice(n.Key, Loc.Pick(n.Bg, n.En), r.Lists.TryGetValue(n.Key, out var l) ? l.Count : 0)).ToList();
        SelectedList = Lists.FirstOrDefault(l => l.Key == keep) ?? Lists[0];
        UsesOverride = File.Exists(ReferenceData.UserOverridePath);
        SourceText = Loc.Format("Ref_Source", string.IsNullOrWhiteSpace(r.Source) ? "—" : r.Source, string.IsNullOrWhiteSpace(r.Version) ? "—" : r.Version,
            r.ExtractedAtUtc == default ? "—" : r.ExtractedAtUtc.ToLocalTime().ToString("dd.MM.yyyy"))
            + (UsesOverride ? " " + Loc.Get("Ref_OverrideActive") : "");
    }

    private void LoadItems()
    {
        IsCn = SelectedList?.Key == ListNames.CnCodes;
        var items = !IsCn && SelectedList is not null && ReferenceData.Current.Lists.TryGetValue(SelectedList.Key, out var l) ? l : new List<CodeItem>();
        ItemsView = new ListCollectionView(items) { Filter = Filter };
        if (IsCn) LoadCn();
        ApplyFilter();
    }

    /// <summary>The CN codes with their sections and chapters to filter by (built again when the language changes).</summary>
    private void LoadCn()
    {
        var r = ReferenceData.Current;
        var section = SelectedCnSection?.Key ?? "";
        CnView = new ListCollectionView(CnSearch.Catalog(r).Select(e => new CnRow(e)).ToList()) { Filter = CnFilterOf };
        CnSections = new[] { new CnFilter("", Loc.Get("Ref_CnAllSections")) }
            .Concat(CnSearch.Sections(r).Select(s => new CnFilter(s.Section, $"{s.Section} · {s.Name}")))
            .ToList();
        SelectedCnSection = CnSections.FirstOrDefault(s => s.Key == section) ?? CnSections[0];
        OnSelectedCnSectionChanged(SelectedCnSection);
    }

    private bool CnFilterOf(object o)
    {
        var e = ((CnRow)o).E;
        if (SelectedCnSection is { Key.Length: > 0 } s && e.Section != s.Key) return false;
        if (SelectedCnChapter is { Key.Length: > 0 } c && e.Chapter != c.Key) return false;
        return _cnHits is null || _cnHits.Contains(e.Code);
    }

    private bool Filter(object o)
    {
        var q = SearchText?.Trim();
        if (string.IsNullOrEmpty(q)) return true;
        var i = (CodeItem)o;
        return Has(i.Code, q) || Has(i.Name, q) || Has(i.NameEn, q) || Has(i.Group, q) || Has(i.GroupName, q) || Has(i.Note, q);
    }

    private static bool Has(string? s, string q) => s?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;

    private void ApplyFilter()
    {
        if (IsCn)
        {
            // The same search as the CN code dialog: the start of the code, or words of the name and of its heading.
            var q = SearchText?.Trim() ?? "";
            _cnHits = q.Length == 0 ? null : CnSearch.Find(ReferenceData.Current, q, int.MaxValue).Select(h => h.Code).ToHashSet(StringComparer.Ordinal);
            CnView.Refresh();
            VisibleCount = CnView is ListCollectionView cv ? cv.Count : 0;
            return;
        }
        ItemsView.Refresh();
        VisibleCount = ItemsView is ListCollectionView v ? v.Count : 0;
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var path = Shell.PickFile("Excel (*.xlsx)|*.xlsx", Loc.Get("Ref_PickFile"));
        if (path is null) return;
        IsBusy = true;
        try
        {
            var data = await Task.Run(() => ReferenceDataExtractor.Extract(path));
            if (data.Accounts.Count == 0 || data.TaxCodes.Count == 0)
            {
                await Shell.ShowErrorAsync(Loc.Get("Ref_ImportFailed"), Loc.Get("Ref_ImportNotNra"));
                return;
            }
            Directory.CreateDirectory(ReferenceData.UserFolder);
            data.Save(ReferenceData.UserOverridePath);
            UsesOverride = true;
            Notifier.Success(Loc.Get("Ref_Imported"), Loc.Get("Ref_RestartNeeded"));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            await Shell.ShowErrorAsync(Loc.Get("Ref_ImportFailed"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ResetToBuiltIn()
    {
        try
        {
            if (File.Exists(ReferenceData.UserOverridePath)) File.Delete(ReferenceData.UserOverridePath);
            UsesOverride = false;
            Notifier.Info(Loc.Get("Ref_Reset"), Loc.Get("Ref_RestartNeeded"));
        }
        catch (Exception ex)
        {
            Notifier.Error(Loc.Get("Common_Error"), ex.Message);
        }
    }
}
