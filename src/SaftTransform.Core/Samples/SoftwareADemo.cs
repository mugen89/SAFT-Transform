using System.Globalization;
using ClosedXML.Excel;

namespace SaftTransform.Core.Samples;

/// <summary>
/// A synthetic set of "software A" exports (the reports read by <see cref="Sources.SoftwareA.ReportReader"/>) for the
/// fictional company of <see cref="DemoData"/>, January 2026, in EUR: the chart of accounts (flat list and individual
/// chart), the trial balance, the journal („Хронология“) and the VAT sales and purchase ledgers. The trial balance is
/// computed from the opening balances and the journal, and the ledgers hold the journal's VAT documents, so the set
/// passes the cross checks of <see cref="Sources.SoftwareA.SourceChecks"/>. The layouts follow the parsers: title rows,
/// header rows, column order, "Партида" (open item) and sub-account conventions, the program's placeholder ID and the
/// NRA column numbers of the ledgers. Every name, identifier and amount is invented; the EIKs are in the fictional
/// range of <see cref="DemoData"/> and the IBAN is the usual valid example IBAN.
/// </summary>
public static class SoftwareADemo
{
    public const int Year = 2026;
    public const int Month = 1;
    public const string Currency = "EUR";
    public static readonly DateOnly PeriodStart = new(Year, Month, 1);
    public static readonly DateOnly PeriodEnd = new(Year, Month, DateTime.DaysInMonth(Year, Month));

    public const string ChartListFile = "sa-chart-list.xlsx";
    public const string ChartIndividualFile = "sa-chart-individual.xlsx";
    public const string TrialBalanceFile = "sa-trial-balance-2026-01.xlsx";
    public const string JournalFile = "sa-journal-2026-01.xlsx";
    public const string SalesLedgerFile = "sa-sales-ledger-2026-01.xlsx";
    public const string PurchaseLedgerFile = "sa-purchase-ledger-2026-01.xlsx";

    /// <summary>The company's bank account: the name of sub-account 503/1, as the program often names bank accounts.</summary>
    public const string Iban = "BG80BNBG96611020345678";

    public const string CustomerName = "Клиент Пример ООД";
    public const string CustomerEik = "999000017";
    /// <summary>A customer without an EIK or VAT number (411/2).</summary>
    public const string PrivateCustomerName = "Физическо лице Пример";
    /// <summary>The program's placeholder ID of <see cref="PrivateCustomerName"/>: 15 nines and the party's number (13).</summary>
    public const string PrivateCustomerId = "99999999999999900013";
    public const string SupplierName = "Доставчик Пример АД";
    public const string SupplierEik = "999000024";
    public const string AccountantName = "Счетоводна къща Пример ЕООД";
    public const string AccountantEik = "999000031";
    public const string LandlordName = "Имоти Пример ЕООД";
    public const string LandlordEik = "999000056";
    /// <summary>An EU supplier of transport services; the reverse charge is a protocol under art. 117 (only 4531/4532 lines).</summary>
    public const string EuSupplierName = "Example Trading GmbH";
    public const string EuSupplierVat = "DE123456789";

    private const string Sales = "Продажби";
    private const string Purchases = "Покупки";
    private const string Bank = "Банка";
    private const string Vat = "ДДС";

    // ------------------------------------------------------------------ data

    private sealed record ChartEntry(string Account, string Name, string Definition, string Kind, string? Method, (int Code, string Name)[] Subs, bool Individual = true);

