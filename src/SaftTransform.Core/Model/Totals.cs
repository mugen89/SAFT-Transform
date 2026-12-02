namespace SaftTransform.Core.Model;

public readonly record struct SectionTotals(long NumberOfEntries, decimal TotalDebit, decimal TotalCredit);

public readonly record struct MovementTotals(long Lines, decimal Received, decimal Issued);

/// <summary>Control totals as NRA defines them (Structure Definition notes and FAQ).</summary>
public static class Totals
{
    /// <summary>GL.1 = number of Transaction elements (FAQ III.3, GL.1); GL.2/3 = sum of line debit/credit amounts.</summary>
    public static SectionTotals ForGeneralLedger(GeneralLedgerEntries gl)
    {
        long n = 0; decimal dr = 0, cr = 0;
        foreach (var t in gl.AllTransactions)
        {
            n++;
            foreach (var l in t.Lines)
            {
                if (l.DebitAmount?.Value is { } d) dr += d;
                if (l.CreditAmount?.Value is { } c) cr += c;
            }
        }
        return new(n, dr, cr);
    }

    /// <summary>SD.SI.1 / SD.PI.1 = number of invoices; totals = InvoiceLineAmount by DebitCreditIndicator (without tax, FAQ IV.2.5).</summary>
    public static SectionTotals ForInvoices(InvoiceSection s)
    {
        decimal dr = 0, cr = 0;
        foreach (var l in s.Invoices.SelectMany(i => i.Lines))
        {
            var v = l.InvoiceLineAmount?.Value ?? 0m;
            if (IsCredit(l.DebitCreditIndicator)) cr += v; else if (IsDebit(l.DebitCreditIndicator)) dr += v;
        }
        return new(s.Invoices.Count, dr, cr);
    }

    /// <summary>SD.P.1 = number of payment lines (all lines of all payments); totals by DebitCreditIndicator.</summary>
    public static SectionTotals ForPayments(PaymentSection s)
    {
        long n = 0; decimal dr = 0, cr = 0;
        foreach (var l in s.Payments.SelectMany(p => p.Lines))
        {
            n++;
            var v = l.PaymentLineAmount?.Value ?? 0m;
            if (IsCredit(l.DebitCreditIndicator)) cr += v; else if (IsDebit(l.DebitCreditIndicator)) dr += v;
        }
        return new(n, dr, cr);
    }

    /// <summary>SD.MG.1 = number of movement lines; received = sum of positive quantities; issued = sum of negative quantities.</summary>
    public static MovementTotals ForMovements(MovementOfGoods m)
    {
        long n = 0; decimal rec = 0, iss = 0;
        foreach (var l in m.StockMovements.SelectMany(s => s.Lines))
        {
            n++;
            var q = l.Quantity ?? 0m;
            if (q > 0) rec += q; else iss += q;
        }
        return new(n, rec, iss);
    }

    public static bool IsDebit(string? indicator) => string.Equals(indicator?.Trim(), "D", StringComparison.OrdinalIgnoreCase);
    public static bool IsCredit(string? indicator) => string.Equals(indicator?.Trim(), "C", StringComparison.OrdinalIgnoreCase);
}
