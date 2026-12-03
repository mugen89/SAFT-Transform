using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// "АНАЛИТИЧНА ОБОРОТНА ВЕДОМОСТ". The printed header has 8 labels, but the data has 10 columns:
/// account | "account name\sub name" | analytic path ("\" = account row, "\5" = sub-account 5) | sub code |
/// opening Dt | opening Kt | turnover Dt | turnover Kt | closing Dt | closing Kt. The parser therefore anchors on the
/// path column found in the data, not on the header. Layout and checks: docs/parsers/software-a.md.
/// </summary>
public static class TrialBalanceParser
{
    private const char Bs = '\\';

    public static TrialBalanceReport Parse(SourceTable t, IssueList issues, string? path = null)
    {
        var report = new TrialBalanceReport { Kind = ReportKind.TrialBalance, FileName = t.FileName, FilePath = path };
        var titleRow = -1;
        for (var r = 0; r < Math.Min(t.RowCount, 10); r++)
        {
            var text = t.RowText(r);
            if (text.Contains("ОБОРОТНА ВЕДОМОСТ", StringComparison.OrdinalIgnoreCase))
            {
                titleRow = r;
                if (r > 0) report.CompanyName ??= t.RowText(r - 1);
            }
            if (text.Contains("нулеви", StringComparison.OrdinalIgnoreCase)) report.WithoutZeroRows = text.Contains("Без нулеви", StringComparison.OrdinalIgnoreCase);
            if (report.From is null && text.Contains("период", StringComparison.OrdinalIgnoreCase))
                (report.From, report.To) = ReportReader.DateRange(text);
        }
        if (report.From is null || report.To is null)
            issues.Warning("SA-TB-PERIOD", "Оборотна ведомост: периодът („за период от … до …“) не е намерен.",
                "Trial balance: the period ('за период от … до …') was not found.", t.FileName);

        // The path column: the first column whose text starts with a backslash in a row that starts with an account number.
        var pathCol = -1;
        var firstData = -1;
        for (var r = Math.Max(titleRow, 0); r < t.RowCount && pathCol < 0; r++)
        {
            if (t.Number(r, 0) is null) continue;
            for (var c = 1; c < Math.Min(t.Rows[r].Length, 6); c++)
                if (t.Text(r, c) is { } s && s[0] == Bs) { pathCol = c; firstData = r; break; }
        }
        if (pathCol < 0)
        {
            issues.Error("SA-TB-HEAD", "Оборотна ведомост: не са намерени редове със сметки (очаква се колона с аналитичност „\\…“).",
                "Trial balance: no account rows found (a column with the analytic path '\\…' is expected).", t.FileName);
            return report;
        }
        var nameCol = pathCol - 1;
        var subCol = pathCol + 1;
        var amountCol = pathCol + 2;

        var arithmetic = 0;
        for (var r = firstData; r < t.RowCount; r++)
        {
            if (t.IsBlankRow(r)) continue;
            var label = t.Text(r, nameCol) ?? t.Text(r, 0);
            if (t.Text(r, 0) is null && label is not null && label.StartsWith("Общо", StringComparison.OrdinalIgnoreCase))
            {
                report.Totals = Enumerable.Range(0, 6).Select(i => SourceText.Money(t.Number(r, amountCol + i) ?? 0)).ToArray();
                report.TotalsRef = t.Ref(r);
                continue;
            }
            var account = t.Number(r, 0) is not null ? t.Text(r, 0) : null;
            var analyticPath = t.Text(r, pathCol);
            if (account is null || analyticPath is null || analyticPath[0] != Bs)
            {
                issues.Warning("SA-TB-ROW", "Ред, който не е сметка, подсметка или общ сбор — пропуска се.", "A row that is not an account, a sub-account or the total is skipped.",
                        t.Ref(r), null, t.RowText(r));
                continue;
            }
            var nums = new decimal[6];
            var missing = false;
            for (var i = 0; i < 6; i++)
            {
                var n = t.Number(r, amountCol + i);
                if (n is null && !t.IsBlank(r, amountCol + i)) missing = true;
                nums[i] = SourceText.Money(n ?? 0);
            }
            if (missing)
                issues.Error("SA-TB-NUM", $"Сметка {account}: стойност, която не е число, в колоните със салда и обороти.",
                    $"Account {account}: a value that is not a number in the balance and turnover columns.", t.Ref(r), null, t.RowText(r));

            string? subCode = null;
            string? subName = null;
            var fullName = t.Text(r, nameCol) ?? "";
            var accountName = fullName;
            if (analyticPath.Length > 1)
            {
                var segments = analyticPath.Split(Bs, StringSplitOptions.RemoveEmptyEntries);
                subCode = string.Join("/", segments);
                var cut = fullName.IndexOf(Bs);
                if (cut >= 0)
                {
                    accountName = fullName[..cut].Trim();
                    subName = fullName[(cut + 1)..].Trim();
                }
                if (t.Text(r, subCol) is { } sc && sc != segments[^1])
                    issues.Warning("SA-TB-SUB", $"Сметка {account}: кодът на подсметката ({sc}) не съвпада с аналитичността ({analyticPath}).",
                        $"Account {account}: the sub-account code ({sc}) does not match the analytic path ({analyticPath}).", t.Ref(r), null, analyticPath);
                if (segments.Length > 1)
                    issues.Info("SA-TB-LEVEL2", $"Сметка {account}: подсметка от второ ниво ({analyticPath}) — кодът се записва като {subCode}.",
                        $"Account {account}: a second-level sub-account ({analyticPath}) — the code is kept as {subCode}.", t.Ref(r), null, analyticPath);
            }
            var row = new TrialBalanceRow
            {
                Account = account,
                AccountName = accountName,
                SubCode = subCode,
                SubName = subName,
                OpeningDebit = nums[0],
                OpeningCredit = nums[1],
                DebitTurnover = nums[2],
                CreditTurnover = nums[3],
                ClosingDebit = nums[4],
                ClosingCredit = nums[5],
                SourceRef = t.Ref(r),
            };
            report.Rows.Add(row);
            var diff = row.OpeningNet + row.DebitTurnover - row.CreditTurnover - row.ClosingNet;
            if (Math.Abs(diff) > 0.01m && arithmetic++ < 50)
                issues.Error("SA-TB-ARITH",
                    $"Сметка {row.Account}{(subCode is null ? "" : "/" + subCode)}: начално салдо {F(row.OpeningNet)} + Дт {F(row.DebitTurnover)} − Кт {F(row.CreditTurnover)} ≠ крайно салдо {F(row.ClosingNet)} (разлика {F(diff)}).",
                    $"Account {row.Account}{(subCode is null ? "" : "/" + subCode)}: opening {F(row.OpeningNet)} + Dt {F(row.DebitTurnover)} − Kt {F(row.CreditTurnover)} ≠ closing {F(row.ClosingNet)} (difference {F(diff)}).",
                    row.SourceRef, null, F(diff));
        }
        if (report.Rows.Count == 0)
        {
            issues.Error("SA-TB-EMPTY", "Оборотната ведомост няма редове със сметки.", "The trial balance has no account rows.", t.FileName);
            return report;
        }
        Check(report, issues);
        return report;
    }