    /// <summary>The flat list holds every account; the individual chart only the accounts the company opened (<see cref="ChartEntry.Individual"/>).</summary>
    private static readonly ChartEntry[] Chart =
    {
        new("101", "Основен капитал", "П", "Ст.", null, None()),
        new("121", "Непокрита загуба от минали години", "А", "Ст.", null, None(), Individual: false),
        new("122", "Неразпределена печалба от минали години", "П", "Ст.", null, None()),
        new("123", "Печалби и загуби от текущата година", "А/П", "Ст.", null, None()),
        new("304", "Стоки", "А", "Кол.", "Средно претеглена цена", None()),
        new("401", "Доставчици", "А/П", "Ст.", null, new[] { (1, SupplierName), (2, AccountantName), (3, LandlordName), (4, EuSupplierName) }),
        new("411", "Клиенти", "А/П", "Ст.", null, new[] { (1, CustomerName), (2, PrivateCustomerName) }),
        new("4531", "Начислен ДДС за покупките", "А", "Ст.", null, None()),
        new("4532", "Начислен ДДС за продажбите", "П", "Ст.", null, None()),
        new("4538", "ДДС за внасяне", "А/П", "Ст.", null, None()),
        new("501", "Каса в евро", "А", "Ст.", null, None()),
        new("503", "Разплащателна сметка в евро", "А", "Ст.", null, new[] { (1, Iban) }),
        new("602", "Разходи за външни услуги", "А", "Ст.", null, new[] { (1, "Счетоводни услуги"), (2, "Наем на офис"), (3, "Транспортни услуги") }),
        new("702", "Приходи от продажби на стоки", "П", "Ст.", null, None()),
        new("703", "Приходи от продажби на услуги", "П", "Ст.", null, None()),
    };

    private static (int Code, string Name)[] None() => Array.Empty<(int, string)>();

    /// <summary>Balances on 01.01.2026 (debit − credit) per account or "account/sub".</summary>
    private static readonly (string Key, decimal Net)[] Opening =
    {
        ("101", -5000m), ("122", -3000m), ("304", 2500m), ("401/1", -1200m), ("411/1", 1800m), ("503/1", 4900m),
    };

    /// <summary>One side of a journal row; <see cref="Lot"/> is the open item ("Партида"), "0" when there is none.</summary>
    private sealed record Side(string Account, int? Sub = null, string Lot = "0", decimal? Quantity = null, string? Unit = null);

    /// <summary>A journal row: a debit and a credit side next to each other.</summary>
    private sealed record Row(Side? Debit, Side? Credit, decimal Amount, string Comment);

    /// <summary>A journal article (ID + "СС"). <see cref="NumericId"/>: the party ID is stored as a number, as the program does with its placeholder.</summary>
    private sealed record Entry(long Id, int Article, string Folder, int DocCode, string DocName, string? Number, DateOnly Date, string? PartyId, string? Party,
        DateTime Posted, string Operation, Row[] Rows, bool NumericId = false);

    private static DateOnly D(int day) => new(Year, Month, day);

    private static DateTime T(int day, int hour, int minute) => new(Year, Month, day, hour, minute, 0);

