using System.Globalization;
using ClosedXML.Excel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Storage;

/// <summary>How sure the one who filled in a product (an AI assistant or a person) is of its CN code and unit.</summary>
public enum AiCertainty
{
    /// <summary>Not given: a value typed in by hand. Applied.</summary>
    None,

    /// <summary>The name identifies the goods and one code fits. Applied.</summary>
    High,

    /// <summary>The heading is clear, the 8-digit code depends on a detail the name does not give. Applied, with a note.</summary>
    Medium,

    /// <summary>The name does not say what the product is. Not applied: the user decides.</summary>
    Low,
}

/// <summary>A row of the AI workbook as read back, and whether it may be applied.</summary>
public sealed record AiProductRow(int Row, string ProductCode, string GoodsServices, string CnCode, string Uom, AiCertainty Certainty,
    string Note, string Alternatives)
{
    /// <summary>The kind, CN code and unit may be applied: the certainty is not low and the code, if any, is valid.</summary>
    public bool Apply { get; init; }

    /// <summary>
    /// The assistant wrote something of its own in the row: a certainty, a note or other codes. A row without any is
    /// one it has not come to yet (a long list is done in parts), unless its kind, code or unit were changed by hand.
    /// </summary>
    public bool Answered => Certainty != AiCertainty.None || Note.Length > 0 || Alternatives.Length > 0;

    /// <summary>The unit is one of the NRA's.</summary>
    public bool UnitOk { get; init; }
}

/// <summary>What was read from an AI workbook.</summary>
public sealed class AiWorkbookResult
{
    public List<AiProductRow> Rows { get; } = new();
    public IssueList Issues { get; } = new();
}

/// <summary>
/// The workbook for filling in the products' CN codes and units with an AI assistant (Claude, ChatGPT …) or by hand.
/// <list type="bullet">
/// <item>"Продукти за AI": the products to fill in, with the columns of the products workbook (code, account, account
/// name, description, goods or services, CN code, unit, group) and three for the answer: certainty, a note or question,
/// other possible codes;</item>
/// <item>"КН8": the NRA's CN8 list with section, chapter and heading, and the two codes the NRA adds (00000000 for
/// services, 0 when no CN code applies);</item>
/// <item>"Мерни единици": the NRA's units, the common ones first;</item>
/// <item>"Указания": the rules, for an assistant that reads only the file.</item>
/// </list>
/// The file holds no client name, parties, amounts or personal data: it is meant to be given to an outside service.
/// Read back (<see cref="Read"/>), a row of low certainty, a code not in the list or a unit not in the list is not
/// applied: the user decides.
/// </summary>
public static class ProductAiWorkbook
{
    public const string ProductsSheet = "Продукти за AI";
    public const string CnSheet = "КН8";
    public const string UnitsSheet = "Мерни единици";
    public const string GuideSheet = "Указания";
    private const string ListsSheet = "Списъци";
    private const int HeaderRow = 5;
    private const int FirstRow = 6;

    /// <summary>The columns of the products sheet, A to K.</summary>
    public static readonly IReadOnlyList<string> Headers = new[]
    {
        "Код на продукта / Product code",
        "Сметка по подразбиране / Default account",
        "Име на сметката / Account name",
        "Описание / Description",
        "Стока/Услуга (01/02) / Goods/Services",
        "Код по КН (8 цифри) / CN code",
        "Мярка / Unit",
        "Група / Group",
        "Сигурност / Certainty",
        "Бележка или въпрос / Note or question",
        "Други възможни кодове / Other possible codes",
    };

    private static readonly double[] Widths = { 18, 14, 30, 42, 13, 15, 10, 16, 12, 52, 28 };

    /// <summary>The columns the answer goes into: E, F, G, I, J, K.</summary>
    private static readonly bool[] Answer = { false, false, false, false, true, true, true, false, true, true, true };

    /// <summary>The words of the certainty column.</summary>
    public static readonly IReadOnlyList<string> CertaintyWords = new[] { "Висока", "Средна", "Ниска" };

