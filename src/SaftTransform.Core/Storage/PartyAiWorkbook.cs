using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Storage;

/// <summary>A row of the parties' AI workbook as read back, and whether its values may be applied.</summary>
public sealed record AiPartyRow(int Row, string At, long PartyId, string Name, string Registration, string Vat, string Country, string City,
    string Street, string PostalCode, string OfficialName, AiCertainty Certainty, string Source, string Note, string Alternatives)
{
    /// <summary>The values may be applied (to the party's empty fields): the certainty is not low.</summary>
    public bool Apply { get; init; }

    /// <summary>
    /// The assistant wrote something of its own in the row: a certainty, the official name, a source, a note or other
    /// candidates. A row without any is one it has not come to yet, unless its values were changed by hand.
    /// </summary>
    public bool Answered => Certainty != AiCertainty.None || OfficialName.Length > 0 || Source.Length > 0 || Note.Length > 0 || Alternatives.Length > 0;

    /// <summary>Any of the party's fields is given (the number, the VAT number, the address).</summary>
    public bool HasValues => Registration.Length + Vat.Length + Country.Length + City.Length + Street.Length + PostalCode.Length > 0;
}

/// <summary>What was read from the parties' AI workbook.</summary>
public sealed class AiPartiesResult
{
    public List<AiPartyRow> Rows { get; } = new();
    public IssueList Issues { get; } = new();
}

/// <summary>What applying a row did to a party.</summary>
public sealed class AiPartyApplied
{
    /// <summary>The fields filled in: <see cref="PartyAiWorkbook.Fields"/>.</summary>
    public List<string> Filled { get; } = new();

    /// <summary>The fields the party has with another value than the AI's: left as they are.</summary>
    public List<(string Field, string Proposed, string Current)> Differs { get; } = new();

    /// <summary>The AI's numbers are not the party's: it found another company, and nothing was applied.</summary>
    public bool OtherCompany { get; init; }

    /// <summary>The party as it was before (null when nothing changed): to undo the row.</summary>
    public PartyRecord? Before { get; internal set; }

    public bool Changed => Filled.Count > 0;
}

/// <summary>The parties put in the workbook, and how many were left out as natural persons.</summary>
public sealed record PartyAiSelection(IReadOnlyList<PartyRecord> Parties, int Persons);

/// <summary>
/// The workbook for filling in what the parties lack with an AI assistant that searches the web (Claude, ChatGPT …): the
/// step after the VIES check, for the parties VIES cannot fill (no EU VAT number, a country that does not disclose the
/// address, outside the EU).
/// <list type="bullet">
/// <item>"Контрагенти за AI": the parties, with the name as the books have it (often in Bulgarian, shortened or without
/// the legal form), whether a customer or a supplier, and their numbers and address so far; the assistant fills in the
/// empty ones and gives the official name, its certainty, the source, a note or question and other candidates;</item>
/// <item>"Държави": the ISO country codes;</item>
/// <item>"Указания": the rules, for an assistant that reads only the file.</item>
/// </list>
/// Natural persons are never put in (<see cref="IsPerson"/>), nor the client's name, notes or amounts: the file is meant
/// for an outside service. Read back (<see cref="Read"/>), the values of high and medium certainty fill the party's empty
/// fields only (<see cref="Apply"/>); a value that differs from the party's is reported, not applied.
/// </summary>
public static class PartyAiWorkbook
{
    public const string PartiesSheet = "Контрагенти за AI";
    public const string CountriesSheet = "Държави";
    public const string GuideSheet = "Указания";
    private const string ListsSheet = "Списъци";
    private const int HeaderRow = 5;
    private const int FirstRow = 6;

    /// <summary>The fields a row may fill in, in the order of the columns D–I.</summary>
    public static readonly IReadOnlyList<string> Fields = new[] { "registration", "vat", "country", "city", "street", "postal" };

    /// <summary>The columns of the parties sheet, A to N.</summary>
    public static readonly IReadOnlyList<string> Headers = new[]
    {
        "№ / ID",
        "Име в счетоводството / Name in the books",
        "Вид / Role",
        "ЕИК / рег. № / Registration no.",
        "ДДС номер / VAT number",
        "Държава (ISO) / Country",
        "Населено място / City",
        "Улица и № / Street",
        "Пощенски код / Postal code",
        "Официално име / Official name",
        "Сигурност / Certainty",
        "Източник / Source",
        "Бележка или въпрос / Note or question",
        "Други възможни / Other candidates",
    };

    private static readonly double[] Widths = { 8, 36, 12, 16, 17, 10, 18, 30, 11, 40, 12, 36, 48, 36 };

    /// <summary>The columns the answer goes into: D to N.</summary>
    private static readonly bool[] Answer = { false, false, false, true, true, true, true, true, true, true, true, true, true, true };

    private static readonly XLColor Navy = XLColor.FromHtml("#1F3A5F");
    private static readonly XLColor EditFill = XLColor.FromHtml("#FFF2CC");
    private static readonly XLColor ReadFill = XLColor.FromHtml("#F2F2F2");

    /// <summary>The usual file name: no client name, as the file goes to an outside service.</summary>
    public static string FileName(DateTime when) => $"Контрагенти за AI {when:yyyy-MM-dd}.xlsx";

    // ------------------------------------------------------------------ who is put in

    /// <summary>
    /// Writes the workbook for <paramref name="parties"/> (as the user chose them) and returns those put in: the natural
    /// persons (<see cref="IsPerson"/>) are left out and counted.
    /// </summary>
    public static PartyAiSelection Export(string path, IEnumerable<PartyRecord> parties, IReadOnlyCollection<PartyKey> keys,
        IReadOnlyCollection<AccountMap> accounts, ReferenceData r, string? clientKey = null)
    {
        var selection = Select(parties, keys, accounts);
        var subs = SubAccounts(keys);
        var maps = Maps(accounts);
        using var wb = new XLWorkbook();
        var sheet = AddParties(wb, selection.Parties, p => Role(subs[p.Id], maps));
        var countries = AddCountries(wb, r);
        AddGuide(wb);
        var certainty = AddLists(wb);
        Validate(sheet, selection.Parties.Count, countries, certainty);
        sheet.SetTabActive();
        // The client's code only: the file goes to an outside service and must not tell who the client is.
        FileStamps.Write(wb, new FileStamp { Kind = FileKinds.PartiesAi, ClientKey = clientKey });
        wb.SaveAs(path);
        return selection;
    }

