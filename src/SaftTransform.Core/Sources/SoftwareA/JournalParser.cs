using System.Text.RegularExpressions;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// "Хронология" — the journal. One header row (ID, СС, Папка, Код.док., Документ, Номер, Дата, ИН ЗДДС, Контрагент,
/// Сч.Дата, Операция, then a debit block and a credit block, then Коментар). Each row prints a debit and a credit
/// side next to each other; the two sides are independent lines (amounts differ, one side may be empty), so every
/// side becomes its own <see cref="JournalLine"/>. Lines are grouped into articles by (ID, СС); every article balances.
/// Layout, quirks and checks: docs/parsers/software-a.md, "Хронология".
/// </summary>
public static class JournalParser
{
    private sealed record Side(char Code, int Account, int AccountName, int Sub, int SubName, int Lot, int Quantity, int Unit, int Amount);

    private static readonly string[] Known =
    {
        "id", "сс", "папка", "коддок", "документ", "номер", "дата", SourceText.Key("ИН ЗДДС"), "контрагент", "счдата", "операция",
        "дтсметка", "ктсметка", "именасметка", SourceText.Key("Дт Подсм. ниво 1"), SourceText.Key("Кт Подсм. ниво 1"), SourceText.Key("Име подсметка ниво 1"),
        "дтпартида", "ктпартида", "дтколич", "ктколич", "мярка", "дебит", "кредит", "коментар",
    };