    /// <summary>The NRA's notes on the NC8_TARIC sheet of Appendix 2, quoted in the guide sheet.</summary>
    public static readonly IReadOnlyList<string> NraNotes = new[]
    {
        "„Обща категория за попълване на продуктовия код на УСЛУГИ в SAF-T файла: 00000000 (съответния код се посочва за получени или извършени услуги и не представлява категория стоки - класифицирани другаде)“",
        "„В случаите, когато кодът по КН за продукта не е приложим, за попълване на кода на продукта в SAF-T файла се използва код 0 (нула)“",
        "„Продуктовите кодове за получени, произведени или продадени стоки е съответния код по Комбинираната номенклатура (КН) - 2026“; „Кодовете по КН8 - 2026 ... са актуални към 01.01.2026 г.“",
    };

    private static readonly XLColor Navy = XLColor.FromHtml("#1F3A5F");
    private static readonly XLColor EditFill = XLColor.FromHtml("#FFF2CC");
    private static readonly XLColor ReadFill = XLColor.FromHtml("#F2F2F2");

    /// <summary>The usual file name: no client name, as the file goes to an outside service.</summary>
    public static string FileName(DateTime when) => $"Продукти за AI {when:yyyy-MM-dd}.xlsx";

    // ------------------------------------------------------------------ export

    /// <summary>Writes the workbook for <paramref name="products"/> (the ones to fill in, as the user chose them).</summary>
    /// <param name="clientKey">The client's code (<see cref="ClientOptions.FileKey"/>): the file is stamped with it, not with the client's name or EIK.</param>
    public static void Export(string path, IReadOnlyList<ProductMap> products, IReadOnlyCollection<AccountMap> accounts, ReferenceData r, string? clientKey = null)
    {
        using var wb = new XLWorkbook();
        var units = Units(r);
        var products_ = AddProducts(wb, products, accounts);
        AddCn(wb, r);
        AddUnits(wb, units);
        AddGuide(wb);
        var lists = AddLists(wb);
        Validate(products_, products.Count, lists, units.Count);
        products_.SetTabActive();
        FileStamps.Write(wb, new FileStamp { Kind = FileKinds.ProductsAi, ClientKey = clientKey });
        wb.SaveAs(path);
    }

