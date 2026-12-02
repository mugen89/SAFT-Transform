namespace SaftTransform.Core.Model;

/// <summary>
/// Control totals of a section (NumberOfEntries / TotalDebit / TotalCredit). When a value is null the
/// writer calculates it from the data; values read from an existing file are kept so they can be checked.
/// </summary>
public sealed class ControlTotals
{
    public long? NumberOfEntries { get; set; }
    public decimal? TotalDebit { get; set; }
    public decimal? TotalCredit { get; set; }
}

/// <summary>GeneralLedgerEntries (GL).</summary>
public sealed class GeneralLedgerEntries
{
    public ControlTotals Declared { get; set; } = new();
    public List<Journal> Journals { get; set; } = new();

    public IEnumerable<GlTransaction> AllTransactions => Journals.SelectMany(j => j.Transactions);
    public IEnumerable<GlTransactionLine> AllLines => AllTransactions.SelectMany(t => t.Lines);
}

/// <summary>Journal (GL.4).</summary>
public sealed class Journal
{
    public string? JournalID { get; set; }
    public string? Description { get; set; }
    public string? Type { get; set; }
    public List<GlTransaction> Transactions { get; set; } = new();
}

/// <summary>Transaction (GL.8) — one accounting entry (статия).</summary>
public sealed class GlTransaction
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public string? TransactionID { get; set; }
    public long? Period { get; set; }
    public long? PeriodYear { get; set; }
    public DateOnly? TransactionDate { get; set; }
    public string? SourceID { get; set; }
    public string? TransactionType { get; set; }
    public string? Description { get; set; }
    public string? BatchID { get; set; }
    public DateOnly? SystemEntryDate { get; set; }
    public DateOnly? GLPostingDate { get; set; }
    public string? CustomerID { get; set; }
    public string? SupplierID { get; set; }
    public string? SystemID { get; set; }
    public List<GlTransactionLine> Lines { get; set; } = new();
}

/// <summary>TransactionLine (GL.22).</summary>
public sealed class GlTransactionLine
{
    public string? RecordID { get; set; }
    public string? AccountID { get; set; }
    public string? TaxpayerAccountID { get; set; }
    public List<Analysis> Analysis { get; set; } = new();
    public DateOnly? ValueDate { get; set; }
    public string? SourceDocumentID { get; set; }
    public string? CustomerID { get; set; }
    public string? SupplierID { get; set; }
    public string? Description { get; set; }
    /// <summary>Set either <see cref="DebitAmount"/> or <see cref="CreditAmount"/>.</summary>
    public Amount? DebitAmount { get; set; }
    public Amount? CreditAmount { get; set; }
    public List<TaxInformation> TaxInformation { get; set; } = new();

    /// <summary>Source position for error messages (e.g. "GL!12").</summary>
    public string? SourceRef { get; set; }
}

/// <summary>CorrespondingAccountsReport/CorrespondingAccountReport (CAR) — optional monthly section.</summary>
public sealed class CorrespondingAccountReport
{
    /// <summary>Source position for messages, e.g. "Клиенти!12".</summary>
    public string? SourceRef { get; set; }

    public long? LineNo { get; set; }
    public long? Period { get; set; }
    public long? PeriodYear { get; set; }
    public string? AccountID { get; set; }
    public decimal? DebitOpeningBalance { get; set; }
    public decimal? CreditOpeningBalance { get; set; }
    public List<CorrespondingAccount> CorrespondingAccounts { get; set; } = new();
    public decimal? TotalDebitClosingBalance { get; set; }
    public decimal? TotalCreditClosingBalance { get; set; }
}

public sealed class CorrespondingAccount
{
    public string? CorrespondingAccountID { get; set; }
    public decimal? DebitTurnover { get; set; }
    public decimal? CreditTurnover { get; set; }
}
