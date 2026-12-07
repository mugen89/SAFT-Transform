using System.Globalization;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>A month's invoice line as edited in the program: what the person gave, next to the line as it was built.</summary>
public sealed record EditedLine(InvoiceLineExport Source, decimal? Quantity, string Uom, decimal? UnitPrice, string ProductCode, string Description);

/// <summary>
/// The program's counterpart of the invoice lines workbook: lines edited in the program are stored for the next build,
/// as the lines of an imported workbook are (<see cref="ClientDb.SaveInvoiceLines"/>).
/// </summary>
public static class InvoiceLineEdits
{
    /// <summary>The document a line belongs to, as the stored lines are keyed (the number without leading zeros).</summary>
    public static (string Side, string Number, DateOnly Date) DocumentOf(InvoiceLineExport line) =>
        (line.Line.Side, SourceChecks.DocNumberKey(line.Line.DocNumber), line.Line.DocDate);

    /// <summary>The unit price of a line from its amount and quantity, as the monthly file reports it (two decimals).</summary>
    public static decimal? PriceOf(decimal? amount, decimal? quantity) =>
        amount is { } a && quantity is { } q && q != 0 ? Math.Round(Math.Abs(a / q), 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>
    /// The lines to store. Give every line of each edited document: stored lines replace what the reports give for the
    /// document. Account, amount and tax code stay as built, so the lines still fit the VAT ledger's columns. The product
    /// code and the unit are stored when the person gave them or when they were stored before; otherwise the account's
    /// default product (and its unit) is used at the next build. A unit that is not in the nomenclature is not taken.
    /// </summary>
    public static (List<InvoiceLineData> Lines, IssueList Issues) ToStore(IEnumerable<EditedLine> lines, ReferenceData r)
    {
        var issues = new IssueList();
        var list = new List<InvoiceLineData>();
        foreach (var l in lines)
        {
            var built = l.Source.Line;
            var stored = l.Source.Stored;
            var number = built.DocNumber.Trim();
            var line = new InvoiceLineData
            {
                Side = built.Side,
                DocNumber = SourceChecks.DocNumberKey(number),
                DocDate = built.DocDate,
                LineNo = built.LineNo,
                Account = built.Account,
                ProductCode = Keep(l.ProductCode.Trim(), built.ProductCode, stored?.ProductCode),
                Description = l.Description.Trim(),
                Quantity = l.Quantity is { } q ? Math.Round(q, 6, MidpointRounding.AwayFromZero) : null,
                Uom = Keep(l.Uom.Trim().ToUpperInvariant(), built.Uom.ToUpperInvariant(), stored?.Uom),
                UnitPrice = l.UnitPrice is { } p ? Math.Round(p, 2, MidpointRounding.AwayFromZero) : null,
                Amount = built.Amount,
                TaxCode = built.TaxCode,
            };
            if (line.Uom.Length > 0 && !r.Contains(ListNames.UnitsOfMeasure, line.Uom))
            {
                issues.Error("INV-EDIT-UOM", $"№ {number}, ред {line.LineNo}: мярка „{line.Uom}“ не е в номенклатурата — не е взета.",
                    $"No. {number}, line {line.LineNo}: unit '{line.Uom}' is not in the nomenclature — not taken.", null, "Uom", line.Uom);
                line.Uom = "";
            }
            // Absolute values, as the validator's INVL-PRICE: a credit note may be written as -1 × 200 = -200 or 1 × 200 = -200.
            if (line.Quantity is { } qq && line.UnitPrice is { } pp && line.Amount is { } amount &&
                Math.Abs(Math.Abs(Math.Round(qq * pp, 2)) - Math.Abs(amount)) > Math.Max(0.05m, Math.Abs(amount) * 0.01m))
                issues.Warning("INV-EDIT-QxP", $"№ {number}, ред {line.LineNo}: количество × цена = {F(qq * pp)}, а стойността е {F(amount)}.",
                    $"No. {number}, line {line.LineNo}: quantity × price = {F(qq * pp)}, but the amount is {F(amount)}.", null, "UnitPrice", F(pp));
            list.Add(line);
        }
        return (list, issues);
    }

    /// <summary>A value is stored when the person changed it, or when it was stored before; a default stays a default.</summary>
    private static string Keep(string given, string built, string? stored) =>
        given != built.Trim() || !string.IsNullOrEmpty(stored) ? given : "";

    private static string F(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
}
