using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;

namespace SaftTransform.Core.Excel;

public enum ColType { Text, Code, Date, Time, Money, Quantity, Decimal, Integer, Rate, Percent }

/// <summary>How a column must be filled in the Excel template.</summary>
public enum Need
{
    /// <summary>Must be filled (NRA mandatory and not derivable).</summary>
    Required,
    /// <summary>May be left empty.</summary>
    Optional,
    /// <summary>Required in some cases (see the hint).</summary>
    Conditional,
    /// <summary>May be left empty: the application fills it in (see the hint).</summary>
    Auto,
}

public enum SheetKind { Table, Form }

public sealed record ColumnDef(
    string Key, string Bg, string En, ColType Type, Need Need,
    int MaxLength = 0, string? List = null, string? NraId = null, string? Xsd = null,
    string? HintBg = null, string? HintEn = null, string? Default = null, string? Section = null)
{
    public double Width => Type switch
    {
        ColType.Date => 12,
        ColType.Time => 10,
        ColType.Money or ColType.Quantity => 14,
        ColType.Decimal or ColType.Rate or ColType.Percent or ColType.Integer => 11,
        _ when List is not null => 26,
        _ => MaxLength switch { <= 9 => 11, <= 18 => 15, <= 35 => 20, <= 70 => 28, _ => 36 },
    };
}

public sealed class SheetDef
{
    public required string Key { get; init; }
    /// <summary>Excel tab name (Bulgarian, max 31 characters).</summary>
    public required string Name { get; init; }
    public required string TitleBg { get; init; }
    public required string TitleEn { get; init; }
    public required string DescBg { get; init; }
    public required string DescEn { get; init; }
    public required ReportType[] Reports { get; init; }
    public SheetKind Kind { get; init; } = SheetKind.Table;
    /// <summary>The sheet may be left empty.</summary>
    public bool Optional { get; init; }
    public required IReadOnlyList<ColumnDef> Columns { get; init; }

    public ColumnDef? Column(string key) => Columns.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Fixed lists from XSD enumerations and NRA rules (not part of the Appendix 2 nomenclature sheets).</summary>
public static class FixedLists
{
    public static readonly IReadOnlyDictionary<string, CodeItem[]> All = new Dictionary<string, CodeItem[]>
    {
        [ListNames.YesNo] = new[] { I("Y", "Да", "Yes"), I("N", "Не", "No") },
        [ListNames.DebitCredit] = new[] { I("D", "Дебит", "Debit"), I("C", "Кредит", "Credit") },
        [ListNames.AccountTypes] = new[] { I("Active", "Активна", "Active"), I("Passive", "Пасивна", "Passive"), I("Bifunctional", "Активно-пасивна", "Bifunctional") },
        [ListNames.AddressTypes] = new[]
        {
            I("StreetAddress", "Адрес (улица)", "Street address"), I("PostalAddress", "Пощенски адрес", "Postal address"),
            I("BillingAddress", "Адрес за фактуриране", "Billing address"), I("ShipToAddress", "Адрес за доставка", "Ship-to address"),
            I("ShipFromAddress", "Адрес на изпращане", "Ship-from address"),
        },
        [ListNames.GoodsServices] = new[] { I("01", "Стоки", "Goods"), I("02", "Услуги", "Services") },
        [ListNames.PartOfGroup] = new[]
        {
            I("1", "Централа на местна група", "Head of a local group"), I("2", "Централа на мултинационална група", "Head of a multinational group"),
            I("3", "Част от местна група", "Part of a local group"), I("4", "Част от мултинационална група", "Part of a multinational group"),
            I("5", "Не е част от група", "Not part of a group"),
        },
        [ListNames.TaxAccountingBasis] = new[]
        {
            I("A", "Търговско предприятие", "Commercial entity"), I("P", "Бюджетно предприятие", "Public entity"),
            I("BANK", "Кредитна / небанкова финансова институция", "Bank / financial institution"), I("INSURANCE", "Застрахователна компания", "Insurance company"),
        },
        [ReportTypesList] = new[] { I("M", "Месечен", "Monthly"), I("D", "При поискване (запаси)", "On demand (stock)"), I("A", "Годишен (активи)", "Annual (assets)") },
        [ValuationKindsList] = new[] { I("D", "Амортизируем актив (САП/ДАП)", "Depreciable asset"), I("N", "Неамортизируем актив", "Non-depreciable asset") },
        [TaxCategoriesList] = Enumerable.Range(0, 8).Select(i => I(i.ToString(), i == 0 ? "Само в САП / няма данъчна категория" : $"Категория {Roman(i)} (чл. 55 ЗКПО)", i == 0 ? "Accounting plan only" : $"Tax category {Roman(i)}")).ToArray(),
        [ListNames.Months] = Enumerable.Range(1, 12).Select(i => I(i.ToString(), $"{i:00}", $"{i:00}")).ToArray(),
    };

    public const string ReportTypesList = "ReportTypes";
    public const string ValuationKindsList = "ValuationKinds";
    public const string TaxCategoriesList = "TaxCategories";

    private static CodeItem I(string code, string bg, string en) => new() { Code = code, Name = bg, NameEn = en };

    private static string Roman(int i) => i switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", _ => "" };
}

/// <summary>
/// Definition of the Excel templates: every sheet and column, with bilingual labels, NRA field IDs
/// (Appendix 2), XSD references (for the English documentation), dropdown lists and fill rules.
/// The same definitions drive the template writer, the importer, the exporter and the field dictionary.
/// </summary>
public static class Catalog
{
    private static readonly ReportType[] M = { ReportType.Monthly };
    private static readonly ReportType[] D = { ReportType.OnDemand };
    private static readonly ReportType[] A = { ReportType.Annual };
    private static readonly ReportType[] All = { ReportType.Monthly, ReportType.OnDemand, ReportType.Annual };
    private static readonly ReportType[] MD = { ReportType.Monthly, ReportType.OnDemand };

    // ------------------------------------------------------------------ column helpers

    private static ColumnDef C(string key, string bg, string en, ColType t, Need n, int max = 0, string? list = null,
        string? id = null, string? xsd = null, string? hBg = null, string? hEn = null, string? def = null, string? sec = null) =>
        new(key, bg, en, t, n, max, list, id, xsd, hBg, hEn, def, sec);

    private static IEnumerable<ColumnDef> AddressCols(string prefix, string xsdParent, bool required, string secBg)
    {
        var need = required ? Need.Required : Need.Conditional;
        var cond = required ? null : "Задължително, ако се попълва адрес.";
        var condEn = required ? null : "Required when an address is given.";
        yield return C(prefix + "StreetName", "Улица", "Street name", ColType.Text, Need.Optional, 70, id: "S.AD.1", xsd: xsdParent + "/StreetName", sec: secBg);
        yield return C(prefix + "Number", "Номер", "Number", ColType.Text, Need.Optional, 18, id: "S.AD.2", xsd: xsdParent + "/Number", sec: secBg);
        yield return C(prefix + "AdditionalAddressDetail", "Допълнителен адрес", "Additional address detail", ColType.Text, Need.Optional, 70, id: "S.AD.3", xsd: xsdParent + "/AdditionalAddressDetail", sec: secBg);
        yield return C(prefix + "Building", "Сграда / блок", "Building", ColType.Text, Need.Optional, 35, id: "S.AD.4", xsd: xsdParent + "/Building", sec: secBg);
        yield return C(prefix + "City", "Населено място", "City", ColType.Text, need, 35, id: "S.AD.5", xsd: xsdParent + "/City", hBg: cond, hEn: condEn, sec: secBg);
        yield return C(prefix + "PostalCode", "Пощенски код", "Postal code", ColType.Text, Need.Optional, 18, id: "S.AD.6", xsd: xsdParent + "/PostalCode", sec: secBg);
        yield return C(prefix + "Region", "Област", "Region", ColType.Code, Need.Optional, 35, ListNames.Regions, "S.AD.7", xsdParent + "/Region", "Код по ISO 3166-2:BG, напр. BG-22 (София-град).", "ISO 3166-2:BG code, e.g. BG-22 (Sofia city).", sec: secBg);
        yield return C(prefix + "Country", "Държава", "Country", ColType.Code, need, 2, ListNames.Countries, "S.AD.8", xsdParent + "/Country", "Двубуквен код по ISO 3166-1, напр. BG.", "Two-letter ISO 3166-1 code, e.g. BG.", def: required ? "BG" : null, sec: secBg);
        yield return C(prefix + "AddressType", "Вид адрес", "Address type", ColType.Code, Need.Optional, 18, ListNames.AddressTypes, "S.AD.9", xsdParent + "/AddressType", sec: secBg);
    }

    private static IEnumerable<ColumnDef> ContactCols(string sec) => new[]
    {
        C("ContactFirstName", "Лице за контакт — име", "Contact first name", ColType.Text, Need.Optional, 35, id: "S.PN.2", xsd: "PersonNameStructure/FirstName", hBg: "Ако се попълни име, попълнете и фамилия.", hEn: "If a first name is given, give the last name too.", sec: sec),
        C("ContactLastName", "Лице за контакт — фамилия", "Contact last name", ColType.Text, Need.Optional, 70, id: "S.PN.5", xsd: "PersonNameStructure/LastName", sec: sec),
        C("Telephone", "Телефон", "Telephone", ColType.Text, Need.Optional, 18, id: "S.CI.2", xsd: "ContactInformationStructure/Telephone", sec: sec),
        C("Email", "Имейл", "E-mail", ColType.Text, Need.Optional, 70, id: "S.CI.4", xsd: "ContactInformationStructure/Email", sec: sec),
    };

    private static IEnumerable<ColumnDef> CompanyCols(string sec) => new[]
    {
        C("RegistrationNumber", "Регистрационен номер (ЕИК/ЕГН/ДДС №)", "Registration number", ColType.Text, Need.Required, 35, id: "S.C.1", xsd: "CompanyStructure/RegistrationNumber",
            hBg: "Номер от държавен регистър: ЕИК за българско лице, ДДС/данъчен номер за чуждестранно.", hEn: "Number from a government register: EIK for Bulgarian parties, VAT/tax number for foreign ones.", sec: sec),
        C("Name", "Наименование (кирилица)", "Name (Cyrillic)", ColType.Text, Need.Conditional, 70, id: "S.C.2", xsd: "CompanyStructure/Name",
            hBg: "Попълва се „Наименование“ или „Наименование (латиница)“.", hEn: "Fill either the Cyrillic or the Latin name.", sec: sec),
        C("NameLatin", "Наименование (латиница)", "Name (Latin)", ColType.Text, Need.Conditional, 70, id: "S.C.2.1", xsd: "CompanyStructure/NameLatin", sec: sec),
    };

    private static IEnumerable<ColumnDef> PartyExtraCols(string sec) => new[]
    {
        C("VatNumber", "ДДС номер", "VAT number", ColType.Text, Need.Optional, 35, id: "S.TID.1", xsd: "TaxIDStructure/TaxRegistrationNumber",
            hBg: "Идентификационен номер по ДДС с префикс на държавата, напр. BG123456789.", hEn: "VAT number with country prefix, e.g. BG123456789.", sec: sec),
        C("VatTaxType", "Данъчен режим по ДДС", "VAT tax regime", ColType.Code, Need.Optional, 9, ListNames.VatTaxTypes, "S.TID.2", "TaxIDStructure/TaxType", sec: sec),
        C("IBANNumber", "IBAN", "IBAN", ColType.Text, Need.Optional, 35, id: "S.BA.1", xsd: "BankAccountStructure/IBANNumber", sec: sec),
        C("RelatedParty", "Свързано лице", "Related party", ColType.Code, Need.Auto, 1, ListNames.YesNo, "S.C.7", "CompanyStructure/RelatedParty",
            "Y — свързано лице, N — не. Празно = N.", "Y = related party, N = not. Empty = N.", "N", sec),
        C("RelatedPartyStartDate", "Свързано лице от", "Related party from", ColType.Date, Need.Optional, id: "S.C.8", xsd: "CompanyStructure/RelatedPartyStartDate", sec: sec),
        C("RelatedPartyEndDate", "Свързано лице до", "Related party until", ColType.Date, Need.Optional, id: "S.C.9", xsd: "CompanyStructure/RelatedPartyEndDate", sec: sec),
    };

    private static IEnumerable<ColumnDef> BalanceCols(string idPrefix, string xsdParent, int first, string sec) => new[]
    {
        C("OpeningDebitBalance", "Начално салдо — дебит", "Opening debit balance", ColType.Money, Need.Conditional, id: $"{idPrefix}.{first}", xsd: xsdParent + "/OpeningDebitBalance",
            hBg: "Салдото е едностранно: попълнете дебит ИЛИ кредит. Ако са попълнени и двете, се подава разликата.", hEn: "The balance is one-sided: fill debit OR credit. If both are filled, the net is reported.", sec: sec),
        C("OpeningCreditBalance", "Начално салдо — кредит", "Opening credit balance", ColType.Money, Need.Conditional, id: $"{idPrefix}.{first + 1}", xsd: xsdParent + "/OpeningCreditBalance", sec: sec),
        C("ClosingDebitBalance", "Крайно салдо — дебит", "Closing debit balance", ColType.Money, Need.Conditional, id: $"{idPrefix}.{first + 2}", xsd: xsdParent + "/ClosingDebitBalance", sec: sec),
        C("ClosingCreditBalance", "Крайно салдо — кредит", "Closing credit balance", ColType.Money, Need.Conditional, id: $"{idPrefix}.{first + 3}", xsd: xsdParent + "/ClosingCreditBalance", sec: sec),
    };

    private static IEnumerable<ColumnDef> AmountCols(string amountKey, string bg, string en, string id, string xsd, Need need, string sec) => new[]
    {
        C(amountKey, bg + " (EUR)", en + " (EUR)", ColType.Money, need, id: id, xsd: xsd + "/Amount",
            hBg: "Сума в основната валута (EUR). Сторно — с отрицателен знак.", hEn: "Amount in the default currency (EUR). Reversals are negative.", sec: sec),
        C("CurrencyCode", "Валута", "Currency", ColType.Code, Need.Auto, 3, ListNames.Currencies, "S.AM.2", "AmountStructure/CurrencyCode",
            "Код по ISO 4217. Празно = EUR.", "ISO 4217 code. Empty = EUR.", "EUR", sec),
        C("CurrencyAmount", "Сума във валута", "Currency amount", ColType.Money, Need.Auto, id: "S.AM.3", xsd: "AmountStructure/CurrencyAmount",
            hBg: "Празно = сумата в EUR (когато валутата е EUR).", hEn: "Empty = the EUR amount (when the currency is EUR).", sec: sec),
        C("ExchangeRate", "Курс", "Exchange rate", ColType.Rate, Need.Optional, id: "S.AM.4", xsd: "AmountStructure/ExchangeRate",
            hBg: "Курс от валутата към EUR (до 4 знака). Сума във валута × курс = сума в EUR.", hEn: "Rate from the currency to EUR (max 4 decimals). Currency amount × rate = EUR amount.", sec: sec),
    };

