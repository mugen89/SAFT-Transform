using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// Checks between the reports of one import: the same client everywhere, trial balance ↔ journal turnovers,
/// VAT ledgers ↔ journal documents and VAT accounts, chart ↔ accounts in use, and the party names on sub-accounts.
/// They need no client mapping, so they run right after the import. Codes start with SA-X-.
/// </summary>
public static class SourceChecks
{
    /// <summary>Accounts that close the VAT period: an article whose lines are all on 453x is the VAT settlement, not a document.</summary>
    public static bool IsVatClosing(JournalArticle a) =>
        a.Lines.All(l => l.Account.StartsWith("453", StringComparison.Ordinal)) &&
        (a.Comment?.Contains("Приключване на ДДС", StringComparison.OrdinalIgnoreCase) == true || a.DocCode == 800 || a.DocNumber is null);

    public static string DocNumberKey(string? number) => (number ?? "").Trim().TrimStart('0').ToUpperInvariant();

    public static void Run(SourceSet set)
    {
        Company(set);
        Charts(set);
        foreach (var tb in set.TrialBalances) TrialBalance(set, tb);
        foreach (var l in set.SalesLedgers.Concat(set.PurchaseLedgers)) Ledger(set, l);
        Parties(set);
        Ibans(set);
    }

    /// <summary>An IBAN in a bank account's name that fails the check (a typing error): it is not taken as the company's.</summary>
    private static void Ibans(SourceSet set)
    {
        foreach (var g in MappingSuggester.IbansInNames(set).Where(x => !x.Iban.IsValid).GroupBy(x => x.Iban.Value, StringComparer.Ordinal))
        {
            var x = g.First();
            set.Issues.Warning("SA-X-IBAN",
                $"Сметка {x.Account} „{x.Name}“: IBAN {x.Iban.Value} не минава проверката (контролните цифри) и не се взема. Поправете името в счетоводната програма или въведете верния IBAN в „Клиенти“ › „Банкови сметки“.",
                $"Account {x.Account} '{x.Name}': IBAN {x.Iban.Value} fails the check (check digits) and is not taken. Correct the name in the accounting program or enter the right IBAN under 'Clients' › 'Bank accounts'.",
                x.SourceRef, null, x.Iban.Value, key: $"SA-X-IBAN|{x.Iban.Value}");
        }
    }

    private static string F(decimal v) => ReportReader.F(v);

    private static void Company(SourceSet set)
    {
        var names = set.Files.Where(f => f.Report?.CompanyName is { Length: > 0 })
            .GroupBy(f => SourceText.NameKey(f.Report!.CompanyName)).ToList();
        if (names.Count > 1)
            set.Issues.Error("SA-X-COMPANY",
                $"Отчетите са за различни фирми: {string.Join("; ", names.Select(g => $"„{g.First().Report!.CompanyName}“ ({string.Join(", ", g.Select(f => f.FileName))})"))}. Импортирайте отчетите на един клиент заедно.",
                $"The reports belong to different companies: {string.Join("; ", names.Select(g => $"'{g.First().Report!.CompanyName}' ({string.Join(", ", g.Select(f => f.FileName))})"))}. Import one client's reports together.");
    }