    /// <summary><paramref name="parties"/> without the natural persons (<see cref="IsPerson"/>), and their count.</summary>
    public static PartyAiSelection Select(IEnumerable<PartyRecord> parties, IReadOnlyCollection<PartyKey> keys, IReadOnlyCollection<AccountMap> accounts)
    {
        var subs = SubAccounts(keys);
        var maps = Maps(accounts);
        var list = new List<PartyRecord>();
        var persons = 0;
        foreach (var p in parties)
        {
            if (IsPerson(p, subs[p.Id], maps)) persons++;
            else list.Add(p);
        }
        return new PartyAiSelection(list, persons);
    }

    private static ILookup<long, string> SubAccounts(IEnumerable<PartyKey> keys) =>
        keys.Where(k => k.Kind == Sources.SoftwareA.PartyKinds.Sub).ToLookup(k => k.PartyId, k => k.Key);

    private static Dictionary<string, AccountMap> Maps(IEnumerable<AccountMap> accounts) =>
        accounts.GroupBy(a => a.Account, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    /// <summary>The NRA account a sub-account ("4112/5") is kept under; failing that, the client's own account.</summary>
    private static string GroupOf(string sub, IReadOnlyDictionary<string, AccountMap> accounts)
    {
        var slash = sub.IndexOf('/');
        var parent = slash > 0 ? sub[..slash] : sub;
        if (accounts.TryGetValue(sub, out var own) && own.NraAccount.Length >= 2) return own.NraAccount;
        if (accounts.TryGetValue(parent, out var map) && map.NraAccount.Length >= 2) return map.NraAccount;
        return parent;
    }

    /// <summary>
    /// "клиент", "доставчик" or "клиент и доставчик", by the accounts of the party's sub-accounts (what their sub-accounts
    /// are, else the NRA group: 41 customers, 40 suppliers); "" when they do not tell.
    /// </summary>
    public static string Role(IEnumerable<string> subAccounts, IReadOnlyDictionary<string, AccountMap> accounts)
    {
        bool customer = false, supplier = false;
        foreach (var sub in subAccounts)
        {
            var slash = sub.IndexOf('/');
            var analytics = accounts.TryGetValue(slash > 0 ? sub[..slash] : sub, out var map) ? map.Analytics : "";
            if (analytics == Analytics.Customers) customer = true;
            else if (analytics == Analytics.Suppliers) supplier = true;
            else
            {
                var group = GroupOf(sub, accounts);
                if (group.StartsWith("41", StringComparison.Ordinal)) customer = true;
                else if (group.StartsWith("40", StringComparison.Ordinal)) supplier = true;
            }
        }
        return customer && supplier ? "клиент и доставчик" : customer ? "клиент" : supplier ? "доставчик" : "";
    }

    /// <summary>
    /// The party is a natural person, or may well be one: an EGN or LNC (also inside a BG VAT number), a sub-account of the
    /// personnel accounts (NRA group 42), or a name that reads as a person's (<see cref="LooksLikePerson"/>) without an
    /// EIK or VAT number of a company. Such parties are never sent to an outside service.
    /// </summary>
    public static bool IsPerson(PartyRecord p, IEnumerable<string> subAccounts, IReadOnlyDictionary<string, AccountMap> accounts)
    {
        var id = PartyIdentity.Of(TestValues.Real(p));
        if (id.IsPerson) return true;
        if (subAccounts.Any(s => GroupOf(s, accounts).StartsWith("42", StringComparison.Ordinal))) return true;
        return LooksLikePerson(p.Name) && !id.StrongKeys.Any();
    }

    private static readonly Regex PersonMarker = new(
        @"(?<!\p{L})(ФИЗИЧЕСКО\s+ЛИЦЕ|ФИЗ\.\s*ЛИЦЕ|Ф\.\s*Л\.|ФЛ|ЧАСТНО\s+ЛИЦЕ|АДВОКАТ|НОТАРИУС|Д-Р|PRIVATE\s+PERSON|NATURAL\s+PERSON)(?!\p{L})",
        RegexOptions.CultureInvariant);

    /// <summary>The endings of Bulgarian (and Slavic) family names, in Cyrillic and in Latin letters.</summary>
    private static readonly string[] SurnameEndings =
    {
        "ОВ", "ОВА", "ЕВ", "ЕВА", "СКИ", "СКА", "ЦКИ", "ЦКА", "ВИЧ", "ЕНКО",
        "OV", "OVA", "EV", "EVA", "SKI", "SKA", "CKI", "CKA", "VIC", "VIĆ", "VICH", "ENKO",
    };

    /// <summary>Words that make a name a firm's or an institution's, also when another word reads as a family name.</summary>
    private static readonly HashSet<string> FirmWords = new(StringComparer.Ordinal)
    {
        "БАНКА", "BANK", "ОБЩИНА", "МИНИСТЕРСТВО", "АГЕНЦИЯ", "ДИРЕКЦИЯ", "УНИВЕРСИТЕТ", "УЧИЛИЩЕ", "ГИМНАЗИЯ", "ГРАДИНА", "БОЛНИЦА",
        "КЛИНИКА", "ЛАБОРАТОРИЯ", "ЦЕНТЪР", "CENTER", "CENTRE", "СДРУЖЕНИЕ", "ФОНДАЦИЯ", "ЧИТАЛИЩЕ", "КООПЕРАЦИЯ", "СЪЮЗ", "КАМАРА",
        "АСОЦИАЦИЯ", "ДРУЖЕСТВО", "АДВОКАТСКО", "КАНТОРА", "ХОТЕЛ", "HOTEL", "РЕСТОРАНТ", "МАГАЗИН", "АПТЕКА", "КАФЕ", "БАР",
        "СЕРВИЗ", "SERVICE", "SERVICES", "СТРОЙ", "БИЛД", "BUILD", "ИНВЕСТ", "INVEST", "ТРАНС", "TRANS", "ТРАНСПОРТ", "ТРЕЙД", "TRADE",
        "ТРЕЙДИНГ", "TRADING", "ГРУП", "GROUP", "КОНСУЛТ", "CONSULT", "КОНСУЛТИНГ", "CONSULTING", "ХОЛДИНГ", "HOLDING", "ИМОТИ",
        "ЛОГИСТИК", "ЛОГИСТИКС", "LOGISTICS", "ФАРМА", "PHARMA", "АГРО", "AGRO", "ТУР", "ТУРС", "TOURS", "ТРАВЪЛ", "TRAVEL", "ДИЗАЙН",
        "DESIGN", "МЕДИА", "МЕДИЯ", "MEDIA", "СТУДИО", "STUDIO", "АТЕЛИЕ", "ОФИС", "OFFICE", "ЕКСПРЕС", "EXPRESS", "АВТО", "AUTO",
        "МОТОРС", "MOTORS", "ТЕХНИКА", "ТЕХ", "TECH", "СОФТ", "SOFT", "СИСТЕМС", "SYSTEMS", "ЕНЕРДЖИ", "ENERGY", "ЕНЕРГО", "ЕЛЕКТРО",
        "ОЙЛ", "OIL", "ГАЗ", "GAS", "ТЕЛЕКОМ", "TELECOM", "МАРКЕТ", "MARKET", "ШОП", "SHOP", "СТОР", "STORE", "ХАУС", "HOUSE", "КОМПАНИ",
        "COMPANY", "ИМПОРТ", "ЕКСПОРТ", "ИМПЕКС", "IMPEX", "КОМЕРС", "COMMERCE", "ИНЖЕНЕРИНГ", "ENGINEERING", "СПОРТ", "SPORT",
        "ФИТНЕС", "FITNESS", "МЕБЕЛИ", "ПЕЧАТНИЦА", "ПРИНТ", "PRINT", "ФИНАНС", "FINANCE", "КАПИТАЛ", "CAPITAL", "ЛИЗИНГ", "LEASING",
        "ЗАСТРАХОВАНЕ", "INSURANCE", "АКАДЕМИЯ", "ACADEMY", "ИНСТИТУТ", "INSTITUTE", "БЪЛГАРИЯ", "BULGARIA", "ИНТЕРНЕШЪНЪЛ",
        "INTERNATIONAL", "СОЛЮШЪНС", "SOLUTIONS", "ФУУД", "ФУД", "FOOD", "ЕКО", "ECO", "ПЛЮС", "PLUS",
    };

    /// <summary>
    /// The name reads as a natural person's: "физическо лице" (or "Ф.Л.", "адвокат" …) in it, or — without a legal form —
    /// two or three words of letters only, each with a capital first, one of them ending like a family name ("Иван
    /// Петров", "ПЕТРОВА МАРИЯ ИВАНОВА", "Ivan Petrov") and none a firm's word ("Петров Транс").
    /// </summary>
    public static bool LooksLikePerson(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (PersonMarker.IsMatch(name.Trim().ToUpperInvariant())) return true;
        if (CountryHints.LegalForm(name) is not null) return false;
        var words = Regex.Split(name.Trim(), @"[\s,]+").Where(w => w.Length > 0).ToList();
        if (words.Count is < 2 or > 3) return false;
        foreach (var w in words)
        {
            if (w.Length < 2 || !char.IsUpper(w[0]) || !w.All(c => char.IsLetter(c) || c == '-')) return false;
            if (FirmWords.Contains(w.ToUpperInvariant())) return false;
        }
        return words.Select(w => w.ToUpperInvariant()).Any(w => SurnameEndings.Any(e => w.Length > e.Length + 1 && w.EndsWith(e, StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------ export

    private static IXLWorksheet AddParties(XLWorkbook wb, IReadOnlyList<PartyRecord> parties, Func<PartyRecord, string> role)
    {
        var ws = wb.Worksheets.Add(PartiesSheet);
        ws.Cell(1, 1).Value = "Контрагенти за попълване: номер, държава и адрес";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = "Попълнете жълтите колони D–N по лист „Указания“. Не променяйте колони A–C и не добавяйте, не трийте и не пренареждайте редове.";
        ws.Cell(3, 1).Value = "Fill in the yellow columns D–N as sheet 'Указания' says. Do not change columns A–C, and do not add, delete or reorder rows.";
        ws.Range(2, 1, 3, 1).Style.Font.Italic = true;
        ws.Range(2, 1, 3, 1).Style.Font.FontColor = XLColor.FromHtml("#404040");

        for (var i = 0; i < Headers.Count; i++)
        {
            var h = ws.Cell(HeaderRow, i + 1);
            h.Value = Headers[i];
            h.Style.Font.Bold = true;
            h.Style.Font.FontColor = XLColor.White;
            h.Style.Fill.BackgroundColor = Navy;
            h.Style.Alignment.WrapText = true;
            h.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ws.Column(i + 1).Width = Widths[i];
        }
        ws.Row(HeaderRow).Height = 32;

        var last = Math.Max(FirstRow, FirstRow + parties.Count - 1);
        for (var c = 1; c <= Headers.Count; c++)
        {
            var range = ws.Range(FirstRow, c, last, c);
            range.Style.Fill.BackgroundColor = Answer[c - 1] ? EditFill : ReadFill;
            if (c > 1) range.Style.NumberFormat.Format = "@";
            range.Style.Alignment.WrapText = c is 2 or 10 or 13;
        }

        var row = FirstRow;
        foreach (var party in parties)
        {
            // The values the register sees: the test buttons' country and city count as empty.
            var p = TestValues.Real(party);
            ws.Cell(row, 1).Value = p.Id;
            Put(ws, row, 2, p.Name);
            Put(ws, row, 3, role(party));
            Put(ws, row, 4, Placeholder(p.Registration) ? "" : p.Registration);
            Put(ws, row, 5, Placeholder(p.Vat) ? "" : p.Vat);
            Put(ws, row, 6, p.Country);
            Put(ws, row, 7, p.City);
            Put(ws, row, 8, p.Street);
            Put(ws, row, 9, p.PostalCode);
            row++;
        }
        ws.SheetView.FreezeRows(HeaderRow);
        ws.Range(HeaderRow, 1, last, Headers.Count).SetAutoFilter();
        ws.SetTabColor(XLColor.FromHtml("#2E75B6"));
        return ws;
    }

    /// <summary>The ISO country codes with their names; returns the range of the codes.</summary>
    private static IXLRange AddCountries(XLWorkbook wb, ReferenceData r)
    {
        var ws = wb.Worksheets.Add(CountriesSheet);
        string[] headers = { "Код", "Държава", "Country" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        var countries = r.Countries.GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(c => c.Code, StringComparer.Ordinal).ToList();
        ws.Range(2, 1, Math.Max(2, countries.Count + 1), 1).Style.NumberFormat.Format = "@";
        ws.Cell(2, 1).InsertData(countries.Select(c => new object[] { c.Code, c.Name, c.NameEn ?? "" }));
        double[] widths = { 8, 40, 40 };
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, countries.Count + 1, headers.Length).SetAutoFilter();
        return ws.Range(2, 1, Math.Max(2, countries.Count + 1), 1);
    }

    /// <summary>The lines of the guide sheet (Bulgarian, then English).</summary>
    public static IReadOnlyList<string> GuideLines { get; } = new[]
    {
        "Указания за попълване — за човек или за AI асистент с достъп до интернет (Claude, ChatGPT и др.)",
        "",
        "1. Лист „Контрагенти за AI“: всеки ред е клиент или доставчик на фирмата, на когото липсват данни за SAF-T файла: държава, населено място, адрес, ЕИК или ДДС номер. Ред 5 е заглавният, данните започват от ред 6.",
        "2. Колона B е името, както е в счетоводството: често на български, съкратено, без правната форма, търговска марка или преведено (например „Майкрософт Ирландия“ за Microsoft Ireland Operations Limited). Задачата е да се намери ЮРИДИЧЕСКОТО ЛИЦЕ зад името и неговите официални данни. Колона C казва дали е клиент или доставчик (подсказка: доставчикът е този, който издава фактури на фирмата).",
        "3. Попълват се само жълтите колони D–N. Колони A–C не се променят. Не се добавят, трият или пренареждат редове и не се преименуват листове.",
        "4. Попълнените вече стойности в D–I не се заменят: ако официалните данни са други, напишете го в колона M.",
        "5. Колона D: ЕИК (9 цифри, с вярна контролна цифра) за българска фирма или ЕТ; за чуждестранна — регистрационният номер в нейната държава, ако е намерен. Колона E: ДДС номерът с префикса на държавата (BG123456789, DE123456789, IE1234567X, EL123456789 за Гърция), само ако фирмата е регистрирана по ДДС. Колона F: двубуквеният код на държавата по ISO 3166 от лист „Държави“ (BG, DE, IE, GR …) — държавата на седалището. Колона G: населеното място на седалището (за българска фирма на кирилица, без „гр.“ и „с.“). Колона H: улица и номер. Колона I: пощенски код.",
        "6. Колона J: официалното пълно име с правната форма (например „Майкрософт България ЕООД“, „Microsoft Ireland Operations Limited“). Програмата не го записва: то показва на потребителя коя фирма е намерена.",
        "7. Колона K — сигурността, една от думите „Висока“, „Средна“ или „Ниска“:",
        "   • Висока — фирмата е намерена в официален регистър (Търговски регистър, VIES, търговският регистър на държавата ѝ) по номер или по име, което съвпада напълно, и е само една.",
        "   • Средна — името в B се различава (превод, съкращение, марка, без правна форма), но фирмата е ясно определена — например по номера, по вида или защото е единствената с това име; или данните са от сайта на фирмата, а не от регистър. Обяснете в M защо.",
        "   • Ниска — възможни са няколко фирми, името е твърде общо, или нищо не е намерено. Колони D–I остават празни; в M напишете въпроса към потребителя, в N — до 3 възможни фирми (име, номер, град).",
        "8. Колона L: източникът — адресът (URL) на страницата или името на регистъра („Търговски регистър“, „VIES“). Всяка попълнена стойност трябва да има източник.",
        "9. Стойности не се измислят и не се пишат по памет. При съмнение — „Ниска“ и въпрос.",
        "10. Ако редът е на физическо лице (не фирма или ЕТ), не го търсете: напишете „физическо лице“ в M и оставете останалото празно.",
        "11. Програмата прилага редовете със сигурност „Висока“ и „Средна“ и само в празните клетки; редовете с „Ниска“ не се прилагат — решава потребителят. Намерените ДДС номера програмата може да провери във VIES.",
        "12. Файлът не съдържа името на клиента, суми или физически лица.",
        "",
        "Instructions (English summary)",
        "Each row of sheet 'Контрагенти за AI' is a customer or supplier of the company that lacks data for the SAF-T file. Column B is the name as the books have it — often in Bulgarian, shortened, without the legal form, a brand or translated; find the legal entity behind it and its official data. Fill in only the yellow columns D–N, never change A–C, do not add, delete or reorder rows or rename sheets, and do not replace values already in D–I (say in M when the official data differ). D: the EIK (9 digits, valid check digit) of a Bulgarian company, or the registration number of a foreign one; E: the VAT number with its country prefix (EL for Greece), only if the company is VAT-registered; F: the ISO 3166 code of the country of the registered office, from sheet 'Държави'; G: the city (in Cyrillic for a Bulgarian company, without 'гр.'); H: street and number; I: postal code; J: the official full name with the legal form (shown to the user, not stored); K: Висока (high: found in an official register by number or exact name, only one), Средна (medium: the name differs but the entity is clear, or the data come from the company's website — say why in M), Ниска (low: several candidates, a generic name or nothing found — leave D–I empty, ask in M, list up to 3 candidates in N); L: the source (URL or register) of every value; M: a note or question; N: other candidates. Never invent values or write them from memory. Skip natural persons (write 'физическо лице' in M). The program applies high and medium rows to empty fields only.",
    };

    private static void AddGuide(XLWorkbook wb)
    {
        var ws = wb.Worksheets.Add(GuideSheet);
        ws.Column(1).Width = 150;
        for (var i = 0; i < GuideLines.Count; i++)
        {
            var c = ws.Cell(i + 1, 1);
            c.Value = GuideLines[i];
            c.Style.Alignment.WrapText = true;
            c.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        }
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(GuideLines.ToList().IndexOf("Instructions (English summary)") + 1, 1).Style.Font.Bold = true;
    }

    /// <summary>The certainty words, on a hidden sheet.</summary>
    private static IXLRange AddLists(XLWorkbook wb)
    {
        var ws = wb.Worksheets.Add(ListsSheet);
        ws.Cell(1, 1).Value = "Сигурност";
        for (var i = 0; i < ProductAiWorkbook.CertaintyWords.Count; i++) ws.Cell(i + 2, 1).Value = ProductAiWorkbook.CertaintyWords[i];
        ws.Hide();
        return ws.Range(2, 1, ProductAiWorkbook.CertaintyWords.Count + 1, 1);
    }

    private static void Validate(IXLWorksheet ws, int count, IXLRange countries, IXLRange certainty)
    {
        var last = Math.Max(FirstRow, FirstRow + count - 1);
        void List(int col, IXLRange range)
        {
            var dv = ws.Range(FirstRow, col, last, col).CreateDataValidation();
            dv.List(range, true);
            dv.IgnoreBlanks = true;
            dv.ErrorStyle = XLErrorStyle.Warning;
        }
        List(6, countries);
        List(11, certainty);
    }

    private static void Put(IXLWorksheet ws, int row, int col, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) ws.Cell(row, col).SetValue(value.Trim());
    }

    /// <summary>"0", "1111111111", "BG000000000", the program's 999… numbers: they identify nobody.</summary>
    private static bool Placeholder(string? value)
    {
        var v = (value ?? "").Trim().Replace(" ", "").ToUpperInvariant();
        if (v.Length > 2 && char.IsAsciiLetter(v[0]) && char.IsAsciiLetter(v[1])) v = v[2..];
        return PartyIdentity.IsPlaceholder(v);
    }

    // ------------------------------------------------------------------ read

    /// <summary>The columns read back, by the start of their Bulgarian header or a part of the English one.</summary>
    private static readonly (string Key, string Bg, string En)[] Columns =
    {
        ("name", "Име в счетоводството", "Name in the books"),
        ("role", "Вид", "Role"),
        ("reg", "ЕИК", "Registration"),
        ("vat", "ДДС", "VAT"),
        ("country", "Държава", "Country"),
        ("city", "Населено място", "City"),
        ("street", "Улица", "Street"),
        ("postal", "Пощенски код", "Postal"),
        ("official", "Официално име", "Official name"),
        ("certainty", "Сигурност", "Certainty"),
        ("source", "Източник", "Source"),
        ("note", "Бележка", "Note"),
        ("other", "Други възможни", "Other candidates"),
    };

    /// <summary>The column of the party's №: "№ / ID", "№" or "ID".</summary>
    private static bool IsIdHeader(string t) =>
        t.StartsWith('№') || t.Equals("ID", StringComparison.OrdinalIgnoreCase) || t.StartsWith("ID ", StringComparison.OrdinalIgnoreCase) ||
        t.StartsWith("ID/", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the file is the parties' AI workbook (by the sheet's name, else by its headers).</summary>
    public static bool IsAiWorkbook(string path)
    {
        var names = ProductAiWorkbook.SheetNames(path);
        if (names is not null)
        {
            if (names.Contains(PartiesSheet)) return true;
            if (names.Any(ClientWorkbooks.IsMiniSheet) || names.Contains(ProductAiWorkbook.ProductsSheet)) return false;
        }
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var wb = new XLWorkbook(stream);
            return Find(wb) is not null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// The sheet with the parties and its header row: found by the headers "№", "Име в счетоводството" and "Сигурност",
    /// whatever the sheet's name or the header's row, as an assistant may write the file anew.
    /// </summary>
    internal static (IXLWorksheet Sheet, int Header, Dictionary<string, int> Cols)? Find(XLWorkbook wb)
    {
        foreach (var ws in wb.Worksheets.OrderBy(w => w.Name == PartiesSheet ? 0 : 1))
        {
            var lastCol = Math.Min(ws.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
            for (var row = 1; row <= 12; row++)
            {
                var cols = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var c = 1; c <= lastCol; c++)
                {
                    var t = ClientWorkbooks.Text(ws.Cell(row, c));
                    if (t.Length == 0) continue;
                    if (!cols.ContainsKey("id") && IsIdHeader(t))
                    {
                        cols["id"] = c;
                        continue;
                    }
                    foreach (var (key, bg, en) in Columns)
                        if (!cols.ContainsKey(key) && (t.StartsWith(bg, StringComparison.OrdinalIgnoreCase) || t.Contains(en, StringComparison.OrdinalIgnoreCase)))
                        {
                            cols[key] = c;
                            break;
                        }
                }
                if (cols.ContainsKey("id") && cols.ContainsKey("name") && cols.ContainsKey("certainty")) return (ws, row, cols);
            }
        }
        return null;
    }

    /// <summary>
    /// Reads the answers back. A row is applied (<see cref="AiPartyRow.Apply"/>) unless its certainty is low or not
    /// understood. Values that cannot be right are left out of the row, with a warning: a country that is not an ISO code,
    /// a VAT number in the wrong form, an EIK with a wrong check digit, an EGN (a natural person), a Bulgarian postal code
    /// that is not 4 digits, or an EIK and a BG VAT number that do not match.
    /// </summary>
    public static AiPartiesResult Read(string path, ReferenceData r)
    {
        var result = new AiPartiesResult();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var wb = new XLWorkbook(stream);
        if (Find(wb) is not { } found)
        {
            result.Issues.Error("WB-AIP-SHEET",
                $"„{Path.GetFileName(path)}“ няма лист с колони „№“, „Име в счетоводството“ и „Сигурност“ — това не е файлът „Контрагенти за AI“, експортиран от програмата.",
                $"'{Path.GetFileName(path)}' has no sheet with the columns '№', 'Име в счетоводството' and 'Сигурност' — it is not the 'Контрагенти за AI' workbook exported by the program.");
            return result;
        }
        var (ws, header, cols) = found;
        var seen = new HashSet<long>();
        var last = ws.LastRowUsed()?.RowNumber() ?? header;
        for (var row = header + 1; row <= last; row++)
        {
            string Get(string key) => cols.TryGetValue(key, out var c) ? ClientWorkbooks.Text(ws.Cell(row, c)) : "";
            var at = $"{ws.Name}!{row}";
            var idText = Get("id");
            var name = Get("name");
            if (idText.Length == 0)
            {
                if (name.Length > 0 || Columns.Skip(2).Any(c => Get(c.Key).Length > 0))
                    result.Issues.Error("WB-AIP-ID", "Ред без № на контрагента — пропуснат.", "Row without the party's ID — skipped.", at, "A");
                continue;
            }
            if (!long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                result.Issues.Error("WB-AIP-ID", $"№ „{idText}“ не е номер на контрагент — редът е пропуснат.", $"ID '{idText}' is not a party's ID — the row was skipped.", at, "A", idText);
                continue;
            }
            if (!seen.Add(id))
            {
                result.Issues.Error("WB-AIP-DUP", $"№ {id} се повтаря — ползва се първият ред.", $"ID {id} is repeated — the first row is used.", at, "A", idText);
                continue;
            }
            var who = name.Length > 0 ? name : $"№ {id}";

            var certaintyText = Get("certainty");
            var certainty = ProductAiWorkbook.ParseCertainty(certaintyText, out var known);
            if (!known)
                result.Issues.Warning("WB-AIP-CERT", $"{who}: сигурност „{certaintyText}“ не е „Висока“, „Средна“ или „Ниска“ — приема се за ниска.",
                    $"{who}: certainty '{certaintyText}' is not 'Висока', 'Средна' or 'Ниска' — taken as low.", at, "K", certaintyText);

            var country = CountryOf(Get("country"));
            if (country.Length > 0 && !r.Contains(ListNames.Countries, country))
            {
                result.Issues.Warning("WB-AIP-COUNTRY", $"{who}: държава „{country}“ не е код по ISO 3166 (BG, DE, IE …) — пренебрегната.",
                    $"{who}: country '{country}' is not an ISO 3166 code (BG, DE, IE …) — ignored.", at, "F", country);
                country = "";
            }

            var vat = VatOf(Get("vat"), country);
            string? proven = null;
            if (vat.Length > 0)
            {
                var prefix = vat.Length > 2 && char.IsAsciiLetter(vat[0]) && char.IsAsciiLetter(vat[1]) ? vat[..2] : "";
                var body = prefix.Length > 0 ? vat[2..] : vat;
                if (prefix == "BG" && body.Length == 10 && body.All(char.IsAsciiDigit) && (Egn.IsValid(body) || Egn.IsValidLnc(body)))
                {
                    result.Issues.Warning("WB-AIP-PERSON", $"{who}: ДДС номер „{vat}“ е на физическо лице (ЕГН/ЛНЧ) — пренебрегнат.",
                        $"{who}: VAT number '{vat}' is a natural person's (EGN/LNC) — ignored.", at, "E", vat);
                    vat = "";
                }
                else if (prefix.Length == 0 || (prefix == "BG" ? !Eik.IsValid(body) : !body.Any(char.IsAsciiDigit) || body.Length is < 2 or > 14))
                {
                    result.Issues.Warning("WB-AIP-VAT", $"{who}: ДДС номер „{vat}“ — префикс на държавата и номер (BG + ЕИК, DE123456789 …); пренебрегнат.",
                        $"{who}: VAT number '{vat}' — the country prefix and the number (BG + EIK, DE123456789 …); ignored.", at, "E", vat);
                    vat = "";
                }
                else if (prefix == "BG") proven = "BG";
                else if (PartyId.EuVatPrefixes.Contains(prefix)) proven = prefix switch { "EL" => "GR", "XI" => "GB", _ => prefix };
            }
            if (proven is not null)
            {
                if (country.Length == 0) country = proven;
                else if (country != proven)
                    result.Issues.Info("WB-AIP-CTRYVAT", $"{who}: държавата е {country}, а ДДС номерът е от {proven} — проверете (възможно е при регистрация по ДДС и в друга държава).",
                        $"{who}: the country is {country}, but the VAT number is from {proven} — check it (possible when the company is VAT-registered in another country too).",
                        at, "F", country);
            }

            var reg = Get("reg").Replace(" ", "");
            var bulgarian = country == "BG" || proven == "BG";
            if (reg.Length > 0 && bulgarian)
            {
                var digits = reg.StartsWith("BG", StringComparison.OrdinalIgnoreCase) ? reg[2..] : reg;
                if (digits.All(char.IsAsciiDigit) && digits.Length is > 0 and < 9) digits = digits.PadLeft(9, '0');
                if (digits.Length == 10 && digits.All(char.IsAsciiDigit) && (Egn.IsValid(digits) || Egn.IsValidLnc(digits)))
                {
                    result.Issues.Warning("WB-AIP-PERSON", $"{who}: „{reg}“ е ЕГН или ЛНЧ на физическо лице — пренебрегнат.",
                        $"{who}: '{reg}' is a natural person's EGN or LNC — ignored.", at, "D", reg);
                    reg = "";
                }
                else if (!Eik.IsValid(digits))
                {
                    result.Issues.Warning("WB-AIP-EIK", $"{who}: ЕИК „{reg}“ — 9 или 13 цифри с вярна контролна цифра; пренебрегнат.",
                        $"{who}: EIK '{reg}' — 9 or 13 digits with a valid check digit; ignored.", at, "D", reg);
                    reg = "";
                }
                else reg = digits;
            }
            if (reg.Length > 0 && vat.StartsWith("BG", StringComparison.Ordinal) && reg != vat[2..] && reg[..Math.Min(9, reg.Length)] != vat[2..])
            {
                result.Issues.Warning("WB-AIP-EIKVAT", $"{who}: ЕИК „{reg}“ и ДДС номер „{vat}“ не съвпадат — пренебрегнати.",
                    $"{who}: EIK '{reg}' and VAT number '{vat}' do not match — ignored.", at, "D", reg);
                reg = "";
                vat = "";
            }

            var city = CityOf(Get("city"));
            var street = Collapse(Get("street"));
            var postal = Collapse(Get("postal"));
            if (postal.Length > 0 && country == "BG" && !(postal.Length == 4 && postal.All(char.IsAsciiDigit)))
            {
                result.Issues.Warning("WB-AIP-POSTAL", $"{who}: пощенски код „{postal}“ — в България е 4 цифри; пренебрегнат.",
                    $"{who}: postal code '{postal}' — in Bulgaria it has 4 digits; ignored.", at, "I", postal);
                postal = "";
            }

            var official = Get("official");
            var note = Get("note");
            var other = Get("other");
            var apply = true;
            if (certainty == AiCertainty.Low)
            {
                apply = false;
                // The AI's question and candidates, after the message (" " + …, so the message has no trailing space).
                var question = string.Concat(new[] { note, other.Length > 0 ? $"({other})" : "" }.Where(t => t.Length > 0).Select(t => " " + t));
                result.Issues.Warning("WB-AIP-LOW", $"{who}: ниска сигурност — не е приложено, решете Вие.{question}",
                    $"{who}: low certainty — not applied, you decide.{question}", at, "K", name);
            }
            result.Rows.Add(new AiPartyRow(row, at, id, name, reg, vat, country, city, street, postal, official, certainty, Get("source"), note, other) { Apply = apply });
        }
        return result;
    }

    /// <summary>The ISO code of a country cell: upper case; Greece's VAT prefix EL and the UK are taken for GR and GB.</summary>
    private static string CountryOf(string text)
    {
        var c = text.Trim().ToUpperInvariant();
        return c switch { "EL" => "GR", "UK" => "GB", _ => c };
    }

    /// <summary>
    /// A VAT number without spaces, dots and dashes, in upper case, with Greece's prefix EL; a number written without its
    /// prefix gets the country's (BG, or the EU country's prefix).
    /// </summary>
    private static string VatOf(string text, string country)
    {
        var v = Regex.Replace(text, @"[\s.\-/]", "").ToUpperInvariant();
        if (v.Length == 0) return "";
        if (v.StartsWith("GR", StringComparison.Ordinal)) v = "EL" + v[2..];
        if (v.All(char.IsAsciiDigit))
        {
            var prefix = country switch { "GR" => "EL", "" => "", _ => country };
            if (prefix == "BG" || PartyId.EuVatPrefixes.Contains(prefix)) v = prefix + v;
        }
        return v;
    }

    private static readonly Regex CityPrefix = new(@"^\s*(гр\.|град\s|с\.|село\s)\s*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>A city without "гр." or "с." in front, the spaces tidied.</summary>
    private static string CityOf(string text) => Collapse(CityPrefix.Replace(text, ""));

    private static string Collapse(string text) => Regex.Replace(text.Trim(), @"\s+", " ");

    // ------------------------------------------------------------------ apply

    /// <summary>
    /// Applies a row read back to a party: its values fill the party's empty fields (the test buttons' values count as
    /// empty); a filled field that differs is left as it is and reported (WB-AIP-DIFF), and with a country or city that
    /// differs the rest of that address is left too. When the AI's EIK or VAT number has nothing in common with the
    /// party's, it found another company: nothing is applied (WB-AIP-OTHER). The official name, source and note are not
    /// stored. <paramref name="issues"/> gets what was not applied.
    /// </summary>
    public static AiPartyApplied Apply(PartyRecord p, AiPartyRow a, IssueList? issues = null)
    {
        var who = p.Name.Trim().Length > 0 ? p.Name.Trim() : $"№ {p.Id}";
        var fileName = SourceText.NameKey(a.Name);
        if (fileName.Length > 0 && fileName != SourceText.NameKey(p.Name))
            issues?.Info("WB-AIP-NAME", $"{who}: във файла името е „{a.Name}“ — редът е приложен по № {p.Id}.",
                $"{who}: the workbook names it '{a.Name}' — the row was applied by ID {p.Id}.", a.At, "B", a.Name);
        if (!a.Apply || !a.HasValues) return new AiPartyApplied();

        // The party as the register sees it: a copy, with the test values empty.
        var q = TestValues.Has(p) ? TestValues.Real(p) : p.Copy();
        var mine = Numbers(q.Registration, q.Vat, q.Country);
        var theirs = Numbers(a.Registration, a.Vat, a.Country.Length > 0 ? a.Country : q.Country);
        if (mine.Count > 0 && theirs.Count > 0 && !mine.Overlaps(theirs))
        {
            var found = string.Join(", ", new[] { a.Registration, a.Vat }.Where(x => x.Length > 0));
            var have = string.Join(", ", new[] { q.Registration, q.Vat }.Where(x => x.Trim().Length > 0 && !Placeholder(x)).Select(x => x.Trim()));
            issues?.Warning("WB-AIP-OTHER", $"{who}: AI посочва друга фирма ({found}), а в програмата е {have} — нищо не е приложено; проверете.",
                $"{who}: the AI names another company ({found}), while the program has {have} — nothing was applied; check it.", a.At, "D", found);
            return new AiPartyApplied { OtherCompany = true };
        }

        var result = new AiPartyApplied();
        void Fill(string field, string current, string proposed, Action<string> set, Func<string, string, bool> same)
        {
            if (proposed.Length == 0) return;
            if (current.Trim().Length == 0 || (field is "registration" or "vat" && Placeholder(current)))
            {
                set(proposed);
                result.Filled.Add(field);
            }
            else if (!same(current, proposed)) result.Differs.Add((field, proposed, current.Trim()));
        }

        Fill("registration", q.Registration, a.Registration, v => { q.Registration = v; q.RegistrationSource = PartySources.Ai; }, SameId);
        Fill("vat", q.Vat, a.Vat, v => { q.Vat = v; q.VatSource = PartySources.Ai; }, SameId);
        var countryDiffers = q.Country.Trim().Length > 0 && a.Country.Length > 0 && !SameText(q.Country, a.Country);
        Fill("country", q.Country, a.Country, v => q.Country = v, SameText);
        if (!countryDiffers)
        {
            var cityDiffers = q.City.Trim().Length > 0 && a.City.Length > 0 && !SameCity(q.City, a.City);
            Fill("city", q.City, a.City, v => q.City = v, SameCity);
            if (!cityDiffers)
            {
                Fill("street", q.Street, a.Street, v => q.Street = v, SameText);
                Fill("postal", q.PostalCode, a.PostalCode, v => q.PostalCode = v, SameText);
            }
        }
        foreach (var (field, proposed, current) in result.Differs)
            issues?.Warning("WB-AIP-DIFF", $"{who}: {FieldName(field, true)} — AI предлага „{proposed}“, в програмата е „{current}“; не е променено.",
                $"{who}: {FieldName(field, false)} — the AI proposes '{proposed}', the program has '{current}'; not changed.", a.At, ColumnOf(field), proposed);
        if (!result.Changed) return result;

        result.Before = p.Copy();
        p.Registration = q.Registration;
        p.Vat = q.Vat;
        p.RegistrationSource = q.RegistrationSource;
        p.VatSource = q.VatSource;
        // Country, city, street and postal code, and the record of the test values that are left.
        TestValues.Merge(p, q);
        if (result.Filled.Any(f => f is "country" or "city" or "street" or "postal")) p.AddressSource = PartySources.Ai;
        return result;
    }

    /// <summary>Puts a party back as it was before <see cref="Apply"/> (an AI answer VIES did not confirm).</summary>
    public static void Undo(PartyRecord p, AiPartyApplied applied)
    {
        if (applied.Before is not { } b) return;
        p.Registration = b.Registration;
        p.Vat = b.Vat;
        p.Country = b.Country;
        p.City = b.City;
        p.Street = b.Street;
        p.PostalCode = b.PostalCode;
        p.Notes = b.Notes;
        p.RegistrationSource = b.RegistrationSource;
        p.VatSource = b.VatSource;
        p.AddressSource = b.AddressSource;
    }

    /// <summary>"ЕИК/рег. №", "ДДС номер" … for a field of <see cref="Fields"/>.</summary>
    public static string FieldName(string field, bool bulgarian) => field switch
    {
        "registration" => bulgarian ? "ЕИК/рег. №" : "EIK/registration no.",
        "vat" => bulgarian ? "ДДС номер" : "VAT number",
        "country" => bulgarian ? "държава" : "country",
        "city" => bulgarian ? "населено място" : "city",
        "street" => bulgarian ? "улица" : "street",
        "postal" => bulgarian ? "пощенски код" : "postal code",
        _ => field,
    };

    private static string ColumnOf(string field) => field switch
    {
        "registration" => "D", "vat" => "E", "country" => "F", "city" => "G", "street" => "H", "postal" => "I", _ => "",
    };

    /// <summary>The numbers that identify a party: its keys (EIK, VAT, registration) and the VAT number without its prefix.</summary>
    private static HashSet<string> Numbers(string registration, string vat, string country)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (kind, key) in PartyIdentity.Of(null, registration, vat, country).Keys)
        {
            if (kind == RegistryKinds.Name) continue;
            set.Add(key);
            if (kind == RegistryKinds.Vat && key.Length > 2) set.Add(key[2..]);
        }
        return set;
    }

    private static string Plain(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static bool SameId(string a, string b)
    {
        string Norm(string s)
        {
            var p = Plain(s);
            return p.StartsWith("GR", StringComparison.Ordinal) ? "EL" + p[2..] : p;
        }
        return Norm(a) == Norm(b);
    }

    private static bool SameText(string a, string b) => Plain(a) == Plain(b);

    /// <summary>The same place: "гр. София" and "София", case, spaces and punctuation aside.</summary>
    public static bool SameCity(string a, string b) => Plain(CityOf(a)) == Plain(CityOf(b));

    /// <summary>
    /// The name VIES gives shares a word (three letters or more, the legal forms aside) with one of the other names — the
    /// AI's official name, the books' name: the same company, as far as names can tell. True when a side has no such word.
    /// </summary>
    public static bool SameCompanyName(string vies, params string[] others)
    {
        var mine = NameWords(vies);
        var theirs = others.SelectMany(NameWords).ToHashSet(StringComparer.Ordinal);
        return mine.Count == 0 || theirs.Count == 0 || mine.Overlaps(theirs);
    }

    private static readonly HashSet<string> LegalWords = new(StringComparer.Ordinal)
    {
        "ЕООД", "ООД", "ЕАД", "АДСИЦ", "ДЗЗД", "LIMITED", "LTD", "GMBH", "SARL", "SRL", "SPA", "INC", "LLC", "CORP", "COMPANY", "THE", "AND", "UND",
    };

    private static HashSet<string> NameWords(string name) =>
        Regex.Matches(name.ToUpperInvariant(), @"\p{L}{3,}").Select(m => m.Value).Where(w => !LegalWords.Contains(w)).ToHashSet(StringComparer.Ordinal);
}