    private static readonly Entry[] Journal =
    {
        new(1001, 1, Sales, 1, "Фактура", "0000000101", D(5), "BG" + CustomerEik, CustomerName, T(5, 9, 15), "Продажба на стоки", new[]
        {
            new Row(new Side("411", 1, "0000000101"), new Side("702", Quantity: 10m, Unit: "бр."), 2000m, "Продажба на стоки по ф-ра 0000000101"),
            new Row(new Side("411", 1, "0000000101"), new Side("4532"), 400m, "ДДС по ф-ра 0000000101"),
        }),
        new(1002, 1, Sales, 1, "Фактура", "0000000102", D(14), "BG" + CustomerEik, CustomerName, T(14, 11, 2), "Продажба на стоки и услуги", new[]
        {
            new Row(new Side("411", 1, "0000000102"), new Side("702", Quantity: 5m, Unit: "бр."), 1000m, "Продажба на стоки по ф-ра 0000000102"),
            new Row(new Side("411", 1, "0000000102"), new Side("703"), 500m, "Монтаж по ф-ра 0000000102"),
            new Row(new Side("411", 1, "0000000102"), new Side("4532"), 300m, "ДДС по ф-ра 0000000102"),
        }),
        new(1003, 1, Sales, 1, "Фактура", "0000000103", D(19), PrivateCustomerId, PrivateCustomerName, T(19, 15, 40), "Продажба на услуги", new[]
        {
            new Row(new Side("411", 2, "0000000103"), new Side("703"), 250m, "Услуги по ф-ра 0000000103"),
            new Row(new Side("411", 2, "0000000103"), new Side("4532"), 50m, "ДДС по ф-ра 0000000103"),
        }, NumericId: true),
        // Red reversal: the credit note keeps the sides of the invoice with negative amounts.
        new(1004, 1, Sales, 3, "Кредитно известие", "0000000104", D(26), "BG" + CustomerEik, CustomerName, T(26, 10, 0), "Отстъпка по ф-ра 0000000101", new[]
        {
            new Row(new Side("411", 1, "0000000101"), new Side("702"), -200m, "Отстъпка по ф-ра 0000000101"),
            new Row(new Side("411", 1, "0000000101"), new Side("4532"), -40m, "ДДС по КИ 0000000104"),
        }),
        new(2001, 1, Purchases, 1, "Фактура", "0000004501", D(8), "BG" + AccountantEik, AccountantName, T(9, 8, 30), "Счетоводни услуги 12.2025", new[]
        {
            new Row(new Side("602", 1), new Side("401", 2, "0000004501"), 300m, "Счетоводно обслужване 12.2025"),
            new Row(new Side("4531"), new Side("401", 2, "0000004501"), 60m, "ДДС по ф-ра 0000004501"),
        }),
        new(2002, 1, Purchases, 1, "Фактура", "0000000789", D(15), "BG" + LandlordEik, LandlordName, T(15, 12, 0), "Наем на офис 01.2026", new[]
        {
            new Row(new Side("602", 2), new Side("401", 3, "0000000789"), 800m, "Наем на офис 01.2026"),
            new Row(new Side("4531"), new Side("401", 3, "0000000789"), 160m, "ДДС по ф-ра 0000000789"),
        }),
        // Services from an EU supplier: no VAT on the invoice; the VAT is charged by the protocol below.
        new(2003, 1, Purchases, 1, "Фактура", "2026-0042", D(20), EuSupplierVat, EuSupplierName, T(21, 9, 0), "Транспортни услуги", new[]
        {
            new Row(new Side("602", 3), new Side("401", 4, "2026-0042"), 600m, "Транспорт на стоки"),
        }),
        new(2004, 1, Purchases, 9, "Протокол", "0000000001", D(22), EuSupplierVat, EuSupplierName, T(22, 9, 5), "Протокол по чл. 117", new[]
        {
            new Row(new Side("4531"), new Side("4532"), 120m, "ДДС по чл. 82, ал. 2 към ф-ра 2026-0042"),
        }),
        new(3001, 1, Bank, 70, "Банково извлечение", "01/2026 001", D(7), "BG" + CustomerEik, CustomerName, T(7, 16, 0), "Получено плащане", new[]
        {
            new Row(new Side("503", 1), new Side("411", 1, "0000000095"), 1800m, "Плащане по ф-ра 0000000095"),
        }),
        new(3001, 2, Bank, 70, "Банково извлечение", "01/2026 001", D(7), "BG" + SupplierEik, SupplierName, T(7, 16, 0), "Плащане към доставчик", new[]
        {
            new Row(new Side("401", 1, "0000003301"), new Side("503", 1), 1200m, "Плащане по ф-ра 0000003301"),
        }),
        new(3002, 1, Bank, 70, "Банково извлечение", "01/2026 002", D(20), "BG" + AccountantEik, AccountantName, T(20, 16, 0), "Плащане към доставчик", new[]
        {
            new Row(new Side("401", 2, "0000004501"), new Side("503", 1), 360m, "Плащане по ф-ра 0000004501"),
        }),
        new(3003, 1, Bank, 70, "Банково извлечение", "01/2026 003", D(28), "BG" + CustomerEik, CustomerName, T(28, 16, 0), "Получено плащане", new[]
        {
            new Row(new Side("503", 1), new Side("411", 1, "0000000101"), 2160m, "Плащане по ф-ра 0000000101 и КИ 0000000104"),
        }),
        new(3003, 2, Bank, 70, "Банково извлечение", "01/2026 003", D(28), EuSupplierVat, EuSupplierName, T(28, 16, 0), "Плащане към доставчик", new[]
        {
            new Row(new Side("401", 4, "2026-0042"), new Side("503", 1), 600m, "Плащане по ф-ра 2026-0042"),
        }),
        new(4001, 1, Vat, 800, "Приключване на ДДС", "01/2026", D(31), null, null, T(31, 18, 0), "Приключване на ДДС", new[]
        {
            new Row(new Side("4532"), new Side("4531"), 340m, "Приключване на ДДС за 01.2026"),
            new Row(new Side("4532"), new Side("4538"), 490m, "Приключване на ДДС за 01.2026"),
        }),
    };

