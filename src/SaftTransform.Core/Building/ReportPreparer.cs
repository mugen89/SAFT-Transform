using System.Text.RegularExpressions;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Building;

public sealed class PrepareOptions
{
    /// <summary>S.H.5 when the file does not give one.</summary>
    public string? SoftwareCompanyName { get; set; }
    /// <summary>S.H.6 when the file does not give one.</summary>
    public string? SoftwareID { get; set; }
    /// <summary>S.H.7 when the file does not give one.</summary>
    public string? SoftwareVersion { get; set; }
    /// <summary>Adds the NRA zero structure (FAQ IV.2.6) to mandatory sections without data.</summary>
    public bool EmptySectionPlaceholders { get; set; } = true;
    /// <summary>Adds every tax code / unit / movement type used in the file to the lookup tables.</summary>
    public bool CompleteLookupTables { get; set; } = true;
    public DateOnly Today { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    public static string DefaultSoftwareCompany => "SAF-T Transform";
    public static string DefaultSoftwareId => "SAF-T Transform (BG)";
    public static string DefaultSoftwareVersion =>
        typeof(PrepareOptions).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
}

/// <summary>
/// Fills in everything that can be derived (defaults, party IDs, dates, numbering, lookup tables,
/// NRA fillers and empty-section placeholders) before validation. Every change is reported as Info.
/// </summary>
public static class ReportPreparer
{
    /// <summary>Marker value of AccountID used by NRA in zero structures of empty sections.</summary>
    public const string PlaceholderAccount = "998";

    public static readonly DateOnly PlaceholderDate = new(1900, 1, 1);

    private static readonly string[] CreditNoteTypes = { "03", "13", "23" };
    private static readonly string[] SalesReportTypes = { "81", "82" };

    public static void Prepare(AuditFile f, ReferenceData reference, PrepareOptions options, IssueList issues)
    {
        var p = new Run(f, reference, options, issues);
        p.Header();
        p.MasterData();
        switch (f.ReportType)
        {
            case ReportType.Monthly:
                p.GeneralLedger();
                p.CorrespondingAccounts();
                p.Invoices(f.SourceDocuments.SalesInvoices, sales: true);
                p.Invoices(f.SourceDocuments.PurchaseInvoices, sales: false);
                p.Payments();
                break;
            case ReportType.OnDemand:
                p.Movements();
                break;
            case ReportType.Annual:
                p.Assets();
                break;
        }
        if (options.CompleteLookupTables) p.LookupTables();
        if (options.EmptySectionPlaceholders) p.Placeholders();
        p.Flush();
    }

    /// <summary>True for the zero structures added for empty sections (they are skipped by most validation rules).</summary>
    public static bool IsPlaceholder(string? sourceRef) => sourceRef == PlaceholderRef;

    public const string PlaceholderRef = "(placeholder)";

    private sealed class Run
    {
        private readonly AuditFile _f;
        private readonly ReferenceData _r;
        private readonly PrepareOptions _o;
        private readonly IssueList _issues;
        private readonly string _own;
        private readonly Dictionary<string, (int Count, string Bg, string En, string? FirstRef)> _counts = new();

        public Run(AuditFile f, ReferenceData r, PrepareOptions o, IssueList issues)
        {
            _f = f;
            _r = r;
            _o = o;
            _issues = issues;
            var eik = NormalizeEik(f.Header.Company.RegistrationNumber);
            _own = string.IsNullOrEmpty(eik) ? "10" : PartyId.FromEik(eik);
        }

        /// <summary>Counts an automatic change; one Info per kind of change is reported at the end.</summary>
        private void Note(string code, string bg, string en, string? sourceRef = null)
        {
            if (_counts.TryGetValue(code, out var c)) _counts[code] = (c.Count + 1, c.Bg, c.En, c.FirstRef);
            else _counts[code] = (1, bg, en, sourceRef);
        }

        public void Flush()
        {
            foreach (var (code, c) in _counts)
                _issues.Info(code, c.Count > 1 ? $"{c.Bg} ({c.Count} пъти)" : c.Bg, c.Count > 1 ? $"{c.En} ({c.Count} times)" : c.En,
                    c.Count > 1 ? null : c.FirstRef);
        }

        private static string? NormalizeEik(string? v)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            var s = v.Trim().Replace(" ", "");
            if (s.StartsWith("BG", StringComparison.OrdinalIgnoreCase) && s.Length is 11 or 15 && s[2..].All(char.IsAsciiDigit)) s = s[2..];
            return s;
        }

        // ------------------------------------------------------------------ header

        public void Header()
        {
            var h = _f.Header;
            var type = _f.ReportType;
            if (!string.Equals(h.HeaderComment, type.HeaderComment(), StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(h.HeaderComment) && ReportTypeExtensions.FromHeaderComment(h.HeaderComment) != type)
                    _issues.Warning("PRE-HC", $"Вид на файла „{h.HeaderComment}“ е заменен с „{type.HeaderComment()}“.",
                        $"File type '{h.HeaderComment}' was replaced by '{type.HeaderComment()}'.");
                h.HeaderComment = type.HeaderComment();
            }
            if (string.IsNullOrWhiteSpace(h.AuditFileVersion)) h.AuditFileVersion = "1.0.3";
            if (string.IsNullOrWhiteSpace(h.AuditFileCountry)) h.AuditFileCountry = "BG";
            if (string.IsNullOrWhiteSpace(h.DefaultCurrencyCode)) h.DefaultCurrencyCode = "EUR";
            if (string.IsNullOrWhiteSpace(h.TaxAccountingBasis)) h.TaxAccountingBasis = "A";
            if (h.AuditFileDateCreated is null)
            {
                h.AuditFileDateCreated = _o.Today;
                Note("PRE-DATE", "Дата на създаване на файла: днешна дата.", "File creation date set to today.");
            }
            if (string.IsNullOrWhiteSpace(h.SoftwareCompanyName))
            {
                h.SoftwareCompanyName = Coalesce(_o.SoftwareCompanyName, PrepareOptions.DefaultSoftwareCompany);
                h.SoftwareID = Coalesce(h.SoftwareID, _o.SoftwareID, PrepareOptions.DefaultSoftwareId);
                h.SoftwareVersion = Coalesce(h.SoftwareVersion, _o.SoftwareVersion, PrepareOptions.DefaultSoftwareVersion);
                Note("PRE-SW", $"Данни за софтуера: {h.SoftwareCompanyName} / {h.SoftwareID} {h.SoftwareVersion} (от настройките).",
                    $"Software details set to {h.SoftwareCompanyName} / {h.SoftwareID} {h.SoftwareVersion} (from settings).");
            }
            h.SoftwareID = Coalesce(h.SoftwareID, _o.SoftwareID, PrepareOptions.DefaultSoftwareId);
            h.SoftwareVersion = Coalesce(h.SoftwareVersion, _o.SoftwareVersion, PrepareOptions.DefaultSoftwareVersion);

            var co = h.Company;
            var eik = NormalizeEik(co.RegistrationNumber);
            if (eik != co.RegistrationNumber?.Trim() && eik is not null)
                Note("PRE-EIK", $"ЕИК на фирмата е подаден без префикс BG: {eik}.", $"Company EIK is reported without the BG prefix: {eik}.");
            co.RegistrationNumber = eik ?? co.RegistrationNumber;
            foreach (var a in co.Addresses) DefaultCountry(a, "Фирма");
            // A contact person with no name at all is none (ContactPerson is optional since 1.0.3); older versions of the
            // program stored an empty one with the telephone, and the file then asked for both names.
            foreach (var c in co.Contacts)
                if (c.ContactPerson is { } person && IsEmpty(person))
                    c.ContactPerson = null;
            if (co.Contacts.Count == 0)
            {
                co.Contacts.Add(new Contact());
                _issues.Warning("PRE-CONTACT", "Няма данни за контакт на фирмата (телефон / имейл). Подава се празна структура.",
                    "The company has no contact details (telephone / e-mail). An empty contact structure is submitted.", "Фирма");
            }
            foreach (var b in co.BankAccounts)
                if (b.IBANNumber is { } iban && Iban.Normalize(iban) != iban)
                {
                    b.IBANNumber = Iban.Normalize(iban);
                    Note("PRE-IBAN", "IBAN е записан без интервали и с главни букви.", "IBAN written without spaces and in upper case.", b.SourceRef);
                }

            Ownership(h.Ownership);
        }

