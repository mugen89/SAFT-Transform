using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// "ДНЕВНИК ПРОДАЖБИ" / "ДНЕВНИК ПОКУПКИ". Title rows (company, title, period "1`2026г."), then a row with the
/// NRA column numbers ("1" … "8", "8a", "9" … "25" / "15") instead of labels, then one row per document and the
/// totals row "Суми дневник". Columns are found by their number, so a re-ordered export still reads correctly.
/// Layout and checks: docs/parsers/software-a.md, "Дневници по ДДС".
/// </summary>
public static class VatLedgerParser
{
    /// <summary>The program's placeholder for parties without an ID: 15 nines followed by the party's number.</summary>
    public const string PseudoIdPrefix = "999999999999999";

    public static VatLedgerReport Parse(SourceTable t, ReportKind kind, IssueList issues, string? path = null)
    {
        var report = new VatLedgerReport { Kind = kind, FileName = t.FileName, FilePath = path };
        var sales = kind == ReportKind.SalesLedger;
        var title = sales ? "Дневник продажби" : "Дневник покупки";
        var titleEn = sales ? "Sales ledger" : "Purchase ledger";

        var header = -1;
        for (var r = 0; r < Math.Min(t.RowCount, 12) && header < 0; r++)
        {
            if (t.Text(r, 0) == "1" && t.Text(r, 1) == "2" && t.Text(r, 2) == "3") header = r;
            else if (header < 0 && r > 0 && t.RowText(r).Contains("ДНЕВНИК", StringComparison.OrdinalIgnoreCase)) report.CompanyName ??= t.RowText(r - 1);
        }
        if (header < 0)
        {
            issues.Error("SA-L-HEAD", $"{title}: не е намерен редът с номерата на колоните (1, 2, 3 …).", $"{titleEn}: the row with the column numbers (1, 2, 3 …) was not found.", t.FileName);
            return report;
        }
        for (var r = 0; r < header; r++)
        {
            var (m, y) = ReportReader.MonthYear(t.RowText(r));
            if (m is not null && !t.RowText(r).Contains("ДНЕВНИК", StringComparison.OrdinalIgnoreCase))
            {
                report.Month = m;
                report.Year = y;
            }
        }
        if (report.Month is null)
            issues.Warning("SA-L-PERIOD", $"{title}: данъчният период (напр. „1`2026г.“) не е намерен.", $"{titleEn}: the tax period (e.g. '1`2026г.') was not found.", t.FileName);

        var col = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var c = 0; c < t.Rows[header].Length; c++)
        {
            var label = ColumnLabel(t.Text(header, c));
            if (label is null) continue;
            report.Columns.Add(label);
            col.TryAdd(label, c);
        }
        var maxColumn = sales ? 25 : 15;
        var amountColumns = Enumerable.Range(9, maxColumn - 8).Select(i => i.ToString()).Where(col.ContainsKey).ToList();
        var missing = Enumerable.Range(1, maxColumn).Select(i => i.ToString()).Where(c => !col.ContainsKey(c)).ToList();
        if (missing.Count > 0)
            issues.Warning("SA-L-COLS", $"{title}: липсват колони {string.Join(", ", missing)}.", $"{titleEn}: columns {string.Join(", ", missing)} are missing.", t.Ref(header));
        var extra = report.Columns.Where(c => int.TryParse(c, out var n) ? n > maxColumn : c != "8a").ToList();
        if (extra.Count > 0)
            issues.Info("SA-L-COLS", $"{title}: непознати колони {string.Join(", ", extra)} — не се използват.", $"{titleEn}: unknown columns {string.Join(", ", extra)} — not used.", t.Ref(header));

        string? Field(int r, string c) => col.TryGetValue(c, out var i) ? t.Text(r, i) : null;

