using System.Text.RegularExpressions;
using ClosedXML.Excel;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Storage;

/// <summary>A row of the accounts workbook for AI as read back, and whether it may be applied.</summary>
public sealed record AiAccountRow(int Row, string Account, string NraAccount, string AccountType, AiCertainty Certainty, string Note, string Alternatives)
{
    /// <summary>The NRA account and the type may be applied: the certainty is not low and the account, if any, is in the NRA chart.</summary>
    public bool Apply { get; init; }

    /// <summary>The assistant wrote something of its own in the row: a certainty, a note or other accounts (see <see cref="AiProductRow.Answered"/>).</summary>
    public bool Answered => Certainty != AiCertainty.None || Note.Length > 0 || Alternatives.Length > 0;
}

/// <summary>What was read from an accounts workbook for AI.</summary>
public sealed class AiAccountsResult
{
    public List<AiAccountRow> Rows { get; } = new();
    public IssueList Issues { get; } = new();
}

/// <summary>
/// The workbook for checking or choosing the NRA account and the type of the client's accounts with an AI assistant
/// (Claude, ChatGPT …) or by hand: for a chart that does not follow the national one, where the program's proposals
/// by number do not hold.
/// <list type="bullet">
/// <item>"Сметки за AI": the accounts as the table shows them — number, name, what the sub-accounts are, the NRA account
/// now and why — and the answer: NRA account and type (filled in with the present ones), certainty, a note or
/// question, other possible accounts;</item>
/// <item>"Сметкоплан на НАП": the NRA chart with its classes and groups;</item>
/// <item>"Указания": the rules, for an assistant that reads only the file.</item>
/// </list>
/// The file holds no client name, parties, amounts or personal data (an IBAN in an account's name is masked): it is
/// meant to be given to an outside service. Read back (<see cref="Read"/>), a row of low certainty or with an account
/// the NRA chart does not have is not applied: the user decides.
/// </summary>
public static class AccountAiWorkbook
{
    public const string AccountsSheet = "Сметки за AI";
    public const string ChartSheet = "Сметкоплан на НАП";
    public const string GuideSheet = "Указания";
    private const string ListsSheet = "Списъци";
    private const int HeaderRow = 5;
    private const int FirstRow = 6;

    /// <summary>The columns of the accounts sheet, A to J.</summary>
    public static readonly IReadOnlyList<string> Headers = new[]
    {
        "Сметка на клиента / Client account",
        "Име на сметката / Account name",
        "Подсметки / Sub-accounts",
        "Сега: сметка по НАП / Now: NRA account",
        "Сега: защо / Now: why",
        "Сметка по НАП / NRA account",
        "Вид / Type",
        "Сигурност / Certainty",
        "Бележка или въпрос / Note or question",
        "Други възможни сметки / Other possible accounts",
    };

    private static readonly double[] Widths = { 14, 42, 18, 14, 30, 14, 17, 12, 52, 28 };

    /// <summary>The columns the answer goes into: F to J.</summary>
    private static readonly bool[] Answer = { false, false, false, false, false, true, true, true, true, true };

    /// <summary>The words of the type column, as written: active, passive, bifunctional.</summary>
    public static readonly IReadOnlyList<string> TypeWords = new[] { "Активна", "Пасивна", "Активно-пасивна" };

    private static readonly XLColor Navy = XLColor.FromHtml("#1F3A5F");
    private static readonly XLColor EditFill = XLColor.FromHtml("#FFF2CC");
    private static readonly XLColor ReadFill = XLColor.FromHtml("#F2F2F2");

    /// <summary>An IBAN in an account's name (bank accounts are often named after it): it would tell whose the file is.</summary>
    private static readonly Regex IbanLike = new(@"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]){11,30}\b", RegexOptions.CultureInvariant);

    /// <summary>The usual file name: no client name, as the file goes to an outside service.</summary>
    public static string FileName(DateTime when) => $"Сметки за AI {when:yyyy-MM-dd}.xlsx";

    // ------------------------------------------------------------------ export

    /// <summary>Writes the workbook for <paramref name="accounts"/> (as the user chose them in the table).</summary>
    /// <param name="clientKey">The client's code (<see cref="ClientOptions.FileKey"/>): the file is stamped with it, not with the client's name or EIK.</param>
    public static void Export(string path, IReadOnlyList<AccountMap> accounts, ReferenceData r, string? clientKey = null)
    {
        using var wb = new XLWorkbook();
        var ws = AddAccounts(wb, accounts, r);
        AddChart(wb, r);
        AddGuide(wb);
        var lists = AddLists(wb);
        Validate(ws, accounts.Count, lists);
        ws.SetTabActive();
        FileStamps.Write(wb, new FileStamp { Kind = FileKinds.AccountsAi, ClientKey = clientKey });
        wb.SaveAs(path);
    }