        private static bool IsEmpty(PersonName p) =>
            new[] { p.Title, p.FirstName, p.Initials, p.LastNamePrefix, p.LastName, p.BirthName, p.Salutation }.All(string.IsNullOrWhiteSpace) &&
            p.OtherTitles.All(string.IsNullOrWhiteSpace);

        private static string Coalesce(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

        private void Ownership(Ownership o)
        {
            const string Fill = "00";
            foreach (var b in o.BeneficialOwners)
            {
                var bulgarian = !string.IsNullOrWhiteSpace(b.NameCyrillicBG) || !string.IsNullOrWhiteSpace(b.EGN);
                var foreign = !string.IsNullOrWhiteSpace(b.NameLatinForeign) || !string.IsNullOrWhiteSpace(b.CountryForeign) || !string.IsNullOrWhiteSpace(b.CountryForeignCode);
                if (bulgarian && !foreign)
                {
                    b.NameLatinForeign = Fill; b.CountryForeign = Fill; b.CountryForeignCode = Fill;
                    Note("PRE-OWN-BG", "Действителен собственик — българско лице: в полетата за чуждестранно лице се подава „00“.",
                        "Beneficial owner is Bulgarian: \"00\" is reported in the foreign-person fields.", b.SourceRef);
                }
                else if (foreign && !bulgarian)
                {
                    b.NameCyrillicBG = Fill; b.EGN = Fill;
                    Note("PRE-OWN-FR", "Действителен собственик — чуждестранно лице: в полетата за българско лице се подава „00“.",
                        "Beneficial owner is foreign: \"00\" is reported in the Bulgarian-person fields.", b.SourceRef);
                }
                b.NameCyrillicBG = Blank(b.NameCyrillicBG, Fill); b.EGN = Blank(b.EGN, Fill); b.NameLatinForeign = Blank(b.NameLatinForeign, Fill);
                b.CountryForeign = Blank(b.CountryForeign, Fill); b.CountryForeignCode = Blank(b.CountryForeignCode, Fill);
            }

            var group = o.IsPartOfGroup?.Trim();
            if (group is "1" or "2" or "5")
            {
                if (o.UltimateOwners.Any(u => HasData(u)))
                    _issues.Warning("PRE-ULT", "„Част от група“ е 1, 2 или 5 — данните за крайни предприятия майки не се подават (подава се „00“).",
                        "'Part of a group' is 1, 2 or 5 — ultimate parent data is not reported (\"00\" is submitted).", "Крайни предприятия майки");
                o.UltimateOwners.Clear();
                o.UltimateOwners.Add(new UltimateOwner { NameCyrillicBG = Fill, UICBG = Fill, NameCyrillicForeign = Fill, NameLatinForeign = Fill, CountryForeign = Fill });
                Note("PRE-ULT00", "Крайни предприятия майки: подава се „00“ (част от група = 1, 2 или 5).",
                    "Ultimate parents: \"00\" is reported (part of group = 1, 2 or 5).");
            }
            else if (group is "3" or "4")
            {
                foreach (var u in o.UltimateOwners)
                {
                    var bg = !string.IsNullOrWhiteSpace(u.NameCyrillicBG) || !string.IsNullOrWhiteSpace(u.UICBG);
                    var foreign = !string.IsNullOrWhiteSpace(u.NameCyrillicForeign) || !string.IsNullOrWhiteSpace(u.NameLatinForeign) || !string.IsNullOrWhiteSpace(u.CountryForeign);
                    if (bg && !foreign) { u.NameCyrillicForeign = Fill; u.NameLatinForeign = Fill; u.CountryForeign = Fill; }
                    else if (foreign && !bg) { u.NameCyrillicBG = Fill; u.UICBG = Fill; }
                    u.NameCyrillicBG = Blank(u.NameCyrillicBG, Fill); u.UICBG = Blank(u.UICBG, Fill); u.NameCyrillicForeign = Blank(u.NameCyrillicForeign, Fill);
                    u.NameLatinForeign = Blank(u.NameLatinForeign, Fill); u.CountryForeign = Blank(u.CountryForeign, Fill);
                }
            }
        }

        private static bool HasData(UltimateOwner u) =>
            new[] { u.NameCyrillicBG, u.UICBG, u.NameCyrillicForeign, u.NameLatinForeign, u.CountryForeign }.Any(v => !string.IsNullOrWhiteSpace(v) && v != "00");

        private static string Blank(string? v, string fill) => string.IsNullOrWhiteSpace(v) ? fill : v.Trim();

        private static Address CopyAddress(Address a) => new()
        {
            StreetName = a.StreetName, Number = a.Number, AdditionalAddressDetail = a.AdditionalAddressDetail, Building = a.Building,
            City = a.City, PostalCode = a.PostalCode, Region = a.Region, Country = a.Country, AddressType = a.AddressType,
        };

        /// <summary>No street and no city: the whole address is taken from <paramref name="from"/>; otherwise only the missing city/postcode/country.</summary>
        private static void FillAddress(Address target, Address from, Action<Address> replace)
        {
            if (string.IsNullOrWhiteSpace(target.StreetName) && string.IsNullOrWhiteSpace(target.City))
            {
                replace(CopyAddress(from));
                return;
            }
            if (string.IsNullOrWhiteSpace(target.City)) target.City = from.City;
            if (string.IsNullOrWhiteSpace(target.PostalCode)) target.PostalCode = from.PostalCode;
            if (string.IsNullOrWhiteSpace(target.Country)) target.Country = from.Country;
        }

        /// <summary>ShipTo/ShipFrom addresses are optional: one without a street and a city is left out.</summary>
        private void CleanShippingPoint(ShippingPoint? sp, string? sourceRef)
        {
            if (sp?.Address is not { } a || !string.IsNullOrWhiteSpace(a.City) || !string.IsNullOrWhiteSpace(a.StreetName)) return;
            sp.Address = null;
            Note("PRE-SHIP-ADDR", "Адрес за доставка (ShipTo / ShipFrom) без улица и населено място — пропуска се (не е задължителен).",
                "Ship-to / ship-from address without street and city — left out (it is optional).", sourceRef);
        }

        private void DefaultCountry(Address a, string? sourceRef)
        {
            if (string.IsNullOrWhiteSpace(a.Country) && !string.IsNullOrWhiteSpace(a.City))
            {
                a.Country = "BG";
                Note("PRE-CNTRY", "Държава в адрес: BG (не е посочена).", "Address country set to BG (not given).", sourceRef);
            }
        }

        // ------------------------------------------------------------------ master data

        public void MasterData()
        {
            var m = _f.MasterFiles;
            foreach (var a in m.GeneralLedgerAccounts)
                NormalizeBalances(a.OpeningDebitBalance, a.OpeningCreditBalance, a.ClosingDebitBalance, a.ClosingCreditBalance,
                    (od, oc, cd, cc) => { a.OpeningDebitBalance = od; a.OpeningCreditBalance = oc; a.ClosingDebitBalance = cd; a.ClosingCreditBalance = cc; }, a.SourceRef);

            foreach (var c in m.Customers)
            {
                c.CustomerID = PartyIdFor(c.CustomerID, c.Company, c.SourceRef);
                Company(c.Company, c.SourceRef);
                NormalizeBalances(c.OpeningDebitBalance, c.OpeningCreditBalance, c.ClosingDebitBalance, c.ClosingCreditBalance,
                    (od, oc, cd, cc) => { c.OpeningDebitBalance = od; c.OpeningCreditBalance = oc; c.ClosingDebitBalance = cd; c.ClosingCreditBalance = cc; }, c.SourceRef);
            }
            foreach (var s in m.Suppliers)
            {
                s.SupplierID = PartyIdFor(s.SupplierID, s.Company, s.SourceRef);
                Company(s.Company, s.SourceRef);
                NormalizeBalances(s.OpeningDebitBalance, s.OpeningCreditBalance, s.ClosingDebitBalance, s.ClosingCreditBalance,
                    (od, oc, cd, cc) => { s.OpeningDebitBalance = od; s.OpeningCreditBalance = oc; s.ClosingDebitBalance = cd; s.ClosingCreditBalance = cc; }, s.SourceRef);
            }
            foreach (var o in m.Owners)
            {
                o.OwnerID = PartyIdFor(o.OwnerID, o.Company, o.SourceRef);
                Company(o.Company, o.SourceRef);
            }

            var productsByCode = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in m.Products)
            {
                if (string.IsNullOrWhiteSpace(p.UOMBase) && !string.IsNullOrWhiteSpace(p.UOMStandard))
                {
                    p.UOMBase = p.UOMStandard;
                    Note("PRE-UOMBASE", "Основна мерна единица = стандартната (не е посочена).", "Base unit set to the standard unit (not given).", p.SourceRef);
                }
                if (p.UOMToUOMBaseConversionFactor is null && string.Equals(p.UOMBase?.Trim(), p.UOMStandard?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    p.UOMToUOMBaseConversionFactor = 1;
                    Note("PRE-UOMF", "Коефициент на преобразуване на мерната единица: 1.", "Unit conversion factor set to 1.", p.SourceRef);
                }
                if (string.IsNullOrWhiteSpace(p.ProductCommodityCode) && p.GoodsServicesID == "02")
                {
                    p.ProductCommodityCode = "00000000";
                    Note("PRE-CN-SRV", "Код по КН за услуги: 00000000.", "CN code for services set to 00000000.", p.SourceRef);
                }
                foreach (var t in p.Taxes) t.TaxType ??= TaxTypeOf(t.TaxCode);
                if (p.ProductCode is not null) productsByCode.TryAdd(p.ProductCode, p);
            }

            foreach (var s in m.PhysicalStock)
            {
                if (string.IsNullOrWhiteSpace(s.OwnerID))
                {
                    s.OwnerID = _own;
                    Note("PRE-PS-OWN", "Собственик на запаса: Вашата фирма.", "Stock owner set to your company.", s.SourceRef);
                }
                if (string.IsNullOrWhiteSpace(s.StockAccountCommodityCode) && s.ProductCode is not null && productsByCode.TryGetValue(s.ProductCode, out var prod)
                    && !string.IsNullOrWhiteSpace(prod.ProductCommodityCode))
                {
                    s.StockAccountCommodityCode = prod.ProductCommodityCode;
                    Note("PRE-PS-CN", "Код по КН на наличността: от лист „Продукти“.", "Stock CN code taken from the Products sheet.", s.SourceRef);
                }
                if (s.UOMToUOMBaseConversionFactor is null)
                {
                    s.UOMToUOMBaseConversionFactor = 1;
                    Note("PRE-PS-F", "Коефициент към основната мерна единица на наличността: 1.", "Stock unit conversion factor set to 1.", s.SourceRef);
                }
            }

            foreach (var e in m.TaxTable)
            {
                e.TaxType ??= e.TaxCodeDetails.Select(d => TaxTypeOf(d.TaxCode)).FirstOrDefault(t => t is not null);
                if (string.IsNullOrWhiteSpace(e.Description)) e.Description = _r.Find(ListNames.TaxTypes, e.TaxType)?.Name;
                foreach (var d in e.TaxCodeDetails) CompleteTaxCode(e.TaxType, d);
            }
            foreach (var u in m.UOMTable)
                if (string.IsNullOrWhiteSpace(u.Description)) u.Description = _r.Find(ListNames.UnitsOfMeasure, u.UnitOfMeasure)?.Name ?? u.UnitOfMeasure;
            foreach (var t in m.MovementTypeTable)
                if (string.IsNullOrWhiteSpace(t.Description)) t.Description = _r.Find(ListNames.StockMovementTypes, t.MovementType)?.Name ?? t.MovementType;
        }

        private void CompleteTaxCode(string? taxType, TaxCodeDetail d)
        {
            var item = _r.Find(ListNames.TaxCodes, d.TaxCode);
            if (string.IsNullOrWhiteSpace(d.Description) && item is not null) d.Description = item.Name;
            if (d.TaxPercentage is null && d.FlatTaxRate is null && item?.Rate is { } rate) d.TaxPercentage = rate * 100m;
            if (d.TaxPercentage is null && d.FlatTaxRate is null && !string.IsNullOrWhiteSpace(d.TaxCode))
            {
                // The XSD needs a rate or a flat amount; codes such as 100330/100331 have none in the nomenclature (Н/П).
                if (RateFromUsage(d.TaxCode.Trim()) is { } used)
                {
                    d.TaxPercentage = used;
                    Note("PRE-TT-RATE", $"Данъчна таблица, код {d.TaxCode}: ставка {used:0.##}% — по редовете с този код (в номенклатурата няма фиксирана ставка).",
                        $"Tax table, code {d.TaxCode}: rate {used:0.##}% taken from the lines with this code (the nomenclature has no fixed rate).", d.SourceRef);
                }
                else
                {
                    d.TaxPercentage = 0m;
                    Note("PRE-TT-RATE0", $"Данъчна таблица, код {d.TaxCode}: в номенклатурата няма фиксирана ставка и редовете не я показват — подава се 0. Проверете.",
                        $"Tax table, code {d.TaxCode}: the nomenclature has no fixed rate and the lines do not show one — 0 is reported. Please check.", d.SourceRef);
                }
            }
            if (d.BaseRate is null)
            {
                d.BaseRate = 1m;
                Note("PRE-BASERATE", "Данъчна таблица: коефициент (BaseRate) = 1.", "Tax table: base rate set to 1.", d.SourceRef);
            }
            if (string.IsNullOrWhiteSpace(d.Country)) d.Country = "BG";
        }

        private static string? TaxTypeOf(string? taxCode) => Excel.ExcelImporter.DeriveTaxType(taxCode);

        /// <summary>The most frequent rate (%) on the lines that use <paramref name="code"/>: their TaxPercentage, else tax ÷ base.</summary>
        private decimal? RateFromUsage(string code)
        {
            var rates = new List<decimal>();
            void Add(TaxInformation t, decimal? lineAmount)
            {
                if (!string.Equals(t.TaxCode?.Trim(), code, StringComparison.OrdinalIgnoreCase)) return;
                if (t.TaxPercentage is { } pct) { rates.Add(pct); return; }
                var b = t.TaxBase ?? lineAmount;
                if (t.TaxAmount?.Value is { } tax && b is { } bv && bv != 0 && tax != 0) rates.Add(Math.Round(Math.Abs(tax / bv) * 100m, 0));
            }
            var sd = _f.SourceDocuments;
            foreach (var l in sd.SalesInvoices.Invoices.Concat(sd.PurchaseInvoices.Invoices).SelectMany(i => i.Lines))
                foreach (var t in l.TaxInformation) Add(t, l.InvoiceLineAmount?.Value);
            foreach (var l in _f.GeneralLedgerEntries.AllLines) foreach (var t in l.TaxInformation) Add(t, null);
            foreach (var l in sd.Payments.Payments.SelectMany(p => p.Lines)) foreach (var t in l.TaxInformation) Add(t, null);
            return rates.Count == 0 ? null : rates.GroupBy(r => r).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
        }

        private string? PartyIdFor(string? id, CompanyInfo c, string? sourceRef)
        {
            if (!string.IsNullOrWhiteSpace(id)) return id.Trim().Replace(" ", "");
            var country = c.Addresses.FirstOrDefault()?.Country;
            var suggested = PartyId.Suggest(c.RegistrationNumber, country);
            if (suggested is not null)
                Note("PRE-PARTYID", $"Идентификатор на контрагент е изчислен от регистрационния номер (напр. {suggested}).",
                    $"Party ID derived from the registration number (e.g. {suggested}).", sourceRef);
            return suggested;
        }

        private void Company(CompanyInfo c, string? sourceRef)
        {
            if (string.IsNullOrWhiteSpace(c.RelatedParty))
            {
                c.RelatedParty = "N";
                Note("PRE-RELATED", "Свързано лице: N (не е посочено).", "Related party set to N (not given).", sourceRef);
            }
            foreach (var a in c.Addresses)
                if (string.IsNullOrWhiteSpace(a.Country) && !string.IsNullOrWhiteSpace(a.City) && Eik.IsValid(c.RegistrationNumber?.Trim()))
                {
                    a.Country = "BG";
                    Note("PRE-CNTRY", "Държава в адрес: BG (български ЕИК, държавата не е посочена).", "Address country set to BG (Bulgarian EIK, country not given).", sourceRef);
                }
            foreach (var b in c.BankAccounts)
                if (b.IBANNumber is { } iban) b.IBANNumber = Iban.Normalize(iban);
        }

        private void NormalizeBalances(decimal? od, decimal? oc, decimal? cd, decimal? cc, Action<decimal?, decimal?, decimal?, decimal?> set, string? sourceRef)
        {
            var (nod, noc) = Net(od, oc);
            var (ncd, ncc) = Net(cd, cc);
            if (nod != od || noc != oc || ncd != cd || ncc != cc)
            {
                if ((od is not null && oc is not null) || (cd is not null && cc is not null) || od < 0 || oc < 0 || cd < 0 || cc < 0)
                    Note("PRE-BAL", "Салдото е нетирано до едностранно (дебит или кредит).", "Balance netted to a one-sided debit or credit.", sourceRef);
                set(nod, noc, ncd, ncc);
            }
        }

        private static (decimal? Dr, decimal? Cr) Net(decimal? dr, decimal? cr)
        {
            if (dr is null && cr is null) return (0m, null);
            var net = (dr ?? 0m) - (cr ?? 0m);
            if (dr is not null && cr is null && dr >= 0) return (dr, null);
            if (cr is not null && dr is null && cr >= 0) return (null, cr);
            return net >= 0 ? (net, null) : (null, -net);
        }

        // ------------------------------------------------------------------ general ledger

        public void GeneralLedger()
        {
            var chart = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in _f.MasterFiles.GeneralLedgerAccounts)
                if (a.TaxpayerAccountID is not null) chart.TryAdd(a.TaxpayerAccountID.Trim(), a.AccountID);

            foreach (var t in _f.GeneralLedgerEntries.AllTransactions)
            {
                if (t.GLPostingDate is null && t.TransactionDate is not null)
                {
                    t.GLPostingDate = t.TransactionDate;
                    Note("PRE-GL-POST", "Дата на осчетоводяване = дата на документа.", "GL posting date set to the document date.", t.SourceRef);
                }
                if (t.SystemEntryDate is null && (t.GLPostingDate ?? t.TransactionDate) is { } sys)
                {
                    t.SystemEntryDate = sys;
                    Note("PRE-GL-SYS", "Дата на въвеждане = дата на осчетоводяване.", "System entry date set to the GL posting date.", t.SourceRef);
                }
                var basis = t.GLPostingDate ?? t.TransactionDate;
                if (basis is { } b)
                {
                    if (t.Period is null) { t.Period = b.Month; Note("PRE-GL-PER", "Период (месец) от датата на осчетоводяване.", "Period (month) taken from the GL posting date.", t.SourceRef); }
                    if (t.PeriodYear is null) t.PeriodYear = b.Year;
                }
                if (string.IsNullOrWhiteSpace(t.Description) && t.Lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Description))?.Description is { } d)
                {
                    t.Description = d;
                    Note("PRE-GL-DESC", "Описание на статията = описанието на първия ред.", "Entry description taken from its first line.", t.SourceRef);
                }