        for (var r = header + 1; r < t.RowCount; r++)
        {
            if (t.IsBlankRow(r)) continue;
            var seq = col.TryGetValue("1", out var c1) ? t.Number(r, c1) : null;
            var typeName = Field(r, "3");
            if (seq is null or 0 && typeName is not null && typeName.StartsWith("Суми", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var c in amountColumns) report.Totals[c] = SourceText.Money(t.Number(r, col[c]) ?? 0);
                report.TotalsRef = t.Ref(r);
                continue;
            }
            if (seq is null or <= 0)
            {
                issues.Warning("SA-L-ROW", $"{title}: ред без пореден номер — пропуска се.", $"{titleEn}: a row without a sequence number is skipped.", t.Ref(r), null, t.RowText(r));
                continue;
            }
            var dateText = Field(r, "5");
            var date = col.TryGetValue("5", out var c5) ? SourceText.ToDate(t[r, c5]) : null;
            if (date is null)
                issues.Warning("SA-L-DATE", $"{title}: датата „{dateText}“ не може да бъде прочетена.", $"{titleEn}: the date '{dateText}' cannot be read.", t.Ref(r), "5", dateText);
            var row = new VatLedgerRow
            {
                Seq = (int)seq.Value,
                DocTypeName = typeName,
                DocType = VatColumns.DocType(typeName),
                DocNumber = Field(r, "4"),
                DocDate = date,
                PartyId = Field(r, "6")?.Replace(" ", "").ToUpperInvariant(),
                PartyName = Field(r, "7"),
                Description = Field(r, "8"),
                SourceRef = t.Ref(r),
            };
            foreach (var c in amountColumns)
            {
                var n = t.Number(r, col[c]);
                if (n is null && !t.IsBlank(r, col[c]))
                    issues.Error("SA-L-NUM", $"{title}: колона {c} не е число.", $"{titleEn}: column {c} is not a number.", t.Ref(r), c, t.Text(r, col[c]));
                var v = SourceText.Money(n ?? 0);
                if (v != 0) row.Amounts[c] = v;
            }
            foreach (var c in new[] { "2", "8a" })
                if (Field(r, c) is { } other && other != "0") row.Other[c] = other;
            report.Rows.Add(row);
        }
        Check(report, issues, title, titleEn);
        return report;
    }

    /// <summary>"8a" with a Latin or Cyrillic "a"; numbers as text or as numbers.</summary>
    internal static string? ColumnLabel(string? text)
    {
        if (text is null) return null;
        var s = text.Trim().ToLowerInvariant().Replace('а', 'a').Replace(" ", "").Replace(".", "");
        return s.Length is > 0 and <= 4 && char.IsAsciiDigit(s[0]) ? s : null;
    }

    private static void Check(VatLedgerReport report, IssueList issues, string title, string titleEn)
    {
        if (report.Rows.Count == 0)
        {
            issues.Info("SA-L-EMPTY", $"{title}: няма документи за периода.", $"{titleEn}: no documents for the period.", report.FileName);
            return;
        }
        string F(decimal v) => ReportReader.F(v);

        // Totals row against the sum of the documents.
        if (report.TotalsRef is null)
            issues.Warning("SA-L-NOTOTAL", $"{title}: няма ред „Суми дневник“ — общите суми не са сверени.", $"{titleEn}: no totals row ('Суми дневник') — the totals were not checked.", report.FileName);
        else
            foreach (var (c, total) in report.Totals)
            {
                var sum = report.Rows.Sum(r => r.Amount(c));
                if (Math.Abs(sum - total) > 0.01m)
                    issues.Error("SA-L-TOTAL", $"{title}, колона {c}: сумата на документите {F(sum)} ≠ реда „Суми дневник“ {F(total)}.",
                        $"{titleEn}, column {c}: the documents add up to {F(sum)}, the totals row says {F(total)}.", report.TotalsRef, c, F(total));
            }

        var defaults = VatColumns.Defaults(report.IsSales);
        var unknownTypes = new List<string>();
        var pseudo = new List<string>();
        var outside = new List<string>();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in report.Rows)
        {
            var label = $"{row.DocTypeName} № {row.DocNumber} ({row.PartyName})";
            if (row.DocType is null) unknownTypes.Add(row.DocTypeName ?? "?");
            if (row.DocNumber is null)
                issues.Error("SA-L-NONUM", $"{title}: документ без номер.", $"{titleEn}: a document without a number.", row.SourceRef, "4");
            else if (!seen.TryAdd($"{row.DocType}|{row.DocNumber.TrimStart('0')}|{row.PartyId}", row.SourceRef))
                issues.Error("SA-L-DUP", $"{title}: {label} е вписан повече от веднъж.", $"{titleEn}: {label} is entered more than once.", row.SourceRef, "4", row.DocNumber,
                    key: $"SA-L-DUP|{report.Kind}|{row.DocNumber}");

            // Party identifier.
            var id = row.PartyId;
            if (string.IsNullOrEmpty(id))
                issues.Warning("SA-L-PARTY", $"{title}: {label} — липсва идентификатор на контрагента.", $"{titleEn}: {label} — the party ID is missing.", row.SourceRef, "6");
            else if (id.StartsWith(PseudoIdPrefix, StringComparison.Ordinal))
                pseudo.Add(row.PartyName ?? id);
            else if (id.StartsWith("BG", StringComparison.Ordinal) && !Eik.IsValid(id[2..]) && !Egn.IsValid(id[2..]))
                issues.Warning("SA-L-PARTY", $"{title}: {label} — ДДС номер „{id}“ е невалиден (контролна цифра).", $"{titleEn}: {label} — VAT number '{id}' is invalid (check digit).",
                    row.SourceRef, "6", id, key: $"SA-L-PARTY|{id}");
            else if (id.All(char.IsAsciiDigit) && !Eik.IsValid(id) && !Egn.IsValid(id))
                issues.Warning("SA-L-PARTY", $"{title}: {label} — идентификатор „{id}“ не е валиден ЕИК или ЕГН.", $"{titleEn}: {label} — ID '{id}' is not a valid EIK or EGN.",
                    row.SourceRef, "6", id, key: $"SA-L-PARTY|{id}");

            if (row.DocDate is { } d && report.Month is { } m && report.Year is { } y && (d.Month != m || d.Year != y))
                outside.Add($"{row.DocNumber} ({d:dd.MM.yyyy})");

            // Base × rate = VAT for the columns with a fixed rate; one rule per VAT column.
            foreach (var vatCol in defaults.Where(c => c.Role == VatColumnRole.Vat))
            {
                var bases = defaults.Where(b => b.Role == VatColumnRole.Base && b.VatColumnRef == vatCol.Column).ToList();
                var baseSum = bases.Sum(b => row.Amount(b.Column));
                var vat = row.Amount(vatCol.Column);
                if (baseSum == 0 && vat == 0) continue;
                var cols = string.Join("+", bases.Select(b => b.Column));
                if (baseSum == 0)
                {
                    issues.Warning("SA-L-VATONLY", $"{title}: {label} — данък в колона {vatCol.Column} ({F(vat)}) без данъчна основа в колона {cols}.",
                        $"{titleEn}: {label} — tax in column {vatCol.Column} ({F(vat)}) without a tax base in column {cols}.", row.SourceRef, vatCol.Column, F(vat),
                        key: $"SA-L-VATONLY|{report.Kind}|{row.DocNumber}");
                    continue;
                }
                var rates = vatCol.Rate is { } fixedRate ? new[] { fixedRate } : new[] { 0.20m, 0.09m };
                if (rates.Any(rate => Math.Abs(Math.Round(baseSum * rate, 2) - vat) <= Math.Max(0.05m, Math.Abs(vat) * 0.005m))) continue;
                if (vat == 0)
                    issues.Warning("SA-L-NOVAT",
                        $"{title}: {label} — данъчна основа {F(baseSum)} в колона {cols} без данък в колона {vatCol.Column}. Проверете дали документът е в правилната колона (напр. освободена доставка).",
                        $"{titleEn}: {label} — a tax base of {F(baseSum)} in column {cols} without tax in column {vatCol.Column}. Check that the document is in the right column (e.g. an exempt supply).",
                        row.SourceRef, vatCol.Column, F(baseSum), key: $"SA-L-NOVAT|{report.Kind}|{row.DocNumber}");
                else
                    issues.Warning("SA-L-RATE",
                        $"{title}: {label} — данък {F(vat)} не съответства на основа {F(baseSum)} × {string.Join(" или ", rates.Select(r => ReportReader.Q(r * 100) + "%"))}.",
                        $"{titleEn}: {label} — tax {F(vat)} does not match base {F(baseSum)} × {string.Join(" or ", rates.Select(r => ReportReader.Q(r * 100) + "%"))}.",
                        row.SourceRef, vatCol.Column, F(vat), key: $"SA-L-RATE|{report.Kind}|{row.DocNumber}");
            }

            if (report.IsSales)
            {
                // Column 9 = taxable bases (11, 13, 14, 17, 19, 20, 21); column 10 = all VAT (12, 15, 16, 18).
                var base9 = new[] { "11", "13", "14", "17", "19", "20", "21" }.Sum(row.Amount);
                var vat10 = new[] { "12", "15", "16", "18" }.Sum(row.Amount);
                if (Math.Abs(base9 - row.Amount("9")) > 0.01m)
                    issues.Warning("SA-L-SUM9", $"{title}: {label} — колона 9 ({F(row.Amount("9"))}) ≠ колони 11+13+14+17+19+20+21 ({F(base9)}).",
                        $"{titleEn}: {label} — column 9 ({F(row.Amount("9"))}) ≠ columns 11+13+14+17+19+20+21 ({F(base9)}).", row.SourceRef, "9", F(row.Amount("9")),
                        key: $"SA-L-SUM9|{row.DocNumber}");
                if (Math.Abs(vat10 - row.Amount("10")) > 0.01m)
                    issues.Warning("SA-L-SUM10", $"{title}: {label} — колона 10 ({F(row.Amount("10"))}) ≠ колони 12+15+16+18 ({F(vat10)}).",
                        $"{titleEn}: {label} — column 10 ({F(row.Amount("10"))}) ≠ columns 12+15+16+18 ({F(vat10)}).", row.SourceRef, "10", F(row.Amount("10")),
                        key: $"SA-L-SUM10|{row.DocNumber}");
            }
            if (row.Amounts.Count == 0)
                issues.Warning("SA-L-ZERO", $"{title}: {label} — всички суми са 0.", $"{titleEn}: {label} — all amounts are 0.", row.SourceRef, null, row.DocNumber,
                    key: $"SA-L-ZERO|{report.Kind}|{row.DocNumber}");
            foreach (var (c, v) in row.Other)
                issues.Info("SA-L-OTHER", $"{title}: {label} — колона {c} съдържа „{v}“; значението ѝ не е известно и не се използва.",
                    $"{titleEn}: {label} — column {c} holds '{v}'; its meaning is unknown and it is not used.", row.SourceRef, c, v);
        }
        if (unknownTypes.Count > 0)
            issues.Warning("SA-L-TYPE", $"{title}: непознат вид документ: {ReportReader.Examples(unknownTypes)}.", $"{titleEn}: unknown document type: {ReportReader.Examples(unknownTypes)}.", report.FileName);
        if (pseudo.Count > 0)
            issues.Info("SA-L-PSEUDO",
                $"{title}: {pseudo.Count} документа са с контрагент без ЕИК/ДДС номер (служебен номер {PseudoIdPrefix}…): {ReportReader.Examples(pseudo)}. Идентификаторът в SAF-T се задава в „Съпоставяне“ › „Контрагенти“.",
                $"{titleEn}: {pseudo.Count} documents have a party without an EIK/VAT number (placeholder {PseudoIdPrefix}…): {ReportReader.Examples(pseudo)}. The SAF-T ID is set under 'Mapping' › 'Parties'.",
                report.FileName);
        if (outside.Count > 0)
            issues.Info("SA-L-OUTSIDE",
                $"{title}: {outside.Count} документа са с дата извън данъчния период {report.Month}/{report.Year}: {ReportReader.Examples(outside)}.",
                $"{titleEn}: {outside.Count} documents are dated outside the tax period {report.Month}/{report.Year}: {ReportReader.Examples(outside)}.", report.FileName);
    }
}