    private static IXLWorksheet AddProducts(XLWorkbook wb, IReadOnlyList<ProductMap> products, IReadOnlyCollection<AccountMap> accounts)
    {
        var ws = wb.Worksheets.Add(ProductsSheet);
        ws.Cell(1, 1).Value = "Продукти за попълване: вид, код по КН и мярка";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = "Попълнете жълтите колони E, F, G, I, J и K по лист „Указания“. Не променяйте колони A–D и H и не добавяйте, не трийте и не пренареждайте редове.";
        ws.Cell(3, 1).Value = "Fill in the yellow columns E, F, G, I, J and K as sheet 'Указания' says. Do not change columns A–D and H, and do not add, delete or reorder rows.";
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

        var names = accounts.GroupBy(a => a.Account, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
        var row = FirstRow;
        foreach (var p in products)
        {
            Put(ws, row, 1, p.ProductCode);
            Put(ws, row, 2, p.Account);
            Put(ws, row, 3, names.GetValueOrDefault(p.Account) ?? names.GetValueOrDefault(p.Account.Split('/')[0]));
            Put(ws, row, 4, p.Description);
            Put(ws, row, 5, p.GoodsServices);
            Put(ws, row, 6, p.CnCode);
            Put(ws, row, 7, p.Uom);
            Put(ws, row, 8, p.ProductGroup);
            row++;
        }

        var last = Math.Max(FirstRow, FirstRow + products.Count - 1);
        for (var c = 1; c <= Headers.Count; c++)
        {
            var range = ws.Range(FirstRow, c, last, c);
            range.Style.Fill.BackgroundColor = Answer[c - 1] ? EditFill : ReadFill;
            range.Style.NumberFormat.Format = "@";
            range.Style.Alignment.WrapText = c is 4 or 10;
        }
        ws.SheetView.FreezeRows(HeaderRow);
        ws.Range(HeaderRow, 1, last, Headers.Count).SetAutoFilter();
        ws.SetTabColor(XLColor.FromHtml("#2E75B6"));
        return ws;
    }

    private static void AddCn(XLWorkbook wb, ReferenceData r)
    {
        var ws = wb.Worksheets.Add(CnSheet);
        string[] headers = { "Раздел", "Име на раздела", "Глава", "Име на главата", "Позиция", "Име на позицията", "Код по КН", "Описание", "Степен на подробност" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        var rows = new List<object[]>
        {
            new object[] { "", "", "", "", "", "", ProductNeeds.ServiceCn, "Услуги — обща категория по указанието на НАП (не са стоки)", "" },
            new object[] { "", "", "", "", "", "", "0", "Кодът по КН не е приложим за продукта (указание на НАП)", "" },
        };
        rows.AddRange(CnSearch.Catalog(r).Select(e => new object[]
        {
            e.Section, e.SectionName, e.Chapter, e.ChapterName, e.Heading, e.HeadingName, e.Code, e.Name,
            e.Level > 0 ? e.Level.ToString(CultureInfo.InvariantCulture) : "",
        }));
        ws.Range(2, 1, rows.Count + 1, headers.Length).Style.NumberFormat.Format = "@";
        ws.Cell(2, 1).InsertData(rows);
        double[] widths = { 8, 40, 7, 40, 9, 50, 11, 60, 6 };
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, rows.Count + 1, headers.Length).SetAutoFilter();
    }

    /// <summary>The NRA's units, the common ones first (marked "да").</summary>
    private static List<(CodeItem Unit, bool Common)> Units(ReferenceData r)
    {
        var all = r.UnitsOfMeasure.GroupBy(u => u.Code, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var common = ProductNeeds.CommonUnits.Select(c => all.FirstOrDefault(u => u.Code == c)).OfType<CodeItem>().ToList();
        return common.Select(u => (u, true))
                     .Concat(all.Except(common).OrderBy(u => u.Code, StringComparer.Ordinal).Select(u => (u, false)))
                     .ToList();
    }

    private static void AddUnits(XLWorkbook wb, List<(CodeItem Unit, bool Common)> units)
    {
        var ws = wb.Worksheets.Add(UnitsSheet);
        string[] headers = { "Код", "Наименование", "Наименование (EN)", "Често ползвана" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        ws.Range(2, 1, units.Count + 1, 1).Style.NumberFormat.Format = "@";
        ws.Cell(2, 1).InsertData(units.Select(u => new object[] { u.Unit.Code, u.Unit.Name, u.Unit.NameEn ?? "", u.Common ? "да" : "" }));
        double[] widths = { 9, 40, 40, 14 };
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, units.Count + 1, headers.Length).SetAutoFilter();
    }

    /// <summary>The lines of the guide sheet (Bulgarian, then English).</summary>
    public static IReadOnlyList<string> GuideLines { get; } = new[]
    {
        "Указания за попълване — за човек или за AI асистент (Claude, ChatGPT и др.)",
        "",
        "1. Лист „Продукти за AI“: всеки ред е продукт на клиента, на който липсва код по КН или мярка. Ред 5 е заглавният, данните започват от ред 6.",
        "2. Попълват се само жълтите колони: E (Стока/Услуга), F (Код по КН), G (Мярка), I (Сигурност), J (Бележка или въпрос) и K (Други възможни кодове). Колони A–D и H не се променят. Не се добавят, трият или пренареждат редове и не се преименуват листове.",
        "3. Колона E: „01“ за стока, „02“ за услуга.",
        "4. Колона F: за стока — 8-цифрен код от колона G на лист „КН8“, записан като текст с водещите нули (например 04012011, не 4012011). За услуга — 00000000. Ако за стоката няма приложим код по КН — 0. Кодове не се измислят: всеки код в колона F трябва да го има в лист „КН8“. За някои позиции списъкът на НАП няма име (колона F на „КН8“ е празна, например 2203 — бира от малц): търси ги по първите 4 цифри.",
        "5. Колона G: кодът от колона A на лист „Мерни единици“ за мярката, в която се броят количествата във фактурите. H87 (бройка) за артикули, които се продават на брой; KGM (килограм) за стоки на тегло; LTR (литър) за течности в насипно състояние; MTR (метър), MTK (кв. метър), MTQ (куб. метър), SET (комплект), PR (чифт). За услуги обикновено H87 или HUR (час). Най-често ползваните мерки са първи в листа.",
        "6. Колона I — сигурността на кода и мярката, една от думите „Висока“, „Средна“ или „Ниска“:",
        "   • Висока — името ясно казва каква е стоката (или услугата) и ѝ пасва само един код по КН.",
        "   • Средна — позицията (първите 4 цифри на кода) е ясна, но изборът между 8-цифрените кодове зависи от подробност, която името не дава (процент масленост, опаковка, материал, размер …). Попълнете най-вероятния код, в J напишете коя подробност решава, а в K — другите възможни кодове.",
        "   • Ниска — името е неясно, твърде общо, съкратено, само марка или вътрешен код, или не е ясно дали е стока или услуга. Колона F остава празна; в J напишете въпроса към потребителя, а в K — до 3 възможни кода.",
        "7. Колона J: кратко защо е избран кодът, или въпросът, който трябва да се уточни. Колона K: другите възможни кодове, разделени със запетая.",
        "8. Програмата прилага редовете със сигурност „Висока“ и „Средна“. Редовете с „Ниска“ не се прилагат: решава потребителят.",
        "9. Указанията на НАП (лист NC8_TARIC на Приложение 2):",
        "   " + "{0}",
        "   " + "{1}",
        "   " + "{2}",
        "10. Файлът не съдържа името на клиента, контрагенти, суми или лични данни.",
        "",
        "Instructions (English summary)",
        "Fill in only the yellow columns of sheet 'Продукти за AI': E goods (01) or services (02); F the 8-digit CN code from column G of sheet 'КН8', written as text with its leading zeros, 00000000 for services, 0 when no CN code applies, never a code that is not in the sheet; G the unit code from column A of sheet 'Мерни единици' in which the invoices count the quantity; I the certainty: Висока (high: the name says what it is and one code fits), Средна (medium: the heading is clear, the 8-digit code depends on a detail the name lacks — give the most likely code, say in J what decides, list the others in K), Ниска (low: the name does not say what it is — leave F empty, put the question in J and up to 3 possible codes in K); J a short reason or the question; K other possible codes. Do not change columns A–D and H, and do not add, delete or reorder rows or rename sheets. The program applies high and medium rows; low ones are left for the user to decide.",
    }.Select(l => string.Format(CultureInfo.InvariantCulture, l, NraNotes[0], NraNotes[1], NraNotes[2])).ToList();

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

    /// <summary>The drop-down lists (goods/services, certainty), on a hidden sheet.</summary>
    private static (IXLRange Kinds, IXLRange Certainty) AddLists(XLWorkbook wb)
    {
        var ws = wb.Worksheets.Add(ListsSheet);
        ws.Cell(1, 1).Value = "Стока/Услуга";
        ws.Cell(2, 1).SetValue("01");
        ws.Cell(3, 1).SetValue("02");
        ws.Cell(1, 2).Value = "Сигурност";
        for (var i = 0; i < CertaintyWords.Count; i++) ws.Cell(i + 2, 2).Value = CertaintyWords[i];
        ws.Hide();
        return (ws.Range(2, 1, 3, 1), ws.Range(2, 2, CertaintyWords.Count + 1, 2));
    }

    private static void Validate(IXLWorksheet ws, int count, (IXLRange Kinds, IXLRange Certainty) lists, int units)
    {
        var last = Math.Max(FirstRow, FirstRow + count - 1);
        void List(int col, IXLRange range)
        {
            var dv = ws.Range(FirstRow, col, last, col).CreateDataValidation();
            dv.List(range, true);
            dv.IgnoreBlanks = true;
            dv.ErrorStyle = XLErrorStyle.Warning;
        }
        List(5, lists.Kinds);
        List(9, lists.Certainty);
        List(7, ws.Workbook.Worksheet(UnitsSheet).Range(2, 1, units + 1, 1));
    }

    private static void Put(IXLWorksheet ws, int row, int col, string? value)
    {
        if (!string.IsNullOrEmpty(value)) ws.Cell(row, col).SetValue(value);
    }

    // ------------------------------------------------------------------ read

    /// <summary>The columns read back, by the start of their Bulgarian header or a part of the English one.</summary>
    private static readonly (string Key, string Bg, string En)[] Columns =
    {
        ("code", "Код на продукта", "Product code"),
        ("kind", "Стока/Услуга", "Goods/Services"),
        ("cn", "Код по КН", "CN code"),
        ("unit", "Мярка", "Unit"),
        ("certainty", "Сигурност", "Certainty"),
        ("note", "Бележка", "Note"),
        ("other", "Други възможни", "Other possible"),
    };

    /// <summary>
    /// True when the file is an AI workbook (it has the products sheet with its header). The sheet names are read
    /// first, from the file's index alone: a mini workbook or the AI workbook as exported is told without loading it.
    /// </summary>
    public static bool IsAiWorkbook(string path)
    {
        var names = SheetNames(path);
        if (names is not null)
        {
            if (names.Contains(ProductsSheet)) return true;
            if (names.Any(ClientWorkbooks.IsMiniSheet)) return false;
        }
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var wb = new XLWorkbook(stream);
            return FindProducts(wb) is not null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The names of a workbook's sheets, from xl/workbook.xml without loading the cells; null when that cannot be read.</summary>
    internal static List<string>? SheetNames(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
            if (zip.GetEntry("xl/workbook.xml") is not { } entry) return null;
            using var xml = entry.Open();
            return System.Xml.Linq.XDocument.Load(xml).Descendants()
                .Where(e => e.Name.LocalName == "sheet")
                .Select(e => (string?)e.Attribute("name") ?? "")
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The sheet with the products and its header row: found by the headers "Код на продукта" and "Сигурност", whatever
    /// the sheet's name or the header's row, as an assistant may write the file anew.
    /// </summary>
    internal static (IXLWorksheet Sheet, int Header, Dictionary<string, int> Cols)? FindProducts(XLWorkbook wb)
    {
        foreach (var ws in wb.Worksheets.OrderBy(w => w.Name == ProductsSheet ? 0 : 1))
        {
            var lastCol = Math.Min(ws.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
            for (var row = 1; row <= 12; row++)
            {
                var cols = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var c = 1; c <= lastCol; c++)
                {
                    var t = ClientWorkbooks.Text(ws.Cell(row, c));
                    if (t.Length == 0) continue;
                    foreach (var (key, bg, en) in Columns)
                        if (!cols.ContainsKey(key) && (t.StartsWith(bg, StringComparison.OrdinalIgnoreCase) || t.Contains(en, StringComparison.OrdinalIgnoreCase)))
                        {
                            cols[key] = c;
                            break;
                        }
                }
                if (cols.ContainsKey("code") && cols.ContainsKey("certainty")) return (ws, row, cols);
            }
        }
        return null;
    }

    /// <summary>
    /// Reads the answers back. A row is applied (<see cref="AiProductRow.Apply"/>) unless its certainty is low or not
    /// understood, or its CN code is not 8 digits from the list, 00000000 or 0. A unit not in the NRA's list is not applied.
    /// </summary>
    public static AiWorkbookResult Read(string path, ReferenceData r)
    {
        var result = new AiWorkbookResult();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var wb = new XLWorkbook(stream);
        if (FindProducts(wb) is not { } found)
        {
            result.Issues.Error("WB-AI-SHEET",
                $"„{Path.GetFileName(path)}“ няма лист с колони „Код на продукта“ и „Сигурност“ — това не е файлът „Продукти за AI“, експортиран от програмата.",
                $"'{Path.GetFileName(path)}' has no sheet with the columns 'Код на продукта' and 'Сигурност' — it is not the 'Продукти за AI' workbook exported by the program.");
            return result;
        }
        var (ws, header, cols) = found;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var last = ws.LastRowUsed()?.RowNumber() ?? header;
        for (var row = header + 1; row <= last; row++)
        {
            IXLCell? Cell(string key) => cols.TryGetValue(key, out var c) ? ws.Cell(row, c) : null;
            string Get(string key) => Cell(key) is { } cell ? ClientWorkbooks.Text(cell) : "";
            var at = $"{ws.Name}!{row}";
            var code = Get("code");
            var kindText = Get("kind");
            var certaintyText = Get("certainty");
            var unit = Get("unit").ToUpperInvariant();
            var cnText = Get("cn");
            if (code.Length == 0)
            {
                if (kindText.Length + cnText.Length + unit.Length + certaintyText.Length > 0)
                    result.Issues.Error("WB-AI-CODE", "Ред без код на продукта — пропуснат.", "Row without a product code — skipped.", at, "A");
                continue;
            }
            if (!seen.Add(code))
            {
                result.Issues.Error("WB-AI-DUP", $"Продукт {code} се повтаря — ползва се първият ред.", $"Product {code} is repeated — the first row is used.", at, "A", code);
                continue;
            }
            var kind = Kind(kindText);
            if (kindText.Length > 0 && kind.Length == 0)
                result.Issues.Warning("WB-AI-GS", $"Продукт {code}: вид „{kindText}“ — 01 (стока) или 02 (услуга); пренебрегнат.",
                    $"Product {code}: kind '{kindText}' — 01 (goods) or 02 (services); ignored.", at, "E", kindText);
            var cn = CnOf(Cell("cn"), kind);
            var certainty = ParseCertainty(certaintyText, out var known);
            var note = Get("note");
            var other = Get("other");
            var apply = true;
            if (!known)
                result.Issues.Warning("WB-AI-CERT", $"Продукт {code}: сигурност „{certaintyText}“ не е „Висока“, „Средна“ или „Ниска“ — приема се за ниска.",
                    $"Product {code}: certainty '{certaintyText}' is not 'Висока', 'Средна' or 'Ниска' — taken as low.", at, "I", certaintyText);
            if (certainty == AiCertainty.Low)
            {
                apply = false;
                // The AI's question and candidates, after the message (" " + …, so the message has no trailing space).
                var question = string.Concat(new[] { note, other.Length > 0 ? $"({other})" : "" }.Where(t => t.Length > 0).Select(t => " " + t));
                result.Issues.Warning("WB-AI-LOW", $"Продукт {code}: ниска сигурност — не е приложен, решете Вие.{question}",
                    $"Product {code}: low certainty — not applied, you decide.{question}", at, "I", code);
            }
            else if (cn.Length > 0 && !(cn == "0" || cn == ProductNeeds.ServiceCn || ProductNeeds.IsCnFormat(cn)))
            {
                apply = false;
                result.Issues.Error("WB-AI-CN", $"Продукт {code}: код по КН „{cn}“ — 8 цифри, 00000000 за услуги или 0; не е приложен.",
                    $"Product {code}: CN code '{cn}' — 8 digits, 00000000 for services or 0; not applied.", at, "F", cn);
            }
            else if (cn.Length == 8 && cn != ProductNeeds.ServiceCn && !r.Contains(ListNames.CnCodes, cn))
            {
                apply = false;
                result.Issues.Warning("WB-AI-CNNOM", $"Продукт {code}: код по КН „{cn}“ го няма в номенклатурата КН8 — не е приложен.",
                    $"Product {code}: CN code '{cn}' is not in the CN8 nomenclature — not applied.", at, "F", cn);
            }
            var unitOk = unit.Length > 0 && r.Contains(ListNames.UnitsOfMeasure, unit);
            if (apply && unit.Length > 0 && !unitOk)
                result.Issues.Warning("WB-AI-UOM", $"Продукт {code}: мярка „{unit}“ я няма в номенклатурата на НАП — не е приложена.",
                    $"Product {code}: unit '{unit}' is not in the NRA's list — not applied.", at, "G", unit);
            result.Rows.Add(new AiProductRow(row, code, kind, cn, unit, certainty, note, other) { Apply = apply, UnitOk = unitOk });
        }
        return result;
    }

    /// <summary>
    /// Applies a row read back to a product: the CN code (00000000 makes it a service, an 8-digit code goods; with 0 the
    /// kind given stays), the kind when no code is given, and the unit when it is the NRA's. Returns whether anything changed.
    /// </summary>
    public static bool Apply(ProductMap p, AiProductRow a)
    {
        if (!a.Apply) return false;
        var before = (p.GoodsServices, p.CnCode, p.Uom);
        if (a.CnCode.Length > 0)
        {
            p.CnCode = a.CnCode;
            if (a.CnCode == ProductNeeds.ServiceCn) p.GoodsServices = "02";
            else if (a.CnCode != "0") p.GoodsServices = "01";
            else if (a.GoodsServices.Length > 0) p.GoodsServices = a.GoodsServices;
        }
        else if (a.GoodsServices.Length > 0) p.GoodsServices = a.GoodsServices;
        if (a.UnitOk) p.Uom = a.Uom;
        ProductNeeds.FillDefaults(p);
        return before != (p.GoodsServices, p.CnCode, p.Uom);
    }

    /// <summary>
    /// Finds the product a row read back is for: by its code (case ignored), or — when Excel turned a numeric code into
    /// a number and dropped its leading zeros — by the code without them, when only one product has it.
    /// </summary>
    public static Func<string, T?> Matcher<T>(IEnumerable<T> products, Func<T, string> codeOf) where T : class
    {
        var exact = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        var unpadded = new Dictionary<string, List<T>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in products)
        {
            var c = codeOf(p).Trim();
            if (c.Length == 0) continue;
            exact.TryAdd(c, p);
            if (!c.All(char.IsAsciiDigit)) continue;
            var key = c.TrimStart('0');
            if (!unpadded.TryGetValue(key, out var list)) unpadded[key] = list = new List<T>();
            list.Add(p);
        }
        return code =>
        {
            var c = code.Trim();
            if (exact.TryGetValue(c, out var p)) return p;
            return c.Length > 0 && c.All(char.IsAsciiDigit) && unpadded.TryGetValue(c.TrimStart('0'), out var list) && list.Count == 1 ? list[0] : null;
        };
    }

    /// <summary>"Висока", "high", "95%", "0.95" … The empty text is <see cref="AiCertainty.None"/>; one not understood is low.</summary>
    public static AiCertainty ParseCertainty(string? text, out bool known)
    {
        known = true;
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0) return AiCertainty.None;
        if (t.StartsWith("вис", StringComparison.Ordinal) || t.StartsWith("high", StringComparison.Ordinal) || t is "h" or "в") return AiCertainty.High;
        if (t.StartsWith("сред", StringComparison.Ordinal) || t.StartsWith("med", StringComparison.Ordinal) || t is "m" or "с") return AiCertainty.Medium;
        if (t.StartsWith("ниск", StringComparison.Ordinal) || t.StartsWith("low", StringComparison.Ordinal) || t is "l" or "н") return AiCertainty.Low;
        var n = t.TrimEnd('%').Trim().Replace(',', '.');
        if (double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0)
        {
            if (v <= 1) v *= 100;
            return v >= 90 ? AiCertainty.High : v >= 60 ? AiCertainty.Medium : AiCertainty.Low;
        }
        known = false;
        return AiCertainty.Low;
    }

    /// <summary>The word of a certainty, as the workbook writes it.</summary>
    public static string Word(AiCertainty c) => c switch
    {
        AiCertainty.High => CertaintyWords[0],
        AiCertainty.Medium => CertaintyWords[1],
        AiCertainty.Low => CertaintyWords[2],
        _ => "",
    };

    /// <summary>01 or 02 from "01", "1", "стока", "goods" …; "" when not understood.</summary>
    private static string Kind(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        if (t is "01" or "1" || t.StartsWith("сток", StringComparison.Ordinal) || t.StartsWith("good", StringComparison.Ordinal)) return "01";
        if (t is "02" or "2" || t.StartsWith("услуг", StringComparison.Ordinal) || t.StartsWith("servic", StringComparison.Ordinal)) return "02";
        return "";
    }

    /// <summary>
    /// The CN code of a cell: spaces and dots dropped, and the leading zero Excel drops from a number put back
    /// (4012011 → 04012011). A number 0 is 00000000 for a service (the zeros of 00000000 dropped), else 0.
    /// </summary>
    private static string CnOf(IXLCell? cell, string kind)
    {
        if (cell is null) return "";
        var v = cell.Value;
        if (v.IsNumber)
        {
            var d = v.GetNumber();
            if (d == 0) return kind == "02" ? ProductNeeds.ServiceCn : "0";
            if (d != Math.Floor(d) || d < 0) return d.ToString(CultureInfo.InvariantCulture);
            var s = ((long)d).ToString(CultureInfo.InvariantCulture);
            return s.Length == 7 ? "0" + s : s;
        }
        var t = ProductNeeds.CleanCn(ClientWorkbooks.Text(cell));
        if (t.Length == 7 && t.All(char.IsAsciiDigit)) return "0" + t;
        return t;
    }
}