    public static JournalReport Parse(SourceTable t, IssueList issues, string? path = null)
    {
        var report = new JournalReport { Kind = ReportKind.Journal, FileName = t.FileName, FilePath = path };
        var header = -1;
        for (var r = 0; r < Math.Min(t.RowCount, 10) && header < 0; r++)
            if (ReportReader.RowKeys(t, r) is var k && k.Contains("id") && k.Contains("сс") && k.Contains("папка")) header = r;
        if (header < 0)
        {
            issues.Error("SA-J-HEAD", "Хронология: не е намерен заглавният ред (ID, СС, Папка …).", "Journal: the header row (ID, СС, Папка …) was not found.", t.FileName);
            return report;
        }
        if (header > 0) report.CompanyName = t.RowText(0);

        int Col(string key, int from = 0, int to = int.MaxValue)
        {
            var cells = t.Rows[header];
            for (var c = Math.Max(0, from); c < Math.Min(cells.Length, to); c++)
                if (cells[c] is string s && SourceText.Key(s) == key) return c;
            return -1;
        }

        var cId = Col("id");
        var cArt = Col("сс");
        var cFolder = Col("папка");
        var cDocCode = Col("коддок");
        var cDocName = Col("документ");
        var cNumber = Col("номер");
        var cDate = Col("дата");
        var cPartyId = Col(SourceText.Key("ИН ЗДДС"));
        if (cPartyId < 0) cPartyId = Col(SourceText.Key("ИН"));
        var cParty = Col("контрагент");
        var cPosted = Col("счдата");
        var cOperation = Col("операция");
        var cComment = Col("коментар");
        var dStart = Col("дтсметка");
        var kStart = Col("ктсметка");
        var debit = new Side('D', dStart, Col("именасметка", dStart, kStart), Col(SourceText.Key("Дт Подсм. ниво 1"), dStart, kStart),
            Col(SourceText.Key("Име подсметка ниво 1"), dStart, kStart), Col("дтпартида", dStart, kStart), Col("дтколич", dStart, kStart),
            Col("мярка", dStart, kStart), Col("дебит", dStart, kStart));
        var credit = new Side('C', kStart, Col("именасметка", kStart), Col(SourceText.Key("Кт Подсм. ниво 1"), kStart),
            Col(SourceText.Key("Име подсметка ниво 1"), kStart), Col("ктпартида", kStart), Col("ктколич", kStart),
            Col("мярка", kStart), Col("кредит", kStart));

        var missing = new List<string>();
        if (cArt < 0) missing.Add("СС");
        if (cPosted < 0) missing.Add("Сч.Дата");
        if (dStart < 0) missing.Add("Дт Сметка");
        if (debit.Amount < 0) missing.Add("Дебит");
        if (kStart < 0) missing.Add("Кт Сметка");
        if (credit.Amount < 0) missing.Add("Кредит");
        if (missing.Count > 0)
        {
            issues.Error("SA-J-HEAD", $"Хронология: липсват колони {string.Join(", ", missing)}.", $"Journal: columns {string.Join(", ", missing)} are missing.", t.Ref(header));
            return report;
        }
        foreach (var cell in t.Rows[header])
        {
            if (cell is not string label) continue;
            var key = SourceText.Key(label);
            if (key.Length > 0 && !Known.Contains(key)) report.ExtraColumns.Add(label.Trim());
        }
        if (report.ExtraColumns.Count > 0)
        {
            var level2 = report.ExtraColumns.Any(c => SourceText.Key(c).Contains("ниво2", StringComparison.Ordinal));
            issues.Add(level2 ? Severity.Warning : Severity.Info, "SA-J-EXTRA",
                $"Хронология: непознати колони, които не се използват: {string.Join(", ", report.ExtraColumns)}.{(level2 ? " Подсметки от второ ниво не се поддържат — използва се само първото ниво." : "")}",
                $"Journal: unknown columns that are not used: {string.Join(", ", report.ExtraColumns)}.{(level2 ? " Second-level sub-accounts are not supported — only the first level is used." : "")}",
                t.Ref(header));
        }

        var badDates = 0;
        for (var r = header + 1; r < t.RowCount; r++)
        {
            if (t.IsBlankRow(r)) continue;
            var idValue = t.Number(r, cId);
            var artValue = t.Number(r, cArt);
            if (idValue is null || artValue is null)
            {
                issues.Warning("SA-J-ROW", "Ред без ID или СС — пропуска се.", "A row without ID or СС is skipped.", t.Ref(r), "ID", t.RowText(r));
                continue;
            }
            var docId = (long)idValue.Value;
            var article = (int)artValue.Value;
            var posted = SourceText.ToDateTime(t[r, cPosted]);
            if (posted is null && badDates++ < 50)
                issues.Error("SA-J-DATE", $"Документ {docId}: счетоводната дата „{t.Text(r, cPosted)}“ не може да бъде прочетена.",
                    $"Document {docId}: the posting date '{t.Text(r, cPosted)}' cannot be read.", t.Ref(r), "Сч.Дата", t.Text(r, cPosted), key: $"SA-J-DATE|{docId}-{article}");
            DateOnly? docDate = null;
            if (cDate >= 0 && !t.IsBlank(r, cDate))
            {
                docDate = SourceText.ToDate(t[r, cDate]);
                if (docDate is null)
                    issues.Warning("SA-J-DOCDATE", $"Документ {docId}: датата на документа „{t.Text(r, cDate)}“ не може да бъде прочетена.",
                        $"Document {docId}: the document date '{t.Text(r, cDate)}' cannot be read.", t.Ref(r), "Дата", t.Text(r, cDate), key: $"SA-J-DOCDATE|{docId}");
            }
            var (partyId, form) = PartyIdOf(cPartyId >= 0 ? t[r, cPartyId] : null);
            var docCode = cDocCode >= 0 ? t.Number(r, cDocCode) : null;

            foreach (var side in new[] { debit, credit })
            {
                var account = ReportReader.Code(t, r, side.Account);
                var amount = t.Number(r, side.Amount);
                if (account is null && amount is null) continue;
                if (account is null)
                {
                    if (amount != 0)
                        issues.Error("SA-J-ACC", $"Документ {docId}: сума {ReportReader.F(SourceText.Money(amount!.Value))} по {(side.Code == 'D' ? "дебит" : "кредит")} без сметка.",
                            $"Document {docId}: a {(side.Code == 'D' ? "debit" : "credit")} amount of {ReportReader.F(SourceText.Money(amount!.Value))} without an account.", t.Ref(r),
                            side.Code == 'D' ? "Дебит" : "Кредит", null, key: $"SA-J-ACC|{docId}-{article}");
                    continue;
                }
                if (amount is null)
                    issues.Warning("SA-J-NOAMOUNT", $"Документ {docId}: сметка {account} без сума — приема се 0.", $"Document {docId}: account {account} without an amount — 0 is used.",
                        t.Ref(r), side.Code == 'D' ? "Дебит" : "Кредит", account);
                var quantity = side.Quantity >= 0 ? t.Number(r, side.Quantity) : null;
                report.Lines.Add(new JournalLine
                {
                    DocId = docId,
                    Article = article,
                    Folder = cFolder >= 0 ? t.Text(r, cFolder) ?? "" : "",
                    DocCode = docCode is null ? null : (int)docCode.Value,
                    DocName = cDocName >= 0 ? t.Text(r, cDocName) : null,
                    DocNumber = cNumber >= 0 ? t.Text(r, cNumber) : null,
                    DocDate = docDate,
                    PartyId = partyId,
                    PartyIdForm = form,
                    PartyName = cParty >= 0 ? t.Text(r, cParty) : null,
                    Posted = posted,
                    Operation = cOperation >= 0 ? t.Text(r, cOperation) : null,
                    Side = side.Code,
                    Account = account,
                    AccountName = side.AccountName >= 0 ? t.Text(r, side.AccountName) : null,
                    SubCode = side.Sub >= 0 ? t.Text(r, side.Sub) : null,
                    SubName = side.SubName >= 0 ? t.Text(r, side.SubName) : null,
                    Lot = side.Lot >= 0 ? t.Text(r, side.Lot) : null,
                    Quantity = quantity is null ? null : SourceText.Quantity(quantity.Value),
                    Unit = side.Unit >= 0 ? t.Text(r, side.Unit) : null,
                    Amount = SourceText.Money(amount ?? 0),
                    Comment = cComment >= 0 ? t.Text(r, cComment)?.Replace("\r\n", " ").Replace('\n', ' ') : null,
                    Row = r,
                    SourceRef = t.Ref(r),
                });
            }
        }
        if (badDates > 50)
            issues.Error("SA-J-DATE", $"Още {badDates - 50} реда с непрочетена счетоводна дата.", $"{badDates - 50} more rows with an unreadable posting date.", t.FileName);
        if (report.Lines.Count == 0)
        {
            issues.Error("SA-J-EMPTY", "Хронологията няма редове.", "The journal has no rows.", t.FileName);
            return report;
        }
        BuildArticles(report, issues);
        Check(report, issues);
        return report;
    }