    private static IEnumerable<ColumnDef> TaxCols(Need need, string sec, bool withExemption)
    {
        var autoBg = need == Need.Auto ? "Празно = 000 / 000000 (неприложимо). " : "";
        var autoEn = need == Need.Auto ? "Empty = 000 / 000000 (not applicable). " : "";
        yield return C("TaxType", "Вид данък", "Tax type", ColType.Code, need, 9, ListNames.TaxTypes, "S.TI.1", "TaxInformationStructure/TaxType",
            autoBg + "Номенклатура TAX-IMP, напр. 100 за ДДС; 000 когато няма приложим код.", autoEn + "TAX-IMP nomenclature, e.g. 100 for VAT; 000 when no code applies.", sec: sec);
        yield return C("TaxCode", "Код на данъка", "Tax code", ColType.Code, need, 9, ListNames.TaxCodes, "S.TI.2", "TaxInformationStructure/TaxCode",
            autoBg + "Номенклатура TAX-IMP, напр. 100211 продажба 20%, 100331 покупка с пълен ДК; 000000 когато няма приложим код.",
            autoEn + "TAX-IMP nomenclature, e.g. 100211 sale at 20%, 100331 purchase with full credit; 000000 when no code applies.", sec: sec);
        yield return C("TaxPercentage", "Ставка %", "Tax rate %", ColType.Percent, Need.Optional, id: "S.TI.3", xsd: "TaxInformationStructure/TaxPercentage",
            hBg: "В проценти, напр. 20 или 9.", hEn: "As a percentage, e.g. 20 or 9.", sec: sec);
        yield return C("TaxBase", "Данъчна основа", "Tax base", ColType.Decimal, Need.Optional, id: "S.TI.4", xsd: "TaxInformationStructure/TaxBase", sec: sec);
        yield return C("TaxAmount", "Сума на данъка (EUR)", "Tax amount (EUR)", ColType.Money, need == Need.Required ? Need.Required : Need.Auto, id: "S.TI.6", xsd: "TaxInformationStructure/TaxAmount",
            hBg: "Празно = 0.00.", hEn: "Empty = 0.00.", sec: sec);
        if (withExemption)
        {
            yield return C("TaxExemptionReason", "Основание за освобождаване", "Tax exemption reason", ColType.Text, Need.Optional, 70, id: "S.TI.7", xsd: "TaxInformationStructure/TaxExemptionReason", sec: sec);
            yield return C("TaxDeclarationPeriod", "Данъчен период на деклариране", "Tax declaration period", ColType.Text, Need.Optional, 35, id: "S.TI.8", xsd: "TaxInformationStructure/TaxDeclarationPeriod", sec: sec);
        }
    }

    private static IEnumerable<ColumnDef> AnalysisCols(string sec) => new[]
    {
        C("AnalysisType", "Аналитичен признак — вид", "Analysis type", ColType.Text, Need.Optional, 35, id: "S.AN.1", xsd: "AnalysisStructure/AnalysisType",
            hBg: "Напр. CC (разходен център). Трябва да съществува в лист „Аналитични признаци“.", hEn: "E.g. CC (cost centre). Must exist in the Analysis types sheet.", sec: sec),
        C("AnalysisID", "Аналитичен признак — код", "Analysis ID", ColType.Text, Need.Optional, 256, id: "S.AN.2", xsd: "AnalysisStructure/AnalysisID", sec: sec),
    };

    private static ColumnDef PartyIdCol(string key, string bg, string en, Need need, string id, string xsd, string sec, string? extraBg = null, string? extraEn = null) =>
        C(key, bg, en, ColType.Text, need, 35, id: id, xsd: xsd,
            hBg: "Формат: 10+ЕИК (без BG), 11+код ЕС държава+ДДС №, 12+държава+номер, 13+ЕГН, 14+държава+вътр. код, 15+вътр. код, 16+служебен № (307…); 0 = неприложимо. " + extraBg,
            hEn: "Format: 10+EIK (no BG), 11+EU country+VAT no., 12+country+number, 13+EGN, 14+country+internal code, 15+internal code, 16+NRA no. (307…); 0 = not applicable. " + extraEn,
            sec: sec);

    // ------------------------------------------------------------------ sheets

    public static readonly IReadOnlyList<SheetDef> Sheets = Build();

    public static IEnumerable<SheetDef> For(ReportType type) => Sheets.Where(s => s.Reports.Contains(type));

    public static SheetDef Get(string key) => Sheets.First(s => s.Key == key);

