using System.Globalization;
using ClosedXML.Excel;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Storage;

/// <summary>What an import of a mini workbook did.</summary>
public sealed class WorkbookImportResult
{
    public int Read { get; set; }
    public int Added { get; set; }
    public int Changed { get; set; }
    public int Removed { get; set; }
    public IssueList Issues { get; } = new();

    public override string ToString() => $"{Read} read, {Added} added, {Changed} changed, {Removed} removed, {Issues.ErrorCount} error(s), {Issues.WarningCount} warning(s)";
}

/// <summary>An invoice line as the assembler would report it, with the party name for the person filling the workbook.</summary>
public sealed record InvoiceLineExport(InvoiceLineData Line, string PartyName, string DocTypeName)
{
    /// <summary>Where the line comes from (a journal row or the VAT ledger row): the location of its findings.</summary>
    public string? SourceRef { get; init; }

    /// <summary>The VAT ledger row of the document: the location of the document's findings.</summary>
    public string? DocumentRef { get; init; }

    /// <summary>The stored party of the document (0 = none: a protocol of the company itself, or a party not stored).</summary>
    public long PartyId { get; init; }

    /// <summary>The stored line the document was built from (a workbook or the program), null when the reports gave it.</summary>
    public InvoiceLineData? Stored { get; init; }
}

/// <summary>
/// The "mini" workbooks that bring in what the accounting reports do not contain: the account mapping, the parties'
/// identification and addresses, the products per account and the invoice lines (quantity, unit, price). Each is
/// exported from the client database, filled in Excel and imported back. Yellow columns are for editing, grey ones
/// are information; the first column is the key that matches a row to the database.
/// </summary>
public static class ClientWorkbooks
{
    private sealed record Col(string Header, double Width, bool Edit = true, string? List = null, bool Text = true);

    private const int TitleRow = 1;
    private const int HeaderRow = 5;
    private const int FirstRow = 6;
    private const int SpareRows = 300;

    private static readonly XLColor Navy = XLColor.FromHtml("#1F3A5F");
    private static readonly XLColor EditFill = XLColor.FromHtml("#FFF2CC");
    private static readonly XLColor ReadFill = XLColor.FromHtml("#F2F2F2");

    public static readonly string[] AccountTypes = { "Active", "Passive", "Bifunctional" };
    public static readonly string[] AnalyticsValues = { Analytics.Customers, Analytics.Suppliers, Analytics.Split, Analytics.Merge };
    public static readonly string[] QuantityMeanings = { "currency", "quantity" };

    // ------------------------------------------------------------------ common

    /// <summary>The drop-down lists of a workbook (sheet „Списъци“): the code ranges and the ranges for VLOOKUP of the names.</summary>
    private sealed class Lists
    {
        public Dictionary<string, IXLRange> Ranges { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Lookups { get; } = new(StringComparer.Ordinal);

        public string NameFormula(string key, string cell) =>
            Lookups.TryGetValue(key, out var range) ? $"IFERROR(VLOOKUP({cell},{range},2,FALSE),\"\")" : "\"\"";
    }

    private static Lists ListsSheet(XLWorkbook wb, ReferenceData r, IEnumerable<AccountMap>? accounts = null, IEnumerable<ProductMap>? products = null)
    {
        var ws = wb.Worksheets.Add("Списъци");
        var lists = new Lists();
        var col = 1;
        void Add(string key, string header, IEnumerable<(string Code, string Name)> items)
        {
            ws.Cell(1, col).Value = header;
            ws.Cell(1, col).Style.Font.Bold = true;
            var row = 2;
            foreach (var (code, name) in items)
            {
                ws.Cell(row, col).SetValue(code);
                ws.Cell(row, col + 1).SetValue(name);
                row++;
            }
            ws.Column(col).Width = 14;
            ws.Column(col + 1).Width = 50;
            lists.Ranges[key] = ws.Range(2, col, Math.Max(2, row - 1), col);
            lists.Lookups[key] = $"'Списъци'!${ws.Column(col).ColumnLetter()}:${ws.Column(col + 1).ColumnLetter()}";
            col += 3;
        }
        Add("nra", "Сметки НАП / NRA accounts", r.Accounts.Select(a => (a.Code, a.Name)));
        Add("country", "Държави / Countries", r.Countries.Select(c => (c.Code, c.Name)));
        Add("uom", "Мерки / Units", r.UnitsOfMeasure.Select(u => (u.Code, u.Name)));
        Add("tax", "Данъчни кодове / Tax codes", r.TaxCodes.Where(t => t.Code.StartsWith("100", StringComparison.Ordinal)).Select(t => (t.Code, t.Name)));
        Add("type", "Вид / Type", AccountTypes.Select(t => (t, t switch { "Active" => "Активна", "Passive" => "Пасивна", _ => "Активно-пасивна" })));
        Add("analytics", "Подсметки / Sub-accounts", new[]
        {
            (Analytics.Customers, "клиенти — подсметките са клиенти"), (Analytics.Suppliers, "доставчици — подсметките са доставчици"),
            (Analytics.Split, "отделни — всяка подсметка е отделна сметка"), (Analytics.Merge, "обединени — подсметките се сливат в сметката"),
        });
        Add("qty", "Колич. / Quantity", new[] { ("currency", "сума във валута"), ("quantity", "количество") });
        Add("yn", "Да/Не / Yes/No", new[] { ("Y", "да"), ("N", "не") });
        Add("gs", "Стока/Услуга / Goods/Services", new[] { ("01", "стока"), ("02", "услуга") });
        Add("side", "Дневник / Ledger", new[] { ("S", "продажби"), ("P", "покупки") });
        if (accounts is not null)
            Add("acc", "Сметки на клиента / Client accounts", accounts.OrderBy(a => a.Account, AccountComparer.Instance).Select(a => (a.Account, a.Name)));
        if (products is not null)
            Add("prod", "Продукти / Products", products.OrderBy(p => p.ProductCode, StringComparer.OrdinalIgnoreCase).Select(p => (p.ProductCode, p.Description)));
        ws.SheetView.FreezeRows(1);
        ws.SetTabColor(XLColor.FromHtml("#808080"));
        return lists;
    }