    /// <summary>The name as written in the file: an IBAN in it masked.</summary>
    public static string Masked(string name) => IbanLike.Replace(name, "[IBAN]");

    private static IXLWorksheet AddAccounts(XLWorkbook wb, IReadOnlyList<AccountMap> accounts, ReferenceData r)
    {
        var ws = wb.Worksheets.Add(AccountsSheet);
        ws.Cell(1, 1).Value = "Сметки за съпоставяне: сметка по сметкоплана на НАП и вид";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = "Попълнете жълтите колони F–J по лист „Указания“. Не променяйте колони A–E и не добавяйте, не трийте и не пренареждайте редове.";
        ws.Cell(3, 1).Value = "Fill in the yellow columns F–J as sheet 'Указания' says. Do not change columns A–E, and do not add, delete or reorder rows.";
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

        var row = FirstRow;
        foreach (var a in accounts)
        {
            Put(ws, row, 1, a.Account);
            Put(ws, row, 2, Masked(a.Name));
            Put(ws, row, 3, SubAccountsWord(a.Analytics));
            Put(ws, row, 4, a.NraAccount);
            Put(ws, row, 5, AccountAdvice.Why(a, r).Bg);
            Put(ws, row, 6, a.NraAccount);
            Put(ws, row, 7, TypeWord(a.AccountType));
            row++;
        }

        var last = Math.Max(FirstRow, FirstRow + accounts.Count - 1);
        for (var c = 1; c <= Headers.Count; c++)
        {
            var range = ws.Range(FirstRow, c, last, c);
            range.Style.Fill.BackgroundColor = Answer[c - 1] ? EditFill : ReadFill;
            range.Style.NumberFormat.Format = "@";
            range.Style.Alignment.WrapText = c is 2 or 5 or 9;
        }
        ws.SheetView.FreezeRows(HeaderRow);
        ws.Range(HeaderRow, 1, last, Headers.Count).SetAutoFilter();
        ws.SetTabColor(XLColor.FromHtml("#2E75B6"));
        return ws;
    }

    private static void AddChart(XLWorkbook wb, ReferenceData r)
    {
        var ws = wb.Worksheets.Add(ChartSheet);
        string[] headers = { "Раздел", "Група", "Сметка", "Наименование" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        var rows = r.Accounts.OrderBy(a => a.Code, StringComparer.Ordinal)
                    .Select(a => new object[] { a.GroupName ?? "", a.Group ?? "", a.Code, a.Name })
                    .ToList();
        ws.Range(2, 1, rows.Count + 1, headers.Length).Style.NumberFormat.Format = "@";
        ws.Cell(2, 1).InsertData(rows);
        double[] widths = { 40, 50, 10, 80 };
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, rows.Count + 1, headers.Length).SetAutoFilter();
    }