    /// <summary>A VAT ledger document: the printed columns 3–8 and the amounts by NRA column number.</summary>
    private sealed record LedgerRow(string Type, string Number, DateOnly Date, string PartyId, string Party, string Description, (string Column, decimal Amount)[] Amounts);

    private static readonly LedgerRow[] SalesLedger =
    {
        new("Фактура", "0000000101", D(5), "BG" + CustomerEik, CustomerName, "Стоки", new[] { ("9", 2000m), ("10", 400m), ("11", 2000m), ("12", 400m) }),
        new("Фактура", "0000000102", D(14), "BG" + CustomerEik, CustomerName, "Стоки и монтаж", new[] { ("9", 1500m), ("10", 300m), ("11", 1500m), ("12", 300m) }),
        new("Фактура", "0000000103", D(19), PrivateCustomerId, PrivateCustomerName, "Услуги", new[] { ("9", 250m), ("10", 50m), ("11", 250m), ("12", 50m) }),
        new("Протокол по чл. 117", "0000000001", D(22), EuSupplierVat, EuSupplierName, "Транспортни услуги", new[] { ("9", 600m), ("10", 120m), ("14", 600m), ("15", 120m) }),
        new("Кредитно известие", "0000000104", D(26), "BG" + CustomerEik, CustomerName, "Отстъпка", new[] { ("9", -200m), ("10", -40m), ("11", -200m), ("12", -40m) }),
    };

    private static readonly LedgerRow[] PurchaseLedger =
    {
        new("Фактура", "0000004501", D(8), "BG" + AccountantEik, AccountantName, "Счетоводни услуги", new[] { ("10", 300m), ("11", 60m) }),
        new("Фактура", "0000000789", D(15), "BG" + LandlordEik, LandlordName, "Наем", new[] { ("10", 800m), ("11", 160m) }),
        new("Протокол по чл. 117", "0000000001", D(22), EuSupplierVat, EuSupplierName, "Транспортни услуги", new[] { ("10", 600m), ("11", 120m) }),
    };

    // ------------------------------------------------------------------ writing

    /// <summary>Writes the six reports into <paramref name="folder"/> (created when missing) and returns their paths.</summary>
    public static IReadOnlyList<string> Write(string folder)
    {
        Directory.CreateDirectory(folder);
        var paths = new List<string>();
        void Add(string file, Action<string> write)
        {
            var path = Path.Combine(folder, file);
            write(path);
            paths.Add(path);
        }
        Add(ChartListFile, WriteChartList);
        Add(ChartIndividualFile, WriteChartIndividual);
        Add(TrialBalanceFile, WriteTrialBalance);
        Add(JournalFile, WriteJournal);
        Add(SalesLedgerFile, p => WriteLedger(p, sales: true));
        Add(PurchaseLedgerFile, p => WriteLedger(p, sales: false));
        return paths;
    }

    private static readonly DateTime Exported = new(2026, 2, 3, 10, 0, 0);

    private static XLWorkbook NewWorkbook()
    {
        var wb = new XLWorkbook();
        wb.Properties.Author = "SAF-T Transform (demo)";
        wb.Properties.Created = Exported;
        wb.Properties.Modified = Exported;
        return wb;
    }

    private static void Put(IXLWorksheet ws, int row, int col, string? text)
    {
        if (!string.IsNullOrEmpty(text)) ws.Cell(row, col).Value = text;
    }

    private static void Put(IXLWorksheet ws, int row, int col, double number) => ws.Cell(row, col).Value = number;

    private static void Amount(IXLWorksheet ws, int row, int col, decimal amount)
    {
        var cell = ws.Cell(row, col);
        cell.Value = amount;
        cell.Style.NumberFormat.Format = "#,##0.00";
    }