    private static IXLWorksheet Sheet(XLWorkbook wb, string name, string title, string noteBg, string noteEn, Col[] cols, Lists lists, int rows)
    {
        var ws = wb.Worksheets.Add(name);
        ws.Cell(TitleRow, 1).Value = title;
        ws.Cell(TitleRow, 1).Style.Font.Bold = true;
        ws.Cell(TitleRow, 1).Style.Font.FontSize = 14;
        ws.Cell(TitleRow + 1, 1).Value = noteBg;
        ws.Cell(TitleRow + 2, 1).Value = noteEn;
        ws.Range(TitleRow + 1, 1, TitleRow + 2, 1).Style.Font.Italic = true;
        ws.Range(TitleRow + 1, 1, TitleRow + 2, 1).Style.Font.FontColor = XLColor.FromHtml("#404040");
        var last = FirstRow + rows + SpareRows - 1;
        for (var i = 0; i < cols.Length; i++)
        {
            var c = cols[i];
            var h = ws.Cell(HeaderRow, i + 1);
            h.Value = c.Header;
            h.Style.Font.Bold = true;
            h.Style.Font.FontColor = XLColor.White;
            h.Style.Fill.BackgroundColor = Navy;
            h.Style.Alignment.WrapText = true;
            h.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ws.Column(i + 1).Width = c.Width;
            var range = ws.Range(FirstRow, i + 1, last, i + 1);
            range.Style.Fill.BackgroundColor = c.Edit ? EditFill : ReadFill;
            if (c.Text) range.Style.NumberFormat.Format = "@";
            if (c.Edit && c.List is not null && lists.Ranges.TryGetValue(c.List, out var list))
            {
                var dv = range.CreateDataValidation();
                dv.List(list, true);
                dv.IgnoreBlanks = true;
                dv.ErrorStyle = XLErrorStyle.Warning;
                dv.ShowErrorMessage = true;
                dv.ErrorTitle = "Стойност извън списъка / Value not in list";
                dv.ErrorMessage = "Изберете от списъка (лист „Списъци“).\nChoose from the list (sheet 'Списъци').";
            }
        }
        ws.Row(HeaderRow).Height = 32;
        ws.SheetView.FreezeRows(HeaderRow);
        ws.Range(HeaderRow, 1, Math.Max(HeaderRow + 1, FirstRow + rows - 1), cols.Length).SetAutoFilter();
        wb.Worksheet(name).SetTabColor(XLColor.FromHtml("#2E75B6"));
        return ws;
    }

    private static void Put(IXLWorksheet ws, int row, int col, string? value)
    {
        if (!string.IsNullOrEmpty(value)) ws.Cell(row, col).SetValue(value);
    }

    private static void Put(IXLWorksheet ws, int row, int col, decimal? value)
    {
        if (value is { } v)
        {
            ws.Cell(row, col).Value = v;
            ws.Cell(row, col).Style.NumberFormat.Format = "#,##0.00##";
        }
    }

    internal static string Text(IXLCell c)
    {
        var v = c.Value;
        if (v.IsBlank) return "";
        if (v.IsNumber) return v.GetNumber().ToString("0.############", CultureInfo.InvariantCulture);
        if (v.IsText) return v.GetText().Trim();
        if (v.IsBoolean) return v.GetBoolean() ? "Y" : "N";
        if (v.IsDateTime) return v.GetDateTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        return c.GetFormattedString().Trim();
    }

    private static decimal? Number(IXLCell c)
    {
        var v = c.Value;
        if (v.IsBlank) return null;
        if (v.IsNumber) return (decimal)v.GetNumber();
        var t = Text(c).Replace(" ", "").Replace(" ", "");
        if (decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) return d;
        if (decimal.TryParse(t, NumberStyles.Number, CultureInfo.GetCultureInfo("bg-BG"), out d)) return d;
        return null;
    }