                var used = new HashSet<string>(t.Lines.Where(l => !string.IsNullOrWhiteSpace(l.RecordID)).Select(l => l.RecordID!.Trim()), StringComparer.OrdinalIgnoreCase);
                int next = 1;
                foreach (var l in t.Lines)
                {
                    if (string.IsNullOrWhiteSpace(l.RecordID))
                    {
                        while (used.Contains(next.ToString())) next++;
                        l.RecordID = next.ToString();
                        used.Add(l.RecordID);
                        Note("PRE-GL-REC", "Номерата на редовете в статиите (RecordID) са попълнени последователно.", "Line numbers (RecordID) numbered sequentially.", l.SourceRef);
                    }
                    if (string.IsNullOrWhiteSpace(l.AccountID) && l.TaxpayerAccountID is not null && chart.TryGetValue(l.TaxpayerAccountID.Trim(), out var nra) && nra is not null)
                    {
                        l.AccountID = nra;
                        Note("PRE-GL-ACC", "Сметка по номенклатурата на НАП — от лист „Сметкоплан“.", "NRA account taken from the chart of accounts sheet.", l.SourceRef);
                    }
                    if (string.IsNullOrWhiteSpace(l.Description) && !string.IsNullOrWhiteSpace(t.Description))
                    {
                        l.Description = t.Description;
                        Note("PRE-GL-LDESC", "Описание на реда = описанието на статията.", "Line description set to the entry description.", l.SourceRef);
                    }
                    LineParties(l.CustomerID, l.SupplierID, (c, s) => { l.CustomerID = c; l.SupplierID = s; }, l.SourceRef);
                    DefaultAmount(l.DebitAmount);
                    DefaultAmount(l.CreditAmount);
                    if (l.TaxInformation.Count == 0)
                    {
                        l.TaxInformation.Add(NoTax());
                        Note("PRE-GL-TAX", "Редове без данъчна информация: подава се 000 / 000000 (неприложимо).", "Lines without tax information: 000 / 000000 (not applicable) is reported.", l.SourceRef);
                    }
                    foreach (var ti in l.TaxInformation) DefaultTax(ti, l.SourceRef);
                }

