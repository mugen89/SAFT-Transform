using System.IO.Compression;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SaftTransform.Core.Reference;

/// <summary>One entry of an NRA nomenclature.</summary>
public sealed class CodeItem
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? NameEn { get; set; }
    /// <summary>Grouping (tax type of a tax code, payment method of a mechanism, account group ...).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Group { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? GroupName { get; set; }
    /// <summary>Rate as a fraction (0.2 = 20%) when the nomenclature gives one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public decimal? Rate { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; set; }
    /// <summary>Numeric extra value (IBAN length, currency decimals, CN detail level ...).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Number { get; set; }

    public override string ToString() => $"{Code} — {Name}";
}

/// <summary>One field of the official Structure Definition (Appendix 2).</summary>
public sealed class FieldInfo
{
    public string Id { get; set; } = "";
    public string Sheet { get; set; } = "";
    public string? Section { get; set; }
    public string Element { get; set; } = "";
    public string? DescriptionBg { get; set; }
    public string? Type { get; set; }
    public string? Mode { get; set; }
    public string? SyntaxRules { get; set; }
    public string? SemanticRules { get; set; }
    public string? DefaultValue { get; set; }
    public string? Notes { get; set; }
    public bool Monthly { get; set; }
    public bool OnDemand { get; set; }
    public bool Annual { get; set; }
}