    private static DateOnly? Date(IXLCell c)
    {
        var v = c.Value;
        if (v.IsDateTime) return DateOnly.FromDateTime(v.GetDateTime());
        if (v.IsNumber) return DateOnly.FromDateTime(DateTime.FromOADate(v.GetNumber()));
        var t = Text(c);
        foreach (var f in new[] { "dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd" })
            if (DateOnly.TryParseExact(t, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        return null;
    }

    private static string F(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    private static bool YesNo(string v) => v.Trim().ToUpperInvariant() is "Y" or "YES" or "Д" or "ДА" or "1" or "TRUE" or "X";

    private static string Ref(IXLWorksheet ws, int row) => $"{ws.Name}!{row}";

    /// <summary>Opens a mini workbook and finds its data sheet (by name) and header row (by the first column's header).</summary>
    private static (XLWorkbook Wb, IXLWorksheet Ws, int FirstData) Open(string path, string sheet, string firstHeader)
    {
        XLWorkbook wb;
        using (var s = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) wb = new XLWorkbook(s);
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name == sheet)
                 ?? throw new InvalidDataException($"Липсва лист „{sheet}“ — това не е файлът, експортиран от програмата. / Sheet '{sheet}' is missing — this is not the file exported by the program.");
        for (var r = 1; r <= 15; r++)
            if (Text(ws.Cell(r, 1)) == firstHeader) return (wb, ws, r + 1);
        throw new InvalidDataException($"Заглавният ред на лист „{sheet}“ не е намерен. / The header row of sheet '{sheet}' was not found.");
    }

    private static int LastRow(IXLWorksheet ws) => ws.LastRowUsed()?.RowNumber() ?? 0;

    private static bool RowBlank(IXLWorksheet ws, int row, int cols)
    {
        for (var c = 1; c <= cols; c++)
            if (!ws.Cell(row, c).Value.IsBlank && Text(ws.Cell(row, c)).Length > 0) return false;
        return true;
    }

    // ------------------------------------------------------------------ accounts

    private const string AccountsSheet = "Сметки";
    private static readonly Col[] AccountCols =
    {
        new("Сметка / Account", 12, Edit: false),
        new("Име / Name", 40, Edit: false),
        new("Сметка НАП / NRA account", 14, List: "nra"),
        new("Име по НАП / NRA name", 45, Edit: false, Text: false),
        new("Вид / Type", 15, List: "type"),
        new("Подсметки / Sub-accounts", 15, List: "analytics"),
        new("Валута / Currency", 11),
        new("„Колич.“ е / 'Колич.' is", 14, List: "qty"),
        new("Потвърдена (Y/N) / Confirmed", 13, List: "yn"),
        new("Произход / Origin", 11, Edit: false),
    };

    public static void ExportAccounts(string path, ClientRecord client, IReadOnlyList<AccountMap> accounts, ReferenceData r)
    {
        using var wb = new XLWorkbook();
        var lists = ListsSheet(wb, r);
        var ws = Sheet(wb, AccountsSheet, $"Сметки — {client.Name}",
            "Сметка НАП: от номенклатурата на НАП. Подсметки: customers/suppliers = подсметките са контрагенти; split = всяка подсметка е отделна сметка (напр. 602/4 → 60206); merge = обединяват се. „Колич.“: currency = сума във валута, quantity = количество. Y в „Потвърдена“ = прегледана.",
            "NRA account: from the NRA chart. Sub-accounts: customers/suppliers = the sub-accounts are parties; split = each sub-account is an account of its own (e.g. 602/4 → 60206); merge = merged. 'Колич.': currency = amount in foreign currency, quantity = quantity. Y in 'Confirmed' = reviewed.",
            AccountCols, lists, accounts.Count);
        var row = FirstRow;
        foreach (var a in accounts.OrderBy(a => a.Account, AccountComparer.Instance))
        {
            Put(ws, row, 1, a.Account);
            Put(ws, row, 2, a.Name);
            Put(ws, row, 3, a.NraAccount);
            ws.Cell(row, 4).FormulaA1 = lists.NameFormula("nra", $"C{row}");
            Put(ws, row, 5, a.AccountType);
            Put(ws, row, 6, a.Analytics);
            Put(ws, row, 7, a.Currency);
            Put(ws, row, 8, a.QuantityMeaning);
            Put(ws, row, 9, a.Confirmed ? "Y" : "N");
            Put(ws, row, 10, a.Origin);
            row++;
        }
        wb.Worksheet(AccountsSheet).SetTabActive();
        FileStamps.Write(wb, new FileStamp { Kind = FileKinds.Accounts, Eik = client.Eik });
        wb.SaveAs(path);
    }

    public static WorkbookImportResult ImportAccounts(string path, ClientDb db, long clientId, ReferenceData r)
    {
        var result = new WorkbookImportResult();
        var (wb, ws, first) = Open(path, AccountsSheet, AccountCols[0].Header);
        using (wb)
        {
            var stored = db.Accounts(clientId).ToDictionary(a => a.Account, StringComparer.Ordinal);
            var save = new List<AccountMap>();
            for (var row = first; row <= LastRow(ws); row++)
            {
                if (RowBlank(ws, row, AccountCols.Length)) continue;
                var account = Text(ws.Cell(row, 1));
                if (account.Length == 0) continue;
                result.Read++;
                var at = Ref(ws, row);
                var old = stored.GetValueOrDefault(account);
                var a = new AccountMap
                {
                    Account = account,
                    Name = old?.Name ?? Text(ws.Cell(row, 2)),
                    NraAccount = Text(ws.Cell(row, 3)),
                    AccountType = Text(ws.Cell(row, 5)),
                    Analytics = Text(ws.Cell(row, 6)).ToLowerInvariant(),
                    Currency = Text(ws.Cell(row, 7)).ToUpperInvariant(),
                    QuantityMeaning = Text(ws.Cell(row, 8)).ToLowerInvariant(),
                    Confirmed = YesNo(Text(ws.Cell(row, 9))),
                    Origin = old?.Origin ?? "import",
                };
                if (a.NraAccount.Length > 0 && !r.Contains(ListNames.Accounts, a.NraAccount))
                {
                    result.Issues.Error("WB-ACC-NRA", $"Сметка {account}: „{a.NraAccount}“ не е сметка от номенклатурата на НАП — редът не е променен.",
                        $"Account {account}: '{a.NraAccount}' is not an NRA account — the row was not changed.", at, "C", a.NraAccount);
                    continue;
                }
                a.AccountType = a.AccountType.ToUpperInvariant() switch
                {
                    "A" or "А" or "ACTIVE" or "АКТИВНА" => "Active",
                    "P" or "П" or "PASSIVE" or "ПАСИВНА" => "Passive",
                    "AP" or "А/П" or "A/P" or "BIFUNCTIONAL" or "АКТИВНО-ПАСИВНА" => "Bifunctional",
                    "" => "",
                    _ => "?",
                };
                if (a.AccountType == "?")
                {
                    result.Issues.Error("WB-ACC-TYPE", $"Сметка {account}: вид „{Text(ws.Cell(row, 5))}“ — допустими са Active, Passive, Bifunctional.",
                        $"Account {account}: type '{Text(ws.Cell(row, 5))}' — allowed are Active, Passive, Bifunctional.", at, "E");
                    continue;
                }
                if (a.Analytics.Length > 0 && !AnalyticsValues.Contains(a.Analytics))
                {
                    result.Issues.Error("WB-ACC-AN", $"Сметка {account}: „{a.Analytics}“ — допустими са {string.Join(", ", AnalyticsValues)} или празно.",
                        $"Account {account}: '{a.Analytics}' — allowed are {string.Join(", ", AnalyticsValues)} or empty.", at, "F");
                    continue;
                }
                if (a.QuantityMeaning.Length > 0 && !QuantityMeanings.Contains(a.QuantityMeaning))
                {
                    result.Issues.Error("WB-ACC-QTY", $"Сметка {account}: „{a.QuantityMeaning}“ — допустими са currency, quantity или празно.",
                        $"Account {account}: '{a.QuantityMeaning}' — allowed are currency, quantity or empty.", at, "H");
                    continue;
                }
                if (a.Currency.Length > 0 && !r.Contains(ListNames.Currencies, a.Currency))
                    result.Issues.Warning("WB-ACC-CUR", $"Сметка {account}: валута „{a.Currency}“ не е в номенклатурата.", $"Account {account}: currency '{a.Currency}' is not in the nomenclature.", at, "G");
                if (old is not null && Same(old, a)) continue;
                if (old is null) result.Added++;
                else
                {
                    result.Changed++;
                    a.Origin = "import";
                }
                save.Add(a);
            }
            db.SaveAccounts(clientId, save);
        }
        return result;
    }

    private static bool Same(AccountMap a, AccountMap b) =>
        a.NraAccount == b.NraAccount && a.AccountType == b.AccountType && a.Analytics == b.Analytics && a.Currency == b.Currency &&
        a.QuantityMeaning == b.QuantityMeaning && a.Confirmed == b.Confirmed;

    // ------------------------------------------------------------------ parties

    private const string PartiesSheet = "Контрагенти";
    private static readonly Col[] PartyCols =
    {
        new("№ / ID", 7, Edit: false),
        new("Име / Name", 38),
        new("ЕИК / ЕГН / рег. № / Registration", 18),
        new("ДДС номер / VAT number", 17),
        new("Държава / Country", 10, List: "country"),
        new("Населено място / City", 18),
        new("Адрес / Street", 30),
        new("Пощ. код / Postal code", 10),
        new("SAF-T ID (само ако е различен) / SAF-T ID override", 20),
        new("SAF-T ID за подаване / SAF-T ID used", 20, Edit: false),
        new("Свързано лице (Y/N) / Related", 11, List: "yn"),
        new("Код в програмата / Program code", 12),
        new("Валута / Currency", 9),
        new("В отчетите като / In the reports as", 40, Edit: false),
        new("Потвърден (Y/N) / Confirmed", 11, List: "yn"),
        new("Бележки / Notes", 30),
    };

    public static void ExportParties(string path, ClientRecord client, IReadOnlyList<PartyRecord> parties, IReadOnlyList<PartyKey> keys, ReferenceData r)
    {
        using var wb = new XLWorkbook();
        var lists = ListsSheet(wb, r);
        var ws = Sheet(wb, PartiesSheet, $"Контрагенти — {client.Name}",
            "Задължителни за SAF-T: име, рег. номер, държава и населено място. SAF-T ID се изчислява от ДДС номера (11 + ДДС №), ЕИК (10 + ЕИК) или ЕГН (13 + ЕГН); без тях — вътрешен код (15/14). Нов контрагент: ред без №.",
            "Required in SAF-T: name, registration number, country and city. The SAF-T ID is derived from the VAT number (11 + VAT no.), the EIK (10 + EIK) or the EGN (13 + EGN); without them an internal code (15/14) is used. New party: a row without an ID.",
            PartyCols, lists, parties.Count);
        var byParty = keys.ToLookup(k => k.PartyId);
        var row = FirstRow;
        foreach (var p in parties.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            ws.Cell(row, 1).Value = p.Id;
            Put(ws, row, 2, p.Name);
            Put(ws, row, 3, p.Registration);
            Put(ws, row, 4, p.Vat);
            Put(ws, row, 5, p.Country);
            Put(ws, row, 6, p.City);
            Put(ws, row, 7, p.Street);
            Put(ws, row, 8, p.PostalCode);
            Put(ws, row, 9, p.SaftId);
            Put(ws, row, 10, Sources.SoftwareA.ClientMaps.SaftId(p) ?? Sources.SoftwareA.ClientMaps.InternalId(p));
            Put(ws, row, 11, p.Related);
            Put(ws, row, 12, p.InternalCode);
            Put(ws, row, 13, p.Currency);
            Put(ws, row, 14, string.Join("; ", byParty[p.Id].Where(k => k.Kind != "name").Select(k => k.Kind == "sub" ? k.Key : $"ID {k.Key}")));
            Put(ws, row, 15, p.Confirmed ? "Y" : "N");
            Put(ws, row, 16, p.Notes);
            row++;
        }
        wb.Worksheet(PartiesSheet).SetTabActive();
        FileStamps.Write(wb, new FileStamp { Kind = FileKinds.Parties, Eik = client.Eik });
        wb.SaveAs(path);
    }

    public static WorkbookImportResult ImportParties(string path, ClientDb db, long clientId, ReferenceData r)
    {
        var result = new WorkbookImportResult();
        var (wb, ws, first) = Open(path, PartiesSheet, PartyCols[0].Header);
        using (wb)
        {
            var stored = db.Parties(clientId).ToDictionary(p => p.Id);
            var usedKeys = db.PartyKeys(clientId).Where(k => k.Kind == "name").Select(k => k.Key).ToHashSet(StringComparer.Ordinal);
            var save = new List<PartyRecord>();
            var named = new List<PartyRecord>();
            for (var row = first; row <= LastRow(ws); row++)
            {
                if (RowBlank(ws, row, PartyCols.Length)) continue;
                var at = Ref(ws, row);
                var idText = Text(ws.Cell(row, 1));
                var name = Text(ws.Cell(row, 2));
                if (name.Length == 0)
                {
                    result.Issues.Error("WB-PTY-NAME", "Ред без име — пропуснат.", "Row without a name — skipped.", at, "B");
                    continue;
                }
                result.Read++;
                PartyRecord? old = null;
                if (idText.Length > 0)
                {
                    if (!long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || !stored.TryGetValue(id, out old))
                    {
                        result.Issues.Error("WB-PTY-ID", $"№ {idText} не е контрагент на този клиент — редът е пропуснат.", $"ID {idText} is not a party of this client — the row was skipped.", at, "A", idText);
                        continue;
                    }
                }
                var p = new PartyRecord
                {
                    Id = old?.Id ?? 0,
                    Name = name,
                    Registration = Text(ws.Cell(row, 3)).Replace(" ", ""),
                    Vat = Text(ws.Cell(row, 4)).Replace(" ", "").ToUpperInvariant(),
                    Country = Text(ws.Cell(row, 5)).ToUpperInvariant(),
                    City = Text(ws.Cell(row, 6)),
                    Street = Text(ws.Cell(row, 7)),
                    PostalCode = Text(ws.Cell(row, 8)),
                    SaftId = Text(ws.Cell(row, 9)).Replace(" ", "").ToUpperInvariant(),
                    Related = YesNo(Text(ws.Cell(row, 11))) ? "Y" : "N",
                    InternalCode = Text(ws.Cell(row, 12)),
                    Currency = Text(ws.Cell(row, 13)).ToUpperInvariant(),
                    Confirmed = YesNo(Text(ws.Cell(row, 15))),
                    Notes = Text(ws.Cell(row, 16)),
                };
                if (p.Country.Length == 0 && p.Vat.Length > 2 && char.IsAsciiLetter(p.Vat[0]) && char.IsAsciiLetter(p.Vat[1]))
                    p.Country = p.Vat[..2] == "EL" ? "GR" : p.Vat[..2];
                if (p.Country.Length > 0 && !r.Contains(ListNames.Countries, p.Country))
                {
                    result.Issues.Error("WB-PTY-COUNTRY", $"{name}: държава „{p.Country}“ не е код по ISO 3166 (напр. BG, RO, DE) — не е записана.",
                        $"{name}: country '{p.Country}' is not an ISO 3166 code (e.g. BG, RO, DE) — it was not stored.", at, "E", p.Country);
                    p.Country = old?.Country ?? "";
                }
                if (p.SaftId.Length > 0 && PartyId.Check(p.SaftId) is { IsValid: false } bad)
                {
                    result.Issues.Error("WB-PTY-SAFTID", $"{name}: SAF-T ID „{p.SaftId}“ — {bad.ProblemBg}", $"{name}: SAF-T ID '{p.SaftId}' — {bad.ProblemEn}", at, "I", p.SaftId);
                    p.SaftId = old?.SaftId ?? "";
                }
                if (p.Country == "BG" && p.Registration.Length > 0 && !Eik.IsValid(p.Registration) && !Egn.IsValid(p.Registration) && !Egn.IsValidLnc(p.Registration))
                    result.Issues.Warning("WB-PTY-REG", $"{name}: „{p.Registration}“ не е валиден ЕИК или ЕГН.", $"{name}: '{p.Registration}' is not a valid EIK or EGN.", at, "C", p.Registration);
                if (p.City.Length == 0 || p.Country.Length == 0)
                    result.Issues.Warning("WB-PTY-ADDR", $"{name}: без населено място или държава — задължителни в SAF-T.", $"{name}: no city or country — required in SAF-T.", at, "F");
                if (old is not null && SameParty(old, p)) continue;
                if (old is null) result.Added++;
                else result.Changed++;
                if (old is null || old.Name != p.Name) named.Add(p);
                save.Add(p);
            }
            db.SaveParties(clientId, save, PartySources.Excel);
            // A new party, or a party with a new name, is found by that name in the reports (unless the name belongs to another party).
            db.SetPartyKeys(clientId, named.Select(p => new PartyKey("name", Sources.SourceText.NameKey(p.Name), p.Id))
                .Where(k => k.Key.Length > 0 && usedKeys.Add(k.Key)));
        }
        return result;
    }

    private static bool SameParty(PartyRecord a, PartyRecord b) =>
        a.Name == b.Name && a.Registration == b.Registration && a.Vat == b.Vat && a.Country == b.Country && a.City == b.City && a.Street == b.Street &&
        a.PostalCode == b.PostalCode && a.SaftId == b.SaftId && a.Related == b.Related && a.InternalCode == b.InternalCode && a.Currency == b.Currency &&
        a.Confirmed == b.Confirmed && a.Notes == b.Notes;

    // ------------------------------------------------------------------ products

    private const string ProductsSheet = "Продукти";
    private static readonly Col[] ProductCols =
    {
        new("Код на продукта / Product code", 18),
        new("Сметка по подразбиране / Default account", 14, List: "acc"),
        new("Име на сметката / Account name", 32, Edit: false, Text: false),
        new("Описание / Description", 38),
        new("Стока/Услуга (01/02) / Goods/Services", 13, List: "gs"),
        new("Код по КН (8 цифри) / CN code", 14),
        new("Мярка / Unit", 10, List: "uom"),
        new("Група / Group", 16),
        new("Изтрий (Y) / Delete (Y)", 10, List: "yn"),
    };

    /// <summary>
    /// A default product for each account that needs one (lines posted to it have no product) and has none: the code is
    /// the account, the description its name, goods or services by its NRA account, and for services the CN code and
    /// unit (<see cref="ProductNeeds.ForMonth"/>).
    /// </summary>
    public static List<ProductMap> NewProducts(IEnumerable<string> needed, IReadOnlyCollection<ProductMap> products, IReadOnlyCollection<AccountMap> accounts) =>
        ProductNeeds.ForMonth(needed, null, products, accounts);

    /// <summary>
    /// The client's products and, for each of the <paramref name="needed"/> accounts without a default product, a
    /// suggested row (<see cref="NewProducts"/>). Suggested rows are stored only when the workbook is imported.
    /// </summary>
    public static void ExportProducts(string path, ClientRecord client, IReadOnlyList<ProductMap> products, IReadOnlyList<AccountMap> accounts,
        IEnumerable<string> needed, ReferenceData r)
    {
        using var wb = new XLWorkbook();
        var lists = ListsSheet(wb, r, accounts, products);
        var rows = products.Concat(NewProducts(needed, products, accounts)).ToList();
        var ws = Sheet(wb, ProductsSheet, $"Продукти — {client.Name}",
            "Продукт по подразбиране на сметка: ползва се за редовете на фактурите, осчетоводени по сметката. Редовете от файла за редове на фактурите могат да сочат всеки код. Код „0“ (разходи и ДМА, които не са стоки) не се записва тук. За услуги кодът по КН е 00000000.",
            "Default product of an account: used for the invoice lines posted to the account. The invoice lines workbook may name any code. Code '0' (expenses and fixed assets that are not stock) is not entered here. For services the CN code is 00000000.",
            ProductCols, lists, rows.Count);
        var last = FirstRow + rows.Count + SpareRows - 1;
        for (var row = FirstRow; row <= last; row++) ws.Cell(row, 3).FormulaA1 = lists.NameFormula("acc", $"B{row}");
        var at = FirstRow;
        foreach (var p in rows)
        {
            Put(ws, at, 1, p.ProductCode);
            Put(ws, at, 2, p.Account);
            Put(ws, at, 4, p.Description);
            Put(ws, at, 5, p.GoodsServices);
            Put(ws, at, 6, p.CnCode);
            Put(ws, at, 7, p.Uom);
            Put(ws, at, 8, p.ProductGroup);
            at++;
        }
        wb.Worksheet(ProductsSheet).SetTabActive();
        FileStamps.Write(wb, new FileStamp { Kind = FileKinds.Products, Eik = client.Eik });
        wb.SaveAs(path);
    }

    public static WorkbookImportResult ImportProducts(string path, ClientDb db, long clientId, ReferenceData r)
    {
        var result = new WorkbookImportResult();
        var (wb, ws, first) = Open(path, ProductsSheet, ProductCols[0].Header);
        using (wb)
        {
            var stored = db.Products(clientId).ToDictionary(p => p.ProductCode, StringComparer.OrdinalIgnoreCase);
            var accounts = db.Accounts(clientId).Select(a => a.Account).ToHashSet(StringComparer.Ordinal);
            var save = new List<ProductMap>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var row = first; row <= LastRow(ws); row++)
            {
                if (RowBlank(ws, row, ProductCols.Length)) continue;
                var at = Ref(ws, row);
                var code = Text(ws.Cell(row, 1));
                if (code.Length == 0)
                {
                    if (Text(ws.Cell(row, 2)).Length > 0 || Text(ws.Cell(row, 4)).Length > 0)
                        result.Issues.Error("WB-PRD-CODE", "Ред без код на продукта — пропуснат.", "Row without a product code — skipped.", at, "A");
                    continue;
                }
                if (code == "0")
                {
                    result.Issues.Warning("WB-PRD-ZERO", "Код „0“ не е продукт — оставете сметката без продукт; програмата ползва „0“, където е разрешено.",
                        "Code '0' is not a product — leave the account without one; the program uses '0' where it is allowed.", at, "A");
                    continue;
                }
                if (!seen.Add(code))
                {
                    result.Issues.Error("WB-PRD-DUP", $"Код „{code}“ се повтаря — ползва се първият ред.", $"Code '{code}' is repeated — the first row is used.", at, "A", code);
                    continue;
                }
                result.Read++;
                if (YesNo(Text(ws.Cell(row, 9))))
                {
                    if (stored.ContainsKey(code))
                    {
                        db.DeleteProduct(clientId, code);
                        result.Removed++;
                    }
                    continue;
                }
                var p = new ProductMap
                {
                    ProductCode = code,
                    Account = Text(ws.Cell(row, 2)),
                    Description = Text(ws.Cell(row, 4)),
                    GoodsServices = Text(ws.Cell(row, 5)),
                    CnCode = Text(ws.Cell(row, 6)).Replace(" ", ""),
                    Uom = Text(ws.Cell(row, 7)).ToUpperInvariant(),
                    ProductGroup = Text(ws.Cell(row, 8)),
                };
                if (p.GoodsServices.Length == 1) p.GoodsServices = "0" + p.GoodsServices;
                if (p.GoodsServices.Length > 0 && p.GoodsServices is not ("01" or "02"))
                {
                    result.Issues.Error("WB-PRD-GS", $"Продукт {code}: „{p.GoodsServices}“ — 01 (стока) или 02 (услуга).", $"Product {code}: '{p.GoodsServices}' — 01 (goods) or 02 (services).", at, "E");
                    continue;
                }
                if (p.Account.Length > 0 && !accounts.Contains(p.Account))
                    result.Issues.Warning("WB-PRD-ACC", $"Продукт {code}: сметка „{p.Account}“ не е сред сметките на клиента.", $"Product {code}: account '{p.Account}' is not one of the client's accounts.", at, "B", p.Account);
                if (p.CnCode.Length > 0 && p.CnCode != "00000000" && !r.Contains(ListNames.CnCodes, p.CnCode))
                    result.Issues.Warning("WB-PRD-CN", $"Продукт {code}: код по КН „{p.CnCode}“ не е в номенклатурата.", $"Product {code}: CN code '{p.CnCode}' is not in the nomenclature.", at, "F", p.CnCode);
                if (p.Uom.Length > 0 && !r.Contains(ListNames.UnitsOfMeasure, p.Uom))
                    result.Issues.Warning("WB-PRD-UOM", $"Продукт {code}: мярка „{p.Uom}“ не е в номенклатурата.", $"Product {code}: unit '{p.Uom}' is not in the nomenclature.", at, "G", p.Uom);
                if (p.Uom.Length == 0 || p.GoodsServices.Length == 0 || p.Description.Length == 0)
                    result.Issues.Warning("WB-PRD-REQ", $"Продукт {code}: няма описание, вид (01/02) или мярка — задължителни в SAF-T.",
                        $"Product {code}: no description, type (01/02) or unit — required in SAF-T.", at);
                var old = stored.GetValueOrDefault(code);
                if (old is not null && old.Account == p.Account && old.Description == p.Description && old.GoodsServices == p.GoodsServices &&
                    old.CnCode == p.CnCode && old.Uom == p.Uom && old.ProductGroup == p.ProductGroup) continue;
                if (old is null) result.Added++;
                else result.Changed++;
                save.Add(p);
            }
            db.SaveProducts(clientId, save);
            foreach (var g in db.Products(clientId).Where(p => p.Account.Length > 0).GroupBy(p => p.Account).Where(g => g.Count() > 1))
                result.Issues.Warning("WB-PRD-ACCDUP", $"Сметка {g.Key} е по подразбиране за няколко продукта ({string.Join(", ", g.Select(p => p.ProductCode))}) — ползва се {g.First().ProductCode}.",
                    $"Account {g.Key} is the default of several products ({string.Join(", ", g.Select(p => p.ProductCode))}) — {g.First().ProductCode} is used.", ProductsSheet, "B", g.Key);
        }
        return result;
    }

    // ------------------------------------------------------------------ invoice lines

    private const string LinesSheet = "Редове";
    private static readonly Col[] LineCols =
    {
        new("Дневник (S/P) / Ledger", 9, Edit: false),
        new("Номер / Number", 14, Edit: false),
        new("Дата / Date", 11, Edit: false, Text: false),
        new("Вид / Type", 18, Edit: false),
        new("Контрагент / Party", 30, Edit: false),
        new("Ред № / Line", 7, Text: false),
        new("Сметка / Account", 11, List: "acc"),
        new("Код на продукта / Product code", 16, List: "prod"),
        new("Описание / Description", 34),
        new("Количество / Quantity", 12, Text: false),
        new("Мярка / Unit", 9, List: "uom"),
        new("Единична цена / Unit price", 13, Text: false),
        new("Стойност / Amount", 14, Text: false),
        new("Данъчен код / Tax code", 11, List: "tax"),
    };

    /// <summary>
    /// The invoice lines of a month as they would be reported, for adding quantity, unit and price (and splitting a line
    /// into several). A document's lines are replaced as a whole on import; their amounts should add up to the ledger base.
    /// </summary>
    public static void ExportInvoiceLines(string path, ClientRecord client, string period, IReadOnlyList<InvoiceLineExport> lines,
        IReadOnlyList<AccountMap> accounts, IReadOnlyList<ProductMap> products, ReferenceData r)
    {
        using var wb = new XLWorkbook();
        var lists = ListsSheet(wb, r, accounts, products);
        var ws = Sheet(wb, LinesSheet, $"Редове на фактурите — {client.Name} — {period}",
            "Попълнете количество, мярка и единична цена (стойност = количество × цена). Ред може да се раздели на няколко: копирайте първите пет колони и сложете нов № на реда. Сумата на редовете на документ трябва да е равна на основата в дневника.",
            "Fill in quantity, unit and unit price (amount = quantity × price). A line can be split into several: copy the first five columns and give a new line number. The lines of a document must add up to the tax base in the ledger.",
            LineCols, lists, lines.Count);
        var row = FirstRow;
        foreach (var (l, party, type) in lines)
        {
            Put(ws, row, 1, l.Side);
            Put(ws, row, 2, l.DocNumber);
            ws.Cell(row, 3).Value = l.DocDate.ToDateTime(TimeOnly.MinValue);
            ws.Cell(row, 3).Style.DateFormat.Format = "dd.MM.yyyy";
            Put(ws, row, 4, type);
            Put(ws, row, 5, party);
            ws.Cell(row, 6).Value = l.LineNo;
            Put(ws, row, 7, l.Account);
            Put(ws, row, 8, l.ProductCode);
            Put(ws, row, 9, l.Description);
            Put(ws, row, 10, l.Quantity);
            Put(ws, row, 11, l.Uom);
            Put(ws, row, 12, l.UnitPrice);
            Put(ws, row, 13, l.Amount);
            Put(ws, row, 14, l.TaxCode);
            row++;
        }
        wb.Worksheet(LinesSheet).SetTabActive();
        FileStamps.Write(wb, new FileStamp { Kind = FileKinds.InvoiceLines, Eik = client.Eik, Period = period });
        wb.SaveAs(path);
    }

    public static WorkbookImportResult ImportInvoiceLines(string path, ClientDb db, long clientId, ReferenceData r)
    {
        var result = new WorkbookImportResult();
        var (wb, ws, first) = Open(path, LinesSheet, LineCols[0].Header);
        using (wb)
        {
            var lines = new List<InvoiceLineData>();
            for (var row = first; row <= LastRow(ws); row++)
            {
                if (RowBlank(ws, row, LineCols.Length)) continue;
                var at = Ref(ws, row);
                var side = Text(ws.Cell(row, 1)).ToUpperInvariant();
                var number = Text(ws.Cell(row, 2));
                var date = Date(ws.Cell(row, 3));
                if (side is not ("S" or "P") || number.Length == 0 || date is null)
                {
                    result.Issues.Error("WB-INV-DOC", "Ред без дневник (S/P), номер или дата на документа — пропуснат.", "Row without ledger (S/P), document number or date — skipped.", at);
                    continue;
                }
                result.Read++;
                var l = new InvoiceLineData
                {
                    Side = side,
                    DocNumber = Sources.SoftwareA.SourceChecks.DocNumberKey(number),
                    DocDate = date.Value,
                    LineNo = (int)(Number(ws.Cell(row, 6)) ?? 0),
                    Account = Text(ws.Cell(row, 7)),
                    ProductCode = Text(ws.Cell(row, 8)),
                    Description = Text(ws.Cell(row, 9)),
                    Quantity = Number(ws.Cell(row, 10)),
                    Uom = Text(ws.Cell(row, 11)).ToUpperInvariant(),
                    UnitPrice = Number(ws.Cell(row, 12)),
                    Amount = Number(ws.Cell(row, 13)),
                    TaxCode = Text(ws.Cell(row, 14)),
                };
                if (l.Amount is null && l.Quantity is { } q && l.UnitPrice is { } p) l.Amount = Math.Round(q * p, 2, MidpointRounding.AwayFromZero);
                if (l.Amount is null)
                {
                    result.Issues.Error("WB-INV-AMOUNT", $"№ {number}: редът няма стойност (нито количество × цена) — пропуснат.", $"No. {number}: the line has no amount (nor quantity × price) — skipped.", at, "M");
                    continue;
                }
                // Absolute values, as the validator's INVL-PRICE: a credit note may be written as -1 × 200 = -200 or 1 × 200 = -200.
                if (l.Quantity is { } qq && l.UnitPrice is { } pp && Math.Abs(Math.Abs(Math.Round(qq * pp, 2)) - Math.Abs(l.Amount.Value)) > 0.05m)
                    result.Issues.Warning("WB-INV-QxP", $"№ {number}, ред {l.LineNo}: количество × цена = {F(qq * pp)}, а стойността е {F(l.Amount.Value)}.",
                        $"No. {number}, line {l.LineNo}: quantity × price = {F(qq * pp)}, but the amount is {F(l.Amount.Value)}.", at, "M");
                if (l.Uom.Length > 0 && !r.Contains(ListNames.UnitsOfMeasure, l.Uom))
                    result.Issues.Warning("WB-INV-UOM", $"№ {number}: мярка „{l.Uom}“ не е в номенклатурата.", $"No. {number}: unit '{l.Uom}' is not in the nomenclature.", at, "K", l.Uom);
                if (l.TaxCode.Length > 0 && !r.Contains(ListNames.TaxCodes, l.TaxCode))
                {
                    // Not taken, like the other rejected values: the line keeps its data and gets the code of its ledger column.
                    result.Issues.Error("WB-INV-TAX", $"№ {number}: данъчен код „{l.TaxCode}“ не е в номенклатурата — не е взет; редът получава кода от колоната на дневника.",
                        $"No. {number}: tax code '{l.TaxCode}' is not in the nomenclature — not taken; the line gets the code of its ledger column.", at, "N", l.TaxCode);
                    l.TaxCode = "";
                }
                lines.Add(l);
            }
            // Line numbers: kept when unique within the document, else renumbered in sheet order.
            foreach (var doc in lines.GroupBy(l => (l.Side, l.DocNumber, l.DocDate)))
            {
                var list = doc.ToList();
                if (list.Any(l => l.LineNo <= 0) || list.Select(l => l.LineNo).Distinct().Count() != list.Count)
                    for (var i = 0; i < list.Count; i++) list[i].LineNo = i + 1;
            }
            db.SaveInvoiceLines(clientId, lines);
            result.Added = lines.Count;
        }
        return result;
    }

    // ------------------------------------------------------------------ any workbook

    /// <summary>Which mini workbook a file is, by its sheets; null when it is none of them.</summary>
    public static WorkbookKind? KindOf(string path) => KindOf(path, out _);

    /// <summary>
    /// Which mini workbook a file is, by its sheets; null when it is none of them. <paramref name="ai"/> tells whether
    /// it is then the workbook for an AI assistant (<see cref="ProductAiWorkbook"/>), which is imported for review.
    /// </summary>
    public static WorkbookKind? KindOf(string path, out bool ai)
    {
        ai = false;
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var wb = new XLWorkbook(stream);
        var names = wb.Worksheets.Select(w => w.Name).ToHashSet(StringComparer.Ordinal);
        if (names.Contains(AccountsSheet)) return WorkbookKind.Accounts;
        if (names.Contains(PartiesSheet)) return WorkbookKind.Parties;
        if (names.Contains(ProductsSheet)) return WorkbookKind.Products;
        if (names.Contains(LinesSheet)) return WorkbookKind.InvoiceLines;
        ai = ProductAiWorkbook.FindProducts(wb) is not null;
        return null;
    }

    /// <summary>A sheet one of the mini workbooks is known by.</summary>
    internal static bool IsMiniSheet(string name) => name is AccountsSheet or PartiesSheet or ProductsSheet or LinesSheet;

    /// <summary>
    /// The client name and month in the title of a mini workbook ("Сметки — Демо Търговия ЕООД", "Редове на фактурите — … — 2026-01");
    /// nulls when the file is not one.
    /// </summary>
    internal static (string? Name, string? Period) TitleOf(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var wb = new XLWorkbook(stream);
            var ws = wb.Worksheets.FirstOrDefault(w => IsMiniSheet(w.Name));
            var title = ws?.Cell(TitleRow, 1).GetString() ?? "";
            var parts = title.Split(" — ", StringSplitOptions.TrimEntries);
            if (parts.Length < 2 || parts[1].Length == 0) return (null, null);
            return (parts[1], parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// Imports any of the mini workbooks (recognised by its sheets). Another client's workbook is refused
    /// (<see cref="FileOwnerException"/>); one from an older version that only looks like another client's (by its file
    /// name or title) is imported with <paramref name="force"/>.
    /// </summary>
    public static (WorkbookKind Kind, WorkbookImportResult Result) Import(string path, ClientDb db, long clientId, ReferenceData r, bool force = false)
    {
        if (db.Client(clientId) is { } client && FileOwner.Check(path, client) is { Ownership: FileOwnership.Other } owner && (owner.Stamped || !force))
            throw new FileOwnerException(path, owner, client);
        var found = KindOf(path, out var ai);
        if (ai)
            throw new InvalidDataException(
                $"„{Path.GetFileName(path)}“ е файлът „Продукти за AI“: внесете го в „Съпоставяне“ › „Продукти“ с бутона „3. Импорт от AI“, за да прегледате предложенията преди запис. / " +
                $"'{Path.GetFileName(path)}' is the 'Products for AI' workbook: import it in Mapping › Products with '3. Import from AI', to review the proposals before saving.");
        if (found is null && PartyAiWorkbook.IsAiWorkbook(path))
            throw new InvalidDataException(
                $"„{Path.GetFileName(path)}“ е файлът „Контрагенти за AI“: внесете го в „Регистър на контрагенти“ › „За попълване“ с бутона „4. Импорт от AI“, за да прегледате предложенията преди запис. / " +
                $"'{Path.GetFileName(path)}' is the 'Контрагенти за AI' workbook: import it in Counterparty register › To fill in with '4. Import from AI', to review the proposals before saving.");
        if (found is null && AccountAiWorkbook.IsAiWorkbook(path))
            throw new InvalidDataException(
                $"„{Path.GetFileName(path)}“ е файлът „Сметки за AI“: внесете го в „Съпоставяне“ › „Сметки“ › „Нестандартен сметкоплан“ с бутона „3. Импорт от AI“, за да прегледате предложенията преди запис. / " +
                $"'{Path.GetFileName(path)}' is the 'Сметки за AI' workbook: import it in Mapping › Accounts › 'Non-standard chart' with '3. Import from AI', to review the proposals before saving.");
        var kind = found ?? throw new InvalidDataException(
            $"„{Path.GetFileName(path)}“ не е файл за сметки, контрагенти, продукти или редове на фактури, експортиран от програмата. / '{Path.GetFileName(path)}' is not an accounts, parties, products or invoice lines workbook exported by the program.");
        var result = kind switch
        {
            WorkbookKind.Accounts => ImportAccounts(path, db, clientId, r),
            WorkbookKind.Parties => ImportParties(path, db, clientId, r),
            WorkbookKind.Products => ImportProducts(path, db, clientId, r),
            _ => ImportInvoiceLines(path, db, clientId, r),
        };
        return (kind, result);
    }

    /// <summary>The usual file name of a mini workbook: "EIK_accounts.xlsx", "EIK_invoice-lines_2026-01.xlsx" …</summary>
    public static string FileName(WorkbookKind kind, ClientRecord client, string? period = null)
    {
        var id = string.IsNullOrWhiteSpace(client.Eik) ? $"client{client.Id}" : client.Eik.Trim();
        return kind switch
        {
            WorkbookKind.Accounts => $"{id}_accounts.xlsx",
            WorkbookKind.Parties => $"{id}_parties.xlsx",
            WorkbookKind.Products => $"{id}_products.xlsx",
            _ => $"{id}_invoice-lines_{period}.xlsx",
        };
    }
}

/// <summary>The mini workbooks for data the reports lack.</summary>
public enum WorkbookKind
{
    Accounts,
    Parties,
    Products,
    InvoiceLines,
}