    public static SheetDef? ByName(string name) =>
        Sheets.FirstOrDefault(s => s.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) || s.Key.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    private static List<SheetDef> Build()
    {
        var list = new List<SheetDef>();
        const string sFile = "Файл / File", sCo = "Фирма / Company", sAddr = "Адрес / Address", sCont = "Контакт / Contact";

        // ---------------- Header (form)
        list.Add(new SheetDef
        {
            Key = "Header", Name = "Фирма", Kind = SheetKind.Form, Reports = All,
            TitleBg = "Заглавна част и данни за фирмата", TitleEn = "Header and company details",
            DescBg = "Данни за отчетния период и за предприятието, което подава файла (секция Header).",
            DescEn = "Reporting period and the company submitting the file (Header section).",
            Columns = new List<ColumnDef>
            {
                C("HeaderComment", "Вид на файла", "File type", ColType.Code, Need.Auto, 1, FixedLists.ReportTypesList, "S.H.11", "Header/HeaderComment",
                    "M — месечен, D — при поискване, A — годишен. Попълнено от шаблона.", "M monthly, D on demand, A annual. Set by the template.", sec: sFile),
                C("SelectionStartDate", "Начална дата на периода", "Period start date", ColType.Date, Need.Required, id: "S.SC.3", xsd: "SelectionCriteriaStructure/SelectionStartDate",
                    hBg: "Месечен: първо число на месеца. Годишен: 01.01. При поискване: посочената от НАП начална дата.", hEn: "Monthly: first day of the month. Annual: 1 January. On demand: the start date requested by NRA.", sec: sFile),
                C("SelectionEndDate", "Крайна дата на периода", "Period end date", ColType.Date, Need.Required, id: "S.SC.4", xsd: "SelectionCriteriaStructure/SelectionEndDate", sec: sFile),
                C("AuditFileDateCreated", "Дата на създаване", "Date created", ColType.Date, Need.Auto, id: "S.H.4", xsd: "HeaderStructure/AuditFileDateCreated", hBg: "Празно = днешна дата.", hEn: "Empty = today.", sec: sFile),
                C("AuditFileVersion", "Версия на SAF-T", "SAF-T version", ColType.Code, Need.Auto, 9, id: "S.H.1", xsd: "HeaderStructure/AuditFileVersion", hBg: "Празно = 1.0.3.", hEn: "Empty = 1.0.3.", def: "1.0.3", sec: sFile),
                C("SoftwareCompanyName", "Софтуер — производител", "Software company", ColType.Text, Need.Auto, 70, id: "S.H.5", xsd: "HeaderStructure/SoftwareCompanyName",
                    hBg: "Производител(и) на софтуера, от който са данните. При няколко системи — изброяват се всички. Празно = от настройките.", hEn: "Producer(s) of the source software; list all when several systems are used. Empty = from settings.", sec: sFile),
                C("SoftwareID", "Софтуер — наименование", "Software name", ColType.Text, Need.Auto, 256, id: "S.H.6", xsd: "HeaderStructure/SoftwareID", hBg: "Празно = от настройките.", hEn: "Empty = from settings.", sec: sFile),
                C("SoftwareVersion", "Софтуер — версия", "Software version", ColType.Text, Need.Auto, 18, id: "S.H.7", xsd: "HeaderStructure/SoftwareVersion", hBg: "Празно = от настройките.", hEn: "Empty = from settings.", sec: sFile),
                C("DefaultCurrencyCode", "Основна валута", "Default currency", ColType.Code, Need.Auto, 3, id: "S.H.9", xsd: "HeaderStructure/DefaultCurrencyCode", hBg: "Винаги EUR.", hEn: "Always EUR.", def: "EUR", sec: sFile),
                C("TaxAccountingBasis", "Вид на данните", "Tax accounting basis", ColType.Code, Need.Auto, 18, ListNames.TaxAccountingBasis, "H.2", "Header/TaxAccountingBasis",
                    "A — търговски предприятия, P — бюджетни, BANK — кредитни/финансови институции, INSURANCE — застрахователи. Празно = A.", "A commercial, P public, BANK credit/financial institutions, INSURANCE insurers. Empty = A.", "A", sFile),
                C("TaxEntity", "Подразделение / клон", "Tax entity", ColType.Text, Need.Optional, 70, id: "H.3", xsd: "Header/TaxEntity", sec: sFile),
                C("AuditFileRegion", "Регион (област)", "Region", ColType.Code, Need.Optional, 9, ListNames.Regions, "S.H.3", "HeaderStructure/AuditFileRegion", sec: sFile),
                C("SegmentIndex", "Номер на сегмент", "Segment index", ColType.Integer, Need.Optional, id: "S.H.12", xsd: "HeaderStructure/SegmentIndex", hBg: "Само ако файлът се подава на части.", hEn: "Only when the file is split into segments.", sec: sFile),
                C("TotalSegmentsInSequence", "Общ брой сегменти", "Total segments", ColType.Integer, Need.Optional, id: "S.H.13", xsd: "HeaderStructure/TotalSegmentsInsequence", sec: sFile),

                C("RegistrationNumber", "ЕИК", "EIK (UIC)", ColType.Text, Need.Required, 35, id: "S.CMH.1", xsd: "CompanyHeaderStructure/RegistrationNumber",
                    hBg: "ЕИК на предприятието, без префикс BG. Използва се и в името на файла.", hEn: "Company EIK without the BG prefix. Also used in the file name.", sec: sCo),
                C("Name", "Наименование", "Company name", ColType.Text, Need.Required, 70, id: "S.CMH.2", xsd: "CompanyHeaderStructure/Name", sec: sCo),
                C("VatNumber", "ДДС номер", "VAT number", ColType.Text, Need.Optional, 35, id: "S.TID.1", xsd: "TaxIDStructure/TaxRegistrationNumber", hBg: "Напр. BG123456789.", hEn: "E.g. BG123456789.", sec: sCo),
                C("VatTaxType", "Данъчен режим по ДДС", "VAT tax regime", ColType.Code, Need.Optional, 9, ListNames.VatTaxTypes, "S.TID.2", "TaxIDStructure/TaxType", sec: sCo),
                C("TaxAuthority", "Данъчна администрация", "Tax authority", ColType.Text, Need.Optional, 35, id: "S.TID.4", xsd: "TaxIDStructure/TaxAuthority", def: "НАП", sec: sCo),
                C("IsPartOfGroup", "Част от група", "Part of a group", ColType.Code, Need.Required, 1, ListNames.PartOfGroup, "S.O.1", "OwnershipStructure/IsPartOfGroup",
                    "При 3 или 4 попълнете лист „Крайни предприятия майки“; при 1, 2, 5 там автоматично се подава „00“.", "For 3 or 4 fill the 'Ultimate owners' sheet; for 1, 2, 5 '00' is reported automatically.", sec: sCo),
            }.Concat(AddressCols("", "AddressStructure", required: true, sAddr))
             .Concat(new[]
             {
                 C("ContactFirstName", "Лице за контакт — име", "Contact first name", ColType.Text, Need.Optional, 35, id: "S.PN.2", xsd: "PersonNameStructure/FirstName", sec: sCont),
                 C("ContactLastName", "Лице за контакт — фамилия", "Contact last name", ColType.Text, Need.Optional, 70, id: "S.PN.5", xsd: "PersonNameStructure/LastName", sec: sCont),
                 C("ContactPosition", "Длъжност", "Position", ColType.Text, Need.Optional, 35, id: "S.PN.8", xsd: "PersonNameStructure/OtherTitles", sec: sCont),
                 C("Telephone", "Телефон", "Telephone", ColType.Text, Need.Conditional, 18, id: "S.CI.2", xsd: "ContactInformationStructure/Telephone", hBg: "Препоръчително.", hEn: "Recommended.", sec: sCont),
                 C("Fax", "Факс", "Fax", ColType.Text, Need.Optional, 18, id: "S.CI.3", xsd: "ContactInformationStructure/Fax", sec: sCont),
                 C("Email", "Имейл", "E-mail", ColType.Text, Need.Conditional, 70, id: "S.CI.4", xsd: "ContactInformationStructure/Email", hBg: "Препоръчително.", hEn: "Recommended.", sec: sCont),
                 C("Website", "Уебсайт", "Website", ColType.Text, Need.Optional, 256, id: "S.CI.5", xsd: "ContactInformationStructure/Website", sec: sCont),
             }).ToList(),
        });

        list.Add(new SheetDef
        {
            Key = "BankAccounts", Name = "Банкови сметки", Reports = All,
            TitleBg = "Банкови и платежни сметки на фирмата", TitleEn = "Company bank and payment accounts",
            DescBg = "Всички платежни сметки (банки, платежни институции, е-пари), дори без движение. Попълва се IBAN или номер на сметка + данни за доставчика на платежни услуги.",
            DescEn = "Every payment account (banks, payment institutions, e-money), even without movements. Give the IBAN, or an account number plus the payment provider.",
            Columns = new[]
            {
                C("IBANNumber", "IBAN", "IBAN", ColType.Text, Need.Conditional, 35, id: "S.BA.1", xsd: "BankAccountStructure/IBANNumber", hBg: "Без интервали. Ако сметката няма IBAN, попълнете колоните вдясно.", hEn: "Without spaces. If the account has no IBAN, fill the columns to the right."),
                C("AccountNumber", "Номер на сметка (без IBAN)", "Account number (non-IBAN)", ColType.Text, Need.Conditional, 35, id: "S.BA.2", xsd: "BankAccountStructure/AccountNumber"),
                C("AccountName", "Титуляр", "Account name", ColType.Text, Need.Optional, 70, id: "S.BA.3", xsd: "BankAccountStructure/AccountName"),
                C("BankRegistrationNumber", "Рег. номер на доставчика на платежни услуги", "Payment provider registration no.", ColType.Text, Need.Conditional, 35, id: "S.BA.5", xsd: "SortCode/RegistrationNumber"),
                C("BankName", "Доставчик на платежни услуги (кирилица)", "Payment provider name (Cyrillic)", ColType.Text, Need.Conditional, 70, id: "S.BA.6", xsd: "SortCode/Name"),
                C("BankNameLatin", "Доставчик на платежни услуги (латиница)", "Payment provider name (Latin)", ColType.Text, Need.Conditional, 70, id: "S.BA.7", xsd: "SortCode/NameLatin"),
                C("BankCountry", "Държава на доставчика", "Payment provider country", ColType.Code, Need.Conditional, 2, ListNames.Countries, "S.BA.8", "SortCode/AddressCountry"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "BeneficialOwners", Name = "Действителни собственици", Reports = All, Optional = true,
            TitleBg = "Действителни собственици (физически лица)", TitleEn = "Beneficial owners (natural persons)",
            DescBg = "Един ред за всеки действителен собственик по ЗМИП. За български гражданин — име на кирилица и ЕГН; за чужденец — име на латиница и държави. Празните полета се подават като „00“.",
            DescEn = "One row per beneficial owner. Bulgarian citizen: Cyrillic name and EGN; foreigner: Latin name and countries. Empty cells are reported as \"00\".",
            Columns = new[]
            {
                C("NameCyrillicBG", "Име (кирилица) — българин", "Name (Cyrillic) — Bulgarian", ColType.Text, Need.Conditional, 70, id: "S.O.2", xsd: "OwnershipStructure/BeneficialOwnerNameCyrillicBG"),
                C("EGN", "ЕГН", "EGN (personal no.)", ColType.Text, Need.Conditional, 35, id: "S.O.3", xsd: "OwnershipStructure/BeneficialOwnerEGN"),
                C("NameLatinForeign", "Име (латиница) — чужденец", "Name (Latin) — foreigner", ColType.Text, Need.Conditional, 70, id: "S.O.4", xsd: "OwnershipStructure/BeneficialOwnerNameLatinForeign"),
                C("CountryForeign", "Гражданство", "Citizenship", ColType.Code, Need.Conditional, 2, ListNames.Countries, "S.O.5", "OwnershipStructure/BeneficialCountryForeign"),
                C("CountryForeignCode", "Държава на пребиваване", "Country of residence", ColType.Code, Need.Conditional, 2, ListNames.Countries, "S.O.6", "OwnershipStructure/BeneficialCountryForeignCode"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "UltimateOwners", Name = "Крайни предприятия майки", Reports = All, Optional = true,
            TitleBg = "Крайни предприятия майки на групата", TitleEn = "Ultimate parent companies of the group",
            DescBg = "Попълва се само ако „Част от група“ е 3 или 4. Един ред за всяко крайно предприятие майка; празните полета се подават като „00“.",
            DescEn = "Fill only when 'Part of a group' is 3 or 4. One row per ultimate parent; empty cells are reported as \"00\".",
            Columns = new[]
            {
                C("NameCyrillicBG", "Наименование (кирилица) — БГ лице", "Name (Cyrillic) — BG entity", ColType.Text, Need.Conditional, 70, id: "S.O.7", xsd: "OwnershipStructure/UltimateOwnerNameCyrillicBG"),
                C("UICBG", "ЕИК — БГ лице", "EIK — BG entity", ColType.Text, Need.Conditional, 35, id: "S.O.8", xsd: "OwnershipStructure/UltimateOwnerUICBG"),
                C("NameCyrillicForeign", "Наименование (кирилица) — чуждестранно", "Name (Cyrillic) — foreign", ColType.Text, Need.Conditional, 70, id: "S.O.9", xsd: "OwnershipStructure/UltimateOwnerNameCyrillicForeign"),
                C("NameLatinForeign", "Наименование (латиница) — чуждестранно", "Name (Latin) — foreign", ColType.Text, Need.Conditional, 70, id: "S.O.10", xsd: "OwnershipStructure/UltimateOwnerNameLatinForeign"),
                C("CountryForeign", "Държава на регистрация", "Country of registration", ColType.Code, Need.Conditional, 2, ListNames.Countries, "S.O.11", "OwnershipStructure/CountryForeign"),
            },
        });

        // ---------------- Master files
        list.Add(new SheetDef
        {
            Key = "Accounts", Name = "Сметкоплан", Reports = M,
            TitleBg = "Сметкоплан — аналитични сметки със салда", TitleEn = "General ledger accounts with balances",
            DescBg = "Аналитичните сметки от Вашия сметкоплан с ненулево салдо или обороти за периода, всяка мапирана към сметка от номенклатурата на НАП. Синтетичните сметки не се подават.",
            DescEn = "Analytic accounts of your chart with a non-zero balance or turnover in the period, each mapped to an NRA account. Synthetic parent accounts are not reported.",
            Columns = new[]
            {
                C("TaxpayerAccountID", "Сметка във Вашата система", "Your account code", ColType.Text, Need.Required, 35, id: "MF.GLA.4", xsd: "Account/TaxpayerAccountID",
                    hBg: "Аналитичната сметка, както е в счетоводната програма (до 35 знака по указания на НАП). Една Ваша сметка се мапира само към една сметка на НАП.", hEn: "Analytic account as in your accounting software (max 35 chars per NRA). One own account maps to exactly one NRA account."),
                C("AccountID", "Сметка по номенклатурата на НАП", "NRA account", ColType.Code, Need.Required, 5, ListNames.Accounts, "MF.GLA.2", "Account/AccountID"),
                C("AccountDescription", "Наименование на сметката", "Account description", ColType.Text, Need.Required, 256, id: "MF.GLA.3", xsd: "Account/AccountDescription",
                    hBg: "Наименованието на синтетичната сметка + аналитичните признаци.", hEn: "Name of the synthetic account plus the analytic attributes."),
                C("AccountType", "Вид на сметката", "Account type", ColType.Code, Need.Required, 18, ListNames.AccountTypes, "MF.GLA.7", "Account/AccountType"),
                C("GroupingCategory", "Категория за групиране", "Grouping category", ColType.Text, Need.Optional, 35, id: "MF.GLA.5", xsd: "Account/GroupingCategory"),
                C("GroupingCode", "Код за групиране", "Grouping code", ColType.Text, Need.Optional, 35, id: "MF.GLA.6", xsd: "Account/GroupingCode"),
                C("AccountCreationDate", "Дата на създаване", "Creation date", ColType.Date, Need.Optional, id: "MF.GLA.8", xsd: "Account/AccountCreationDate"),
            }.Concat(BalanceCols("MF.GLA", "Account", 9, "Салда / Balances")).ToList(),
        });

        foreach (var (key, name, isCust) in new[] { ("Customers", "Клиенти", true), ("Suppliers", "Доставчици", false) })
        {
            var p = isCust ? "MF.C" : "MF.S";
            var idKey = isCust ? "CustomerID" : "SupplierID";
            list.Add(new SheetDef
            {
                Key = key, Name = name, Reports = M,
                TitleBg = isCust ? "Клиенти" : "Доставчици", TitleEn = isCust ? "Customers" : "Suppliers",
                DescBg = (isCust ? "Всички клиенти" : "Всички доставчици") + ", за които има данни във файла. По един ред за всеки контрагент и разчетна сметка (напр. 411 и 412 → два реда със същия идентификатор). Без компенсиране на вземания и задължения.",
                DescEn = (isCust ? "Every customer" : "Every supplier") + " that appears elsewhere in the file. One row per counterparty and settlement account (e.g. 411 and 412 → two rows with the same ID). No netting of receivables and payables.",
                Columns = new[]
                {
                    PartyIdCol(idKey, isCust ? "Идентификатор на клиента" : "Идентификатор на доставчика", isCust ? "Customer ID" : "Supplier ID", Need.Auto, $"{p}.3", $"{(isCust ? "Customer" : "Supplier")}/{idKey}", "Контрагент / Party",
                        "Празно = изчислява се от регистрационния номер (ЕИК → 10+ЕИК, ДДС № от ЕС → 11+…).", "Empty = derived from the registration number (EIK → 10+EIK, EU VAT → 11+…)."),
                }.Concat(CompanyCols("Контрагент / Party"))
                 .Concat(AddressCols("", "AddressStructure", required: true, sAddr))
                 .Concat(ContactCols(sCont))
                 .Concat(PartyExtraCols("Други / Other"))
                 .Concat(new[]
                 {
                     C("SelfBillingIndicator", "Самофактуриране", "Self-billing", ColType.Code, Need.Optional, 1, ListNames.YesNo, $"{p}.4", $"{(isCust ? "Customer" : "Supplier")}/SelfBillingIndicator", sec: "Салда / Balances"),
                     C("AccountID", "Разчетна сметка (НАП)", "Settlement account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, $"{p}.5", $"{(isCust ? "Customer" : "Supplier")}/AccountID",
                         isCust ? "Напр. 411, 412, 414." : "Напр. 401, 402, 405.", isCust ? "E.g. 411, 412, 414." : "E.g. 401, 402, 405.", sec: "Салда / Balances"),
                 })
                 .Concat(BalanceCols(p, isCust ? "Customer" : "Supplier", 6, "Салда / Balances")).ToList(),
            });
        }

        list.Add(new SheetDef
        {
            Key = "TaxTable", Name = "Данъчна таблица", Reports = MD, Optional = true,
            TitleBg = "Данъчна таблица (използвани видове и кодове данъци)", TitleEn = "Tax table (tax types and codes used)",
            DescBg = "Може да се остави празен: приложението я попълва автоматично от номенклатурата TAX-IMP за всички използвани кодове. Попълнете ред само ако искате различна ставка или коефициент (напр. BaseRate при частичен данъчен кредит).",
            DescEn = "May be left empty: the application builds it from the TAX-IMP nomenclature for every code used. Add a row only to override a rate or coefficient (e.g. BaseRate for partial tax credit).",
            Columns = new[]
            {
                C("TaxType", "Вид данък", "Tax type", ColType.Code, Need.Required, 9, ListNames.TaxTypes, "MF.TT.2", "TaxTableEntry/TaxType"),
                C("TaxTypeDescription", "Описание на вида данък", "Tax type description", ColType.Text, Need.Auto, 256, id: "MF.TT.3", xsd: "TaxTableEntry/Description", hBg: "Празно = от номенклатурата.", hEn: "Empty = from the nomenclature."),
                C("TaxCode", "Код на данъка", "Tax code", ColType.Code, Need.Required, 9, ListNames.TaxCodes, "MF.TT.5", "TaxCodeDetails/TaxCode"),
                C("Description", "Описание на кода", "Tax code description", ColType.Text, Need.Auto, 256, id: "MF.TT.8", xsd: "TaxCodeDetails/Description", hBg: "Празно = от номенклатурата.", hEn: "Empty = from the nomenclature."),
                C("EffectiveDate", "В сила от", "Effective date", ColType.Date, Need.Optional, id: "MF.TT.6", xsd: "TaxCodeDetails/EffectiveDate"),
                C("ExpirationDate", "В сила до", "Expiration date", ColType.Date, Need.Optional, id: "MF.TT.7", xsd: "TaxCodeDetails/ExpirationDate"),
                C("TaxPercentage", "Ставка %", "Tax rate %", ColType.Percent, Need.Auto, id: "MF.TT.9", xsd: "TaxCodeDetails/TaxPercentage", hBg: "В проценти (20, 9, 0). Празно = от номенклатурата, ако има.", hEn: "As a percentage (20, 9, 0). Empty = from the nomenclature when given."),
                C("FlatTaxRateAmount", "Фиксирана сума (EUR)", "Flat tax amount (EUR)", ColType.Money, Need.Optional, id: "MF.TT.10", xsd: "TaxCodeDetails/FlatTaxRate", hBg: "Само за данъци с фиксирана сума; тогава не попълвайте ставка.", hEn: "Only for flat-amount taxes; then leave the rate empty."),
                C("BaseRate", "Коефициент (0–1)", "Base rate (0–1)", ColType.Decimal, Need.Auto, id: "MF.TT.11", xsd: "TaxCodeDetails/BaseRate", hBg: "Коефициент за приспадане на частичен данъчен кредит. Празно = 1.", hEn: "Deduction coefficient for partial tax credit. Empty = 1.", def: "1"),
                C("Country", "Държава", "Country", ColType.Code, Need.Auto, 2, id: "MF.TT.12", xsd: "TaxCodeDetails/Country", def: "BG", hBg: "Винаги BG.", hEn: "Always BG."),
                C("Region", "Регион", "Region", ColType.Code, Need.Optional, 9, id: "MF.TT.13", xsd: "TaxCodeDetails/Region"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "UOMTable", Name = "Мерни единици", Reports = MD, Optional = true,
            TitleBg = "Мерни единици (използвани)", TitleEn = "Units of measure (used)",
            DescBg = "Може да се остави празен: попълва се автоматично с описанията от номенклатурата за всички използвани мерни единици (UN/ECE Rec. 20, напр. H87 брой, KGM килограм, HUR час).",
            DescEn = "May be left empty: filled automatically with nomenclature descriptions for every unit used (UN/ECE Rec. 20, e.g. H87 piece, KGM kilogram, HUR hour).",
            Columns = new[]
            {
                C("UnitOfMeasure", "Мерна единица", "Unit of measure", ColType.Code, Need.Required, 9, ListNames.UnitsOfMeasure, "MF.UOM.2", "UOMTableEntry/UnitOfMeasure"),
                C("Description", "Описание", "Description", ColType.Text, Need.Auto, 256, id: "MF.UOM.3", xsd: "UOMTableEntry/Description", hBg: "Празно = от номенклатурата.", hEn: "Empty = from the nomenclature."),
            },
        });

        list.Add(new SheetDef
        {
            Key = "AnalysisTypes", Name = "Аналитични признаци", Reports = M, Optional = true,
            TitleBg = "Аналитични признаци (разходни центрове, проекти…)", TitleEn = "Analysis types (cost centres, projects…)",
            DescBg = "Незадължителен. Попълва се, ако в Главна книга, фактури или плащания използвате колоните за аналитичен признак.",
            DescEn = "Optional. Fill it if you use the analysis columns in the GL, invoices or payments.",
            Columns = new[]
            {
                C("AnalysisType", "Вид", "Analysis type", ColType.Text, Need.Required, 35, id: "MF.AT.2", xsd: "AnalysisTypeTableEntry/AnalysisType", hBg: "Напр. CC.", hEn: "E.g. CC."),
                C("AnalysisTypeDescription", "Описание на вида", "Type description", ColType.Text, Need.Required, 256, id: "MF.AT.3", xsd: "AnalysisTypeTableEntry/AnalysisTypeDescription", hBg: "Напр. Разходен център.", hEn: "E.g. Cost centre."),
                C("AnalysisID", "Код", "Analysis ID", ColType.Text, Need.Required, 35, id: "MF.AT.4", xsd: "AnalysisTypeTableEntry/AnalysisID"),
                C("AnalysisIDDescription", "Описание на кода", "ID description", ColType.Text, Need.Required, 256, id: "MF.AT.5", xsd: "AnalysisTypeTableEntry/AnalysisIDDescription"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "MovementTypes", Name = "Видове движения", Reports = D, Optional = true,
            TitleBg = "Видове складови движения (използвани)", TitleEn = "Stock movement types (used)",
            DescBg = "Може да се остави празен: попълва се автоматично от номенклатурата „Stock movement“ за използваните кодове.",
            DescEn = "May be left empty: filled automatically from the 'Stock movement' nomenclature for the codes used.",
            Columns = new[]
            {
                C("MovementType", "Вид движение", "Movement type", ColType.Code, Need.Required, 9, ListNames.StockMovementTypes, "MF.MT.2", "MovementTypeTableEntry/MovementType"),
                C("Description", "Описание", "Description", ColType.Text, Need.Auto, 256, id: "MF.MT.3", xsd: "MovementTypeTableEntry/Description", hBg: "Празно = от номенклатурата.", hEn: "Empty = from the nomenclature."),
            },
        });

        list.Add(new SheetDef
        {
            Key = "Products", Name = "Продукти", Reports = MD,
            TitleBg = "Продукти (стоково-материални запаси и услуги)", TitleEn = "Products (inventory items and services)",
            DescBg = "Всички стоки, материали, продукция и услуги с Ваш код, използвани във фактурите или складовите движения. Код „0“ (разходи, ДМА, отчети за продажби) не се описва тук.",
            DescEn = "All goods, materials, finished products and services with your own code used in invoices or stock movements. Product code \"0\" (expenses, fixed assets, sales reports) is not listed here.",
            Columns = new[]
            {
                C("ProductCode", "Код на продукта", "Product code", ColType.Text, Need.Required, 70, id: "MF.P.2", xsd: "Product/ProductCode"),
                C("Description", "Наименование", "Description", ColType.Text, Need.Required, 256, id: "MF.P.5", xsd: "Product/Description"),
                C("GoodsServicesID", "Стока / услуга", "Goods / services", ColType.Code, Need.Optional, 2, ListNames.GoodsServices, "MF.P.3", "Product/GoodsServicesID"),
                C("ProductGroup", "Продуктова група", "Product group", ColType.Text, Need.Optional, 70, id: "MF.P.4", xsd: "Product/ProductGroup"),
                C("ProductCommodityCode", "Код по КН (8 цифри)", "CN code (8 digits)", ColType.Code, Need.Required, 8, ListNames.CnCodes, "MF.P.6", "Product/ProductCommodityCode",
                    "Код по Комбинираната номенклатура. Услуги: 00000000. Стока, която не е в КН: 0.", "Combined Nomenclature code. Services: 00000000. Goods not in the CN: 0."),
                C("ProductNumberCode", "Баркод / EAN", "Barcode / EAN", ColType.Text, Need.Optional, 70, id: "MF.P.7", xsd: "Product/ProductNumberCode"),
                C("ValuationMethod", "Метод на оценка", "Valuation method", ColType.Text, Need.Optional, 35, id: "MF.P.8", xsd: "Product/ValuationMethod", hBg: "Напр. Средно претеглена, FIFO.", hEn: "E.g. Weighted average, FIFO."),
                C("UOMBase", "Основна мерна единица (Ваша)", "Base unit (yours)", ColType.Text, Need.Required, 35, ListNames.UnitsOfMeasure, "MF.P.9", "Product/UOMBase",
                    "Мерната единица на складовата отчетност.", "The unit used in your stock records."),
                C("UOMStandard", "Стандартна мерна единица", "Standard unit", ColType.Code, Need.Required, 9, ListNames.UnitsOfMeasure, "MF.P.10", "Product/UOMStandard",
                    "Код от номенклатурата на мерните единици.", "Code from the units nomenclature."),
                C("UOMToUOMBaseConversionFactor", "Коефициент стандартна → основна", "Standard → base factor", ColType.Decimal, Need.Auto, id: "MF.P.11", xsd: "Product/UOMToUOMBaseConversionFactor",
                    hBg: "1 когато двете единици съвпадат; иначе различен от 1. Празно = 1.", hEn: "1 when both units are the same; otherwise not 1. Empty = 1.", def: "1"),
                C("TaxType", "Вид данък", "Tax type", ColType.Code, Need.Optional, 9, ListNames.TaxTypes, "MF.P.13", "Tax/TaxType"),
                C("TaxCode", "Код на данъка", "Tax code", ColType.Code, Need.Optional, 9, ListNames.TaxCodes, "MF.P.14", "Tax/TaxCode"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "PhysicalStock", Name = "Наличности", Reports = D,
            TitleBg = "Наличности по складове", TitleEn = "Physical stock by warehouse",
            DescBg = "По един ред за всеки продукт и място на съхранение (склад, цех, превозно средство) — начални и крайни количества и стойности за периода.",
            DescEn = "One row per product and location (warehouse, workshop, vehicle) with opening and closing quantities and values for the period.",
            Columns = new[]
            {
                C("WarehouseID", "Склад", "Warehouse", ColType.Text, Need.Required, 35, id: "MF.PS.2", xsd: "PhysicalStockEntry/WarehouseID"),
                C("LocationID", "Място в склада", "Location", ColType.Text, Need.Optional, 35, id: "MF.PS.3", xsd: "PhysicalStockEntry/LocationID"),
                C("ProductCode", "Код на продукта", "Product code", ColType.Text, Need.Required, 70, id: "MF.PS.4", xsd: "PhysicalStockEntry/ProductCode"),
                C("StockAccountNo", "Партида / сериен №", "Batch / serial no.", ColType.Text, Need.Optional, 70, id: "MF.PS.5", xsd: "PhysicalStockEntry/StockAccountNo"),
                C("ProductType", "Вид запас", "Inventory type", ColType.Code, Need.Required, 2, ListNames.InventoryTypes, "MF.PS.6", "PhysicalStockEntry/ProductType"),
                C("ProductStatus", "Статус", "Status", ColType.Text, Need.Optional, 70, id: "MF.PS.7", xsd: "PhysicalStockEntry/ProductStatus"),
                C("StockAccountCommodityCode", "Код по КН (8 цифри)", "CN code (8 digits)", ColType.Code, Need.Auto, 8, ListNames.CnCodes, "MF.PS.8", "PhysicalStockEntry/StockAccountCommodityCode",
                    "Празно = кодът по КН от лист „Продукти“.", "Empty = the CN code from the Products sheet."),
                C("OwnerID", "Собственик на запаса", "Stock owner ID", ColType.Text, Need.Auto, 35, id: "MF.PS.9", xsd: "PhysicalStockEntry/OwnerID",
                    hBg: "Празно = Вашата фирма (10+ЕИК). Чужд запас — идентификатор от лист „Собственици на запаси“.", hEn: "Empty = your company (10+EIK). Third-party stock: ID from the Stock owners sheet."),
                C("UOMPhysicalStock", "Мерна единица", "Unit of measure", ColType.Code, Need.Required, 9, ListNames.UnitsOfMeasure, "MF.PS.10", "PhysicalStockEntry/UOMPhysicalStock"),
                C("UOMToUOMBaseConversionFactor", "Коефициент към основна единица", "Factor to base unit", ColType.Decimal, Need.Auto, id: "MF.PS.11", xsd: "PhysicalStockEntry/UOMToUOMBaseConversionFactor", hBg: "Празно = 1.", hEn: "Empty = 1.", def: "1"),
                C("UnitPriceBegin", "Ед. цена в началото", "Unit price at start", ColType.Money, Need.Required, id: "MF.PS.12", xsd: "PhysicalStockEntry/UnitPriceBegin"),
                C("UnitPriceEnd", "Ед. цена в края", "Unit price at end", ColType.Money, Need.Required, id: "MF.PS.12.1", xsd: "PhysicalStockEntry/UnitPriceEnd"),
                C("OpeningStockQuantity", "Начално количество", "Opening quantity", ColType.Quantity, Need.Required, id: "MF.PS.13", xsd: "PhysicalStockEntry/OpeningStockQuantity"),
                C("OpeningStockValue", "Начална стойност", "Opening value", ColType.Money, Need.Required, id: "MF.PS.14", xsd: "PhysicalStockEntry/OpeningStockValue"),
                C("ClosingStockQuantity", "Крайно количество", "Closing quantity", ColType.Quantity, Need.Required, id: "MF.PS.15", xsd: "PhysicalStockEntry/ClosingStockQuantity"),
                C("ClosingStockValue", "Крайна стойност", "Closing value", ColType.Money, Need.Required, id: "MF.PS.16", xsd: "PhysicalStockEntry/ClosingStockValue"),
                C("StockCharacteristic", "Характеристика", "Characteristic", ColType.Text, Need.Optional, 35, id: "MF.PS.18", xsd: "StockCharacteristics/StockCharacteristic", hBg: "Напр. ЦВЯТ.", hEn: "E.g. COLOUR."),
                C("StockCharacteristicValue", "Стойност на характеристиката", "Characteristic value", ColType.Text, Need.Optional, 35, id: "MF.PS.19", xsd: "StockCharacteristics/StockCharacteristicValue"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "Owners", Name = "Собственици на запаси", Reports = All, Optional = true,
            TitleBg = "Собственици (на запаси / активи, различни от фирмата)", TitleEn = "Owners (of stock / assets other than the company)",
            DescBg = "Незадължителен. Попълва се, когато във файла има запаси или активи, собственост на друго лице (напр. стоки на консигнация).",
            DescEn = "Optional. Fill it when the file contains stock or assets owned by another party (e.g. consignment goods).",
            Columns = new[]
            {
                PartyIdCol("OwnerID", "Идентификатор на собственика", "Owner ID", Need.Auto, "MF.O.3", "Owner/OwnerID", "Собственик / Owner", "Празно = от регистрационния номер.", "Empty = derived from the registration number."),
            }.Concat(CompanyCols("Собственик / Owner"))
             .Concat(AddressCols("", "AddressStructure", required: true, sAddr))
             .Concat(ContactCols(sCont))
             .Concat(PartyExtraCols("Други / Other"))
             .Concat(new[] { C("AccountID", "Сметка (НАП)", "Account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, "MF.O.4", "Owner/AccountID", sec: "Други / Other") })
             .ToList(),
        });

        list.Add(new SheetDef
        {
            Key = "Assets", Name = "Активи", Reports = A,
            TitleBg = "Дълготрайни активи — счетоводен (САП) и данъчен (ДАП) амортизационен план", TitleEn = "Fixed assets — accounting (SAP) and tax (DAP) depreciation plans",
            DescBg = "Един ред за всеки ДМА/ДНМА, признат през годината. За амортизируем актив попълнете колоните САП и ДАП; за неамортизируем (земи, инвестиционни имоти…) — колоните „Неамортизируем“.",
            DescEn = "One row per tangible/intangible fixed asset recognised in the year. Depreciable assets: fill the SAP and DAP columns; non-depreciable (land, investment property…): the 'Non-depreciable' columns.",
            Columns = new[]
            {
                C("AssetID", "Инвентарен номер", "Asset ID", ColType.Text, Need.Required, 35, id: "MF.A.2", xsd: "Asset/AssetID", sec: "Актив / Asset"),
                C("AccountID", "Сметка (НАП)", "Account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, "MF.A.3", "Asset/AccountID", "Напр. 202, 204, 206.", "E.g. 202, 204, 206.", sec: "Актив / Asset"),
                C("Description", "Наименование", "Description", ColType.Text, Need.Required, 256, id: "MF.A.4", xsd: "Asset/Description", sec: "Актив / Asset"),
                C("SupplierName", "Доставчик — наименование", "Supplier name", ColType.Text, Need.Required, 70, id: "MF.A.10", xsd: "AssetSupplier/SupplierName", hBg: "Ако е собствено производство — Вашата фирма.", hEn: "For self-built assets — your company.", sec: "Доставчик / Supplier"),
                PartyIdCol("SupplierID", "Доставчик — идентификатор", "Supplier ID", Need.Required, "MF.A.11", "AssetSupplier/SupplierID", "Доставчик / Supplier"),
                C("SupplierStreetName", "Доставчик — улица", "Supplier street", ColType.Text, Need.Optional, 70, id: "S.AD.1", xsd: "AddressStructure/StreetName", sec: "Доставчик / Supplier"),
                C("SupplierNumber", "Доставчик — номер", "Supplier number", ColType.Text, Need.Optional, 18, id: "S.AD.2", xsd: "AddressStructure/Number", sec: "Доставчик / Supplier"),
                C("SupplierCity", "Доставчик — населено място", "Supplier city", ColType.Text, Need.Required, 35, id: "S.AD.5", xsd: "AddressStructure/City", sec: "Доставчик / Supplier"),
                C("SupplierPostalCode", "Доставчик — пощенски код", "Supplier postal code", ColType.Text, Need.Optional, 18, id: "S.AD.6", xsd: "AddressStructure/PostalCode", sec: "Доставчик / Supplier"),
                C("SupplierRegion", "Доставчик — област", "Supplier region", ColType.Code, Need.Optional, 35, ListNames.Regions, "S.AD.7", "AddressStructure/Region", "Код по ISO 3166-2:BG, напр. BG-22.", "ISO 3166-2:BG code, e.g. BG-22.", sec: "Доставчик / Supplier"),
                C("SupplierCountry", "Доставчик — държава", "Supplier country", ColType.Code, Need.Required, 2, ListNames.Countries, "S.AD.8", "AddressStructure/Country", def: "BG", sec: "Доставчик / Supplier"),
                C("PurchaseOrderDate", "Дата на поръчка", "Purchase order date", ColType.Date, Need.Optional, id: "MF.A.6", xsd: "Asset/PurchaseOrderDate", sec: "Дати / Dates"),
                C("DateOfAcquisition", "Дата на придобиване", "Date of acquisition", ColType.Date, Need.Required, id: "MF.A.7", xsd: "Asset/DateOfAcquisition", sec: "Дати / Dates"),
                C("StartUpDate", "Дата на въвеждане в експлоатация", "Start-up date", ColType.Date, Need.Conditional, id: "MF.A.8", xsd: "Asset/StartUpDate", hBg: "Задължително за амортизируеми активи.", hEn: "Required for depreciable assets.", sec: "Дати / Dates"),
                C("ValuationKind", "Вид актив", "Asset kind", ColType.Code, Need.Auto, 1, FixedLists.ValuationKindsList, "MF.A.9", "Asset/Valuations",
                    "D — амортизируем (САП/ДАП), N — неамортизируем. Празно = D.", "D depreciable (SAP/DAP), N non-depreciable. Empty = D.", "D", "Дати / Dates"),

                C("SapValuationClass", "САП — класификация", "SAP — valuation class", ColType.Text, Need.Conditional, 35, id: "MF.A.15", xsd: "ValuationSAP/ValuationClass", hBg: "Напр. сметката (206).", hEn: "E.g. the account (206).", sec: "САП / Accounting plan"),
                C("AcquisitionAndProductionCostsBegin", "САП — отчетна стойност (историческа)", "SAP — historical cost", ColType.Money, Need.Conditional, id: "MF.A.16", xsd: "ValuationSAP/AcquisitionAndProductionCostsBegin",
                    hBg: "Цена на придобиване при първоначалното признаване.", hEn: "Cost at initial recognition.", sec: "САП / Accounting plan"),
                C("AcquisitionAndProductionCostsEnd", "САП — отчетна стойност в края", "SAP — cost at end", ColType.Money, Need.Conditional, id: "MF.A.17", xsd: "ValuationSAP/AcquisitionAndProductionCostsEnd",
                    hBg: "= историческа стойност + увеличения − отписвания.", hEn: "= historical cost + additions − disposals.", sec: "САП / Accounting plan"),
                C("InvestmentSupport", "САП — финансиране", "SAP — investment support", ColType.Money, Need.Auto, id: "MF.A.18", xsd: "ValuationSAP/InvestmentSupport", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "САП / Accounting plan"),
                C("AssetLifeYear", "САП — полезен живот (години)", "SAP — useful life (years)", ColType.Decimal, Need.Conditional, id: "MF.A.19", xsd: "ValuationSAP/AssetLifeYear", hBg: "Години ИЛИ месеци.", hEn: "Years OR months.", sec: "САП / Accounting plan"),
                C("AssetLifeMonth", "САП — полезен живот (месеци)", "SAP — useful life (months)", ColType.Decimal, Need.Conditional, id: "MF.A.20", xsd: "ValuationSAP/AssetLifeMonth", sec: "САП / Accounting plan"),
                C("AssetAddition", "САП — увеличения", "SAP — additions", ColType.Money, Need.Auto, id: "MF.A.21", xsd: "ValuationSAP/AssetAddition", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "САП / Accounting plan"),
                C("Transfers", "САП — трансфери", "SAP — transfers", ColType.Money, Need.Auto, id: "MF.A.22", xsd: "ValuationSAP/Transfers", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "САП / Accounting plan"),
                C("AssetDisposal", "САП — отписвания", "SAP — disposals", ColType.Money, Need.Auto, id: "MF.A.23", xsd: "ValuationSAP/AssetDisposal", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "САП / Accounting plan"),
                C("BookValueBegin", "САП — балансова стойност в началото", "SAP — book value at start", ColType.Money, Need.Conditional, id: "MF.A.24", xsd: "ValuationSAP/BookValueBegin", sec: "САП / Accounting plan"),
                C("DepreciationMethod", "САП — метод на амортизация", "SAP — depreciation method", ColType.Text, Need.Conditional, 35, id: "MF.A.25", xsd: "ValuationSAP/DepreciationMethod", hBg: "Напр. Линеен.", hEn: "E.g. Straight-line.", sec: "САП / Accounting plan"),
                C("DepreciationPercentage", "САП — амортизационна норма %", "SAP — depreciation rate %", ColType.Percent, Need.Conditional, id: "MF.A.26", xsd: "ValuationSAP/DepreciationPercentage", sec: "САП / Accounting plan"),
                C("SapDepreciationForPeriod", "САП — амортизация за периода", "SAP — depreciation for period", ColType.Money, Need.Auto, id: "MF.A.27", xsd: "ValuationSAP/DepreciationForPeriod", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "САП / Accounting plan"),
                C("AppreciationForPeriod", "САП — увеличения на балансовата стойност", "SAP — appreciation for period", ColType.Money, Need.Auto, id: "MF.A.28", xsd: "ValuationSAP/AppreciationForPeriod", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "САП / Accounting plan"),
                C("ExtraordinaryDepreciationMethod", "САП — извънредна амортизация: метод", "SAP — extraordinary depreciation method", ColType.Text, Need.Optional, 35, id: "MF.A.33", xsd: "ExtraordinaryDepreciationForPeriod/ExtraordinaryDepreciationMethod", sec: "САП / Accounting plan"),
                C("ExtraordinaryDepreciationAmountForPeriod", "САП — извънредна амортизация / обезценка", "SAP — extraordinary depreciation amount", ColType.Money, Need.Auto, id: "MF.A.34", xsd: "ExtraordinaryDepreciationForPeriod/ExtraordinaryDepreciationAmountForPeriod", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "САП / Accounting plan"),
                C("SapAccumulatedDepreciation", "САП — натрупана амортизация", "SAP — accumulated depreciation", ColType.Money, Need.Conditional, id: "MF.A.30", xsd: "ValuationSAP/AccumulatedDepreciation", sec: "САП / Accounting plan"),
                C("BookValueEnd", "САП — балансова стойност в края", "SAP — book value at end", ColType.Money, Need.Conditional, id: "MF.A.31", xsd: "ValuationSAP/BookValueEnd", sec: "САП / Accounting plan"),

                C("DapValuationClass", "ДАП — класификация", "DAP — valuation class", ColType.Text, Need.Conditional, 35, id: "MF.A.35", xsd: "ValuationDAP/ValuationClass", hBg: "Материални / Нематериални / Финансови.", hEn: "Tangible / Intangible / Financial.", sec: "ДАП / Tax plan"),
                C("CategoryTaxDepreciable", "ДАП — категория (0–7)", "DAP — tax category (0–7)", ColType.Integer, Need.Conditional, list: FixedLists.TaxCategoriesList, id: "MF.A.36", xsd: "ValuationDAP/CategoryTaxDepreciable", hBg: "0 — само в САП; 1–7 — категории I–VII по чл. 55 ЗКПО.", hEn: "0 accounting only; 1–7 categories I–VII (art. 55 CITA).", sec: "ДАП / Tax plan"),
                C("TaxDepreciableValue", "ДАП — данъчна амортизируема стойност", "DAP — tax depreciable value", ColType.Money, Need.Conditional, id: "MF.A.37", xsd: "ValuationDAP/TaxDepreciableValue", sec: "ДАП / Tax plan"),
                C("AccruedTaxDepreciation", "ДАП — начислена данъчна амортизация", "DAP — accrued tax depreciation", ColType.Money, Need.Conditional, id: "MF.A.38", xsd: "ValuationDAP/AccruedTaxDepreciation", sec: "ДАП / Tax plan"),
                C("TaxValueAsset", "ДАП — данъчна стойност", "DAP — tax value", ColType.Money, Need.Conditional, id: "MF.A.39", xsd: "ValuationDAP/TaxValueAsset", sec: "ДАП / Tax plan"),
                C("AnnualTaxDepreciationRate", "ДАП — годишна данъчна норма %", "DAP — annual tax rate %", ColType.Percent, Need.Conditional, id: "MF.A.40", xsd: "ValuationDAP/AnnualTaxDepreciationRate", sec: "ДАП / Tax plan"),
                C("MonthChangeAssetValue", "ДАП — месец на промяна в стойността", "DAP — month of value change", ColType.Text, Need.Auto, 35, id: "MF.A.41", xsd: "ValuationDAP/MonthChangeAssetValue", hBg: "Месец(и) и обстоятелства. Празно = 0.", hEn: "Month(s) and circumstances. Empty = 0.", sec: "ДАП / Tax plan"),
                C("MonthSuspensionResumptionAccrual", "ДАП — месец на спиране/възобновяване", "DAP — month suspended/resumed", ColType.Text, Need.Auto, 35, id: "MF.A.42", xsd: "ValuationDAP/MonthSuspensionResumptionAccrual", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "ДАП / Tax plan"),
                C("MonthWriteOffAccounting", "ДАП — месец на отписване (счетоводно)", "DAP — month written off (accounting)", ColType.Text, Need.Auto, 35, id: "MF.A.43", xsd: "ValuationDAP/MonthWriteOffAccounting", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "ДАП / Tax plan"),
                C("MonthWriteOffTax", "ДАП — месец на отписване (данъчно)", "DAP — month written off (tax)", ColType.Text, Need.Auto, 35, id: "MF.A.44", xsd: "ValuationDAP/MonthWriteOffTax", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "ДАП / Tax plan"),
                C("NumberMonthsDepreciationDuring", "ДАП — брой месеци амортизация", "DAP — months depreciated", ColType.Integer, Need.Conditional, id: "MF.A.45", xsd: "ValuationDAP/NumberMonthsDepreciationDuring", sec: "ДАП / Tax plan"),
                C("DapDepreciationForPeriod", "ДАП — данъчна амортизация за периода", "DAP — depreciation for period", ColType.Money, Need.Conditional, id: "MF.A.46", xsd: "ValuationDAP/DepreciationForPeriod", sec: "ДАП / Tax plan"),
                C("DapAccumulatedDepreciation", "ДАП — натрупана данъчна амортизация", "DAP — accumulated depreciation", ColType.Money, Need.Conditional, id: "MF.A.47", xsd: "ValuationDAP/AccumulatedDepreciation", sec: "ДАП / Tax plan"),
                C("TaxValueEndPeriod", "ДАП — данъчна стойност в края", "DAP — tax value at end", ColType.Money, Need.Conditional, id: "MF.A.48", xsd: "ValuationDAP/TaxValueEndPeriod", sec: "ДАП / Tax plan"),

                C("NDAAcquisitionAndProductionCostsBegin", "Неамортизируем — отчетна стойност в началото", "Non-depr. — cost at start", ColType.Money, Need.Conditional, id: "MF.A.49", xsd: "NonDepreciableAssetDetails/NDAAcquisitionAndProductionCostsBegin", sec: "Неамортизируем / Non-depreciable"),
                C("NDAAcquisitionAndProductionCostsEnd", "Неамортизируем — отчетна стойност в края", "Non-depr. — cost at end", ColType.Money, Need.Conditional, id: "MF.A.50", xsd: "NonDepreciableAssetDetails/NDAAcquisitionAndProductionCostsEnd", sec: "Неамортизируем / Non-depreciable"),
                C("NDAInvestmentSupport", "Неамортизируем — финансиране", "Non-depr. — investment support", ColType.Money, Need.Auto, id: "MF.A.51", xsd: "NonDepreciableAssetDetails/NDAInvestmentSupport", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "Неамортизируем / Non-depreciable"),
                C("NDABookValueBegin", "Неамортизируем — балансова стойност в началото", "Non-depr. — book value at start", ColType.Money, Need.Conditional, id: "MF.A.52", xsd: "NonDepreciableAssetDetails/NDABookValueBegin", sec: "Неамортизируем / Non-depreciable"),
                C("RevaluationForPeriod", "Неамортизируем — преоценка за периода", "Non-depr. — revaluation", ColType.Money, Need.Auto, id: "MF.A.53", xsd: "NonDepreciableAssetDetails/RevaluationForPeriod", hBg: "Празно = 0.", hEn: "Empty = 0.", sec: "Неамортизируем / Non-depreciable"),
                C("NDABookValueEnd", "Неамортизируем — балансова стойност в края", "Non-depr. — book value at end", ColType.Money, Need.Conditional, id: "MF.A.54", xsd: "NonDepreciableAssetDetails/NDABookValueEnd", sec: "Неамортизируем / Non-depreciable"),
            },
        });

        // ---------------- General ledger
        list.Add(new SheetDef
        {
            Key = "GeneralLedger", Name = "Главна книга", Reports = M,
            TitleBg = "Счетоводни записвания (един ред = един ред от статията)", TitleEn = "General ledger entries (one row = one entry line)",
            DescBg = "Всяка статия (TransactionID) се състои от поне два реда с еднакъв номер на статията. Данните на статията (дата, описание…) се повтарят на всеки ред. Сумата е в колона Дебит ИЛИ Кредит.",
            DescEn = "Each entry (TransactionID) has at least two rows with the same transaction ID. Entry-level data (dates, description…) is repeated on every row. Put the amount in Debit OR Credit.",
            Columns = new[]
            {
                C("JournalID", "Дневник — код", "Journal ID", ColType.Text, Need.Optional, 18, id: "GL.5", xsd: "Journal/JournalID", hBg: "Напр. ПОКУПКИ, БАНКА. Редовете с еднакъв код се групират в един дневник.", hEn: "E.g. PURCHASES, BANK. Rows with the same code are grouped into one journal.", sec: "Дневник / Journal"),
                C("JournalDescription", "Дневник — описание", "Journal description", ColType.Text, Need.Optional, 256, id: "GL.6", xsd: "Journal/Description", sec: "Дневник / Journal"),
                C("JournalType", "Дневник — вид", "Journal type", ColType.Text, Need.Optional, 35, id: "GL.7", xsd: "Journal/Type", sec: "Дневник / Journal"),
                C("TransactionID", "Номер на статията", "Transaction ID", ColType.Text, Need.Required, 70, id: "GL.9", xsd: "Transaction/TransactionID",
                    hBg: "Уникален номер на счетоводната статия, генериран от софтуера. Използва се и във фактурите и плащанията.", hEn: "Unique entry number generated by your software. Also referenced by invoices and payments.", sec: "Статия / Entry"),
                C("Period", "Период (месец)", "Period (month)", ColType.Integer, Need.Auto, id: "GL.10", xsd: "Transaction/Period", hBg: "Месецът, за който се отнася осчетоводяването. Празно = месецът на датата на осчетоводяване.", hEn: "Month the posting relates to. Empty = month of the GL posting date.", sec: "Статия / Entry"),
                C("PeriodYear", "Година", "Period year", ColType.Integer, Need.Auto, id: "GL.11", xsd: "Transaction/PeriodYear", hBg: "Празно = годината на датата на осчетоводяване.", hEn: "Empty = year of the GL posting date.", sec: "Статия / Entry"),
                C("TransactionDate", "Дата на документа", "Document date", ColType.Date, Need.Required, id: "GL.12", xsd: "Transaction/TransactionDate", sec: "Статия / Entry"),
                C("SourceID", "Въведено от", "Entered by", ColType.Text, Need.Optional, 35, id: "GL.13", xsd: "Transaction/SourceID", sec: "Статия / Entry"),
                C("TransactionType", "Вид на статията", "Transaction type", ColType.Text, Need.Optional, 18, id: "GL.14", xsd: "Transaction/TransactionType", sec: "Статия / Entry"),
                C("TransactionDescription", "Описание на статията", "Entry description", ColType.Text, Need.Required, 256, id: "GL.15", xsd: "Transaction/Description", sec: "Статия / Entry"),
                C("BatchID", "Пакет", "Batch ID", ColType.Text, Need.Optional, 35, id: "GL.16", xsd: "Transaction/BatchID", sec: "Статия / Entry"),
                C("SystemEntryDate", "Дата на въвеждане", "System entry date", ColType.Date, Need.Auto, id: "GL.17", xsd: "Transaction/SystemEntryDate", hBg: "Празно = датата на осчетоводяване.", hEn: "Empty = the GL posting date.", sec: "Статия / Entry"),
                C("GLPostingDate", "Дата на осчетоводяване", "GL posting date", ColType.Date, Need.Auto, id: "GL.18", xsd: "Transaction/GLPostingDate", hBg: "Празно = датата на документа.", hEn: "Empty = the document date.", sec: "Статия / Entry"),
                PartyIdCol("TransactionCustomerID", "Статия — клиент", "Entry — customer ID", Need.Auto, "GL.19", "Transaction/CustomerID", "Статия / Entry",
                    "Празно = от редовете: един клиент → неговият идентификатор и доставчик 0; няколко или никакви контрагенти → Вашата фирма и в двете полета.", "Empty = from the lines: one customer → its ID and supplier 0; several or no parties → your company in both fields."),
                PartyIdCol("TransactionSupplierID", "Статия — доставчик", "Entry — supplier ID", Need.Auto, "GL.20", "Transaction/SupplierID", "Статия / Entry"),
                C("SystemID", "Системен номер", "System ID", ColType.Text, Need.Optional, 18, id: "GL.21", xsd: "Transaction/SystemID", sec: "Статия / Entry"),

                C("RecordID", "Ред №", "Line no. (RecordID)", ColType.Text, Need.Auto, 18, id: "GL.23", xsd: "TransactionLine/RecordID", hBg: "Пореден номер на реда в статията (1, 2, …). Празно = номерира се автоматично.", hEn: "Ascending line number within the entry (1, 2, …). Empty = numbered automatically.", sec: "Ред / Line"),
                C("TaxpayerAccountID", "Сметка (Ваша)", "Your account", ColType.Text, Need.Required, 35, id: "GL.24.1", xsd: "TransactionLine/TaxpayerAccountID", hBg: "Трябва да съществува в лист „Сметкоплан“.", hEn: "Must exist in the Accounts sheet.", sec: "Ред / Line"),
                C("AccountID", "Сметка (НАП)", "NRA account", ColType.Code, Need.Auto, 5, ListNames.Accounts, "GL.24", "TransactionLine/AccountID", "Празно = от „Сметкоплан“ по Вашата сметка.", "Empty = from the Accounts sheet by your account.", sec: "Ред / Line"),
            }.Concat(AnalysisCols("Ред / Line")).Concat(new[]
            {
                C("ValueDate", "Вальор", "Value date", ColType.Date, Need.Optional, id: "GL.26", xsd: "TransactionLine/ValueDate", sec: "Ред / Line"),
                C("SourceDocumentID", "Номер на документа", "Source document no.", ColType.Text, Need.Optional, 35, id: "GL.27", xsd: "TransactionLine/SourceDocumentID", hBg: "Напр. номер на фактура, платежно, протокол.", hEn: "E.g. invoice, payment order or protocol number.", sec: "Ред / Line"),
                PartyIdCol("CustomerID", "Клиент", "Customer ID", Need.Auto, "GL.28", "TransactionLine/CustomerID", "Ред / Line",
                    "Празно: ако е попълнен доставчик → 0; ако няма контрагент → Вашата фирма (10+ЕИК) и в двете полета.", "Empty: if a supplier is given → 0; with no party → your company (10+EIK) in both fields."),
                PartyIdCol("SupplierID", "Доставчик", "Supplier ID", Need.Auto, "GL.29", "TransactionLine/SupplierID", "Ред / Line"),
                C("Description", "Описание на реда", "Line description", ColType.Text, Need.Auto, 256, id: "GL.30", xsd: "TransactionLine/Description", hBg: "Празно = описанието на статията.", hEn: "Empty = the entry description.", sec: "Ред / Line"),
                C("DebitAmount", "Дебит (EUR)", "Debit (EUR)", ColType.Money, Need.Conditional, id: "GL.31", xsd: "TransactionLine/DebitAmount", hBg: "Попълва се Дебит ИЛИ Кредит. Сторно — с минус.", hEn: "Fill Debit OR Credit. Reversals are negative.", sec: "Суми / Amounts"),
                C("CreditAmount", "Кредит (EUR)", "Credit (EUR)", ColType.Money, Need.Conditional, id: "GL.32", xsd: "TransactionLine/CreditAmount", sec: "Суми / Amounts"),
                C("CurrencyCode", "Валута", "Currency", ColType.Code, Need.Auto, 3, ListNames.Currencies, "S.AM.2", "AmountStructure/CurrencyCode", "Празно = EUR.", "Empty = EUR.", "EUR", "Суми / Amounts"),
                C("CurrencyAmount", "Сума във валута", "Currency amount", ColType.Money, Need.Auto, id: "S.AM.3", xsd: "AmountStructure/CurrencyAmount", hBg: "Празно = сумата в EUR.", hEn: "Empty = the EUR amount.", sec: "Суми / Amounts"),
                C("ExchangeRate", "Курс", "Exchange rate", ColType.Rate, Need.Optional, id: "S.AM.4", xsd: "AmountStructure/ExchangeRate", sec: "Суми / Amounts"),
            }).Concat(TaxCols(Need.Auto, "Данък / Tax", withExemption: false)).ToList(),
        });

        list.Add(new SheetDef
        {
            Key = "CorrespondingAccounts", Name = "Кореспонденции", Reports = M, Optional = true,
            TitleBg = "Справка за кореспонденциите (незадължителна)", TitleEn = "Corresponding accounts report (optional)",
            DescBg = "Незадължителна секция. Един ред за всяка двойка сметка + кореспондираща сметка; салдата на сметката се повтарят на редовете ѝ.",
            DescEn = "Optional section. One row per account + corresponding account; the account's balances are repeated on its rows.",
            Columns = new[]
            {
                C("Period", "Период (месец)", "Period", ColType.Integer, Need.Auto, id: "CAR.2", xsd: "CorrespondingAccountReport/Period", hBg: "Празно = месецът на файла.", hEn: "Empty = the file's month."),
                C("PeriodYear", "Година", "Year", ColType.Integer, Need.Auto, id: "CAR.3", xsd: "CorrespondingAccountReport/PeriodYear", hBg: "Празно = годината на файла.", hEn: "Empty = the file's year."),
                C("AccountID", "Сметка (НАП)", "Account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, "CAR.4", "CorrespondingAccountReport/AccountID"),
                C("DebitOpeningBalance", "Начално салдо — дебит", "Opening debit", ColType.Money, Need.Auto, id: "CAR.5", xsd: "CorrespondingAccountReport/DebitOpeningBalance", hBg: "Празно = 0.", hEn: "Empty = 0."),
                C("CreditOpeningBalance", "Начално салдо — кредит", "Opening credit", ColType.Money, Need.Auto, id: "CAR.6", xsd: "CorrespondingAccountReport/CreditOpeningBalance", hBg: "Празно = 0.", hEn: "Empty = 0."),
                C("CorrespondingAccountID", "Кореспондираща сметка (НАП)", "Corresponding account", ColType.Code, Need.Required, 5, ListNames.Accounts, "CAR.8", "CorrespondingAccountStructure/CorrespondingAccountID"),
                C("DebitTurnover", "Дебитен оборот", "Debit turnover", ColType.Money, Need.Auto, id: "CAR.9", xsd: "CorrespondingAccountStructure/DebitTurnover", hBg: "Празно = 0.", hEn: "Empty = 0."),
                C("CreditTurnover", "Кредитен оборот", "Credit turnover", ColType.Money, Need.Auto, id: "CAR.10", xsd: "CorrespondingAccountStructure/CreditTurnover", hBg: "Празно = 0.", hEn: "Empty = 0."),
                C("TotalDebitClosingBalance", "Крайно салдо — дебит", "Closing debit", ColType.Money, Need.Auto, id: "CAR.11", xsd: "CorrespondingAccountReport/TotalDebitClosingBalance", hBg: "Празно = 0.", hEn: "Empty = 0."),
                C("TotalCreditClosingBalance", "Крайно салдо — кредит", "Closing credit", ColType.Money, Need.Auto, id: "CAR.12", xsd: "CorrespondingAccountReport/TotalCreditClosingBalance", hBg: "Празно = 0.", hEn: "Empty = 0."),
            },
        });

        // ---------------- Invoices
        foreach (var sales in new[] { true, false })
        {
            var party = sales ? "Customer" : "Supplier";
            var partyBg = sales ? "Клиент" : "Доставчик";
            var headerKey = sales ? "SalesInvoices" : "PurchaseInvoices";
            var linesKey = sales ? "SalesInvoiceLines" : "PurchaseInvoiceLines";
            list.Add(new SheetDef
            {
                Key = headerKey, Name = sales ? "Фактури продажби" : "Фактури покупки", Reports = M,
                TitleBg = sales ? "Издадени фактури и документи (заглавна част)" : "Получени фактури и документи (заглавна част)",
                TitleEn = sales ? "Sales invoices and documents (header)" : "Purchase invoices and documents (header)",
                DescBg = "Един ред на документ. Редовете на документа са в лист „" + (sales ? "Редове продажби" : "Редове покупки") + "“ и се свързват по номер на документа + идентификатор на " + (sales ? "клиента" : "доставчика") + "." +
                         (sales ? "" : " Протоколи и митнически декларации се подават вместо фактурата на доставчика."),
                DescEn = "One row per document. Its lines are on the '" + (sales ? "Sales lines" : "Purchase lines") + "' sheet, linked by document number + " + (sales ? "customer" : "supplier") + " ID." +
                         (sales ? "" : " Protocols and customs declarations are reported instead of the supplier's invoice."),
                Columns = new[]
                {
                    C("InvoiceNo", "Номер на документа", "Document number", ColType.Text, Need.Required, 70, id: "S.I.1", xsd: "Invoice/InvoiceNo", hBg: "Както е на документа.", hEn: "As printed on the document.", sec: "Документ / Document"),
                    PartyIdCol(party + "ID", partyBg + " — идентификатор", party + " ID", Need.Required, sales ? "S.I.23" : "S.I.26", $"{party}Info/{party}ID", "Контрагент / Party",
                        "Трябва да съществува в лист „" + (sales ? "Клиенти" : "Доставчици") + "“. Отчет за продажбите (тип 81): Вашата фирма.", "Must exist in the " + (sales ? "Customers" : "Suppliers") + " sheet. Sales report (type 81): your company."),
                    C(party + "Name", partyBg + " — наименование", party + " name", ColType.Text, Need.Auto, 70, id: sales ? "S.I.24" : "S.I.27", xsd: $"{party}Info/Name", hBg: "Празно = от лист „" + (sales ? "Клиенти" : "Доставчици") + "“.", hEn: "Empty = from the master sheet.", sec: "Контрагент / Party"),
                    C("BillingStreetName", "Адрес — улица", "Billing street", ColType.Text, Need.Auto, 70, id: "S.AD.1", xsd: "AddressStructure/StreetName", hBg: "Празно = адресът от главния лист.", hEn: "Empty = the address from the master sheet.", sec: "Контрагент / Party"),
                    C("BillingNumber", "Адрес — номер", "Billing number", ColType.Text, Need.Optional, 18, id: "S.AD.2", xsd: "AddressStructure/Number", sec: "Контрагент / Party"),
                    C("BillingCity", "Адрес — населено място", "Billing city", ColType.Text, Need.Auto, 35, id: "S.AD.5", xsd: "AddressStructure/City", hBg: "Празно = от главния лист.", hEn: "Empty = from the master sheet.", sec: "Контрагент / Party"),
                    C("BillingPostalCode", "Адрес — пощенски код", "Billing postal code", ColType.Text, Need.Optional, 18, id: "S.AD.6", xsd: "AddressStructure/PostalCode", sec: "Контрагент / Party"),
                    C("BillingCountry", "Адрес — държава", "Billing country", ColType.Code, Need.Auto, 2, ListNames.Countries, "S.AD.8", "AddressStructure/Country", "Празно = от главния лист.", "Empty = from the master sheet.", sec: "Контрагент / Party"),
                    C("AccountID", "Разчетна сметка (НАП)", "Settlement account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, "S.I.4", "Invoice/AccountID",
                        sales ? "Сметката за разчети с клиента, напр. 411." : "Сметката за разчети с доставчика, напр. 401.", sales ? "Customer settlement account, e.g. 411." : "Supplier settlement account, e.g. 401.", sec: "Документ / Document"),
                    C("InvoiceDate", "Дата на документа", "Document date", ColType.Date, Need.Required, id: "S.I.8", xsd: "Invoice/InvoiceDate", sec: "Документ / Document"),
                    C("InvoiceType", "Вид документ", "Document type", ColType.Code, Need.Required, 2, ListNames.InvoiceTypes, "S.I.9", "Invoice/InvoiceType", "Напр. 01 фактура, 02 дебитно, 03 кредитно известие, 09 протокол, 81 отчет за продажбите.", "E.g. 01 invoice, 02 debit note, 03 credit note, 09 protocol, 81 sales report.", sec: "Документ / Document"),
                    C("SelfBillingIndicator", "Самофактуриране", "Self-billing", ColType.Code, Need.Auto, 1, ListNames.YesNo, "S.I.13", "Invoice/SelfBillingIndicator", "Y само при самофактуриране по чл. 113, ал. 11 ЗДДС. Празно = N.", "Y only for self-billing (art. 113(11) VAT Act). Empty = N.", "N", "Документ / Document"),
                    C("TransactionID", "Номер на статията в ГК", "GL transaction ID", ColType.Text, Need.Required, 70, id: "S.I.18", xsd: "Invoice/TransactionID", hBg: "Номерът на счетоводната статия от лист „Главна книга“.", hEn: "The entry number from the General ledger sheet.", sec: "Документ / Document"),
                    C("Period", "Период (месец)", "Period", ColType.Integer, Need.Optional, id: "S.I.6", xsd: "Invoice/Period", sec: "Документ / Document"),
                    C("PeriodYear", "Година", "Period year", ColType.Integer, Need.Optional, id: "S.I.7", xsd: "Invoice/PeriodYear", sec: "Документ / Document"),
                    C("GLPostingDate", "Дата на осчетоводяване", "GL posting date", ColType.Date, Need.Optional, id: "S.I.15", xsd: "Invoice/GLPostingDate", sec: "Документ / Document"),
                    C("BranchStoreNumber", "Обект / клон", "Branch / store", ColType.Text, Need.Optional, 35, id: "S.I.5", xsd: "Invoice/BranchStoreNumber", sec: "Документ / Document"),
                    C("PaymentTerms", "Условия на плащане", "Payment terms", ColType.Text, Need.Optional, 70, id: "S.I.12", xsd: "Invoice/PaymentTerms", sec: "Документ / Document"),
                    C("SourceID", "Въведено от", "Entered by", ColType.Text, Need.Optional, 35, id: "S.I.14", xsd: "Invoice/SourceID", sec: "Документ / Document"),
                    C("BatchID", "Пакет", "Batch ID", ColType.Text, Need.Optional, 35, id: "S.I.16", xsd: "Invoice/BatchID", sec: "Документ / Document"),
                    C("SystemID", "Системен номер", "System ID", ColType.Text, Need.Optional, 35, id: "S.I.17", xsd: "Invoice/SystemID", sec: "Документ / Document"),
                    C("ReceiptNumbers", "Номера на касови бележки", "Receipt numbers", ColType.Text, Need.Optional, 256, id: "S.I.19", xsd: "Invoice/ReceiptNumbers", sec: "Документ / Document"),
                    C("SettlementAmount", "Платено в периода (EUR)", "Settled in period (EUR)", ColType.Money, Need.Optional, id: "S.I.61", xsd: "InvoiceSettlement/SettlementAmount", hBg: "Само плащания в същия отчетен период.", hEn: "Only payments made in the same reporting period.", sec: "Плащане / Settlement"),
                    C("SettlementDate", "Дата на плащане", "Settlement date", ColType.Date, Need.Optional, id: "S.I.62", xsd: "InvoiceSettlement/SettlementDate", sec: "Плащане / Settlement"),
                    C("PaymentMechanism", "Механизъм на плащане", "Payment mechanism", ColType.Code, Need.Optional, 9, ListNames.PaymentMechanisms, "S.I.63", "InvoiceSettlement/PaymentMechanism", sec: "Плащане / Settlement"),
                    C("SettlementDiscount", "Отстъпка", "Settlement discount", ColType.Text, Need.Optional, 35, id: "S.I.60", xsd: "InvoiceSettlement/SettlementDiscount", sec: "Плащане / Settlement"),
                    C("NetTotal", "Обща сума без данъци (EUR)", "Net total (EUR)", ColType.Money, Need.Optional, id: "S.I.66", xsd: "InvoiceDocumentTotals/NetTotal", hBg: "Незадължително. Попълнете заедно с „Обща сума с данъци“.", hEn: "Optional. Fill together with the gross total.", sec: "Суми / Totals"),
                    C("GrossTotal", "Обща сума с данъци (EUR)", "Gross total (EUR)", ColType.Money, Need.Optional, id: "S.I.67", xsd: "InvoiceDocumentTotals/GrossTotal", sec: "Суми / Totals"),
                    C("ShippingCostsAmountTotal", "Общо транспортни разходи (EUR)", "Shipping costs total (EUR)", ColType.Money, Need.Optional, id: "S.I.65", xsd: "InvoiceDocumentTotals/ShippingCostsAmountTotal", sec: "Суми / Totals"),
                },
            });

            list.Add(new SheetDef
            {
                Key = linesKey, Name = sales ? "Редове продажби" : "Редове покупки", Reports = M,
                TitleBg = sales ? "Редове на издадените документи" : "Редове на получените документи",
                TitleEn = sales ? "Sales invoice lines" : "Purchase invoice lines",
                DescBg = "Един ред за всеки ред от документа. Свързва се със заглавната част по номер на документа и идентификатор на " + (sales ? "клиента" : "доставчика") + ". Код на продукт „0“ — за разходи, ДМА, гориво от външни обекти и отчети за продажби.",
                DescEn = "One row per document line, linked to the header by document number and " + (sales ? "customer" : "supplier") + " ID. Product code \"0\" — for expenses, fixed assets, fuel from external stations and sales reports.",
                Columns = new[]
                {
                    C("InvoiceNo", "Номер на документа", "Document number", ColType.Text, Need.Required, 70, id: "S.I.1", xsd: "Invoice/InvoiceNo", sec: "Връзка / Link"),
                    C(party + "ID", partyBg + " — идентификатор", party + " ID", ColType.Text, Need.Conditional, 35, id: sales ? "S.I.23" : "S.I.26", xsd: $"{party}Info/{party}ID",
                        hBg: "Задължително, ако един и същ номер на документ се среща при различни контрагенти.", hEn: "Required when the same document number exists for different parties.", sec: "Връзка / Link"),
                    C("LineNumber", "Ред №", "Line number", ColType.Text, Need.Auto, 18, id: "S.I.29", xsd: "InvoiceLine/LineNumber", hBg: "Празно = номерира се автоматично.", hEn: "Empty = numbered automatically.", sec: "Ред / Line"),
                    C("AccountID", "Кореспондираща сметка (НАП)", "Corresponding account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, "S.I.30", "InvoiceLine/AccountID",
                        sales ? "Приходна/балансова сметка по статията, напр. 702, 703, 4532." : "Разходна/балансова сметка по статията, напр. 302, 304, 602, 4531.",
                        sales ? "Revenue/balance account of the entry, e.g. 702, 703, 4532." : "Expense/balance account of the entry, e.g. 302, 304, 602, 4531.", sec: "Ред / Line"),
                    C("ProductCode", "Код на продукта", "Product code", ColType.Text, Need.Required, 70, id: "S.I.36", xsd: "InvoiceLine/ProductCode", hBg: "Ваш код от лист „Продукти“ или 0.", hEn: "Your code from the Products sheet, or 0.", sec: "Ред / Line"),
                    C("ProductDescription", "Наименование на продукта", "Product description", ColType.Text, Need.Optional, 256, id: "S.I.37", xsd: "InvoiceLine/ProductDescription", sec: "Ред / Line"),
                    C("GoodsServicesID", "Стока / услуга", "Goods / services", ColType.Code, Need.Optional, 2, ListNames.GoodsServices, "S.I.35", "InvoiceLine/GoodsServicesID", sec: "Ред / Line"),
                    C("Quantity", "Количество", "Quantity", ColType.Quantity, Need.Required, id: "S.I.39", xsd: "InvoiceLine/Quantity", sec: "Ред / Line"),
                    C("InvoiceUOM", "Мерна единица", "Unit of measure", ColType.Code, Need.Optional, 9, ListNames.UnitsOfMeasure, "S.I.40", "InvoiceLine/InvoiceUOM", sec: "Ред / Line"),
                    C("UOMToUOMBaseConversionFactor", "Коефициент към основна ед.", "Factor to base unit", ColType.Decimal, Need.Optional, id: "S.I.41", xsd: "InvoiceLine/UOMToUOMBaseConversionFactor", hBg: "Само ако мерната единица е различна от основната.", hEn: "Only when the unit differs from the base unit.", sec: "Ред / Line"),
                    C("UnitPrice", "Единична цена (EUR)", "Unit price (EUR)", ColType.Money, Need.Required, id: "S.I.42", xsd: "InvoiceLine/UnitPrice", sec: "Ред / Line"),
                    C("TaxPointDate", "Дата на данъчното събитие", "Tax point date", ColType.Date, Need.Auto, id: "S.I.43", xsd: "InvoiceLine/TaxPointDate", hBg: "Празно = датата на документа.", hEn: "Empty = the document date.", sec: "Ред / Line"),
                    C("Description", "Описание на реда", "Line description", ColType.Text, Need.Auto, 256, id: "S.I.45", xsd: "InvoiceLine/Description", hBg: "Празно = наименованието на продукта.", hEn: "Empty = the product description.", sec: "Ред / Line"),
                    C("InvoiceLineAmount", "Стойност без данъци (EUR)", "Line amount excl. tax (EUR)", ColType.Money, Need.Required, id: "S.I.46", xsd: "InvoiceLine/InvoiceLineAmount", hBg: "Данъчната основа на реда. Намаление: отрицателна сума с D или положителна с C.", hEn: "Tax base of the line. Decrease: negative amount with D, or positive amount with C.", sec: "Суми / Amounts"),
                    C("DebitCreditIndicator", "Индикатор Д/К", "Debit/credit indicator", ColType.Code, Need.Auto, 1, ListNames.DebitCredit, "S.I.47", "InvoiceLine/DebitCreditIndicator",
                        "D — редът увеличава вземането/задължението (или намаление с отрицателна сума); C — намаление с положителна сума. Празно = D (C за кредитно известие с положителна сума).",
                        "D = increases the receivable/payable (or a decrease shown as a negative amount); C = a decrease shown as a positive amount. Empty = D (C for a credit note with a positive amount).", sec: "Суми / Amounts"),
                    C("CurrencyCode", "Валута", "Currency", ColType.Code, Need.Auto, 3, ListNames.Currencies, "S.AM.2", "AmountStructure/CurrencyCode", "Празно = EUR.", "Empty = EUR.", "EUR", "Суми / Amounts"),
                    C("CurrencyAmount", "Сума във валута", "Currency amount", ColType.Money, Need.Auto, id: "S.AM.3", xsd: "AmountStructure/CurrencyAmount", hBg: "Празно = сумата в EUR.", hEn: "Empty = the EUR amount.", sec: "Суми / Amounts"),
                    C("ExchangeRate", "Курс", "Exchange rate", ColType.Rate, Need.Optional, id: "S.AM.4", xsd: "AmountStructure/ExchangeRate", sec: "Суми / Amounts"),
                    C("ShippingCostsAmount", "Транспортни разходи (EUR)", "Shipping costs (EUR)", ColType.Money, Need.Optional, id: "S.I.48", xsd: "InvoiceLine/ShippingCostsAmount", sec: "Суми / Amounts"),
                }.Concat(TaxCols(Need.Required, "Данък / Tax", withExemption: true)).Concat(new[]
                {
                    C("CreditNoteReference", "Към документ №", "Credit note reference", ColType.Text, Need.Optional, 35, id: "S.I.58", xsd: "CreditNote/Reference", hBg: "За кредитни/дебитни известия — номерът на основния документ.", hEn: "For credit/debit notes — the number of the original document.", sec: "Други / Other"),
                    C("CreditNoteReason", "Основание за известието", "Credit note reason", ColType.Text, Need.Optional, 256, id: "S.I.59", xsd: "CreditNote/Reason", sec: "Други / Other"),
                    C("DeliveryDate", "Дата на доставка", "Delivery date", ColType.Date, Need.Optional, id: "S.I.53", xsd: "Delivery/DeliveryDate", hBg: "Или период на доставка (от–до).", hEn: "Or a delivery period (from–to).", sec: "Други / Other"),
                    C("DeliveryFromDate", "Доставка от", "Delivery from", ColType.Date, Need.Optional, id: "S.I.55", xsd: "DeliveryPeriod/FromDate", sec: "Други / Other"),
                    C("DeliveryToDate", "Доставка до", "Delivery to", ColType.Date, Need.Optional, id: "S.I.56", xsd: "DeliveryPeriod/ToDate", sec: "Други / Other"),
                    C("OrderNumber", "Номер на поръчка", "Order number", ColType.Text, Need.Optional, 70, id: "S.I.50", xsd: "OrderReferences/OriginatingON", sec: "Други / Other"),
                    C("OrderDate", "Дата на поръчка", "Order date", ColType.Date, Need.Optional, id: "S.I.51", xsd: "OrderReferences/OrderDate", sec: "Други / Other"),
                }).Concat(AnalysisCols("Други / Other")).ToList(),
            });
        }

        // ---------------- Payments
        list.Add(new SheetDef
        {
            Key = "Payments", Name = "Плащания", Reports = M,
            TitleBg = "Плащания (заглавна част)", TitleEn = "Payments (header)",
            DescBg = "Плащания, свързани с вземания/задължения от/към контрагенти. Отделно плащане за всеки начин на плащане. Не се подават: преводи между собствени сметки, обмяна на валута, аванси на подотчетни лица.",
            DescEn = "Payments related to receivables/payables with counterparties, one payment per payment method. Not reported: transfers between own accounts, currency exchange, cash advances to employees.",
            Columns = new[]
            {
                C("PaymentRefNo", "Номер на плащането", "Payment reference", ColType.Text, Need.Required, 35, id: "SD.P.5", xsd: "Payment/PaymentRefNo", sec: "Плащане / Payment"),
                C("TransactionID", "Номер на статията в ГК", "GL transaction ID", ColType.Text, Need.Required, 70, id: "SD.P.8", xsd: "Payment/TransactionID", hBg: "Номерът на счетоводната статия от лист „Главна книга“.", hEn: "The entry number from the General ledger sheet.", sec: "Плащане / Payment"),
                C("TransactionDate", "Дата", "Date", ColType.Date, Need.Required, id: "SD.P.9", xsd: "Payment/TransactionDate", sec: "Плащане / Payment"),
                C("PaymentMethod", "Начин на плащане", "Payment method", ColType.Code, Need.Required, 2, ListNames.PaymentMethods, "SD.P.10", "Payment/PaymentMethod", "01 в брой, 02 прихващане, 03 безкасово.", "01 cash, 02 offset, 03 non-cash.", sec: "Плащане / Payment"),
                C("Description", "Описание", "Description", ColType.Text, Need.Required, 256, id: "SD.P.11", xsd: "Payment/Description", sec: "Плащане / Payment"),
                C("Period", "Период (месец)", "Period", ColType.Integer, Need.Optional, id: "SD.P.6", xsd: "Payment/Period", sec: "Плащане / Payment"),
                C("PeriodYear", "Година", "Period year", ColType.Integer, Need.Optional, id: "SD.P.7", xsd: "Payment/PeriodYear", sec: "Плащане / Payment"),
                C("BatchID", "Пакет", "Batch ID", ColType.Text, Need.Optional, 35, id: "SD.P.12", xsd: "Payment/BatchID", sec: "Плащане / Payment"),
                C("SystemID", "Системен номер", "System ID", ColType.Text, Need.Optional, 35, id: "SD.P.13", xsd: "Payment/SystemID", sec: "Плащане / Payment"),
                C("SourceID", "Въведено от", "Entered by", ColType.Text, Need.Optional, 35, id: "SD.P.14", xsd: "Payment/SourceID", sec: "Плащане / Payment"),
                C("PaymentMechanism", "Механизъм на плащане", "Payment mechanism", ColType.Code, Need.Optional, 9, ListNames.PaymentMechanisms, "SD.P.32", "PaymentSettlement/PaymentMechanism", "Напр. 10 в брой, 42 по банкова сметка, 48 карта, 97 прихващане, 99 подотчетни лица.", "E.g. 10 cash, 42 bank account, 48 card, 97 offset, 99 accountable persons.", sec: "Уреждане / Settlement"),
                C("SettlementAmount", "Сума на уреждане (EUR)", "Settlement amount (EUR)", ColType.Money, Need.Optional, id: "SD.P.30", xsd: "PaymentSettlement/SettlementAmount", sec: "Уреждане / Settlement"),
                C("SettlementDate", "Дата на уреждане", "Settlement date", ColType.Date, Need.Optional, id: "SD.P.31", xsd: "PaymentSettlement/SettlementDate", sec: "Уреждане / Settlement"),
                C("SettlementDiscount", "Отстъпка", "Settlement discount", ColType.Text, Need.Optional, 35, id: "SD.P.29", xsd: "PaymentSettlement/SettlementDiscount", sec: "Уреждане / Settlement"),
                C("NetTotal", "Сума без данъци (EUR)", "Net total (EUR)", ColType.Money, Need.Optional, id: "SD.P.34", xsd: "PaymentDocumentTotals/NetTotal", sec: "Суми / Totals"),
                C("GrossTotal", "Сума с данъци (EUR)", "Gross total (EUR)", ColType.Money, Need.Optional, id: "SD.P.35", xsd: "PaymentDocumentTotals/GrossTotal", hBg: "Незадължително.", hEn: "Optional.", sec: "Суми / Totals"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "PaymentLines", Name = "Редове плащания", Reports = M,
            TitleBg = "Редове на плащанията", TitleEn = "Payment lines",
            DescBg = "Сметката на реда е разчетната сметка с контрагента (411, 401, 422…), не банковата. D — входящи средства, C — изходящи. Прихващане: един ред за вземането и един за задължението.",
            DescEn = "The line account is the counterparty settlement account (411, 401, 422…), not the bank account. D = money in, C = money out. Offsets: one line for the receivable and one for the payable.",
            Columns = new[]
            {
                C("PaymentRefNo", "Номер на плащането", "Payment reference", ColType.Text, Need.Required, 35, id: "SD.P.5", xsd: "Payment/PaymentRefNo", sec: "Връзка / Link"),
                C("LineNumber", "Ред №", "Line number", ColType.Text, Need.Auto, 18, id: "SD.P.18", xsd: "PaymentLine/LineNumber", hBg: "Празно = номерира се автоматично.", hEn: "Empty = numbered automatically.", sec: "Ред / Line"),
                C("SourceDocumentID", "Към документ №", "Source document", ColType.Text, Need.Optional, 35, id: "SD.P.19", xsd: "PaymentLine/SourceDocumentID", hBg: "Номерът на фактурата, която се плаща.", hEn: "Number of the invoice being paid.", sec: "Ред / Line"),
                C("AccountID", "Разчетна сметка (НАП)", "Settlement account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, "SD.P.20", "PaymentLine/AccountID", "Напр. 411, 401, 422.", "E.g. 411, 401, 422.", sec: "Ред / Line"),
                PartyIdCol("CustomerID", "Клиент", "Customer ID", Need.Auto, "SD.P.22", "PaymentLine/CustomerID", "Ред / Line", "Празно: ако е попълнен доставчик → 0; без контрагент → Вашата фирма.", "Empty: if a supplier is given → 0; with no party → your company."),
                PartyIdCol("SupplierID", "Доставчик", "Supplier ID", Need.Auto, "SD.P.23", "PaymentLine/SupplierID", "Ред / Line"),
                C("Description", "Описание", "Description", ColType.Text, Need.Optional, 256, id: "SD.P.25", xsd: "PaymentLine/Description", sec: "Ред / Line"),
                C("TaxPointDate", "Дата на данъчното събитие", "Tax point date", ColType.Date, Need.Optional, id: "SD.P.24", xsd: "PaymentLine/TaxPointDate", sec: "Ред / Line"),
                C("DebitCreditIndicator", "Индикатор Д/К", "Debit/credit indicator", ColType.Code, Need.Required, 1, ListNames.DebitCredit, "SD.P.26", "PaymentLine/DebitCreditIndicator", "D — входящи парични средства, C — изходящи.", "D = money in, C = money out.", sec: "Суми / Amounts"),
                C("PaymentLineAmount", "Сума (EUR)", "Amount (EUR)", ColType.Money, Need.Required, id: "SD.P.27", xsd: "PaymentLine/PaymentLineAmount", hBg: "Знакът следва счетоводното записване (сторно — отрицателна сума).", hEn: "The sign follows the GL posting (reversal = negative).", sec: "Суми / Amounts"),
                C("CurrencyCode", "Валута", "Currency", ColType.Code, Need.Auto, 3, ListNames.Currencies, "S.AM.2", "AmountStructure/CurrencyCode", "Празно = EUR.", "Empty = EUR.", "EUR", "Суми / Amounts"),
                C("CurrencyAmount", "Сума във валута", "Currency amount", ColType.Money, Need.Auto, id: "S.AM.3", xsd: "AmountStructure/CurrencyAmount", hBg: "Празно = сумата в EUR.", hEn: "Empty = the EUR amount.", sec: "Суми / Amounts"),
                C("ExchangeRate", "Курс", "Exchange rate", ColType.Rate, Need.Optional, id: "S.AM.4", xsd: "AmountStructure/ExchangeRate", sec: "Суми / Amounts"),
            }.Concat(TaxCols(Need.Optional, "Данък / Tax", withExemption: false)).Concat(AnalysisCols("Други / Other")).ToList(),
        });

        // ---------------- Stock movements
        list.Add(new SheetDef
        {
            Key = "StockMovements", Name = "Складови движения", Reports = D,
            TitleBg = "Складови движения (заглавна част)", TitleEn = "Stock movements (header)",
            DescBg = "Един ред за всяко движение (документ). Редовете са в лист „Редове движения“, свързани по номер на движението.",
            DescEn = "One row per movement (document). Its lines are on the 'Movement lines' sheet, linked by the movement reference.",
            Columns = new[]
            {
                C("MovementReference", "Номер на движението", "Movement reference", ColType.Text, Need.Required, 35, id: "SD.MG.5", xsd: "StockMovement/MovementReference", hBg: "Уникален номер от Вашата система.", hEn: "Unique number from your system."),
                C("MovementDate", "Дата на документа", "Document date", ColType.Date, Need.Required, id: "SD.MG.6", xsd: "StockMovement/MovementDate"),
                C("MovementType", "Вид движение", "Movement type", ColType.Code, Need.Required, 9, ListNames.StockMovementTypes, "SD.MG.10", "StockMovement/MovementType"),
                C("DocumentType", "Вид документ", "Document type", ColType.Text, Need.Required, 35, id: "SD.MG.15", xsd: "DocumentReference/DocumentType", hBg: "Както е във Вашата система, напр. Стокова разписка.", hEn: "As in your system, e.g. Goods receipt note."),
                C("DocumentNumber", "Номер на документа", "Document number", ColType.Text, Need.Required, 35, id: "SD.MG.16", xsd: "DocumentReference/DocumentNumber"),
                C("DocumentLine", "Ред от документа", "Document line", ColType.Text, Need.Optional, 18, id: "SD.MG.17", xsd: "DocumentReference/DocumentLine"),
                C("SourceID", "Въведено от", "Entered by", ColType.Text, Need.Required, 35, id: "SD.MG.11", xsd: "StockMovement/SourceID"),
                C("SystemID", "Системен номер", "System ID", ColType.Text, Need.Auto, 35, id: "SD.MG.12", xsd: "StockMovement/SystemID", hBg: "Празно = номерът на движението.", hEn: "Empty = the movement reference."),
                C("MovementPostingDate", "Дата на осчетоводяване", "Posting date", ColType.Date, Need.Optional, id: "SD.MG.7", xsd: "StockMovement/MovementPostingDate"),
                C("MovementPostingTime", "Час на осчетоводяване", "Posting time", ColType.Time, Need.Optional, id: "SD.MG.8", xsd: "StockMovement/MovementPostingTime"),
                C("TaxPointDate", "Дата на доставката", "Tax point date", ColType.Date, Need.Optional, id: "SD.MG.9", xsd: "StockMovement/TaxPointDate"),
            },
        });

        list.Add(new SheetDef
        {
            Key = "StockMovementLines", Name = "Редове движения", Reports = D,
            TitleBg = "Редове на складовите движения", TitleEn = "Stock movement lines",
            DescBg = "Входящите количества са положителни (+), изходящите — отрицателни (−).",
            DescEn = "Incoming quantities are positive (+), outgoing quantities negative (−).",
            Columns = new[]
            {
                C("MovementReference", "Номер на движението", "Movement reference", ColType.Text, Need.Required, 35, id: "SD.MG.5", xsd: "StockMovement/MovementReference", sec: "Връзка / Link"),
                C("LineNumber", "Ред №", "Line number", ColType.Text, Need.Auto, 18, id: "SD.MG.18", xsd: "StockMovementLine/LineNumber", hBg: "Празно = номерира се автоматично.", hEn: "Empty = numbered automatically.", sec: "Ред / Line"),
                C("ProductCode", "Код на продукта", "Product code", ColType.Text, Need.Required, 70, id: "SD.MG.25", xsd: "StockMovementLine/ProductCode", sec: "Ред / Line"),
                C("StockAccountNo", "Партида / сериен №", "Batch / serial no.", ColType.Text, Need.Optional, 70, id: "SD.MG.26", xsd: "StockMovementLine/StockAccountNo", sec: "Ред / Line"),
                C("Quantity", "Количество (+/−)", "Quantity (+/−)", ColType.Quantity, Need.Required, id: "SD.MG.27", xsd: "StockMovementLine/Quantity", sec: "Ред / Line"),
                C("UnitOfMeasure", "Мерна единица", "Unit of measure", ColType.Code, Need.Required, 9, ListNames.UnitsOfMeasure, "SD.MG.28", "StockMovementLine/UnitOfMeasure", sec: "Ред / Line"),
                C("UOMToUOMPhysicalStockConversionFactor", "Коефициент към ед. на наличността", "Factor to stock unit", ColType.Decimal, Need.Auto, id: "SD.MG.29", xsd: "StockMovementLine/UOMToUOMPhysicalStockConversionFactor", hBg: "Празно = 1.", hEn: "Empty = 1.", def: "1", sec: "Ред / Line"),
                C("BookValue", "Стойност по ГК (EUR)", "Book value (EUR)", ColType.Money, Need.Required, id: "SD.MG.30", xsd: "StockMovementLine/BookValue", sec: "Ред / Line"),
                C("MovementSubType", "Подвид на движението", "Movement subtype", ColType.Text, Need.Auto, 35, id: "SD.MG.31", xsd: "StockMovementLine/MovementSubType", hBg: "Видът движение според Вашата система. Празно = видът от заглавната част.", hEn: "Movement kind as in your system. Empty = the header movement type.", sec: "Ред / Line"),
                C("AccountID", "Сметка (НАП)", "Account (NRA)", ColType.Code, Need.Required, 5, ListNames.Accounts, "SD.MG.19", "StockMovementLine/AccountID", "Напр. 302, 304.", "E.g. 302, 304.", sec: "Ред / Line"),
                C("TransactionID", "Номер на статията в ГК", "GL transaction ID", ColType.Text, Need.Required, 70, id: "SD.MG.20", xsd: "StockMovementLine/TransactionID", sec: "Ред / Line"),
                PartyIdCol("CustomerID", "Клиент", "Customer ID", Need.Auto, "SD.MG.21", "StockMovementLine/CustomerID", "Ред / Line", "Празно: ако е попълнен доставчик → 0; без контрагент → Вашата фирма.", "Empty: if a supplier is given → 0; with no party → your company."),
                PartyIdCol("SupplierID", "Доставчик", "Supplier ID", Need.Auto, "SD.MG.22", "StockMovementLine/SupplierID", "Ред / Line"),
                C("MovementComments", "Коментар", "Comments", ColType.Text, Need.Optional, 256, id: "SD.MG.32", xsd: "StockMovementLine/MovementComments", sec: "Ред / Line"),
            }.Concat(TaxCols(Need.Optional, "Данък / Tax", withExemption: false)).ToList(),
        });

        list.Add(new SheetDef
        {
            Key = "AssetTransactions", Name = "Транзакции с активи", Reports = A,
            TitleBg = "Транзакции с дълготрайни активи през годината", TitleEn = "Fixed asset transactions in the year",
            DescBg = "Всяко движение на ДМА/ДНМА през годината (придобиване, амортизация, продажба, брак…). Балансовата стойност е тази след транзакцията.",
            DescEn = "Every fixed-asset movement in the year (acquisition, depreciation, sale, scrapping…). Book value is the value after the transaction.",
            Columns = new[]
            {
                C("AssetTransactionID", "Номер на транзакцията", "Asset transaction ID", ColType.Text, Need.Required, 70, id: "SD.AT.3", xsd: "AssetTransaction/AssetTransactionID", sec: "Транзакция / Transaction"),
                C("AssetID", "Инвентарен номер", "Asset ID", ColType.Text, Need.Required, 35, id: "SD.AT.4", xsd: "AssetTransaction/AssetID", hBg: "Трябва да съществува в лист „Активи“.", hEn: "Must exist in the Assets sheet.", sec: "Транзакция / Transaction"),
                C("AssetTransactionType", "Вид транзакция", "Transaction type", ColType.Code, Need.Required, 9, ListNames.AssetMovementTypes, "SD.AT.5", "AssetTransaction/AssetTransactionType", sec: "Транзакция / Transaction"),
                C("Description", "Описание", "Description", ColType.Text, Need.Optional, 256, id: "SD.AT.6", xsd: "AssetTransaction/Description", sec: "Транзакция / Transaction"),
                C("AssetTransactionDate", "Дата", "Date", ColType.Date, Need.Required, id: "SD.AT.7", xsd: "AssetTransaction/AssetTransactionDate", sec: "Транзакция / Transaction"),
                C("TransactionID", "Номер на статията в ГК", "GL transaction ID", ColType.Text, Need.Required, 70, id: "SD.AT.9", xsd: "AssetTransaction/TransactionID", sec: "Транзакция / Transaction"),
                C("CounterpartyName", "Контрагент — наименование", "Counterparty name", ColType.Text, Need.Optional, 70, id: "SD.AT.11", xsd: "AssetSupplierCustomer/SupplierCustomerName", hBg: "Незадължително; ако се попълни — попълнете идентификатор, населено място и държава.", hEn: "Optional; if given, also give the ID, city and country.", sec: "Контрагент / Counterparty"),
                PartyIdCol("CounterpartyID", "Контрагент — идентификатор", "Counterparty ID", Need.Conditional, "SD.AT.12", "AssetSupplierCustomer/SupplierCustomerID", "Контрагент / Counterparty"),
                C("CounterpartyStreetName", "Контрагент — улица", "Counterparty street", ColType.Text, Need.Optional, 70, id: "S.AD.1", xsd: "AddressStructure/StreetName", sec: "Контрагент / Counterparty"),
                C("CounterpartyNumber", "Контрагент — номер", "Counterparty number", ColType.Text, Need.Optional, 18, id: "S.AD.2", xsd: "AddressStructure/Number", sec: "Контрагент / Counterparty"),
                C("CounterpartyCity", "Контрагент — населено място", "Counterparty city", ColType.Text, Need.Conditional, 35, id: "S.AD.5", xsd: "AddressStructure/City", sec: "Контрагент / Counterparty"),
                C("CounterpartyPostalCode", "Контрагент — пощенски код", "Counterparty postal code", ColType.Text, Need.Optional, 18, id: "S.AD.6", xsd: "AddressStructure/PostalCode", sec: "Контрагент / Counterparty"),
                C("CounterpartyRegion", "Контрагент — област", "Counterparty region", ColType.Code, Need.Optional, 35, ListNames.Regions, "S.AD.7", "AddressStructure/Region", "Код по ISO 3166-2:BG, напр. BG-22.", "ISO 3166-2:BG code, e.g. BG-22.", sec: "Контрагент / Counterparty"),
                C("CounterpartyCountry", "Контрагент — държава", "Counterparty country", ColType.Code, Need.Conditional, 2, ListNames.Countries, "S.AD.8", "AddressStructure/Country", sec: "Контрагент / Counterparty"),
                C("AssetValuationType", "Вид оценка", "Valuation type", ColType.Text, Need.Optional, 35, id: "SD.AT.15", xsd: "AssetTransactionValuation/AssetValuationType", sec: "Стойности / Values"),
                C("AcquisitionAndProductionCostsOnTransaction", "Стойност на придобиване", "Acquisition cost", ColType.Money, Need.Optional, id: "SD.AT.16", xsd: "AssetTransactionValuation/AcquisitionAndProductionCostsOnTransaction", sec: "Стойности / Values"),
                C("BookValueOnTransaction", "Балансова стойност след транзакцията", "Book value after transaction", ColType.Money, Need.Required, id: "SD.AT.17", xsd: "AssetTransactionValuation/BookValueOnTransaction", sec: "Стойности / Values"),
                C("AssetTransactionAmount", "Сума на транзакцията", "Transaction amount", ColType.Money, Need.Required, id: "SD.AT.18", xsd: "AssetTransactionValuation/AssetTransactionAmount", sec: "Стойности / Values"),
            },
        });

        return list;
    }

    /// <summary>All dropdown lists: nomenclatures from the reference data plus the fixed XSD lists.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<CodeItem>> AllLists(ReferenceData reference)
    {
        var d = new Dictionary<string, IReadOnlyList<CodeItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in reference.Lists) d[kv.Key] = kv.Value;
        foreach (var kv in FixedLists.All) d[kv.Key] = kv.Value;
        return d;
    }
}