    /// <summary>The lines of the guide sheet (Bulgarian, then English).</summary>
    public static IReadOnlyList<string> GuideLines { get; } = new[]
    {
        "Указания за попълване — за човек или за AI асистент (Claude, ChatGPT и др.)",
        "",
        "1. Лист „Сметки за AI“: всеки ред е сметка от сметкоплана на клиента. Ред 5 е заглавният, данните започват от ред 6. Колони A–E казват каква е сметката и какво е съпоставено сега; F и G са попълнени със сегашните стойности.",
        "2. Попълват се само жълтите колони: F (Сметка по НАП), G (Вид), H (Сигурност), I (Бележка или въпрос) и J (Други възможни сметки). Колони A–E не се променят. Не се добавят, трият или пренареждат редове и не се преименуват листове.",
        "3. Колона F: кодът на сметката от колона C на лист „Сметкоплан на НАП“ (3, 4 или 5 цифри, например 411, 4531, 60206). Кодове не се измислят: всеки код във F трябва да го има в листа. Ако сегашната сметка е вярна — остава.",
        "4. Номерата в сметкоплана на клиента невинаги следват Националния сметкоплан: съдете по името на сметката, не по номера. Разход се съпоставя със сметка от раздел 6, приход — от раздел 7, вземане или задължение — от раздел 4 и т.н., каквото и да е първата цифра на номера при клиента.",
        "5. Групите 601, 602, 606 и 609 ги има в сметкоплана на НАП само като 5-цифрени сметки (60201 Разходи за подизпълнители …): за разход от тях се избира 5-цифрената сметка по смисъла на името; „Други …“ (60105, 60212, 60605, 60909) — само когато нито една друга не пасва.",
        "6. Колона C казва какви са подсметките: „клиенти“ или „доставчици“ — подсметките са контрагенти и сметката е сметка за разчети (раздел 4: група 41 за клиенти, група 40 за доставчици); „всяка подсметка отделно“ — всяка подсметка се подава като своя сметка (редовете с „/“ в номера); „обединени в сметката“ — подсметките се сливат.",
        "7. Колона G: „Активна“ (само дебитно салдо: активи, разходи), „Пасивна“ (само кредитно салдо: капитал, задължения, приходи, амортизации) или „Активно-пасивна“ (салдото може да е и дебитно, и кредитно: разчети, текущ резултат).",
        "8. Колона H — сигурността на сметката и вида, една от думите „Висока“, „Средна“ или „Ниска“:",
        "   • Висока — името ясно казва каква е сметката и ѝ пасва една сметка на НАП.",
        "   • Средна — смисълът е ясен, но изборът между две-три сметки на НАП зависи от подробност, която името не дава. Попълнете най-вероятната, в I напишете какво решава, а в J — другите възможни.",
        "   • Ниска — името е неясно, съкратено или твърде общо („Други“, „Разни“, „Сметка 1“). Колона F остава както е; в I напишете въпроса към потребителя, а в J — до 3 възможни сметки.",
        "9. Колона I: кратко защо е избрана сметката, или въпросът, който трябва да се уточни. Колона J: другите възможни сметки, разделени със запетая.",
        "10. Програмата прилага редовете със сигурност „Висока“ и „Средна“. Редовете с „Ниска“ не се прилагат: решава потребителят. Нищо не се записва, докато потребителят не прегледа предложенията.",
        "11. Файлът не съдържа името на клиента, контрагенти, суми или лични данни.",
        "",
        "Instructions (English summary)",
        "Fill in only the yellow columns F–J of sheet 'Сметки за AI' (columns F and G hold the present values): F the NRA account, a code from column C of sheet 'Сметкоплан на НАП' (never one that is not there; keep the present one when it is right); G the type: Активна (active: debit balance only), Пасивна (passive: credit balance only) or Активно-пасивна (bifunctional: either); H the certainty: Висока (high: the name says what the account is and one NRA account fits), Средна (medium: two or three NRA accounts fit — give the most likely, say in I what decides, list the others in J), Ниска (low: the name is unclear — leave F as it is, put the question in I and up to 3 possible accounts in J); I a short reason or the question; J other possible accounts. The client's numbers do not always follow the national chart: judge by the account's name, not by its number. The groups 601, 602, 606 and 609 exist at the NRA only as five-digit accounts. Customers' and suppliers' sub-accounts (column C) belong on settlement accounts (class 4). Do not change columns A–E, and do not add, delete or reorder rows or rename sheets. The program applies high and medium rows; low ones are left for the user to decide.",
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

    /// <summary>The drop-down lists (types, certainty), on a hidden sheet.</summary>
    private static (IXLRange Types, IXLRange Certainty) AddLists(XLWorkbook wb)
    {
        var ws = wb.Worksheets.Add(ListsSheet);
        ws.Cell(1, 1).Value = "Вид";
        for (var i = 0; i < TypeWords.Count; i++) ws.Cell(i + 2, 1).Value = TypeWords[i];
        ws.Cell(1, 2).Value = "Сигурност";
        for (var i = 0; i < ProductAiWorkbook.CertaintyWords.Count; i++) ws.Cell(i + 2, 2).Value = ProductAiWorkbook.CertaintyWords[i];
        ws.Hide();
        return (ws.Range(2, 1, TypeWords.Count + 1, 1), ws.Range(2, 2, ProductAiWorkbook.CertaintyWords.Count + 1, 2));
    }

    private static void Validate(IXLWorksheet ws, int count, (IXLRange Types, IXLRange Certainty) lists)
    {
        var last = Math.Max(FirstRow, FirstRow + count - 1);
        void List(int col, IXLRange range)
        {
            var dv = ws.Range(FirstRow, col, last, col).CreateDataValidation();
            dv.List(range, true);
            dv.IgnoreBlanks = true;
            dv.ErrorStyle = XLErrorStyle.Warning;
        }
        List(7, lists.Types);
        List(8, lists.Certainty);
    }

    private static void Put(IXLWorksheet ws, int row, int col, string? value)
    {
        if (!string.IsNullOrEmpty(value)) ws.Cell(row, col).SetValue(value);
    }

    /// <summary>What the sub-accounts are, in the words of the file.</summary>
    public static string SubAccountsWord(string? analytics) => analytics switch
    {
        Analytics.Customers => "клиенти",
        Analytics.Suppliers => "доставчици",
        Analytics.Split => "всяка подсметка отделно",
        Analytics.Merge => "обединени в сметката",
        _ => "",
    };

    /// <summary>The word of a type, as the file writes it ("" for none).</summary>
    public static string TypeWord(string? type) => type switch
    {
        "Active" => TypeWords[0],
        "Passive" => TypeWords[1],
        "Bifunctional" => TypeWords[2],
        _ => "",
    };

    // ------------------------------------------------------------------ read

    /// <summary>The columns read back, by the start of their Bulgarian header or a part of the English one.</summary>
    private static readonly (string Key, string Bg, string En)[] Columns =
    {
        ("account", "Сметка на клиента", "Client account"),
        ("nra", "Сметка по НАП", "NRA account"),
        ("type", "Вид", "Type"),
        ("certainty", "Сигурност", "Certainty"),
        ("note", "Бележка", "Note"),
        ("other", "Други възможни", "Other possible"),
    };

    /// <summary>True when the file is an accounts workbook for AI (it has the accounts sheet with its header); see <see cref="ProductAiWorkbook.IsAiWorkbook"/>.</summary>
    public static bool IsAiWorkbook(string path)
    {
        var names = ProductAiWorkbook.SheetNames(path);
        if (names is not null)
        {
            if (names.Contains(AccountsSheet)) return true;
            if (names.Any(ClientWorkbooks.IsMiniSheet) || names.Contains(ProductAiWorkbook.ProductsSheet)) return false;
        }
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var wb = new XLWorkbook(stream);
            return FindAccounts(wb) is not null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// The sheet with the accounts and its header row: found by the headers "Сметка на клиента" and "Сигурност", whatever
    /// the sheet's name or the header's row, as an assistant may write the file anew. "Сега: сметка по НАП" is not the
    /// answer's column: the answer's header starts with "Сметка по НАП".
    /// </summary>
    internal static (IXLWorksheet Sheet, int Header, Dictionary<string, int> Cols)? FindAccounts(XLWorkbook wb)
    {
        foreach (var ws in wb.Worksheets.OrderBy(w => w.Name == AccountsSheet ? 0 : 1))
        {
            var lastCol = Math.Min(ws.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
            for (var row = 1; row <= 12; row++)
            {
                var cols = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var c = 1; c <= lastCol; c++)
                {
                    var t = ClientWorkbooks.Text(ws.Cell(row, c));
                    if (t.Length == 0 || t.StartsWith("Сега", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Now", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var (key, bg, en) in Columns)
                        if (!cols.ContainsKey(key) && (t.StartsWith(bg, StringComparison.OrdinalIgnoreCase) || t.Contains(en, StringComparison.OrdinalIgnoreCase)))
                        {
                            cols[key] = c;
                            break;
                        }
                }
                if (cols.ContainsKey("account") && cols.ContainsKey("certainty")) return (ws, row, cols);
            }
        }
        return null;
    }

    /// <summary>
    /// Reads the answers back. A row is applied (<see cref="AiAccountRow.Apply"/>) unless its certainty is low or not
    /// understood, or its NRA account is not in the NRA chart; a type that is not understood is left out.
    /// </summary>
    public static AiAccountsResult Read(string path, ReferenceData r)
    {
        var result = new AiAccountsResult();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var wb = new XLWorkbook(stream);
        if (FindAccounts(wb) is not { } found)
        {
            result.Issues.Error("WB-AIA-SHEET",
                $"„{Path.GetFileName(path)}“ няма лист с колони „Сметка на клиента“ и „Сигурност“ — това не е файлът „Сметки за AI“, експортиран от програмата.",
                $"'{Path.GetFileName(path)}' has no sheet with the columns 'Сметка на клиента' and 'Сигурност' — it is not the 'Сметки за AI' workbook exported by the program.");
            return result;
        }
        var (ws, header, cols) = found;
        var codes = MappingSuggester.NraCodes(r);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var last = ws.LastRowUsed()?.RowNumber() ?? header;
        for (var row = header + 1; row <= last; row++)
        {
            string Get(string key) => cols.TryGetValue(key, out var c) ? ClientWorkbooks.Text(ws.Cell(row, c)) : "";
            var at = $"{ws.Name}!{row}";
            var account = Get("account");
            var nra = NraOf(Get("nra"));
            var typeText = Get("type");
            var certaintyText = Get("certainty");
            if (account.Length == 0)
            {
                if (nra.Length + typeText.Length + certaintyText.Length > 0)
                    result.Issues.Error("WB-AIA-CODE", "Ред без сметка на клиента — пропуснат.", "Row without the client's account — skipped.", at, "A");
                continue;
            }
            if (!seen.Add(account))
            {
                result.Issues.Error("WB-AIA-DUP", $"Сметка {account} се повтаря — ползва се първият ред.", $"Account {account} is repeated — the first row is used.", at, "A", account);
                continue;
            }
            var type = ParseType(typeText);
            if (typeText.Length > 0 && type is null)
                result.Issues.Warning("WB-AIA-TYPE", $"Сметка {account}: вид „{typeText}“ — „Активна“, „Пасивна“ или „Активно-пасивна“; пренебрегнат.",
                    $"Account {account}: type '{typeText}' — 'Активна', 'Пасивна' or 'Активно-пасивна'; ignored.", at, "G", typeText);
            var certainty = ProductAiWorkbook.ParseCertainty(certaintyText, out var known);
            var note = Get("note");
            var other = Get("other");
            var apply = true;
            if (!known)
                result.Issues.Warning("WB-AIA-CERT", $"Сметка {account}: сигурност „{certaintyText}“ не е „Висока“, „Средна“ или „Ниска“ — приема се за ниска.",
                    $"Account {account}: certainty '{certaintyText}' is not 'Висока', 'Средна' or 'Ниска' — taken as low.", at, "H", certaintyText);
            if (certainty == AiCertainty.Low)
            {
                apply = false;
                // The AI's question and candidates, after the message (" " + …, so the message has no trailing space).
                var question = string.Concat(new[] { note, other.Length > 0 ? $"({other})" : "" }.Where(t => t.Length > 0).Select(t => " " + t));
                result.Issues.Warning("WB-AIA-LOW", $"Сметка {account}: ниска сигурност — не е приложена, решете Вие.{question}",
                    $"Account {account}: low certainty — not applied, you decide.{question}", at, "H", account);
            }
            else if (nra.Length > 0 && !codes.Contains(nra))
            {
                apply = false;
                result.Issues.Warning("WB-AIA-NRA", $"Сметка {account}: сметка „{nra}“ я няма в сметкоплана на НАП — не е приложена.",
                    $"Account {account}: '{nra}' is not in the NRA chart — not applied.", at, "F", nra);
            }
            result.Rows.Add(new AiAccountRow(row, account, nra, type ?? "", certainty, note, other) { Apply = apply });
        }
        return result;
    }

    /// <summary>Applies a row read back to an account: its NRA account and its type, when given. Returns whether anything changed.</summary>
    public static bool Apply(AccountMap a, AiAccountRow p)
    {
        if (!p.Apply) return false;
        var before = (a.NraAccount, a.AccountType);
        if (p.NraAccount.Length > 0) a.NraAccount = p.NraAccount;
        if (p.AccountType.Length > 0) a.AccountType = p.AccountType;
        return before != (a.NraAccount, a.AccountType);
    }

    /// <summary>The NRA account of a cell: "411", or the code at the start of "411 — Клиенти"; anything else as written.</summary>
    private static string NraOf(string text)
    {
        var t = text.Trim();
        var m = Regex.Match(t, @"^(\d{3,5})(?!\d)");
        return m.Success ? m.Groups[1].Value : t.Replace(" ", "");
    }

    /// <summary>Active, Passive or Bifunctional from "Активна", "А", "active", "А/П" …; "" when empty, null when not understood.</summary>
    public static string? ParseType(string? text)
    {
        var t = (text ?? "").Trim().ToLowerInvariant().Replace(" ", "");
        if (t.Length == 0) return "";
        if (t.StartsWith("активно-пас", StringComparison.Ordinal) || t.StartsWith("активнопас", StringComparison.Ordinal) ||
            t is "а/п" or "a/p" or "ап" or "ap" or "а-п" or "a-p" || t.StartsWith("bifunc", StringComparison.Ordinal) || t.StartsWith("двуфункц", StringComparison.Ordinal))
            return "Bifunctional";
        if (t.StartsWith("актив", StringComparison.Ordinal) || t.StartsWith("activ", StringComparison.Ordinal) || t is "а" or "a") return "Active";
        if (t.StartsWith("пасив", StringComparison.Ordinal) || t.StartsWith("passiv", StringComparison.Ordinal) || t is "п" or "p") return "Passive";
        return null;
    }
}
