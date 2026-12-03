using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>The two chart-of-accounts exports. Layouts and quirks: docs/parsers/software-a.md, "Сметкоплан".</summary>
public static class ChartParser
{
    /// <summary>Sub-account names in the flat list are cut at this length by the program.</summary>
    public const int ListNameLength = 20;

    /// <summary>
    /// Variant 1 — flat list. Title "&lt;company&gt;. Сметкоплан", header "EIK | Сметка | Име на сметка | Код подсм. | Име на подсметка",
    /// one row per sub-account (or per account without sub-accounts). Lists the whole standard chart, used or not.
    /// </summary>
    public static ChartReport ParseList(SourceTable t, IssueList issues, string? path = null)
    {
        var report = new ChartReport { Kind = ReportKind.ChartList, FileName = t.FileName, FilePath = path };
        var header = -1;
        for (var r = 0; r < Math.Min(t.RowCount, 12) && header < 0; r++)
            if (ReportReader.RowKeys(t, r) is var k && k.Contains("сметка") && k.Contains("кодподсм")) header = r;
        if (header < 0)
        {
            issues.Error("SA-CH-HEAD", "Сметкоплан: не е намерен заглавният ред (EIK, Сметка, Име на сметка, Код подсм., Име на подсметка).",
                "Chart of accounts: the header row (EIK, Сметка, Име на сметка, Код подсм., Име на подсметка) was not found.", t.FileName);
            return report;
        }
        var title = t.Text(0, 0);
        if (title is not null && header > 0)
        {
            var i = title.LastIndexOf("Сметкоплан", StringComparison.OrdinalIgnoreCase);
            report.CompanyName = (i > 0 ? title[..i] : title).Trim().TrimEnd('.').Trim();
        }

        var cEik = ReportReader.FindColumn(t, header, 0, SourceText.Key("EIK"), SourceText.Key("ЕИК"), "булстат");
        var cAcc = ReportReader.FindColumn(t, header, 0, "сметка");
        var cAccName = ReportReader.FindColumn(t, header, 0, "именасметка", "наименование");
        var cSub = ReportReader.FindColumn(t, header, 0, "кодподсм", "подсметка");
        var cSubName = ReportReader.FindColumn(t, header, 0, "именаподсметка");

        var accounts = new Dictionary<string, ChartAccount>(StringComparer.Ordinal);
        var subs = new HashSet<string>(StringComparer.Ordinal);
        var eiks = new Dictionary<string, string>(StringComparer.Ordinal);
        var truncated = new List<string>();
        for (var r = header + 1; r < t.RowCount; r++)
        {
            if (t.IsBlankRow(r)) continue;
            var acc = ReportReader.Code(t, r, cAcc);
            if (acc is null)
            {
                issues.Warning("SA-CH-ROW", "Ред без номер на сметка — пропуска се.", "A row without an account number is skipped.", t.Ref(r), "Сметка", t.RowText(r));
                continue;
            }
            if (cEik >= 0 && t.Text(r, cEik) is { } eik) eiks.TryAdd(eik, t.Ref(r));
            var accName = cAccName >= 0 ? t.Text(r, cAccName) ?? "" : "";
            if (!accounts.TryGetValue(acc, out var a))
            {
                a = new ChartAccount { Account = acc, Name = accName, SourceRef = t.Ref(r) };
                accounts[acc] = a;
                report.Accounts.Add(a);
            }
            else if (!string.Equals(SourceText.NameKey(a.Name), SourceText.NameKey(accName), StringComparison.Ordinal) && accName.Length > 0)
            {
                issues.Warning("SA-CH-NAME", $"Сметка {acc} е с различни наименования: „{a.Name}“ и „{accName}“.",
                    $"Account {acc} has different names: '{a.Name}' and '{accName}'.", t.Ref(r), "Име на сметка", accName);
            }

            var sub = ReportReader.Code(t, r, cSub);
            if (sub is null) continue;
            a.Analytic = true;
            var subName = cSubName >= 0 ? t.Text(r, cSubName) ?? "" : "";
            if (!subs.Add($"{acc}/{sub}"))
            {
                issues.Warning("SA-CH-DUP", $"Подсметка {acc}/{sub} е посочена повече от веднъж.", $"Sub-account {acc}/{sub} is listed more than once.",
                    t.Ref(r), "Код подсм.", $"{acc}/{sub}", key: $"SA-CH-DUP|{acc}/{sub}");
                continue;
            }
            if (subName.Length == ListNameLength) truncated.Add($"{acc}/{sub} „{subName}“");
            report.SubAccounts.Add(new ChartSubAccount { Account = acc, Code = sub, Name = subName, SourceRef = t.Ref(r) });
        }

        if (eiks.Count > 1)
            issues.Warning("SA-CH-EIK", $"Сметкопланът съдържа няколко ЕИК: {string.Join(", ", eiks.Keys)}.", $"The chart of accounts contains several EIKs: {string.Join(", ", eiks.Keys)}.", t.FileName);
        if (eiks.Count > 0)
        {
            var (eik, at) = eiks.First();
            report.CompanyEik = eik;
            if (!Eik.IsValid(eik))
                issues.Warning("SA-CH-EIK", $"ЕИК „{eik}“ в сметкоплана е невалиден.", $"EIK '{eik}' in the chart of accounts is invalid.", at, "EIK", eik);
        }
        if (truncated.Count > 0)
            issues.Info("SA-CH-TRUNC",
                $"{truncated.Count} имена на подсметки са точно {ListNameLength} знака — програмата вероятно ги отрязва (пълните имена идват от хронологията и оборотната ведомост): {ReportReader.Examples(truncated)}",
                $"{truncated.Count} sub-account names are exactly {ListNameLength} characters long — the program probably cuts them (the full names come from the journal and the trial balance): {ReportReader.Examples(truncated)}",
                t.FileName);
        foreach (var dup in report.SubAccounts.GroupBy(s => (s.Account, Name: SourceText.NameKey(s.Name))).Where(g => g.Key.Name.Length > 0 && g.Count() > 1))
        {
            var codes = string.Join(", ", dup.Select(s => s.Code));
            issues.Info("SA-CH-SAMENAME",
                $"Сметка {dup.Key.Account}: подсметки {codes} са с едно и също име „{dup.First().Name}“ — може да е един и същ контрагент.",
                $"Account {dup.Key.Account}: sub-accounts {codes} have the same name '{dup.First().Name}' — possibly the same party.",
                dup.First().SourceRef, "Име на подсметка", dup.First().Name, key: $"SA-CH-SAMENAME|{dup.Key.Account}|{dup.Key.Name}");
        }
        return report;
    }