    /// <summary>Internal consistency: sub-accounts against their account row, the totals row, debit = credit.</summary>
    private static void Check(TrialBalanceReport report, IssueList issues)
    {
        var dupAccounts = report.AccountRows.GroupBy(r => r.Account).Where(g => g.Count() > 1);
        foreach (var g in dupAccounts)
            issues.Warning("SA-TB-DUP", $"Сметка {g.Key} има няколко реда в оборотната ведомост.", $"Account {g.Key} has several rows in the trial balance.", g.Skip(1).First().SourceRef);

        var netted = new List<string>();
        foreach (var acc in report.AccountRows)
        {
            var subs = report.SubAccountRows.Where(s => s.Account == acc.Account && !s.SubCode!.Contains('/')).ToList();
            if (subs.Count == 0) continue;
            var turnD = subs.Sum(s => s.DebitTurnover);
            var turnC = subs.Sum(s => s.CreditTurnover);
            var open = subs.Sum(s => s.OpeningNet);
            var close = subs.Sum(s => s.ClosingNet);
            if (Math.Abs(turnD - acc.DebitTurnover) > 0.01m || Math.Abs(turnC - acc.CreditTurnover) > 0.01m
                || Math.Abs(open - acc.OpeningNet) > 0.01m || Math.Abs(close - acc.ClosingNet) > 0.01m)
            {
                issues.Error("SA-TB-SUM",
                    $"Сметка {acc.Account}: сборът на подсметките (нач. {F(open)}, Дт {F(turnD)}, Кт {F(turnC)}, кр. {F(close)}) не съвпада с реда на сметката (нач. {F(acc.OpeningNet)}, Дт {F(acc.DebitTurnover)}, Кт {F(acc.CreditTurnover)}, кр. {F(acc.ClosingNet)}).",
                    $"Account {acc.Account}: the sub-accounts add up to (open. {F(open)}, Dt {F(turnD)}, Kt {F(turnC)}, clos. {F(close)}), not to the account row (open. {F(acc.OpeningNet)}, Dt {F(acc.DebitTurnover)}, Kt {F(acc.CreditTurnover)}, clos. {F(acc.ClosingNet)}).",
                    acc.SourceRef, null, acc.Account);
                continue;
            }
            // The account row shows the net balance; the sub-accounts keep debit and credit balances apart.
            if (Math.Abs(subs.Sum(s => s.OpeningDebit) - acc.OpeningDebit) > 0.01m || Math.Abs(subs.Sum(s => s.ClosingDebit) - acc.ClosingDebit) > 0.01m)
                netted.Add(acc.Account);
        }
        if (netted.Count > 0)
            issues.Info("SA-TB-NET",
                $"Сметки {string.Join(", ", netted)}: редът на сметката показва нетното салдо, а подсметките — отделно дебитните и кредитните салда. В SAF-T салдото на сметката е нетното, а салдата по контрагенти идват от подсметките.",
                $"Accounts {string.Join(", ", netted)}: the account row shows the net balance, while the sub-accounts keep debit and credit balances apart. In SAF-T the account balance is the net one; the balances per party come from the sub-accounts.",
                report.FileName);

        var sums = new decimal[6];
        foreach (var r in report.AccountRows)
        {
            sums[0] += r.OpeningDebit; sums[1] += r.OpeningCredit; sums[2] += r.DebitTurnover;
            sums[3] += r.CreditTurnover; sums[4] += r.ClosingDebit; sums[5] += r.ClosingCredit;
        }
        if (report.Totals is { } tot)
        {
            string[] names = { "нач. салдо Дт", "нач. салдо Кт", "оборот Дт", "оборот Кт", "кр. салдо Дт", "кр. салдо Кт" };
            string[] namesEn = { "opening Dt", "opening Kt", "turnover Dt", "turnover Kt", "closing Dt", "closing Kt" };
            for (var i = 0; i < 6; i++)
                if (Math.Abs(tot[i] - sums[i]) > 0.01m)
                    issues.Error("SA-TB-TOTAL", $"Ред „Общо“: {names[i]} {F(tot[i])} ≠ сбора на сметките {F(sums[i])}.",
                        $"Total row: {namesEn[i]} {F(tot[i])} ≠ the sum of the accounts {F(sums[i])}.", report.TotalsRef, null, F(tot[i]));
        }
        else
        {
            issues.Info("SA-TB-NOTOTAL", "Оборотната ведомост няма ред „Общо“ — общите суми не са сверени.", "The trial balance has no total row — the grand totals were not checked.", report.FileName);
        }
        if (Math.Abs(sums[0] - sums[1]) > 0.01m)
            issues.Error("SA-TB-BAL", $"Началните салда не са равни: Дт {F(sums[0])} ≠ Кт {F(sums[1])}.", $"The opening balances do not balance: Dt {F(sums[0])} ≠ Kt {F(sums[1])}.", report.FileName);
        if (Math.Abs(sums[2] - sums[3]) > 0.01m)
            issues.Error("SA-TB-BAL", $"Оборотите не са равни: Дт {F(sums[2])} ≠ Кт {F(sums[3])}.", $"The turnovers do not balance: Dt {F(sums[2])} ≠ Kt {F(sums[3])}.", report.FileName);
        if (Math.Abs(sums[4] - sums[5]) > 0.01m)
            issues.Error("SA-TB-BAL", $"Крайните салда не са равни: Дт {F(sums[4])} ≠ Кт {F(sums[5])}.", $"The closing balances do not balance: Dt {F(sums[4])} ≠ Kt {F(sums[5])}.", report.FileName);
    }

    private static string F(decimal v) => ReportReader.F(v);
}