    private static void Charts(SourceSet set)
    {
        var list = set.ChartList;
        var individual = set.ChartIndividual;
        if (list is null && individual is null)
        {
            if (set.Articles.Count > 0 || set.TrialBalances.Count > 0)
                set.Issues.Info("SA-X-NOCHART", "Няма сметкоплан — имената на сметките се вземат от оборотната ведомост и хронологията.",
                    "No chart of accounts — the account names come from the trial balance and the journal.");
            return;
        }
        var used = new Dictionary<string, string>(StringComparer.Ordinal);
        var usedSubs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var l in set.JournalLines)
        {
            used.TryAdd(l.Account, l.SourceRef);
            if (l.SubCode is not null) usedSubs.TryAdd($"{l.Account}/{l.SubCode}", l.SourceRef);
        }
        foreach (var r in set.TrialBalances.SelectMany(t => t.Rows))
        {
            used.TryAdd(r.Account, r.SourceRef);
            if (r.SubCode is not null && !r.SubCode.Contains('/')) usedSubs.TryAdd($"{r.Account}/{r.SubCode}", r.SourceRef);
        }
        if (list is not null)
        {
            var accounts = list.Accounts.Select(a => a.Account).ToHashSet(StringComparer.Ordinal);
            var subs = list.SubAccounts.Select(s => $"{s.Account}/{s.Code}").ToHashSet(StringComparer.Ordinal);
            var missing = used.Where(u => !accounts.Contains(u.Key)).ToList();
            foreach (var (acc, at) in missing.Take(50))
                set.Issues.Warning("SA-X-CHART", $"Сметка {acc} се използва, но липсва в сметкоплана „{list.FileName}“.", $"Account {acc} is used but missing from the chart '{list.FileName}'.", at, null, acc,
                    key: $"SA-X-CHART|{acc}");
            var missingSubs = usedSubs.Where(u => accounts.Contains(u.Key.Split('/')[0]) && !subs.Contains(u.Key)).ToList();
            if (missingSubs.Count > 0)
                set.Issues.Warning("SA-X-CHSUB",
                    $"{missingSubs.Count} подсметки се използват, но липсват в сметкоплана: {ReportReader.Examples(missingSubs.Select(m => m.Key), 10)}. Вероятно сметкопланът е по-стар от данните.",
                    $"{missingSubs.Count} sub-accounts are used but missing from the chart of accounts: {ReportReader.Examples(missingSubs.Select(m => m.Key), 10)}. The chart is probably older than the data.",
                    missingSubs[0].Value);
        }
        if (individual is not null)
        {
            var defined = individual.Accounts.Select(a => a.Account).ToHashSet(StringComparer.Ordinal);
            var notInIndividual = used.Keys.Where(a => !defined.Contains(a)).OrderBy(a => a, StringComparer.Ordinal).ToList();
            if (notInIndividual.Count > 0)
                set.Issues.Info("SA-X-CHIND",
                    $"{notInIndividual.Count} сметки с данни липсват в индивидуалния сметкоплан (вид А/П, аналитичност): {ReportReader.Examples(notInIndividual, 15)}. За тях видът се определя по сметкоплана на НАП.",
                    $"{notInIndividual.Count} accounts with data are missing from the individual chart (type, analytics): {ReportReader.Examples(notInIndividual, 15)}. Their type is taken from the NRA chart.",
                    individual.FileName);
        }
    }

    private static void TrialBalance(SourceSet set, TrialBalanceReport tb)
    {
        if (tb.From is not { } from || tb.To is not { } to || set.Articles.Count == 0) return;
        var inPeriod = set.Articles.Where(a => a.Posted is { } p && DateOnly.FromDateTime(p) >= from && DateOnly.FromDateTime(p) <= to).ToList();
        if (inPeriod.Count == 0)
        {
            set.Issues.Info("SA-X-TBNOJ", $"Хронологията няма записвания за периода на оборотната ведомост ({from:dd.MM.yyyy} – {to:dd.MM.yyyy}) — оборотите не са сверени.",
                $"The journal has no postings in the trial balance period ({from:dd.MM.yyyy} – {to:dd.MM.yyyy}) — the turnovers were not compared.", tb.FileName);
            return;
        }
        var first = set.Articles.Where(a => a.Posted is not null).Min(a => DateOnly.FromDateTime(a.Posted!.Value));

        var byAccount = new Dictionary<string, (decimal D, decimal C)>(StringComparer.Ordinal);
        var bySub = new Dictionary<string, (decimal D, decimal C)>(StringComparer.Ordinal);
        foreach (var l in inPeriod.SelectMany(a => a.Lines))
        {
            var v = byAccount.GetValueOrDefault(l.Account);
            byAccount[l.Account] = l.IsDebit ? (v.D + l.Amount, v.C) : (v.D, v.C + l.Amount);
            if (l.SubCode is null) continue;
            var key = $"{l.Account}/{l.SubCode}";
            var s = bySub.GetValueOrDefault(key);
            bySub[key] = l.IsDebit ? (s.D + l.Amount, s.C) : (s.D, s.C + l.Amount);
        }
        var errors = 0;
        var tbAccounts = tb.AccountRows.GroupBy(r => r.Account).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var acc in tbAccounts.Keys.Union(byAccount.Keys).OrderBy(a => a, StringComparer.Ordinal))
        {
            var j = byAccount.GetValueOrDefault(acc);
            tbAccounts.TryGetValue(acc, out var row);
            var td = row?.DebitTurnover ?? 0;
            var tc = row?.CreditTurnover ?? 0;
            if (Math.Abs(td - j.D) <= 0.01m && Math.Abs(tc - j.C) <= 0.01m) continue;
            if (errors++ >= 100) continue;
            set.Issues.Error("SA-X-TBJ",
                $"Сметка {acc}: оборотите в оборотната ведомост (Дт {F(td)}, Кт {F(tc)}) не съвпадат с хронологията за {from:dd.MM.yyyy} – {to:dd.MM.yyyy} (Дт {F(j.D)}, Кт {F(j.C)}).",
                $"Account {acc}: the trial balance turnover (Dt {F(td)}, Kt {F(tc)}) does not match the journal for {from:dd.MM.yyyy} – {to:dd.MM.yyyy} (Dt {F(j.D)}, Kt {F(j.C)}).",
                row?.SourceRef ?? tb.FileName, null, acc, key: $"SA-X-TBJ|{from:yyyyMM}|{acc}");
        }
        var tbSubs = tb.SubAccountRows.Where(r => !r.SubCode!.Contains('/')).GroupBy(r => $"{r.Account}/{r.SubCode}").ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var key in tbSubs.Keys.Union(bySub.Keys.Where(k => tbSubs.Keys.Any(t => t.StartsWith(k.Split('/')[0] + "/", StringComparison.Ordinal)))).OrderBy(k => k, StringComparer.Ordinal))
        {
            var j = bySub.GetValueOrDefault(key);
            tbSubs.TryGetValue(key, out var row);
            var td = row?.DebitTurnover ?? 0;
            var tc = row?.CreditTurnover ?? 0;
            if (Math.Abs(td - j.D) <= 0.01m && Math.Abs(tc - j.C) <= 0.01m) continue;
            if (errors++ >= 100) continue;
            set.Issues.Error("SA-X-TBJ",
                $"Подсметка {key}: оборотите в оборотната ведомост (Дт {F(td)}, Кт {F(tc)}) не съвпадат с хронологията (Дт {F(j.D)}, Кт {F(j.C)}).",
                $"Sub-account {key}: the trial balance turnover (Dt {F(td)}, Kt {F(tc)}) does not match the journal (Dt {F(j.D)}, Kt {F(j.C)}).",
                row?.SourceRef ?? tb.FileName, null, key, key: $"SA-X-TBJ|{from:yyyyMM}|{key}");
        }
        // A journal that starts after the trial balance explains differences; when everything matches it does not matter.
        if (errors > 0 && first > from)
            set.Issues.Warning("SA-X-TBPART",
                $"Хронологията започва на {first:dd.MM.yyyy}, след началото на оборотната ведомост ({from:dd.MM.yyyy}) — ако експортът на хронологията не обхваща целия период, това обяснява разликите в оборотите.",
                $"The journal starts on {first:dd.MM.yyyy}, after the start of the trial balance ({from:dd.MM.yyyy}) — if the journal export does not cover the whole period, that explains the turnover differences.",
                tb.FileName);
        if (errors > 100)
            set.Issues.Error("SA-X-TBJ", $"Още {errors - 100} разлики между оборотната ведомост и хронологията.", $"{errors - 100} more differences between the trial balance and the journal.", tb.FileName);
        else if (errors == 0)
            set.Issues.Info("SA-X-TBJ-OK", $"Оборотите на всички {tbAccounts.Count} сметки и {tbSubs.Count} подсметки съвпадат с хронологията за {from:dd.MM.yyyy} – {to:dd.MM.yyyy}.",
                $"The turnover of all {tbAccounts.Count} accounts and {tbSubs.Count} sub-accounts matches the journal for {from:dd.MM.yyyy} – {to:dd.MM.yyyy}.", tb.FileName);
    }

    private static void Ledger(SourceSet set, VatLedgerReport ledger)
    {
        if (set.Articles.Count == 0) return;
        var sales = ledger.IsSales;
        var title = sales ? "Дневник продажби" : "Дневник покупки";
        var titleEn = sales ? "Sales ledger" : "Purchase ledger";
        var index = set.Articles.Where(a => a.DocNumber is not null)
            .ToLookup(a => (DocNumberKey(a.DocNumber), a.DocDate));
        var found = 0;
        var missing = new List<VatLedgerRow>();
        foreach (var row in ledger.Rows)
        {
            var hits = index[(DocNumberKey(row.DocNumber), row.DocDate)].ToList();
            if (hits.Count == 0) missing.Add(row);
            else found++;
        }
        foreach (var row in missing.Take(50))
            set.Issues.Warning("SA-X-LJ", $"{title}: {row.DocTypeName} № {row.DocNumber} от {row.DocDate:dd.MM.yyyy} ({row.PartyName}) не е намерен в хронологията — няма да има статия в главната книга.",
                $"{titleEn}: {row.DocTypeName} no. {row.DocNumber} of {row.DocDate:dd.MM.yyyy} ({row.PartyName}) is not in the journal — it will have no general ledger entry.",
                row.SourceRef, "4", row.DocNumber, key: $"SA-X-LJ|{ledger.Kind}|{row.DocNumber}|{row.DocDate:yyyyMMdd}");
        if (ledger.Rows.Count > 0 && missing.Count == 0)
            set.Issues.Info("SA-X-LJ-OK", $"{title}: всички {found} документа са намерени в хронологията.", $"{titleEn}: all {found} documents were found in the journal.", ledger.FileName);

        if (ledger.Month is not { } month || ledger.Year is not { } year) return;
        var monthArticles = set.Articles.Where(a => a.Posted is { } p && p.Year == year && p.Month == month).ToList();
        if (monthArticles.Count == 0) return;

        // Journal documents of the month that a VAT ledger should contain.
        var inLedger = ledger.Rows.Select(r => (DocNumberKey(r.DocNumber), r.DocDate)).ToHashSet();
        var expected = monthArticles.Where(a => a.DocCode is 1 or 2 or 3 or 9 && a.DocNumber is not null && !IsVatClosing(a))
            .Where(a => sales
                ? a.Lines.Any(l => l.Account.StartsWith("4532", StringComparison.Ordinal)) || (a.DocCode is 1 or 2 or 3 && a.Lines.Any(l => l.IsDebit && l.Account.StartsWith("411", StringComparison.Ordinal)))
                : a.Lines.Any(l => l.IsDebit && l.Account.StartsWith("4531", StringComparison.Ordinal)))
            .GroupBy(a => (DocNumberKey(a.DocNumber), a.DocDate)).Select(g => g.First())
            .Where(a => !inLedger.Contains((DocNumberKey(a.DocNumber), a.DocDate))).ToList();
        foreach (var a in expected.Take(50))
            set.Issues.Warning("SA-X-JL", $"{a.DocName} № {a.DocNumber} от {a.DocDate:dd.MM.yyyy} ({a.PartyName}) е осчетоводен през {month:00}.{year}, но не е в {title.ToLowerInvariant()} за периода.",
                $"{a.DocName} no. {a.DocNumber} of {a.DocDate:dd.MM.yyyy} ({a.PartyName}) was posted in {month:00}.{year} but is not in the {titleEn.ToLowerInvariant()} for the period.",
                a.SourceRef, "Номер", a.DocNumber, key: $"SA-X-JL|{ledger.Kind}|{a.Key}");
        if (!sales)
        {
            var deferred = monthArticles.Where(a => a.DocCode is 1 or 2 or 3 && a.Lines.Any(l => l.IsDebit && l.Account.StartsWith("4536", StringComparison.Ordinal))).ToList();
            if (deferred.Count > 0)
                set.Issues.Info("SA-X-4536",
                    $"{deferred.Count} документа през {month:00}.{year} са с ДДС по сметка 4536 (отложен данъчен кредит) и не са в дневника за покупки за периода: {ReportReader.Examples(deferred.Select(a => $"{a.DocNumber} ({a.PartyName})"))}",
                    $"{deferred.Count} documents in {month:00}.{year} carry VAT on account 4536 (deferred tax credit) and are not in the purchase ledger for the period: {ReportReader.Examples(deferred.Select(a => $"{a.DocNumber} ({a.PartyName})"))}",
                    deferred[0].SourceRef);
        }

        // Ledger VAT against the VAT accounts (closing entries left out).
        var vatAccount = sales ? "4532" : "4531";
        var lines = monthArticles.Where(a => !IsVatClosing(a)).SelectMany(a => a.Lines).Where(l => l.Account.StartsWith(vatAccount, StringComparison.Ordinal)).ToList();
        var journalVat = sales ? lines.Where(l => !l.IsDebit).Sum(l => l.Amount) - lines.Where(l => l.IsDebit).Sum(l => l.Amount)
            : lines.Where(l => l.IsDebit).Sum(l => l.Amount) - lines.Where(l => !l.IsDebit).Sum(l => l.Amount);
        var vatColumns = sales ? new[] { "12", "15", "16", "18" } : new[] { "11", "13", "14" };
        var ledgerVat = ledger.Rows.Sum(r => vatColumns.Sum(r.Amount));
        if (Math.Abs(journalVat - ledgerVat) > 0.01m)
            set.Issues.Warning("SA-X-VAT",
                $"{title} {month:00}.{year}: ДДС по дневника {F(ledgerVat)} (колони {string.Join(", ", vatColumns)}) ≠ оборот по сметка {vatAccount} в хронологията {F(journalVat)} (без приключването на ДДС).",
                $"{titleEn} {month:00}.{year}: VAT in the ledger {F(ledgerVat)} (columns {string.Join(", ", vatColumns)}) ≠ the turnover of account {vatAccount} in the journal {F(journalVat)} (VAT closing left out).",
                ledger.FileName, null, F(ledgerVat), key: $"SA-X-VAT|{ledger.Kind}|{year}{month:00}");
        else
            set.Issues.Info("SA-X-VAT-OK", $"{title} {month:00}.{year}: ДДС по дневника ({F(ledgerVat)}) съвпада с оборота по сметка {vatAccount}.",
                $"{titleEn} {month:00}.{year}: the ledger VAT ({F(ledgerVat)}) matches the turnover of account {vatAccount}.", ledger.FileName);
    }

    private static void Parties(SourceSet set)
    {
        // One sub-account, several party names in the journal.
        foreach (var g in set.JournalLines.Where(l => l.SubCode is not null && l.SubName is not null).GroupBy(l => $"{l.Account}/{l.SubCode}"))
        {
            var names = g.GroupBy(l => SourceText.NameKey(l.SubName)).Select(n => n.First().SubName!).ToList();
            if (names.Count > 1)
                set.Issues.Warning("SA-X-SUBNAME", $"Подсметка {g.Key} е с различни имена: {string.Join(" / ", names.Select(n => $"„{n}“"))}.",
                    $"Sub-account {g.Key} has different names: {string.Join(" / ", names.Select(n => $"'{n}'"))}.", g.First().SourceRef, null, g.Key, key: $"SA-X-SUBNAME|{g.Key}");
        }
        // One party name on several sub-accounts of the same account: probably the same party twice.
        foreach (var g in set.JournalLines.Where(l => l.SubCode is not null && l.SubName is not null)
                     .GroupBy(l => (l.Account, Name: SourceText.NameKey(l.SubName)))
                     .Where(g => g.Select(l => l.SubCode).Distinct().Count() > 1))
        {
            var codes = g.Select(l => l.SubCode!).Distinct().OrderBy(c => c.Length).ThenBy(c => c, StringComparer.Ordinal).ToList();
            set.Issues.Info("SA-X-SAMENAME",
                $"„{g.First().SubName}“ е на няколко подсметки на сметка {g.Key.Account}: {string.Join(", ", codes)}. В SAF-T те се обединяват в един контрагент, ако бъдат обединени в „Съпоставяне“ › „Контрагенти“.",
                $"'{g.First().SubName}' is on several sub-accounts of account {g.Key.Account}: {string.Join(", ", codes)}. In SAF-T they become one party when they are merged under 'Mapping' › 'Parties'.",
                g.First().SourceRef, null, g.First().SubName, key: $"SA-X-SAMENAME|{g.Key.Account}|{g.Key.Name}");
        }
    }
}