    /// <summary>
    /// Variant 2 — "ИНДИВИДУАЛЕН СМЕТКОПЛАН към dd.MM.yyyy". Two header rows (labels are split over them), then a row
    /// with the column numbers 1–8, then one row per used account: №, Сметка, Наименование, Деф. (А/П, A, П),
    /// Вид (Ст. / Кол.), Аналитичност (Крайна / Аналитична), Метод на изписване, Период на преоценка.
    /// </summary>
    public static ChartReport ParseIndividual(SourceTable t, IssueList issues, string? path = null)
    {
        var report = new ChartReport { Kind = ReportKind.ChartIndividual, FileName = t.FileName, FilePath = path };
        var header = -1;
        for (var r = 0; r < Math.Min(t.RowCount, 12); r++)
        {
            var text = t.RowText(r);
            if (text.Contains("ИНДИВИДУАЛЕН СМЕТКОПЛАН", StringComparison.OrdinalIgnoreCase) && r > 0) report.CompanyName ??= t.RowText(r - 1);
            if (text.Contains("към", StringComparison.OrdinalIgnoreCase) && SourceText.ToDate(text[(text.IndexOf("към", StringComparison.OrdinalIgnoreCase) + 3)..].Trim()) is { } asOf)
                report.AsOf = asOf;
            if (header < 0 && ReportReader.RowKeys(t, r) is var k && k.Contains("сметка") && k.Contains("наименование")) header = r;
        }
        if (header < 0)
        {
            issues.Error("SA-CH-HEAD", "Индивидуален сметкоплан: не е намерен заглавният ред (Сметка, Наименование, Деф., Вид …).",
                "Individual chart of accounts: the header row (Сметка, Наименование, Деф., Вид …) was not found.", t.FileName);
            return report;
        }
        var cAcc = ReportReader.FindColumn(t, header, 0, "сметка");
        var cName = ReportReader.FindColumn(t, header, 0, "наименование");
        var cDef = ReportReader.FindColumn(t, header, 0, "деф", "дефиниция");
        var cKind = ReportReader.FindColumn(t, header, 0, "вид");
        var cAnalytic = ReportReader.FindColumn(t, header, 0, "анали", "аналитичност");
        var cMethod = ReportReader.FindColumn(t, header, 0, "методна", "методнаизписване");
        var cReval = ReportReader.FindColumn(t, header, 0, "периодна", "периоднапреоценка");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var r = header + 1; r < t.RowCount; r++)
        {
            if (t.IsBlankRow(r)) continue;
            var acc = ReportReader.Code(t, r, cAcc);
            var name = cName >= 0 ? t.Text(r, cName) : null;
            // The second header row ("тичност", "изписване" …) and the column-number row (1 … 8) are not data.
            if (acc is null || name is null || (t.Number(r, cName) is not null && t.Number(r, cAcc) is not null && t.Text(r, cName) is { Length: <= 2 }))
            {
                if (acc is not null && name is null)
                    issues.Warning("SA-CH-ROW", $"Сметка {acc} без наименование.", $"Account {acc} has no name.", t.Ref(r), "Наименование", acc);
                continue;
            }
            if (!seen.Add(acc))
            {
                issues.Warning("SA-CH-DUP", $"Сметка {acc} е посочена повече от веднъж.", $"Account {acc} is listed more than once.", t.Ref(r), "Сметка", acc, key: $"SA-CH-DUP|{acc}");
                continue;
            }
            var a = new ChartAccount { Account = acc, Name = name, SourceRef = t.Ref(r) };
            if (cDef >= 0 && t.Text(r, cDef) is { } def)
            {
                a.Definition = Definition(def);
                if (a.Definition is null)
                    issues.Warning("SA-CH-DEF", $"Сметка {acc}: непознат вид „{def}“ (очаква се А/П, А или П).", $"Account {acc}: unknown type '{def}' (А/П, А or П expected).",
                        t.Ref(r), "Деф.", def);
            }
            if (cKind >= 0 && t.Text(r, cKind) is { } kind)
                a.ByQuantity = SourceText.Key(kind) switch { "кол" or "количествена" => true, "ст" or "стойностна" => false, _ => null };
            if (cAnalytic >= 0 && t.Text(r, cAnalytic) is { } an)
                a.Analytic = SourceText.Key(an) is var k2 && k2.StartsWith("анали", StringComparison.Ordinal) ? true : k2.StartsWith("крайн", StringComparison.Ordinal) ? false : null;
            if (cMethod >= 0) a.WriteOffMethod = t.Text(r, cMethod);
            if (cReval >= 0) a.RevaluationPeriod = t.Text(r, cReval);
            report.Accounts.Add(a);
        }
        if (report.Accounts.Count == 0)
            issues.Error("SA-CH-EMPTY", "Индивидуалният сметкоплан няма сметки.", "The individual chart of accounts has no accounts.", t.FileName);
        return report;
    }

    /// <summary>"А/П" (Cyrillic or Latin letters) → "AP", "А" → "A", "П" → "P".</summary>
    public static string? Definition(string? text)
    {
        var k = SourceText.Key(text).Replace("\\", "/");
        return k switch
        {
            "а/п" or "а/р" or "ап" or "ар" or "активнопасивна" => "AP",
            "а" or "активна" => "A",
            "п" or "р" or "пасивна" => "P",
            _ => null,
        };
    }
}