    private static string Date(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>"<c>&lt;company&gt;. Сметкоплан</c>", then EIK | Сметка | Име на сметка | Код подсм. | Име на подсметка, one row per sub-account (names cut at 20 characters).</summary>
    private static void WriteChartList(string path)
    {
        using var wb = NewWorkbook();
        var ws = wb.Worksheets.Add("Сметкоплан");
        Put(ws, 1, 1, $"{DemoData.CompanyName}. Сметкоплан");
        string[] header = { "EIK", "Сметка", "Име на сметка", "Код подсм.", "Име на подсметка" };
        for (var c = 0; c < header.Length; c++) Put(ws, 2, c + 1, header[c]);
        var row = 3;
        foreach (var a in Chart)
        {
            var subs = a.Subs.Length > 0 ? a.Subs.Select(s => ((int?)s.Code, s.Name)).ToArray() : new[] { ((int?)null, "") };
            foreach (var (code, name) in subs)
            {
                Put(ws, row, 1, DemoData.CompanyEik);
                Put(ws, row, 2, double.Parse(a.Account, CultureInfo.InvariantCulture));
                Put(ws, row, 3, a.Name);
                if (code is { } sub)
                {
                    Put(ws, row, 4, sub);
                    Put(ws, row, 5, name.Length > 20 ? name[..20] : name);
                }
                row++;
            }
        }
        wb.SaveAs(path);
    }

    /// <summary>"ИНДИВИДУАЛЕН СМЕТКОПЛАН към …": two header rows, a row with the column numbers 1–8, then one row per account.</summary>
    private static void WriteChartIndividual(string path)
    {
        using var wb = NewWorkbook();
        var ws = wb.Worksheets.Add("Индивидуален сметкоплан");
        Put(ws, 1, 1, DemoData.CompanyName);
        Put(ws, 2, 1, $"ИНДИВИДУАЛЕН СМЕТКОПЛАН към {Date(PeriodEnd)} г.");
        string[] top = { "№", "Сметка", "Наименование", "Деф.", "Вид", "Анали-", "Метод на", "Период на" };
        string[] bottom = { "", "", "", "", "", "тичност", "изписване", "преоценка" };
        for (var c = 0; c < top.Length; c++)
        {
            Put(ws, 3, c + 1, top[c]);
            Put(ws, 4, c + 1, bottom[c]);
            Put(ws, 5, c + 1, c + 1);
        }
        var row = 6;
        var n = 1;
        foreach (var a in Chart.Where(a => a.Individual))
        {
            Put(ws, row, 1, n++);
            Put(ws, row, 2, double.Parse(a.Account, CultureInfo.InvariantCulture));
            Put(ws, row, 3, a.Name);
            Put(ws, row, 4, a.Definition);
            Put(ws, row, 5, a.Kind);
            Put(ws, row, 6, a.Subs.Length > 0 ? "Аналитична" : "Крайна");
            Put(ws, row, 7, a.Method);
            row++;
        }
        wb.SaveAs(path);
    }

    private sealed class Balance
    {
        public decimal Open;
        public decimal Debit;
        public decimal Credit;

        public decimal Close => Open + Debit - Credit;

        public void Add(Balance b)
        {
            Open += b.Open;
            Debit += b.Debit;
            Credit += b.Credit;
        }
    }

    private static string Key(Side s) => s.Sub is { } sub ? $"{s.Account}/{sub}" : s.Account;

    /// <summary>Opening balance and journal turnover per account and "account/sub".</summary>
    private static Dictionary<string, Balance> Balances()
    {
        var result = new Dictionary<string, Balance>(StringComparer.Ordinal);
        Balance Get(string key) => result.TryGetValue(key, out var b) ? b : result[key] = new Balance();
        foreach (var (key, net) in Opening) Get(key).Open += net;
        foreach (var row in Journal.SelectMany(e => e.Rows))
        {
            if (row.Debit is { } d) Get(Key(d)).Debit += row.Amount;
            if (row.Credit is { } c) Get(Key(c)).Credit += row.Amount;
        }
        return result;
    }

    private static (decimal Debit, decimal Credit) Sides(decimal net) => net >= 0 ? (net, 0m) : (0m, -net);

    /// <summary>
    /// "АНАЛИТИЧНА ОБОРОТНА ВЕДОМОСТ", "Без нулеви редове". The printed header has 8 labels; the data has 10 columns: account |
    /// "account name\sub name" | analytic path ("\" or "\1") | sub code | opening Dt | Kt | turnover Dt | Kt | closing Dt | Kt.
    /// The account row shows the net balances, the sub-account rows their own; the "Общо:" row adds up the account rows.
    /// </summary>
    private static void WriteTrialBalance(string path)
    {
        using var wb = NewWorkbook();
        var ws = wb.Worksheets.Add("Оборотна ведомост");
        Put(ws, 1, 1, DemoData.CompanyName);
        Put(ws, 2, 1, "АНАЛИТИЧНА ОБОРОТНА ВЕДОМОСТ");
        Put(ws, 3, 1, $"за период от: {Date(PeriodStart)} до: {Date(PeriodEnd)} г.");
        Put(ws, 4, 1, "Без нулеви редове");
        string[] header = { "Сметка", "Наименование", "Начално салдо Дт", "Начално салдо Кт", "Оборот Дт", "Оборот Кт", "Крайно салдо Дт", "Крайно салдо Кт" };
        for (var c = 0; c < header.Length; c++) Put(ws, 5, c + 1, header[c]);

        var balances = Balances();
        var totals = new decimal[6];
        var row = 6;
        void Line(string account, string name, string analyticPath, int? sub, Balance b, bool addToTotals)
        {
            Put(ws, row, 1, double.Parse(account, CultureInfo.InvariantCulture));
            Put(ws, row, 2, name);
            Put(ws, row, 3, analyticPath);
            if (sub is { } s) Put(ws, row, 4, s);
            var (od, oc) = Sides(b.Open);
            var (cd, cc) = Sides(b.Close);
            var values = new[] { od, oc, b.Debit, b.Credit, cd, cc };
            for (var i = 0; i < values.Length; i++)
            {
                Amount(ws, row, 5 + i, values[i]);
                if (addToTotals) totals[i] += values[i];
            }
            row++;
        }
        foreach (var a in Chart)
        {
            if (a.Subs.Length == 0)
            {
                if (balances.TryGetValue(a.Account, out var b)) Line(a.Account, a.Name, "\\", null, b, addToTotals: true);
                continue;
            }
            var subs = a.Subs.Where(s => balances.ContainsKey($"{a.Account}/{s.Code}")).ToList();
            if (subs.Count == 0) continue;
            var sum = new Balance();
            foreach (var s in subs) sum.Add(balances[$"{a.Account}/{s.Code}"]);
            Line(a.Account, a.Name, "\\", null, sum, addToTotals: true);
            foreach (var s in subs) Line(a.Account, $"{a.Name}\\{s.Name}", $"\\{s.Code}", s.Code, balances[$"{a.Account}/{s.Code}"], addToTotals: false);
        }
        Put(ws, row, 2, "Общо:");
        for (var i = 0; i < totals.Length; i++) Amount(ws, row, 5 + i, totals[i]);
        wb.SaveAs(path);
    }

    private static readonly string[] JournalHeader =
    {
        "ID", "СС", "Папка", "Код.док.", "Документ", "Номер", "Дата", "ИН ЗДДС", "Контрагент", "Сч.Дата", "Операция",
        "Дт Сметка", "Име на сметка", "Дт Подсм. ниво 1", "Име подсметка ниво 1", "Дт Партида", "Дт Колич.", "Мярка", "Дебит",
        "Кт Сметка", "Име на сметка", "Кт Подсм. ниво 1", "Име подсметка ниво 1", "Кт Партида", "Кт Колич.", "Мярка", "Кредит",
        "Коментар",
    };

    /// <summary>"Хронология": company, title, the 28 column labels, then one row per debit/credit pair; the rows of an article are together.</summary>
    private static void WriteJournal(string path)
    {
        using var wb = NewWorkbook();
        var ws = wb.Worksheets.Add("Хронология");
        Put(ws, 1, 1, DemoData.CompanyName);
        Put(ws, 2, 1, $"Хронология на счетоводните записвания от {Date(PeriodStart)} до {Date(PeriodEnd)}");
        for (var c = 0; c < JournalHeader.Length; c++) Put(ws, 3, c + 1, JournalHeader[c]);
        var chart = Chart.ToDictionary(a => a.Account, StringComparer.Ordinal);
        var row = 4;
        foreach (var e in Journal)
            foreach (var r in e.Rows)
            {
                Put(ws, row, 1, e.Id);
                Put(ws, row, 2, e.Article);
                Put(ws, row, 3, e.Folder);
                Put(ws, row, 4, e.DocCode);
                Put(ws, row, 5, e.DocName);
                Put(ws, row, 6, e.Number);
                Put(ws, row, 7, Date(e.Date));
                // The program keeps its 20-digit placeholder as a number, which loses the last digits.
                if (e.NumericId && e.PartyId is not null) Put(ws, row, 8, double.Parse(e.PartyId, CultureInfo.InvariantCulture));
                else Put(ws, row, 8, e.PartyId);
                Put(ws, row, 9, e.Party);
                Put(ws, row, 10, e.Posted.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture));
                Put(ws, row, 11, e.Operation);
                PutSide(ws, row, 12, r.Debit, r.Amount, chart);
                PutSide(ws, row, 20, r.Credit, r.Amount, chart);
                Put(ws, row, 28, r.Comment);
                row++;
            }
        wb.SaveAs(path);
    }