    /// <summary>
    /// The "ИН ЗДДС" cell: a text ID ("RO12345678"), a long number stored as a double (the program's 20-digit
    /// placeholder "999…900013" — its last digits are lost) or a short number (often a typed placeholder).
    /// </summary>
    public static (string? Id, PartyIdForm Form) PartyIdOf(object? cell)
    {
        switch (cell)
        {
            case string s when !string.IsNullOrWhiteSpace(s):
                return (s.Trim().ToUpperInvariant().Replace(" ", ""), PartyIdForm.Text);
            case double d when Math.Abs(d) >= 1e15:
                return (d.ToString("0.##############E+0", System.Globalization.CultureInfo.InvariantCulture), PartyIdForm.Mangled);
            case double d:
                return (SourceText.ToText(d), PartyIdForm.Number);
            default:
                return (null, PartyIdForm.None);
        }
    }

    private static void BuildArticles(JournalReport report, IssueList issues)
    {
        var byKey = new Dictionary<(long, int), JournalArticle>();
        JournalArticle? current = null;
        foreach (var line in report.Lines)
        {
            if (current is not null && current.DocId == line.DocId && current.Article == line.Article)
            {
                current.Lines.Add(line);
                continue;
            }
            if (byKey.TryGetValue((line.DocId, line.Article), out var earlier))
            {
                // The export keeps the rows of an article together; a split article is suspicious but still one article.
                issues.Warning("SA-J-SPLIT", $"Статия {line.DocId}-{line.Article}: редовете ѝ не са един след друг в хронологията.",
                    $"Article {line.DocId}-{line.Article}: its rows are not next to each other in the journal.", line.SourceRef, "СС", null, key: $"SA-J-SPLIT|{line.DocId}-{line.Article}");
                earlier.Lines.Add(line);
                current = earlier;
                continue;
            }
            current = new JournalArticle { DocId = line.DocId, Article = line.Article };
            current.Lines.Add(line);
            byKey[(line.DocId, line.Article)] = current;
            report.Articles.Add(current);
        }
    }

