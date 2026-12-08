using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;

namespace SaftTransform.App.Infrastructure;

/// <summary>
/// The client database (in the program's Data folder, else in the user profile when the program folder is read-only)
/// and the client being worked on, shared by the pages.
/// </summary>
public sealed partial class ClientState : ObservableObject
{
    public static ClientState Current { get; } = new();

    private ClientDb? _db;
    private bool _loaded;

    private ClientState() { }

    /// <summary>Opens the database on first use; throws when it cannot be opened (the pages show the message).</summary>
    public ClientDb Db => _db ??= ClientDb.OpenDefault();

    /// <summary>The database could be opened (or was opened already).</summary>
    public bool TryOpen(out string? error)
    {
        try
        {
            _ = Db;
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Opens the database and reads the clients the first time a page needs them, so every page starts with the
    /// last used client whichever page is opened first. False (with the message) when the database cannot be opened.
    /// </summary>
    public bool EnsureLoaded(out string? error)
    {
        if (!TryOpen(out error)) return false;
        if (!_loaded) Reload();
        return true;
    }

    /// <summary>Works with another database file (the screenshot run uses a temporary one).</summary>
    public void UseDatabase(string path)
    {
        _db = new ClientDb(path);
        Client = null;
        Reload();
    }

    public ObservableCollection<ClientRecord> Clients { get; } = new();

    [ObservableProperty]
    private ClientRecord? _client;

    partial void OnClientChanged(ClientRecord? value)
    {
        if (value is null || AppSettings.Current.LastClientId == value.Id) return;
        AppSettings.Current.LastClientId = value.Id;
        AppSettings.Current.Save();
    }

    /// <summary>Raised when the stored data of the current client changed (mapping, parties, products, decisions, header).</summary>
    public event EventHandler? DataChanged;

    public void NotifyDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Reads the clients again and selects <paramref name="select"/> (else the current or the last used client).</summary>
    public void Reload(long? select = null)
    {
        _loaded = true;
        var id = select ?? Client?.Id ?? AppSettings.Current.LastClientId;
        var list = Db.Clients();
        Clients.Clear();
        foreach (var c in list) Clients.Add(c);
        Client = Clients.FirstOrDefault(c => c.Id == id) ?? Clients.FirstOrDefault();
    }
}

/// <summary>
/// A code with its name for the drop-down lists ("60206 — Разходи за …"). <see cref="NameEn"/> is the English name
/// ("" = the code is English already and says enough); without it the name is the same in both languages.
/// </summary>
public sealed class CodeName : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs TextArgs = new(nameof(Text));
    private static readonly PropertyChangedEventArgs DisplayArgs = new(nameof(Display));

    public CodeName(string code, string name, string? nameEn = null)
    {
        Code = code;
        Name = name;
        NameEn = nameEn;
        // Combo boxes and grid cells show the name in the new language at once (the lists live as long as the app).
        if (nameEn is not null)
            Loc.Instance.LanguageChanged += (_, _) =>
            {
                PropertyChanged?.Invoke(this, TextArgs);
                PropertyChanged?.Invoke(this, DisplayArgs);
            };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Code { get; }

    public string Name { get; }

    public string? NameEn { get; }

    /// <summary>The name in the current language.</summary>
    public string Text => NameEn is not null && Loc.Instance.Code == "en" ? NameEn : Name;

    public string Display => Text.Length == 0 || Text == Code ? Code : $"{Code} — {Text}";

    public override string ToString() => Display;
}

/// <summary>The lists offered in the editable grids and forms.</summary>
public static class Picklists
{
    private static IReadOnlyList<CodeName> From(IEnumerable<CodeItem> items, bool empty = true)
    {
        var list = items.Select(i => new CodeName(i.Code, i.Name)).ToList();
        if (empty) list.Insert(0, new CodeName("", ""));
        return list;
    }

    public static IReadOnlyList<CodeName> NraAccounts { get; } = From(ReferenceData.Current.Accounts);

    public static IReadOnlyList<CodeName> Countries { get; } = From(ReferenceData.Current.Countries);

    public static IReadOnlyList<CodeName> Units { get; } = From(ReferenceData.Current.UnitsOfMeasure);

    /// <summary>The units of products: the common ones first (piece, kilogram, litre, metre, hour …), then the rest of the NRA list.</summary>
    public static IReadOnlyList<CodeName> ProductUnits { get; } = CommonFirst(ReferenceData.Current.UnitsOfMeasure,
        "H87", "KGM", "GRM", "TNE", "LTR", "MLT", "MTQ", "MTR", "KMT", "MTK", "KWH", "MWH", "HUR", "DAY", "WEE", "MON", "ANN", "SET", "PR", "XPK", "XBX",
        "NAR", "ACT", "LS");

    private static IReadOnlyList<CodeName> CommonFirst(IReadOnlyCollection<CodeItem> items, params string[] common)
    {
        var first = common.Select(c => items.FirstOrDefault(i => i.Code == c)).OfType<CodeItem>().ToList();
        return From(first.Concat(items.Where(i => !first.Contains(i))));
    }

    public static IReadOnlyList<CodeName> Regions { get; } = From(ReferenceData.Current.Regions);

    /// <summary>The company's VAT status (S.TID.2).</summary>
    public static IReadOnlyList<CodeName> VatTaxTypes { get; } = new CodeName[]
    {
        new("", ""),
        new("100010", "регистрирано по ЗДДС", "VAT-registered"),
        new("100020", "друго данъчно задължено лице", "other taxable person"),
        new("100030", "данъчно незадължено лице", "non-taxable person"),
    };

    public static IReadOnlyList<CodeName> VatCodes { get; } =
        From(ReferenceData.Current.TaxCodes.Where(t => t.Code.StartsWith("100", StringComparison.Ordinal)));

    public static IReadOnlyList<CodeName> AccountTypes { get; } = new CodeName[]
    {
        new("", ""), new("Active", "активна", ""), new("Passive", "пасивна", ""), new("Bifunctional", "активно-пасивна", ""),
    };

    public static IReadOnlyList<CodeName> Analytics { get; } = new CodeName[]
    {
        new("", ""),
        new(Core.Storage.Analytics.Customers, "клиенти", ""),
        new(Core.Storage.Analytics.Suppliers, "доставчици", ""),
        new(Core.Storage.Analytics.Split, "отделни сметки", "separate accounts"),
        new(Core.Storage.Analytics.Merge, "обединени в сметката", "summed into the account"),
    };

    public static IReadOnlyList<CodeName> QuantityMeanings { get; } = new CodeName[]
    {
        new("", ""), new("currency", "сума във валута", "foreign-currency amount"), new("quantity", "количество", ""),
    };

    public static IReadOnlyList<CodeName> GoodsServices { get; } = new CodeName[]
    {
        new("", ""), new("01", "стока", "goods"), new("02", "услуга", "services"),
    };

    public static IReadOnlyList<CodeName> YesNo { get; } = new CodeName[] { new("N", "не", "no"), new("Y", "да", "yes") };

    public static IReadOnlyList<CodeName> PartOfGroup { get; } = new CodeName[]
    {
        new("", ""),
        new("1", "централа на местна група", "HQ of a local group"),
        new("2", "централа на мултинационална група", "HQ of a multinational group"),
        new("3", "част от местна група", "part of a local group"),
        new("4", "част от мултинационална група", "part of a multinational group"),
        new("5", "не е част от група", "not part of a group"),
    };

    public static IReadOnlyList<CodeName> AccountingBasis { get; } = new CodeName[]
    {
        new("A", "търговски предприятия", "commercial"), new("P", "бюджетни предприятия", "public sector"), new("BANK", "банки", "banks"),
        new("INSURANCE", "застрахователи", "insurers"),
    };

    public static IReadOnlyList<CodeName> Profiles { get; } = new CodeName[]
    {
        new(Core.Sources.SoftwareA.SourceWorkflow.Profile, "Счетоводен софтуер А", "Accounting software A"),
    };
}