    /// <summary>Сметка | Име на сметка | Подсм. ниво 1 | Име подсметка ниво 1 | Партида | Колич. | Мярка | amount, from <paramref name="col"/>.</summary>
    private static void PutSide(IXLWorksheet ws, int row, int col, Side? side, decimal amount, Dictionary<string, ChartEntry> chart)
    {
        if (side is null) return;
        var account = chart[side.Account];
        Put(ws, row, col, double.Parse(side.Account, CultureInfo.InvariantCulture));
        Put(ws, row, col + 1, account.Name);
        if (side.Sub is { } sub)
        {
            Put(ws, row, col + 2, sub);
            Put(ws, row, col + 3, account.Subs.First(s => s.Code == sub).Name);
        }
        if (side.Lot == "0") Put(ws, row, col + 4, 0);
        else Put(ws, row, col + 4, side.Lot);
        if (side.Quantity is { } q) Put(ws, row, col + 5, (double)q);
        Put(ws, row, col + 6, side.Unit);
        Amount(ws, row, col + 7, amount);
    }

    /// <summary>
    /// "ДНЕВНИК ПРОДАЖБИ" / "ДНЕВНИК ПОКУПКИ": company, title, tax period ("1`2026г."), the row of NRA column numbers
    /// (1 … 8, 8а, 9 … 25 / 15), one row per document and the totals row "Суми дневник".
    /// </summary>
    private static void WriteLedger(string path, bool sales)
    {
        using var wb = NewWorkbook();
        var ws = wb.Worksheets.Add(sales ? "Дневник продажби" : "Дневник покупки");
        Put(ws, 1, 1, DemoData.CompanyName);
        Put(ws, 2, 1, sales ? "ДНЕВНИК ПРОДАЖБИ" : "ДНЕВНИК ПОКУПКИ");
        Put(ws, 3, 1, $"Данъчен период: {Month}`{Year}г.");
        var last = sales ? 25 : 15;
        var columns = Enumerable.Range(1, 8).Select(i => i.ToString(CultureInfo.InvariantCulture)).Append("8а")
            .Concat(Enumerable.Range(9, last - 8).Select(i => i.ToString(CultureInfo.InvariantCulture))).ToList();
        for (var c = 0; c < columns.Count; c++)
        {
            if (int.TryParse(columns[c], NumberStyles.None, CultureInfo.InvariantCulture, out var number)) Put(ws, 4, c + 1, number);
            else Put(ws, 4, c + 1, columns[c]);
        }
        int Col(string column) => columns.IndexOf(column) + 1;
        var amountColumns = Enumerable.Range(9, last - 8).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        var rows = sales ? SalesLedger : PurchaseLedger;
        var row = 5;
        var seq = 1;
        foreach (var r in rows)
        {
            Put(ws, row, Col("1"), seq++);
            Put(ws, row, Col("3"), r.Type);
            Put(ws, row, Col("4"), r.Number);
            var date = ws.Cell(row, Col("5"));
            date.Value = r.Date.ToDateTime(TimeOnly.MinValue);
            date.Style.DateFormat.Format = "dd.MM.yyyy";
            Put(ws, row, Col("6"), r.PartyId);
            Put(ws, row, Col("7"), r.Party);
            Put(ws, row, Col("8"), r.Description);
            var amounts = r.Amounts.ToDictionary(a => a.Column, a => a.Amount, StringComparer.Ordinal);
            foreach (var c in amountColumns) Amount(ws, row, Col(c), amounts.GetValueOrDefault(c));
            row++;
        }
        Put(ws, row, Col("3"), "Суми дневник");
        foreach (var c in amountColumns) Amount(ws, row, Col(c), rows.Sum(r => r.Amounts.Where(a => a.Column == c).Sum(a => a.Amount)));
        wb.SaveAs(path);
    }
}
