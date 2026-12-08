using System.Globalization;
using System.Text;
using SaftTransform.Core.Model;
using SaftTransform.Core.Sources.SoftwareA;

namespace SaftTransform.Core.Storage;

/// <summary>What changed between two versions of a file: lines in both languages, and how many items were added, removed or changed.</summary>
public sealed class CompareResult
{
    public List<(string Bg, string En)> Lines { get; } = new();
    public int Added { get; set; }
    public int Removed { get; set; }
    public int Changed { get; set; }

    public bool Same => Added == 0 && Removed == 0 && Changed == 0;

    internal void Line(string bg, string en) => Lines.Add((bg, en));

    /// <summary>The lines in one language (at most <paramref name="max"/>, then how many more there are).</summary>
    public string Text(bool bulgarian, int max = 300)
    {
        var sb = new StringBuilder();
        foreach (var (bg, en) in Lines.Take(max)) sb.AppendLine(bulgarian ? bg : en);
        if (Lines.Count > max) sb.AppendLine(bulgarian ? $"… и още {Lines.Count - max} реда" : $"… and {Lines.Count - max} more lines");
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Two versions of the same report (a corrected export): the accounts of a chart, the amounts of a trial balance, the
/// articles of a journal, the documents of a VAT ledger — what was added, removed or changed.
/// </summary>
public static class ReportCompare
{
    private static readonly CultureInfo Bg = CultureInfo.GetCultureInfo("bg-BG");

    internal static string Money(decimal v) => v.ToString("#,0.00", Bg);

    public static CompareResult Compare(SourceReport before, SourceReport after)
    {
        var r = new CompareResult();
        switch (before, after)
        {
            case (ChartReport a, ChartReport b):
                Items(r, a.Accounts.ToDictionary(x => x.Account, x => x.Name), b.Accounts.ToDictionary(x => x.Account, x => x.Name), "сметка", "account");
                Items(r, a.SubAccounts.GroupBy(x => $"{x.Account}/{x.Code}").ToDictionary(g => g.Key, g => g.First().Name),
                    b.SubAccounts.GroupBy(x => $"{x.Account}/{x.Code}").ToDictionary(g => g.Key, g => g.First().Name), "аналитична сметка", "sub-account");
                break;
            case (TrialBalanceReport a, TrialBalanceReport b):
                TrialBalance(r, a, b);
                break;
            case (JournalReport a, JournalReport b):
                Journal(r, a, b);
                break;
            case (VatLedgerReport a, VatLedgerReport b):
                Ledger(r, a, b);
                break;
            default:
                r.Line($"Отчетите са от различен вид ({before.Kind} и {after.Kind}).", $"The reports are of different kinds ({before.Kind} and {after.Kind}).");
                r.Changed++;
                break;
        }
        if (r.Same) r.Line("Няма разлики в данните.", "No differences in the data.");
        return r;
    }

    /// <summary>Items by key with a text: added, removed, renamed.</summary>
    private static void Items(CompareResult r, Dictionary<string, string> a, Dictionary<string, string> b, string whatBg, string whatEn)
    {
        foreach (var k in b.Keys.Except(a.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Added++;
            r.Line($"+ {whatBg} {k} {b[k]}", $"+ {whatEn} {k} {b[k]}");
        }
        foreach (var k in a.Keys.Except(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Removed++;
            r.Line($"− {whatBg} {k} {a[k]}", $"− {whatEn} {k} {a[k]}");
        }
        foreach (var k in a.Keys.Intersect(b.Keys).Where(k => !string.Equals(a[k].Trim(), b[k].Trim(), StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Changed++;
            r.Line($"≠ {whatBg} {k}: „{a[k]}“ → „{b[k]}“", $"≠ {whatEn} {k}: '{a[k]}' → '{b[k]}'");
        }
    }

    private static void TrialBalance(CompareResult r, TrialBalanceReport a, TrialBalanceReport b)
    {
        if (a.From != b.From || a.To != b.To)
            r.Line($"Период: {a.From:dd.MM.yyyy} – {a.To:dd.MM.yyyy} → {b.From:dd.MM.yyyy} – {b.To:dd.MM.yyyy}", $"Period: {a.From:dd.MM.yyyy} – {a.To:dd.MM.yyyy} → {b.From:dd.MM.yyyy} – {b.To:dd.MM.yyyy}");
        static string Key(TrialBalanceRow x) => x.SubCode is null ? x.Account : $"{x.Account}/{x.SubCode}";
        static string Name(TrialBalanceRow x) => x.SubName ?? x.AccountName;
        var before = a.Rows.GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        var after = b.Rows.GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var k in after.Keys.Except(before.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Added++;
            r.Line($"+ {k} {Name(after[k])}: крайно салдо {Money(after[k].ClosingNet)}", $"+ {k} {Name(after[k])}: closing balance {Money(after[k].ClosingNet)}");
        }
        foreach (var k in before.Keys.Except(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Removed++;
            r.Line($"− {k} {Name(before[k])}: крайно салдо {Money(before[k].ClosingNet)}", $"− {k} {Name(before[k])}: closing balance {Money(before[k].ClosingNet)}");
        }
        var columns = new (string Bg, string En, Func<TrialBalanceRow, decimal> Get)[]
        {
            ("начално Дт", "opening Dr", x => x.OpeningDebit), ("начално Кт", "opening Cr", x => x.OpeningCredit),
            ("оборот Дт", "turnover Dr", x => x.DebitTurnover), ("оборот Кт", "turnover Cr", x => x.CreditTurnover),
            ("крайно Дт", "closing Dr", x => x.ClosingDebit), ("крайно Кт", "closing Cr", x => x.ClosingCredit),
        };
        foreach (var k in before.Keys.Intersect(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var diffs = columns.Where(c => c.Get(before[k]) != c.Get(after[k])).ToList();
            if (diffs.Count == 0) continue;
            r.Changed++;
            r.Line($"≠ {k} {Name(after[k])}: " + string.Join("; ", diffs.Select(c => $"{c.Bg} {Money(c.Get(before[k]))} → {Money(c.Get(after[k]))}")),
                $"≠ {k} {Name(after[k])}: " + string.Join("; ", diffs.Select(c => $"{c.En} {Money(c.Get(before[k]))} → {Money(c.Get(after[k]))}")));
        }
    }

    private static void Journal(CompareResult r, JournalReport a, JournalReport b)
    {
        static string Doc(JournalArticle x) => $"{x.DocName ?? "док."} {x.DocNumber} {x.DocDate:dd.MM.yyyy}".Trim();
        static string Posting(JournalArticle x) => string.Join(", ", x.Lines.OrderBy(l => l.Side).ThenBy(l => l.AccountKey, StringComparer.Ordinal).Select(l => $"{l.Side}{l.AccountKey}={l.Amount}"));
        var before = a.Articles.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First());
        var after = b.Articles.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var k in after.Keys.Except(before.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Added++;
            r.Line($"+ статия {k} ({Doc(after[k])}): {Money(after[k].Debit)}", $"+ article {k} ({Doc(after[k])}): {Money(after[k].Debit)}");
        }
        foreach (var k in before.Keys.Except(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Removed++;
            r.Line($"− статия {k} ({Doc(before[k])}): {Money(before[k].Debit)}", $"− article {k} ({Doc(before[k])}): {Money(before[k].Debit)}");
        }
        foreach (var k in before.Keys.Intersect(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var x = before[k];
            var y = after[k];
            if (Posting(x) == Posting(y) && Doc(x) == Doc(y)) continue;
            r.Changed++;
            r.Line(x.Debit != y.Debit ? $"≠ статия {k} ({Doc(y)}): {Money(x.Debit)} → {Money(y.Debit)}" : $"≠ статия {k} ({Doc(y)}): други сметки или документ",
                x.Debit != y.Debit ? $"≠ article {k} ({Doc(y)}): {Money(x.Debit)} → {Money(y.Debit)}" : $"≠ article {k} ({Doc(y)}): other accounts or document");
        }
    }

    private static void Ledger(CompareResult r, VatLedgerReport a, VatLedgerReport b)
    {
        if (a.Month != b.Month || a.Year != b.Year)
            r.Line($"Период: {a.Month:00}.{a.Year} → {b.Month:00}.{b.Year}", $"Period: {a.Month:00}.{a.Year} → {b.Month:00}.{b.Year}");
        static string Key(VatLedgerRow x) => $"{x.DocType}|{x.DocNumber}|{x.DocDate:yyyy-MM-dd}|{x.PartyId}";
        static string Doc(VatLedgerRow x) => $"{x.DocTypeName ?? x.DocType} {x.DocNumber} {x.DocDate:dd.MM.yyyy}, {x.PartyName}".Trim(' ', ',');
        var before = a.Rows.GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        var after = b.Rows.GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var k in after.Keys.Except(before.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Added++;
            r.Line($"+ {Doc(after[k])}", $"+ {Doc(after[k])}");
        }
        foreach (var k in before.Keys.Except(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            r.Removed++;
            r.Line($"− {Doc(before[k])}", $"− {Doc(before[k])}");
        }
        foreach (var k in before.Keys.Intersect(after.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var x = before[k];
            var y = after[k];
            var columns = x.Amounts.Keys.Union(y.Amounts.Keys).Where(c => x.Amount(c) != y.Amount(c)).OrderBy(c => c, StringComparer.Ordinal).ToList();
            if (columns.Count == 0) continue;
            r.Changed++;
            var what = string.Join("; ", columns.Select(c => $"{c}: {Money(x.Amount(c))} → {Money(y.Amount(c))}"));
            r.Line($"≠ {Doc(y)} — колона {what}", $"≠ {Doc(y)} — column {what}");
        }
        var totals = a.Totals.Keys.Union(b.Totals.Keys).Where(c => a.Totals.GetValueOrDefault(c) != b.Totals.GetValueOrDefault(c)).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (totals.Count > 0)
        {
            r.Changed++;
            var what = string.Join("; ", totals.Select(c => $"{c}: {Money(a.Totals.GetValueOrDefault(c))} → {Money(b.Totals.GetValueOrDefault(c))}"));
            r.Line($"Суми на дневника — {what}", $"Ledger totals — {what}");
        }
    }
}

/// <summary>
/// Two SAF-T files of the same month: the header, the accounts and their balances, the customers, suppliers and
/// products, the transactions, the invoices and the payments — what was added, removed or changed.
/// </summary>
public static class XmlCompare
{
    private static string Money(decimal? v) => ReportCompare.Money(v ?? 0);

    public static CompareResult Compare(AuditFile a, AuditFile b)
    {
        var r = new CompareResult();
        var ha = a.Header;
        var hb = b.Header;
        if (ha.Company.RegistrationNumber != hb.Company.RegistrationNumber)
        {
            r.Changed++;
            r.Line($"Фирма: {ha.Company.Name} ({ha.Company.RegistrationNumber}) → {hb.Company.Name} ({hb.Company.RegistrationNumber}) — файловете са на различни фирми!",
                $"Company: {ha.Company.Name} ({ha.Company.RegistrationNumber}) → {hb.Company.Name} ({hb.Company.RegistrationNumber}) — the files are of different companies!");
        }
        var pa = $"{ha.SelectionCriteria.SelectionStartDate:dd.MM.yyyy} – {ha.SelectionCriteria.SelectionEndDate:dd.MM.yyyy}";
        var pb = $"{hb.SelectionCriteria.SelectionStartDate:dd.MM.yyyy} – {hb.SelectionCriteria.SelectionEndDate:dd.MM.yyyy}";
        if (pa != pb)
        {
            r.Changed++;
            r.Line($"Период: {pa} → {pb}", $"Period: {pa} → {pb}");
        }
        r.Line($"Създаден: {ha.AuditFileDateCreated:dd.MM.yyyy} → {hb.AuditFileDateCreated:dd.MM.yyyy}", $"Created: {ha.AuditFileDateCreated:dd.MM.yyyy} → {hb.AuditFileDateCreated:dd.MM.yyyy}");

        var mfa = a.MasterFiles;
        var mfb = b.MasterFiles;
        Keyed(r, "Сметки", "Accounts", mfa.GeneralLedgerAccounts, mfb.GeneralLedgerAccounts, x => $"{x.AccountID}|{x.TaxpayerAccountID}",
            x => $"{x.TaxpayerAccountID ?? x.AccountID} {x.AccountDescription}",
            x => $"{Money(x.ClosingDebitBalance)} / {Money(x.ClosingCreditBalance)}");
        Keyed(r, "Клиенти", "Customers", mfa.Customers, mfb.Customers, x => $"{x.CustomerID}|{x.AccountID}", x => $"{x.CustomerID} {x.Company.Name}",
            x => $"{Money(x.ClosingDebitBalance)} / {Money(x.ClosingCreditBalance)}");
        Keyed(r, "Доставчици", "Suppliers", mfa.Suppliers, mfb.Suppliers, x => $"{x.SupplierID}|{x.AccountID}", x => $"{x.SupplierID} {x.Company.Name}",
            x => $"{Money(x.ClosingDebitBalance)} / {Money(x.ClosingCreditBalance)}");
        Keyed(r, "Продукти", "Products", mfa.Products, mfb.Products, x => x.ProductCode ?? "", x => $"{x.ProductCode} {x.Description}",
            x => $"{x.ProductCommodityCode} {x.GoodsServicesID}");

        var ta = a.GeneralLedgerEntries.Journals.SelectMany(j => j.Transactions).ToList();
        var tb = b.GeneralLedgerEntries.Journals.SelectMany(j => j.Transactions).ToList();
        static decimal Debit(IEnumerable<GlTransaction> t) => t.SelectMany(x => x.Lines).Sum(l => l.DebitAmount?.Value ?? 0);
        r.Line($"Счетоводни записвания: {ta.Count} ({Money(Debit(ta))}) → {tb.Count} ({Money(Debit(tb))})",
            $"Ledger transactions: {ta.Count} ({Money(Debit(ta))}) → {tb.Count} ({Money(Debit(tb))})");
        Keyed(r, "Записване", "Transaction", ta, tb, x => x.TransactionID ?? "", x => $"{x.TransactionID} {x.Description}",
            x => $"{Money(x.Lines.Sum(l => l.DebitAmount?.Value ?? 0))}", summaryOnly: false);

        var sa = a.SourceDocuments;
        var sb = b.SourceDocuments;
        Keyed(r, "Фактура за продажба", "Sales invoice", sa.SalesInvoices.Invoices, sb.SalesInvoices.Invoices, x => $"{x.InvoiceNo}|{x.InvoiceDate:yyyy-MM-dd}",
            x => $"{x.InvoiceNo} {x.InvoiceDate:dd.MM.yyyy} {x.CustomerInfo?.Name ?? x.SupplierInfo?.Name}",
            x => $"{Money(x.DocumentTotals?.NetTotal)} / {Money(x.DocumentTotals?.GrossTotal)}");
        Keyed(r, "Фактура за покупка", "Purchase invoice", sa.PurchaseInvoices.Invoices, sb.PurchaseInvoices.Invoices, x => $"{x.InvoiceNo}|{x.InvoiceDate:yyyy-MM-dd}",
            x => $"{x.InvoiceNo} {x.InvoiceDate:dd.MM.yyyy} {x.SupplierInfo?.Name ?? x.CustomerInfo?.Name}",
            x => $"{Money(x.DocumentTotals?.NetTotal)} / {Money(x.DocumentTotals?.GrossTotal)}");
        Keyed(r, "Плащане", "Payment", sa.Payments.Payments, sb.Payments.Payments, x => x.PaymentRefNo ?? "", x => $"{x.PaymentRefNo} {x.TransactionDate:dd.MM.yyyy}",
            x => $"{Money(x.DocumentTotals?.GrossTotal)}");
        if (r.Same) r.Line("Няма разлики в данните.", "No differences in the data.");
        return r;
    }

    /// <summary>A list by key: how many before and after, then each one added, removed or with another value.</summary>
    private static void Keyed<T>(CompareResult r, string whatBg, string whatEn, IReadOnlyCollection<T> a, IReadOnlyCollection<T> b, Func<T, string> key,
        Func<T, string> name, Func<T, string> value, bool summaryOnly = false)
    {
        var before = a.GroupBy(key).ToDictionary(g => g.Key, g => g.First());
        var after = b.GroupBy(key).ToDictionary(g => g.Key, g => g.First());
        var added = after.Keys.Except(before.Keys).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var removed = before.Keys.Except(after.Keys).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var changed = before.Keys.Intersect(after.Keys).Where(k => value(before[k]) != value(after[k])).OrderBy(k => k, StringComparer.Ordinal).ToList();
        r.Added += added.Count;
        r.Removed += removed.Count;
        r.Changed += changed.Count;
        if (summaryOnly || added.Count + removed.Count + changed.Count == 0) return;
        foreach (var k in added) r.Line($"+ {whatBg} {name(after[k])}: {value(after[k])}", $"+ {whatEn} {name(after[k])}: {value(after[k])}");
        foreach (var k in removed) r.Line($"− {whatBg} {name(before[k])}: {value(before[k])}", $"− {whatEn} {name(before[k])}: {value(before[k])}");
        foreach (var k in changed) r.Line($"≠ {whatBg} {name(after[k])}: {value(before[k])} → {value(after[k])}", $"≠ {whatEn} {name(after[k])}: {value(before[k])} → {value(after[k])}");
    }
}
