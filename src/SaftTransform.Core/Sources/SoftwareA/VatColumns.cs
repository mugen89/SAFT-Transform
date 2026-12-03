namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// What a VAT ledger column holds and which NRA tax code (SAF-T TaxCode) it becomes. The column numbers follow the
/// NRA ledger format (ППЗДДС; files PRODAGBI.TXT / POKUPKI.TXT), which the exported ledgers repeat in their
/// column-number row. The defaults below are the firm's reading of that format; every client can override them
/// (stored in the database). ⚠ To be confirmed by the accountants — see docs/parsers/software-a.md.
/// </summary>
public sealed record VatColumn(string Column, VatColumnRole Role, string? TaxCode, string? VatColumnRef, decimal? Rate, string DescriptionBg, string DescriptionEn);

public enum VatColumnRole
{
    /// <summary>Not used for tax lines (totals, informational).</summary>
    Total,
    /// <summary>A tax base; its tax is in <see cref="VatColumn.VatColumnRef"/> (if any).</summary>
    Base,
    /// <summary>A tax amount belonging to one or more base columns.</summary>
    Vat,
    /// <summary>A tax amount without a base column (personal needs, annual correction): the base is derived from the rate.</summary>
    VatOnly,
    /// <summary>Base and tax together (purchases without a tax credit).</summary>
    BaseWithVat,
}

public static class VatColumns
{
    public static IReadOnlyList<VatColumn> DefaultSales { get; } = new VatColumn[]
    {
        new("9", VatColumnRole.Total, null, null, null, "Общ размер на данъчните основи за облагане с ДДС", "Total tax base subject to VAT"),
        new("10", VatColumnRole.Total, null, null, null, "Всичко начислен ДДС", "Total VAT charged"),
        new("11", VatColumnRole.Base, "100211", "12", 0.20m, "ДО на облагаемите доставки със ставка 20%", "Taxable supplies at 20%"),
        new("12", VatColumnRole.Vat, null, null, 0.20m, "Начислен ДДС 20%", "VAT charged at 20%"),
        new("13", VatColumnRole.Base, "100212", "15", 0.20m, "ДО на ВОП", "Intra-Community acquisitions"),
        new("14", VatColumnRole.Base, "100226", "15", 0.20m, "ДО на получените доставки по чл. 82, ал. 2–6 ЗДДС", "Supplies received under art. 82(2)–(6)"),
        new("15", VatColumnRole.Vat, null, null, 0.20m, "Начислен ДДС за ВОП и по чл. 82, ал. 2–6", "VAT on intra-Community acquisitions and art. 82(2)–(6)"),
        new("16", VatColumnRole.VatOnly, "100223", null, 0.20m, "ДДС за доставки за лични нужди", "VAT on supplies for personal needs"),
        new("17", VatColumnRole.Base, "100213", "18", 0.09m, "ДО на облагаемите доставки със ставка 9%", "Taxable supplies at 9%"),
        new("18", VatColumnRole.Vat, null, null, 0.09m, "Начислен ДДС 9%", "VAT charged at 9%"),
        new("19", VatColumnRole.Base, "100214", null, 0m, "ДО на доставките със ставка 0% по глава трета", "Supplies at 0% under chapter 3"),
        new("20", VatColumnRole.Base, "100215", null, 0m, "ДО на ВОД", "Intra-Community supplies"),
        new("21", VatColumnRole.Base, "100216", null, 0m, "ДО на доставките по чл. 140, 146 и 173", "Supplies under art. 140, 146 and 173"),
        new("22", VatColumnRole.Base, "100217", null, null, "ДО на услугите по чл. 21, ал. 2 с място на изпълнение в друга държава членка", "Services under art. 21(2) supplied in another member state"),
        new("23", VatColumnRole.Base, "100218", null, null, "ДО на доставките по чл. 69, ал. 2 (място на изпълнение извън страната)", "Supplies under art. 69(2) (place of supply outside Bulgaria)"),
        new("24", VatColumnRole.Base, "100219", null, null, "ДО на освободените доставки и освободените ВОП", "Exempt supplies and exempt acquisitions"),
        new("25", VatColumnRole.Base, "100225", null, 0m, "ДО на доставките като посредник в тристранни операции", "Supplies as an intermediary in triangular transactions"),
    };

    public static IReadOnlyList<VatColumn> DefaultPurchases { get; } = new VatColumn[]
    {
        new("9", VatColumnRole.BaseWithVat, "100330", null, null, "ДО и данък на получените доставки без право на данъчен кредит", "Base and VAT of purchases without a tax credit"),
        new("10", VatColumnRole.Base, "100331", "11", null, "ДО на получените доставки с право на пълен данъчен кредит", "Base of purchases with a full tax credit"),
        new("11", VatColumnRole.Vat, null, null, null, "ДДС с право на пълен данъчен кредит", "VAT with a full tax credit"),
        new("12", VatColumnRole.Base, "100332", "13", null, "ДО на получените доставки с право на частичен данъчен кредит", "Base of purchases with a partial tax credit"),
        new("13", VatColumnRole.Vat, null, null, null, "ДДС с право на частичен данъчен кредит", "VAT with a partial tax credit"),
        new("14", VatColumnRole.VatOnly, "100242", null, null, "Годишна корекция по чл. 73, ал. 8", "Annual adjustment under art. 73(8)"),
        new("15", VatColumnRole.Base, "100344", null, null, "ДО при придобиване от посредник в тристранна операция", "Acquisition from an intermediary in a triangular transaction"),
    };

    public static IReadOnlyList<VatColumn> Defaults(bool sales) => sales ? DefaultSales : DefaultPurchases;

    /// <summary>The ledger document types by printed name (folded with <see cref="SourceText.Key"/>), as the NRA codes them.</summary>
    private static readonly (string Prefix, string Code)[] DocTypes =
    {
        ("кредитноизвестиекасоваотчетност", "13"),
        ("дебитноизвестиекасоваотчетност", "12"),
        ("фактуракасоваотчетност", "11"),
        ("кредитноизвестиепочл126б", "23"),
        ("протоколпочл126б", "29"),
        ("кредитноизвестие", "03"),
        ("дебитноизвестие", "02"),
        ("фактура", "01"),
        ("митническадекларация", "07"),
        ("протоколзаизискуемияданъкпочл151в,ал3", "91"),
        ("протоколзаданъчниякредит", "92"),
        ("протокол", "09"),
        ("отчетзаизвършенитепродажбиприспециален", "82"),
        ("отчетзаизвършенитепродажби", "81"),
        ("отчетзапродажбите", "81"),
        ("регистърнастоки", "04"),
    };

    /// <summary>NRA document type for a name such as "Протокол или друг документ за ДДС разчет"; null when unknown.</summary>
    public static string? DocType(string? name)
    {
        var key = SourceText.Key(name);
        if (key.Length == 0) return null;
        foreach (var (prefix, code) in DocTypes)
            if (key.StartsWith(prefix, StringComparison.Ordinal)) return code;
        return null;
    }

    /// <summary>Journal "Код.док." values that this profile knows (the numbers come from the program, not from the NRA).</summary>
    public static string? DocTypeFromJournalCode(int? code) => code switch
    {
        1 => "01",
        2 => "02",
        3 => "03",
        9 => "09",
        _ => null,
    };
}