                if (string.IsNullOrWhiteSpace(t.CustomerID) || string.IsNullOrWhiteSpace(t.SupplierID))
                {
                    var cs = t.Lines.Select(l => l.CustomerID).Where(IsRealParty).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var ss = t.Lines.Select(l => l.SupplierID).Where(IsRealParty).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    // NRA notes on GL.19/GL.20: a party's ID and "0" in the other field, or the filer's own ID in both.
                    // Several customers or suppliers: the own ID in both too, never in one field only.
                    string c, s;
                    if (cs.Count <= 1 && ss.Count <= 1 && cs.Count + ss.Count > 0)
                    {
                        c = cs.Count == 1 ? cs[0]! : "0";
                        s = ss.Count == 1 ? ss[0]! : "0";
                    }
                    else { c = _own; s = _own; }
                    if (string.IsNullOrWhiteSpace(t.CustomerID)) t.CustomerID = c;
                    if (string.IsNullOrWhiteSpace(t.SupplierID)) t.SupplierID = s;
                    Note("PRE-GL-TXPARTY", "Клиент/доставчик на ниво статия — изчислени от редовете (един контрагент → неговият идентификатор; няколко или никакви → Вашата фирма).",
                        "Entry-level customer/supplier derived from the lines (one party → its ID; several or none → your company).", t.SourceRef);
                }
            }
        }

        private bool IsRealParty(string? id) => !string.IsNullOrWhiteSpace(id) && id.Trim() != "0" && !string.Equals(id.Trim(), _own, StringComparison.OrdinalIgnoreCase);

        /// <summary>Line customer/supplier: one given → "0" in the other; none → own ID in both.</summary>
        private void LineParties(string? customer, string? supplier, Action<string, string> set, string? sourceRef)
        {
            var hasC = !string.IsNullOrWhiteSpace(customer);
            var hasS = !string.IsNullOrWhiteSpace(supplier);
            if (hasC && hasS) return;
            if (!hasC && !hasS)
            {
                set(_own, _own);
                Note("PRE-PARTY-OWN", "Редове без контрагент: идентификаторът на Вашата фирма и в двете полета (клиент и доставчик).",
                    "Lines without a counterparty: your company's ID in both the customer and supplier fields.", sourceRef);
            }
            else
            {
                set(hasC ? customer!.Trim() : "0", hasS ? supplier!.Trim() : "0");
                Note("PRE-PARTY-0", "Попълнен е само клиент или само доставчик: в другото поле се подава „0“.",
                    "Only a customer or only a supplier is given: \"0\" is reported in the other field.", sourceRef);
            }
        }

        private void DefaultAmount(Amount? a)
        {
            if (a is null) return;
            if (string.IsNullOrWhiteSpace(a.CurrencyCode)) a.CurrencyCode = "EUR";
            if (a.CurrencyAmount is null && string.Equals(a.CurrencyCode, "EUR", StringComparison.OrdinalIgnoreCase)) a.CurrencyAmount = a.Value;
        }

        private static TaxInformation NoTax() => new() { TaxType = "000", TaxCode = "000000", TaxAmount = new Amount(0m) };

        private static bool AllZeros(string? v) => !string.IsNullOrWhiteSpace(v) && v.Trim().All(ch => ch == '0');

        private void DefaultTax(TaxInformation t, string? sourceRef = null)
        {
            // "0" / "00" written for "not applicable" → the nomenclature codes 000 / 000000.
            if (AllZeros(t.TaxType) && t.TaxType!.Trim() != "000")
            {
                t.TaxType = "000";
                Note("PRE-TAX-0", "Данъчен вид / код „0“ → 000 / 000000 (неприложимо).", "Tax type / code \"0\" → 000 / 000000 (not applicable).", sourceRef);
            }
            if (AllZeros(t.TaxCode) && t.TaxCode!.Trim() != "000000")
            {
                t.TaxCode = "000000";
                Note("PRE-TAX-0", "Данъчен вид / код „0“ → 000 / 000000 (неприложимо).", "Tax type / code \"0\" → 000 / 000000 (not applicable).", sourceRef);
            }
            if (string.IsNullOrWhiteSpace(t.TaxType)) t.TaxType = TaxTypeOf(t.TaxCode);
            if (string.IsNullOrWhiteSpace(t.TaxType) && string.IsNullOrWhiteSpace(t.TaxCode))
            {
                t.TaxType = "000";
                t.TaxCode = "000000";
                Note("PRE-TAX-000", "Празен данъчен вид и код: подава се 000 / 000000 (неприложимо).", "Empty tax type and code: 000 / 000000 (not applicable) is reported.", sourceRef);
            }
            if (t.TaxType == "000" && string.IsNullOrWhiteSpace(t.TaxCode)) t.TaxCode = "000000";
            t.TaxAmount ??= new Amount(0m);
            t.TaxAmount.Value ??= 0m;
            DefaultAmount(t.TaxAmount);
        }

        // ------------------------------------------------------------------ corresponding accounts report (optional)

        public void CorrespondingAccounts()
        {
            var start = _f.Header.SelectionCriteria.EffectiveStart;
            var used = new HashSet<long>(_f.CorrespondingAccounts.Where(c => c.LineNo is not null).Select(c => c.LineNo!.Value));
            long next = 0;
            foreach (var c in _f.CorrespondingAccounts)
            {
                if (c.LineNo is null)
                {
                    do next++; while (used.Contains(next));
                    c.LineNo = next;
                    used.Add(next);
                    Note("PRE-CAR-LN", "Справка за кореспонденциите: редовете са номерирани последователно.", "Corresponding accounts report: lines numbered sequentially.", c.SourceRef);
                }
                if (start is not null && (c.Period is null || c.PeriodYear is null))
                {
                    c.Period ??= start.Value.Month;
                    c.PeriodYear ??= start.Value.Year;
                    Note("PRE-CAR-PER", "Справка за кореспонденциите: период = месецът на файла.", "Corresponding accounts report: period set to the file's month.", c.SourceRef);
                }
                c.DebitOpeningBalance ??= 0m;
                c.CreditOpeningBalance ??= 0m;
                c.TotalDebitClosingBalance ??= 0m;
                c.TotalCreditClosingBalance ??= 0m;
                foreach (var ca in c.CorrespondingAccounts)
                {
                    ca.DebitTurnover ??= 0m;
                    ca.CreditTurnover ??= 0m;
                }
            }
        }

        // ------------------------------------------------------------------ invoices

        public void Invoices(InvoiceSection section, bool sales)
        {
            var customers = new Dictionary<string, CompanyInfo>(StringComparer.OrdinalIgnoreCase);
            var suppliers = new Dictionary<string, CompanyInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in _f.MasterFiles.Customers) { if (c.CustomerID is not null) customers.TryAdd(c.CustomerID, c.Company); }
            foreach (var s in _f.MasterFiles.Suppliers) { if (s.SupplierID is not null) suppliers.TryAdd(s.SupplierID, s.Company); }
            var products = _f.MasterFiles.Products.Where(p => p.ProductCode is not null)
                .GroupBy(p => p.ProductCode!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var i in section.Invoices)
            {
                // The block the invoice has (the XSD allows either): a sales protocol may name its supplier.
                var supplierBlock = i.UsesSupplierInfo(sales);
                var party = supplierBlock ? (i.SupplierInfo ??= new InvoiceParty()) : (i.CustomerInfo ??= new InvoiceParty());
                var parties = supplierBlock ? suppliers : customers;
                if (string.IsNullOrWhiteSpace(party.ID) && sales && SalesReportTypes.Contains(i.InvoiceType))
                {
                    party.ID = _own;
                    party.Name ??= _f.Header.Company.Name;
                    Note("PRE-INV-OWN", "Отчет за продажбите: контрагент е Вашата фирма.", "Sales report: the counterparty is your company.", i.SourceRef);
                }
                if (party.ID is not null && parties.TryGetValue(party.ID.Trim(), out var master))
                {
                    if (string.IsNullOrWhiteSpace(party.Name)) { party.Name = master.Name ?? master.NameLatin; Note("PRE-INV-NAME", "Име на контрагента във фактурата — от главния лист.", "Invoice party name taken from the master sheet.", i.SourceRef); }
                    var ma = master.Addresses.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.City)) ?? master.Addresses.FirstOrDefault();
                    if (ma is not null && !string.IsNullOrWhiteSpace(ma.City) && string.IsNullOrWhiteSpace(party.BillingAddress.City))
                    {
                        FillAddress(party.BillingAddress, ma, a => party.BillingAddress = a);
                        Note("PRE-INV-ADDR", "Адрес на контрагента във фактурата — от главния лист.", "Invoice party address taken from the master sheet.", i.SourceRef);
                    }
                    // Same city as in the master data: the optional region is taken from there too.
                    if (ma is not null && string.IsNullOrWhiteSpace(party.BillingAddress.Region) && !string.IsNullOrWhiteSpace(ma.Region)
                        && string.Equals(party.BillingAddress.City?.Trim(), ma.City?.Trim(), StringComparison.OrdinalIgnoreCase))
                        party.BillingAddress.Region = ma.Region;
                }
                else if (party.ID is not null && string.Equals(party.ID.Trim(), _own, StringComparison.OrdinalIgnoreCase))
                {
                    party.Name ??= _f.Header.Company.Name;
                    if (string.IsNullOrWhiteSpace(party.BillingAddress.City) && _f.Header.Company.Addresses.FirstOrDefault() is { } own)
                        party.BillingAddress = new Address { StreetName = own.StreetName, Number = own.Number, City = own.City, PostalCode = own.PostalCode, Country = own.Country };
                }
                if (string.IsNullOrWhiteSpace(party.BillingAddress.Country) && !string.IsNullOrWhiteSpace(party.BillingAddress.City))
                {
                    party.BillingAddress.Country = "BG";
                    Note("PRE-CNTRY", "Държава в адрес: BG (не е посочена).", "Address country set to BG (not given).", i.SourceRef);
                }
                if (string.IsNullOrWhiteSpace(i.SelfBillingIndicator))
                {
                    i.SelfBillingIndicator = "N";
                    Note("PRE-INV-SB", "Индикатор за самофактуриране: N.", "Self-billing indicator set to N.", i.SourceRef);
                }

                var used = new HashSet<string>(i.Lines.Where(l => !string.IsNullOrWhiteSpace(l.LineNumber)).Select(l => l.LineNumber!.Trim()), StringComparer.OrdinalIgnoreCase);
                int next = 1;
                var creditNote = CreditNoteTypes.Contains(i.InvoiceType);
                foreach (var l in i.Lines)
                {
                    if (string.IsNullOrWhiteSpace(l.LineNumber))
                    {
                        while (used.Contains(next.ToString())) next++;
                        l.LineNumber = next.ToString();
                        used.Add(l.LineNumber);
                        Note("PRE-INV-LN", "Номерата на редовете във фактурите са попълнени последователно.", "Invoice line numbers numbered sequentially.", l.SourceRef);
                    }
                    if (l.TaxPointDate is null && i.InvoiceDate is not null)
                    {
                        l.TaxPointDate = i.InvoiceDate;
                        Note("PRE-INV-TPD", "Дата на данъчното събитие = дата на документа.", "Tax point date set to the document date.", l.SourceRef);
                    }
                    if (string.IsNullOrWhiteSpace(l.ProductDescription) && l.ProductCode is not null && products.TryGetValue(l.ProductCode.Trim(), out var prod))
                        l.ProductDescription = prod.Description;
                    if (string.IsNullOrWhiteSpace(l.Description))
                    {
                        l.Description = Coalesce(l.ProductDescription, sales ? "Продажба" : "Покупка");
                        Note("PRE-INV-DESC", "Описание на реда = наименованието на продукта.", "Line description set to the product description.", l.SourceRef);
                    }
                    if (string.IsNullOrWhiteSpace(l.DebitCreditIndicator))
                    {
                        var amount = l.InvoiceLineAmount?.Value ?? 0m;
                        l.DebitCreditIndicator = creditNote && amount > 0 ? "C" : "D";
                        Note(creditNote && amount > 0 ? "PRE-INV-DC-C" : "PRE-INV-DC-D",
                            creditNote && amount > 0 ? "Индикатор Д/К: C за кредитно известие с положителна сума." : "Индикатор Д/К: D (увеличение на вземането/задължението).",
                            creditNote && amount > 0 ? "Debit/credit indicator: C for a credit note with a positive amount." : "Debit/credit indicator: D (increase of the receivable/payable).",
                            l.SourceRef);
                    }
                    if (l.UnitPrice is null && l.Quantity is { } q && q != 0 && l.InvoiceLineAmount?.Value is { } v)
                    {
                        l.UnitPrice = Math.Round(Math.Abs(v / q), 2, MidpointRounding.AwayFromZero);
                        Note("PRE-INV-UP", "Единична цена = стойност / количество.", "Unit price calculated as amount / quantity.", l.SourceRef);
                    }
                    DefaultAmount(l.InvoiceLineAmount);
                    DefaultAmount(l.ShippingCostsAmount);
                    foreach (var t in l.TaxInformation) DefaultTax(t, l.SourceRef);
                }
                foreach (var s in i.Settlements) DefaultAmount(s.SettlementAmount);
                if (i.DocumentTotals is { } dt) foreach (var t in dt.TaxInformationTotals) DefaultTax(t, i.SourceRef);
                CleanShippingPoint(i.ShipTo, i.SourceRef);
                CleanShippingPoint(i.ShipFrom, i.SourceRef);
                foreach (var l in i.Lines) { CleanShippingPoint(l.ShipTo, l.SourceRef); CleanShippingPoint(l.ShipFrom, l.SourceRef); }
            }
        }

        // ------------------------------------------------------------------ payments

        public void Payments()
        {
            foreach (var p in _f.SourceDocuments.Payments.Payments)
            {
                var used = new HashSet<string>(p.Lines.Where(l => !string.IsNullOrWhiteSpace(l.LineNumber)).Select(l => l.LineNumber!.Trim()), StringComparer.OrdinalIgnoreCase);
                int next = 1;
                foreach (var l in p.Lines)
                {
                    if (string.IsNullOrWhiteSpace(l.LineNumber))
                    {
                        while (used.Contains(next.ToString())) next++;
                        l.LineNumber = next.ToString();
                        used.Add(l.LineNumber);
                        Note("PRE-PAY-LN", "Номерата на редовете в плащанията са попълнени последователно.", "Payment line numbers numbered sequentially.", l.SourceRef);
                    }
                    LineParties(l.CustomerID, l.SupplierID, (c, s) => { l.CustomerID = c; l.SupplierID = s; }, l.SourceRef);
                    DefaultAmount(l.PaymentLineAmount);
                    foreach (var t in l.TaxInformation) DefaultTax(t, l.SourceRef);
                }
                DefaultAmount(p.Settlement?.SettlementAmount);
                if (p.DocumentTotals is { } dt) foreach (var t in dt.TaxInformationTotals) DefaultTax(t, p.SourceRef);
            }
        }

        // ------------------------------------------------------------------ stock movements

        public void Movements()
        {
            foreach (var s in _f.SourceDocuments.MovementOfGoods.StockMovements)
            {
                if (string.IsNullOrWhiteSpace(s.SystemID) && !string.IsNullOrWhiteSpace(s.MovementReference))
                {
                    s.SystemID = s.MovementReference;
                    Note("PRE-MG-SYS", "Системен номер на движението = номерът на движението.", "Movement system ID set to the movement reference.", s.SourceRef);
                }
                var used = new HashSet<string>(s.Lines.Where(l => !string.IsNullOrWhiteSpace(l.LineNumber)).Select(l => l.LineNumber!.Trim()), StringComparer.OrdinalIgnoreCase);
                int next = 1;
                foreach (var l in s.Lines)
                {
                    if (string.IsNullOrWhiteSpace(l.LineNumber))
                    {
                        while (used.Contains(next.ToString())) next++;
                        l.LineNumber = next.ToString();
                        used.Add(l.LineNumber);
                        Note("PRE-MG-LN", "Номерата на редовете в движенията са попълнени последователно.", "Movement line numbers numbered sequentially.", l.SourceRef);
                    }
                    if (l.UOMToUOMPhysicalStockConversionFactor is null)
                    {
                        l.UOMToUOMPhysicalStockConversionFactor = 1;
                        Note("PRE-MG-F", "Коефициент към мерната единица на наличността: 1.", "Conversion factor to the stock unit set to 1.", l.SourceRef);
                    }
                    if (string.IsNullOrWhiteSpace(l.MovementSubType))
                    {
                        l.MovementSubType = _r.Find(ListNames.StockMovementTypes, s.MovementType)?.Name ?? s.MovementType;
                        Note("PRE-MG-SUB", "Подвид на движението = видът движение от заглавната част.", "Movement subtype set to the header movement type.", l.SourceRef);
                    }
                    LineParties(l.CustomerID, l.SupplierID, (c, sp) => { l.CustomerID = c; l.SupplierID = sp; }, l.SourceRef);
                    CleanShippingPoint(l.ShipTo, l.SourceRef);
                    CleanShippingPoint(l.ShipFrom, l.SourceRef);
                    foreach (var t in l.TaxInformation) DefaultTax(t, l.SourceRef);
                }
            }
        }

        // ------------------------------------------------------------------ assets

        public void Assets()
        {
            var suppliers = _f.MasterFiles.Assets.SelectMany(a => a.Suppliers)
                .Where(s => !string.IsNullOrWhiteSpace(s.SupplierID) && !string.IsNullOrWhiteSpace(s.PostalAddress.City))
                .GroupBy(s => s.SupplierID!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var t in _f.SourceDocuments.AssetTransactions.Transactions)
            {
                if (t.SupplierCustomer is not { } cp || string.IsNullOrWhiteSpace(cp.ID)) continue;
                if (suppliers.TryGetValue(cp.ID.Trim(), out var sup))
                {
                    if (string.IsNullOrWhiteSpace(cp.Name)) cp.Name = sup.SupplierName;
                    if (string.IsNullOrWhiteSpace(cp.PostalAddress.City))
                    {
                        FillAddress(cp.PostalAddress, sup.PostalAddress, a => cp.PostalAddress = a);
                        Note("PRE-AT-ADDR", "Адрес на контрагента по транзакцията — от доставчика на актива със същия идентификатор.",
                            "Transaction counterparty address taken from the asset supplier with the same ID.", t.SourceRef);
                    }
                }
                DefaultCountry(cp.PostalAddress, t.SourceRef);
            }

            foreach (var a in _f.MasterFiles.Assets)
            {
                foreach (var s in a.Suppliers) DefaultCountry(s.PostalAddress, a.SourceRef);
                if (a.NonDepreciable is { } n && a.Valuations is null)
                {
                    n.InvestmentSupport ??= 0m;
                    n.RevaluationForPeriod ??= 0m;
                    continue;
                }
                a.Valuations ??= new AssetValuations();
                foreach (var s in a.Valuations.Sap)
                {
                    s.InvestmentSupport ??= 0m;
                    s.AssetAddition ??= 0m;
                    s.Transfers ??= 0m;
                    s.AssetDisposal ??= 0m;
                    s.DepreciationForPeriod ??= 0m;
                    s.AppreciationForPeriod ??= 0m;
                    if (s.ExtraordinaryDepreciations.Count == 0)
                    {
                        s.ExtraordinaryDepreciations.Add(new ExtraordinaryDepreciation { Method = " ", AmountForPeriod = 0m });
                        Note("PRE-AS-EXD", "Без извънредна амортизация: подава се празен метод и сума 0.00 (по образеца на НАП).",
                            "No extraordinary depreciation: an empty method and 0.00 are reported (as in the NRA sample).", a.SourceRef);
                    }
                    foreach (var e in s.ExtraordinaryDepreciations)
                    {
                        if (string.IsNullOrEmpty(e.Method)) e.Method = " ";
                        e.AmountForPeriod ??= 0m;
                    }
                }
                foreach (var d in a.Valuations.Dap)
                {
                    if (d.CategoryTaxDepreciable == 0)
                    {
                        // MF.A.36: category 0 → "0" in MF.A.36 … MF.A.48.
                        d.TaxDepreciableValue ??= 0m; d.AccruedTaxDepreciation ??= 0m; d.TaxValueAsset ??= 0m; d.AnnualTaxDepreciationRate ??= 0m;
                        d.NumberMonthsDepreciationDuring ??= 0; d.DepreciationForPeriod ??= 0m; d.AccumulatedDepreciation ??= 0m; d.TaxValueEndPeriod ??= 0m;
                    }
                    foreach (var (get, set) in new (Func<string?>, Action<string>)[]
                             {
                                 (() => d.MonthChangeAssetValue, v => d.MonthChangeAssetValue = v),
                                 (() => d.MonthSuspensionResumptionAccrual, v => d.MonthSuspensionResumptionAccrual = v),
                                 (() => d.MonthWriteOffAccounting, v => d.MonthWriteOffAccounting = v),
                                 (() => d.MonthWriteOffTax, v => d.MonthWriteOffTax = v),
                             })
                        if (string.IsNullOrWhiteSpace(get()))
                        {
                            set("0");
                            Note("PRE-AS-MONTH", "ДАП: месеците без промяна / спиране / отписване се подават като 0.", "DAP: months without a change / suspension / write-off are reported as 0.", a.SourceRef);
                        }
                }
            }
        }

        // ------------------------------------------------------------------ lookup tables

        public void LookupTables()
        {
            var m = _f.MasterFiles;
            if (_f.ReportType is ReportType.Monthly or ReportType.OnDemand)
            {
                // Tax table: every TaxType/TaxCode pair used in the file.
                var used = new List<(string Type, string Code)>();
                void Add(TaxInformation t) { if (!string.IsNullOrWhiteSpace(t.TaxType) && !string.IsNullOrWhiteSpace(t.TaxCode)) used.Add((t.TaxType.Trim(), t.TaxCode.Trim())); }
                foreach (var l in _f.GeneralLedgerEntries.AllLines) l.TaxInformation.ForEach(Add);
                foreach (var l in _f.SourceDocuments.SalesInvoices.Invoices.SelectMany(i => i.Lines)) l.TaxInformation.ForEach(Add);
                foreach (var l in _f.SourceDocuments.PurchaseInvoices.Invoices.SelectMany(i => i.Lines)) l.TaxInformation.ForEach(Add);
                foreach (var l in _f.SourceDocuments.Payments.Payments.SelectMany(p => p.Lines)) l.TaxInformation.ForEach(Add);
                foreach (var l in _f.SourceDocuments.MovementOfGoods.StockMovements.SelectMany(s => s.Lines)) l.TaxInformation.ForEach(Add);
                foreach (var p in m.Products) foreach (var t in p.Taxes) if (t.TaxType is not null && t.TaxCode is not null) used.Add((t.TaxType.Trim(), t.TaxCode.Trim()));

                var distinct = used.Distinct().ToList();
                var real = distinct.Where(u => u.Code != "000000").ToList();
                var toAdd = real.Count > 0 || m.TaxTable.Count > 0 ? real : distinct;
                int added = 0;
                foreach (var (type, code) in toAdd)
                {
                    var entry = m.TaxTable.FirstOrDefault(e => string.Equals(e.TaxType, type, StringComparison.OrdinalIgnoreCase));
                    if (entry is null)
                    {
                        entry = new TaxTableEntry { TaxType = type, Description = _r.Find(ListNames.TaxTypes, type)?.Name ?? type };
                        m.TaxTable.Add(entry);
                    }
                    if (entry.TaxCodeDetails.Any(d => string.Equals(d.TaxCode, code, StringComparison.OrdinalIgnoreCase))) continue;
                    var detail = new TaxCodeDetail { TaxCode = code };
                    CompleteTaxCode(type, detail);
                    entry.TaxCodeDetails.Add(detail);
                    added++;
                }
                if (added > 0)
                    _issues.Info("PRE-TT", $"Данъчна таблица: добавени {added} използвани кода от номенклатурата TAX-IMP.",
                        $"Tax table: {added} used code(s) added from the TAX-IMP nomenclature.");

                // UOM table: every unit used.
                var units = new List<string?>();
                foreach (var p in m.Products) { units.Add(p.UOMStandard); if (_r.Contains(ListNames.UnitsOfMeasure, p.UOMBase)) units.Add(p.UOMBase); }
                foreach (var l in _f.SourceDocuments.SalesInvoices.Invoices.SelectMany(i => i.Lines)) units.Add(l.InvoiceUOM);
                foreach (var l in _f.SourceDocuments.PurchaseInvoices.Invoices.SelectMany(i => i.Lines)) units.Add(l.InvoiceUOM);
                foreach (var s in m.PhysicalStock) units.Add(s.UOMPhysicalStock);
                foreach (var l in _f.SourceDocuments.MovementOfGoods.StockMovements.SelectMany(s => s.Lines)) units.Add(l.UnitOfMeasure);
                added = 0;
                foreach (var u in units.Where(u => !string.IsNullOrWhiteSpace(u) && u != "0").Select(u => u!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (m.UOMTable.Any(e => string.Equals(e.UnitOfMeasure, u, StringComparison.OrdinalIgnoreCase))) continue;
                    m.UOMTable.Add(new UomEntry { UnitOfMeasure = u, Description = _r.Find(ListNames.UnitsOfMeasure, u)?.Name ?? u });
                    added++;
                }
                if (added > 0)
                    _issues.Info("PRE-UOM", $"Таблица мерни единици: добавени {added} използвани единици.", $"Units table: {added} used unit(s) added.");
            }

            if (_f.ReportType == ReportType.OnDemand)
            {
                int added = 0;
                foreach (var t in _f.SourceDocuments.MovementOfGoods.StockMovements.Select(s => s.MovementType)
                             .Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (m.MovementTypeTable.Any(e => string.Equals(e.MovementType, t, StringComparison.OrdinalIgnoreCase))) continue;
                    m.MovementTypeTable.Add(new MovementTypeEntry { MovementType = t, Description = _r.Find(ListNames.StockMovementTypes, t)?.Name ?? t });
                    added++;
                }
                if (added > 0)
                    _issues.Info("PRE-MT", $"Таблица видове движения: добавени {added} използвани вида.", $"Movement types table: {added} used type(s) added.");
            }
        }

        // ------------------------------------------------------------------ empty sections (FAQ IV.2.6)

        public void Placeholders()
        {
            var h = _f.Header;
            var start = h.SelectionCriteria.EffectiveStart;
            var m = _f.MasterFiles;
            var sd = _f.SourceDocuments;

            void Added(string sectionBg, string sectionEn) =>
                _issues.Warning("PRE-EMPTY", $"Секция „{sectionBg}“ няма данни — подава се нулева структура по образеца на НАП (въпрос IV.2.6 от ЧЗВ).",
                    $"Section '{sectionEn}' has no data — the NRA zero structure is submitted (FAQ IV.2.6).");

            if (_f.ReportType == ReportType.Monthly)
            {
                if (m.Customers.Count == 0)
                {
                    m.Customers.Add(new Customer { SourceRef = PlaceholderRef, Company = PlaceholderCompany(), CustomerID = "0", AccountID = PlaceholderAccount, OpeningDebitBalance = 0, ClosingDebitBalance = 0 });
                    Added("Клиенти", "Customers");
                }
                if (m.Suppliers.Count == 0)
                {
                    m.Suppliers.Add(new Supplier { SourceRef = PlaceholderRef, Company = PlaceholderCompany(), SupplierID = "0", AccountID = PlaceholderAccount, OpeningDebitBalance = 0, ClosingDebitBalance = 0 });
                    Added("Доставчици", "Suppliers");
                }
                if (m.TaxTable.Count == 0)
                    m.TaxTable.Add(new TaxTableEntry
                    {
                        TaxType = "000", Description = _r.Find(ListNames.TaxTypes, "000")?.Name ?? "Неприложимо",
                        TaxCodeDetails = { new TaxCodeDetail { SourceRef = PlaceholderRef, TaxCode = "000000", Description = "Неприложимо", BaseRate = 1m, Country = "BG" } },
                    });
                if (m.UOMTable.Count == 0)
                {
                    m.UOMTable.Add(new UomEntry { SourceRef = PlaceholderRef, UnitOfMeasure = "0", Description = "0" });
                    Added("Мерни единици", "UOM table");
                }
                if (m.Products.Count == 0)
                {
                    m.Products.Add(new Product
                    {
                        SourceRef = PlaceholderRef, ProductCode = "0", Description = "0", ProductCommodityCode = "0", UOMBase = "0", UOMStandard = "0", UOMToUOMBaseConversionFactor = 1,
                    });
                    Added("Продукти", "Products");
                }
                var gl = _f.GeneralLedgerEntries;
                if (!gl.AllTransactions.Any())
                {
                    gl.Declared = new ControlTotals { NumberOfEntries = 0, TotalDebit = 0, TotalCredit = 0 };
                    gl.Journals.Clear();
                    gl.Journals.Add(new Journal
                    {
                        Transactions =
                        {
                            new GlTransaction
                            {
                                SourceRef = PlaceholderRef, TransactionID = "1", Period = start?.Month ?? 0, PeriodYear = start?.Year ?? 0,
                                TransactionDate = PlaceholderDate, Description = " ", SystemEntryDate = PlaceholderDate, GLPostingDate = PlaceholderDate,
                                CustomerID = "0", SupplierID = "0",
                                Lines =
                                {
                                    new GlTransactionLine
                                    {
                                        SourceRef = PlaceholderRef, RecordID = "1", AccountID = PlaceholderAccount, TaxpayerAccountID = "0",
                                        CustomerID = "0", SupplierID = "0", Description = " ", DebitAmount = new Amount(0m), TaxInformation = { NoTax() },
                                    },
                                },
                            },
                        },
                    });
                    Added("Главна книга", "General ledger entries");
                }
                InvoicePlaceholder(sd.SalesInvoices, sales: true, () => Added("Фактури продажби", "Sales invoices"));
                InvoicePlaceholder(sd.PurchaseInvoices, sales: false, () => Added("Фактури покупки", "Purchase invoices"));
                if (sd.Payments.Payments.Count == 0)
                {
                    sd.Payments.Declared = new ControlTotals { NumberOfEntries = 0, TotalDebit = 0, TotalCredit = 0 };
                    sd.Payments.Payments.Add(new Payment
                    {
                        SourceRef = PlaceholderRef, PaymentRefNo = "0", Period = 0, PeriodYear = 0, TransactionID = "0", TransactionDate = PlaceholderDate,
                        PaymentMethod = "0", Description = "0",
                        Lines =
                        {
                            new PaymentLine
                            {
                                SourceRef = PlaceholderRef, LineNumber = "1", AccountID = PlaceholderAccount, CustomerID = "0", SupplierID = "0",
                                DebitCreditIndicator = "D", PaymentLineAmount = new Amount(0m),
                            },
                        },
                    });
                    Added("Плащания", "Payments");
                }
            }
            else if (_f.ReportType == ReportType.OnDemand)
            {
                if (m.MovementTypeTable.Count == 0)
                {
                    m.MovementTypeTable.Add(new MovementTypeEntry { SourceRef = PlaceholderRef, MovementType = "0", Description = "0" });
                    Added("Видове движения", "Movement types");
                }
                if (m.UOMTable.Count == 0)
                {
                    m.UOMTable.Add(new UomEntry { SourceRef = PlaceholderRef, UnitOfMeasure = "0", Description = "0" });
                    Added("Мерни единици", "UOM table");
                }
                if (m.Products.Count == 0)
                {
                    m.Products.Add(new Product { SourceRef = PlaceholderRef, ProductCode = "0", Description = "0", ProductCommodityCode = "0", UOMBase = "0", UOMStandard = "0", UOMToUOMBaseConversionFactor = 1 });
                    Added("Продукти", "Products");
                }
                if (m.PhysicalStock.Count == 0)
                {
                    m.PhysicalStock.Add(new PhysicalStockEntry
                    {
                        SourceRef = PlaceholderRef, WarehouseID = "0", ProductCode = "0", ProductType = "0", StockAccountCommodityCode = "0", OwnerID = "0",
                        UOMPhysicalStock = "0", UOMToUOMBaseConversionFactor = 1, UnitPriceBegin = 0, UnitPriceEnd = 0, OpeningStockQuantity = 0,
                        OpeningStockValue = 0, ClosingStockQuantity = 0, ClosingStockValue = 0,
                    });
                    Added("Наличности", "Physical stock");
                }
                var mg = sd.MovementOfGoods;
                if (mg.StockMovements.Count == 0)
                {
                    mg.DeclaredNumberOfMovementLines = 0; mg.DeclaredTotalQuantityReceived = 0; mg.DeclaredTotalQuantityIssued = 0;
                    mg.StockMovements.Add(new StockMovement
                    {
                        SourceRef = PlaceholderRef, MovementReference = "0", MovementDate = PlaceholderDate, MovementType = "0", SourceID = "0", SystemID = "0",
                        DocumentType = "0", DocumentNumber = "0",
                        Lines =
                        {
                            new StockMovementLine
                            {
                                SourceRef = PlaceholderRef, LineNumber = "1", AccountID = PlaceholderAccount, TransactionID = "0", CustomerID = "0", SupplierID = "0",
                                ProductCode = "0", Quantity = 0, UnitOfMeasure = "0", UOMToUOMPhysicalStockConversionFactor = 1, BookValue = 0, MovementSubType = "0",
                            },
                        },
                    });
                    Added("Складови движения", "Movement of goods");
                }
            }
            else
            {
                if (sd.AssetTransactions.Transactions.Count == 0)
                {
                    sd.AssetTransactions.DeclaredNumberOfAssetTransactions = 0;
                    sd.AssetTransactions.Transactions.Add(new AssetTransaction
                    {
                        SourceRef = PlaceholderRef, AssetTransactionID = "0", AssetID = "0", AssetTransactionType = "0", AssetTransactionDate = PlaceholderDate,
                        TransactionID = "0", BookValueOnTransaction = 0, AssetTransactionAmount = 0,
                    });
                    Added("Транзакции с активи", "Asset transactions");
                }
            }
        }

        private static CompanyInfo PlaceholderCompany() => new()
        {
            RegistrationNumber = "0", Name = " ", RelatedParty = "N",
            Addresses = { new Address { City = "", Country = "BG" } },
        };

        private void InvoicePlaceholder(InvoiceSection s, bool sales, Action report)
        {
            if (s.Invoices.Count > 0) return;
            s.Declared = new ControlTotals { NumberOfEntries = 0, TotalDebit = 0, TotalCredit = 0 };
            var party = new InvoiceParty { ID = "0", Name = " ", BillingAddress = new Address { City = "", Country = "BG" } };
            s.Invoices.Add(new Invoice
            {
                SourceRef = PlaceholderRef, InvoiceNo = "1", CustomerInfo = sales ? party : null, SupplierInfo = sales ? null : party,
                AccountID = PlaceholderAccount, InvoiceDate = PlaceholderDate, InvoiceType = "01", SelfBillingIndicator = "N", TransactionID = "1",
                Lines =
                {
                    new InvoiceLine
                    {
                        SourceRef = PlaceholderRef, LineNumber = "1", AccountID = PlaceholderAccount, ProductCode = "0", ProductDescription = "0", Quantity = 0,
                        InvoiceUOM = "0", UOMToUOMBaseConversionFactor = 1, UnitPrice = 0, TaxPointDate = PlaceholderDate,
                        Description = sales ? "Продажба" : "Покупка", InvoiceLineAmount = new Amount(0m), DebitCreditIndicator = "D",
                        TaxInformation = { NoTax() },
                    },
                },
            });
            report();
        }
    }
}