/// <summary>
/// NRA nomenclatures and field definitions extracted from SAF-T_BG_Structure_Definition_V_x.xlsx.
/// The embedded copy can be replaced by a file regenerated from a newer NRA workbook
/// (CLI: saft extract-reference), placed in %APPDATA%\SaftTransform\reference.json.
/// </summary>
public sealed class ReferenceData
{
    public string Source { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTime ExtractedAtUtc { get; set; }

    public List<CodeItem> Accounts { get; set; } = new();
    public List<CodeItem> TaxCodes { get; set; } = new();
    public List<CodeItem> TaxTypes { get; set; } = new();
    public List<CodeItem> IbanFormats { get; set; } = new();
    public List<CodeItem> Countries { get; set; } = new();
    public List<CodeItem> Regions { get; set; } = new();
    public List<CodeItem> Currencies { get; set; } = new();
    public List<CodeItem> InvoiceTypes { get; set; } = new();
    public List<CodeItem> PaymentMethods { get; set; } = new();
    public List<CodeItem> PaymentMechanisms { get; set; } = new();
    public List<CodeItem> UnitsOfMeasure { get; set; } = new();
    public List<CodeItem> CnCodes { get; set; } = new();

    /// <summary>
    /// The CN chapters: code "01"…"97", the chapter's name, and its section in <see cref="CodeItem.Group"/> (Roman numeral)
    /// and <see cref="CodeItem.GroupName"/>. Not one of <see cref="Lists"/>, which become drop-downs in the templates.
    /// Empty in a file extracted before 1.1.0-beta.8.
    /// </summary>
    public List<CodeItem> CnChapters { get; set; } = new();

    public List<CodeItem> StockMovementTypes { get; set; } = new();
    public List<CodeItem> AssetMovementTypes { get; set; } = new();
    public List<CodeItem> VatTaxTypes { get; set; } = new();
    public List<CodeItem> InventoryTypes { get; set; } = new();
    public List<FieldInfo> Fields { get; set; } = new();

    // ------------------------------------------------------------------ lookups

    private Dictionary<string, Dictionary<string, CodeItem>>? _index;
    private Dictionary<string, FieldInfo>? _fields;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>All nomenclatures by name (the names are used by the Excel catalog for dropdowns).</summary>
    public IReadOnlyDictionary<string, List<CodeItem>> Lists => new Dictionary<string, List<CodeItem>>
    {
        [ListNames.Accounts] = Accounts,
        [ListNames.TaxCodes] = TaxCodes,
        [ListNames.TaxTypes] = TaxTypes,
        [ListNames.Countries] = Countries,
        [ListNames.Regions] = Regions,
        [ListNames.Currencies] = Currencies,
        [ListNames.InvoiceTypes] = InvoiceTypes,
        [ListNames.PaymentMethods] = PaymentMethods,
        [ListNames.PaymentMechanisms] = PaymentMechanisms,
        [ListNames.UnitsOfMeasure] = UnitsOfMeasure,
        [ListNames.CnCodes] = CnCodes,
        [ListNames.StockMovementTypes] = StockMovementTypes,
        [ListNames.AssetMovementTypes] = AssetMovementTypes,
        [ListNames.VatTaxTypes] = VatTaxTypes,
        [ListNames.InventoryTypes] = InventoryTypes,
        [ListNames.IbanFormats] = IbanFormats,
    };

    public CodeItem? Find(string list, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        _index ??= Lists.ToDictionary(kv => kv.Key,
            kv => kv.Value.GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase)
                          .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        return _index.TryGetValue(list, out var d) && d.TryGetValue(code.Trim(), out var item) ? item : null;
    }

    public bool Contains(string list, string? code) => Find(list, code) is not null;

    public FieldInfo? Field(string id)
    {
        _fields ??= Fields.GroupBy(f => f.Id, StringComparer.OrdinalIgnoreCase)
                          .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return _fields.TryGetValue(id, out var f) ? f : null;
    }

    /// <summary>Tax code entry (TAX-IMP) for a TaxType/TaxCode pair.</summary>
    public CodeItem? FindTaxCode(string? taxType, string? taxCode)
    {
        var item = Find(ListNames.TaxCodes, taxCode);
        if (item is null) return null;
        return string.IsNullOrEmpty(taxType) || string.Equals(item.Group, taxType?.Trim(), StringComparison.Ordinal) ? item : null;
    }

    // ------------------------------------------------------------------ persistence

    public void Save(string path)
    {
        using var fs = File.Create(path);
        if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
        {
            using var gz = new GZipStream(fs, CompressionLevel.SmallestSize);
            JsonSerializer.Serialize(gz, this, JsonOptions);
        }
        else JsonSerializer.Serialize(fs, this, JsonOptions);
    }

    public static ReferenceData LoadFile(string path)
    {
        using var fs = File.OpenRead(path);
        Stream s = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using (s) return JsonSerializer.Deserialize<ReferenceData>(s, JsonOptions) ?? throw new InvalidDataException("Empty reference file.");
    }

    public static ReferenceData LoadEmbedded()
    {
        using var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("SaftTransform.Core.Resources.reference.json.gz")
            ?? throw new InvalidOperationException("Embedded reference data not found.");
        using var gz = new GZipStream(res, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<ReferenceData>(gz, JsonOptions) ?? throw new InvalidDataException("Empty reference data.");
    }

    /// <summary>User override folder: %APPDATA%\SaftTransform.</summary>
    public static string UserFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SaftTransform");

    public static string UserOverridePath => Path.Combine(UserFolder, "reference.json.gz");

    private static readonly Lazy<ReferenceData> Default = new(() =>
    {
        try { if (File.Exists(UserOverridePath)) return LoadFile(UserOverridePath); }
        catch { /* fall back to the embedded copy */ }
        return LoadEmbedded();
    });

    /// <summary>Reference data in use: the user override if present, otherwise the embedded official copy.</summary>
    public static ReferenceData Current => Default.Value;
}

/// <summary>Names of nomenclature lists (also used as Excel named ranges).</summary>
public static class ListNames
{
    public const string Accounts = "Accounts";
    public const string TaxCodes = "TaxCodes";
    public const string TaxTypes = "TaxTypes";
    public const string Countries = "Countries";
    public const string Regions = "Regions";
    public const string Currencies = "Currencies";
    public const string InvoiceTypes = "InvoiceTypes";
    public const string PaymentMethods = "PaymentMethods";
    public const string PaymentMechanisms = "PaymentMechanisms";
    public const string UnitsOfMeasure = "UnitsOfMeasure";
    public const string CnCodes = "CnCodes";
    public const string StockMovementTypes = "StockMovementTypes";
    public const string AssetMovementTypes = "AssetMovementTypes";
    public const string VatTaxTypes = "VatTaxTypes";
    public const string InventoryTypes = "InventoryTypes";
    public const string IbanFormats = "IbanFormats";

    // Small fixed lists that come from the XSD enumerations (not from Appendix 2 sheets).
    public const string YesNo = "YesNo";
    public const string DebitCredit = "DebitCredit";
    public const string AccountTypes = "AccountTypes";
    public const string AddressTypes = "AddressTypes";
    public const string GoodsServices = "GoodsServices";
    public const string PartOfGroup = "PartOfGroup";
    public const string TaxAccountingBasis = "TaxAccountingBasis";
    public const string Months = "Months";
}