    /// <summary>"MM/YYYY …" numbers (bank statements, memorial orders): month 01–12, then the year.</summary>
    private static readonly Regex NumberYear = new(@"^\s*(0?[1-9]|1[0-2])\s*/\s*(?<y>\d{2,4})\b", RegexOptions.CultureInvariant);

    private static void Check(JournalReport report, IssueList issues)
    {
        var unbalanced = 0;
        foreach (var a in report.Articles)
        {
            var diff = a.Debit - a.Credit;
            if (Math.Abs(diff) > 0.005m && unbalanced++ < 100)
                issues.Error("SA-J-BAL", $"Статия {a.Key} ({a.DocName} {a.DocNumber}) не е балансирана: Дт {ReportReader.F(a.Debit)} ≠ Кт {ReportReader.F(a.Credit)}.",
                    $"Article {a.Key} ({a.DocName} {a.DocNumber}) does not balance: Dt {ReportReader.F(a.Debit)} ≠ Kt {ReportReader.F(a.Credit)}.", a.SourceRef, null, ReportReader.F(diff), key: $"SA-J-BAL|{a.Key}");
        }

        // Party IDs that are not usable.
        var mangled = report.Lines.Where(l => l.PartyIdForm == PartyIdForm.Mangled).ToList();
        if (mangled.Count > 0)
            issues.Info("SA-J-MANGLED",
                $"{mangled.Count} реда: идентификаторът на контрагента е записан като число и е загубил последните си цифри (напр. {mangled[0].PartyId}). Това е служебният номер на програмата за лица без ЕИК/ДДС номер; контрагентът се разпознава по подсметката. Засегнати: {ReportReader.Examples(mangled.Select(l => l.PartyName ?? "?"))}",
                $"{mangled.Count} rows: the party ID was saved as a number and lost its last digits (e.g. {mangled[0].PartyId}). It is the program's placeholder for parties without an EIK/VAT number; the party is recognised by its sub-account instead. Affected: {ReportReader.Examples(mangled.Select(l => l.PartyName ?? "?"))}",
                report.FileName);
        foreach (var g in report.Lines.Where(l => l.PartyIdForm == PartyIdForm.Number).GroupBy(l => l.PartyId!))
        {
            var names = g.Select(l => l.PartyName ?? "?").Distinct().ToList();
            var placeholder = g.Key.Distinct().Count() == 1 || names.Count > 1;
            issues.Add(placeholder ? Severity.Warning : Severity.Info, "SA-J-NUMID",
                $"Идентификатор „{g.Key}“ ({g.Count()} реда{(placeholder ? ", изглежда като попълнен на ръка заместител" : "")}): {ReportReader.Examples(names)}. Проверете ЕИК/ЕГН на контрагента.",
                $"ID '{g.Key}' ({g.Count()} rows{(placeholder ? ", looks like a placeholder typed by hand" : "")}): {ReportReader.Examples(names)}. Check the party's EIK/EGN.",
                g.First().SourceRef, "ИН ЗДДС", g.Key, key: $"SA-J-NUMID|{g.Key}");
        }

        var zero = report.Lines.Where(l => l.Amount == 0).ToList();
        if (zero.Count > 0)
            issues.Info("SA-J-ZERO", $"{zero.Count} реда със сума 0 (не се включват в главната книга): {ReportReader.Examples(zero.Select(l => $"{l.DocId}-{l.Article} {l.Account}"))}",
                $"{zero.Count} lines with a zero amount (left out of the general ledger): {ReportReader.Examples(zero.Select(l => $"{l.DocId}-{l.Article} {l.Account}"))}", zero[0].SourceRef);
        var negative = report.Lines.Where(l => l.Amount < 0).ToList();
        if (negative.Count > 0)
            issues.Info("SA-J-NEG",
                $"{negative.Count} реда с отрицателна сума (червено сторно, кредитни известия, прихващания) — запазват знака си: {ReportReader.Examples(negative.Select(l => $"{l.DocId}-{l.Article} {l.DocName}"))}",
                $"{negative.Count} lines with a negative amount (red reversals, credit notes, offsets) — they keep their sign: {ReportReader.Examples(negative.Select(l => $"{l.DocId}-{l.Article} {l.DocName}"))}",
                negative[0].SourceRef);

        // Document numbers with an impossible year (e.g. "05/207" — a three-digit year).
        foreach (var a in report.Articles.GroupBy(a => a.DocId).Select(g => g.First()))
        {
            if (a.DocNumber is not { } number || a.Posted is not { } posted) continue;
            var m = NumberYear.Match(number);
            if (!m.Success) continue;
            var y = m.Groups["y"].Value;
            var year = y.Length == 2 ? 2000 + int.Parse(y) : int.Parse(y);
            if (y.Length == 3 || Math.Abs(year - posted.Year) > 1)
                issues.Warning("SA-J-NUMYEAR", $"Документ {a.DocId} ({a.DocName}): номерът „{number}“ съдържа година {y}, а е осчетоводен през {posted.Year} — вероятно грешка при въвеждане.",
                    $"Document {a.DocId} ({a.DocName}): the number '{number}' contains the year {y} but it was posted in {posted.Year} — probably a typing error.",
                    a.SourceRef, "Номер", number, key: $"SA-J-NUMYEAR|{a.DocId}");
        }

        // The same document (type, number, date) under several IDs.
        foreach (var g in report.Articles.Where(a => a.DocNumber is not null)
                     .GroupBy(a => (a.DocCode, Number: a.DocNumber!.TrimStart('0'), a.DocDate))
                     .Where(g => g.Select(a => a.DocId).Distinct().Count() > 1))
        {
            var ids = string.Join(", ", g.Select(a => a.DocId).Distinct());
            var first = g.First();
            issues.Warning("SA-J-DOCDUP", $"{first.DocName} № {first.DocNumber} от {first.DocDate:dd.MM.yyyy} е под няколко ID: {ids}. Проверете дали не е двойно осчетоводен.",
                $"{first.DocName} no. {first.DocNumber} of {first.DocDate:dd.MM.yyyy} appears under several IDs: {ids}. Check that it is not posted twice.",
                first.SourceRef, "Номер", first.DocNumber, key: $"SA-J-DOCDUP|{first.DocCode}|{g.Key.Number}|{first.DocDate:yyyyMMdd}");
        }

        var late = report.Articles.GroupBy(a => a.DocId).Select(g => g.First())
            .Where(a => a.DocDate is { } d && a.Posted is { } p && DateOnly.FromDateTime(p).DayNumber - d.DayNumber > 92).ToList();
        if (late.Count > 0)
            issues.Info("SA-J-LATE", $"{late.Count} документа са осчетоводени повече от 3 месеца след датата си: {ReportReader.Examples(late.Select(a => $"{a.DocName} {a.DocNumber} ({a.DocDate:dd.MM.yyyy} → {a.Posted:dd.MM.yyyy})"))}",
                $"{late.Count} documents were posted more than 3 months after their date: {ReportReader.Examples(late.Select(a => $"{a.DocName} {a.DocNumber} ({a.DocDate:dd.MM.yyyy} → {a.Posted:dd.MM.yyyy})"))}",
                late[0].SourceRef);
    }
}
