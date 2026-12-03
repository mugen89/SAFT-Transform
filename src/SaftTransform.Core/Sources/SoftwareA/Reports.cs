namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>The kinds of report this profile understands. See docs/parsers/software-a.md for every layout.</summary>
public enum ReportKind
{
    Unknown,
    /// <summary>"…. Сметкоплан" — flat list: EIK, account, account name, sub-account code, sub-account name.</summary>
    ChartList,
    /// <summary>"ИНДИВИДУАЛЕН СМЕТКОПЛАН" — used accounts with type (А/П), value/quantity and analytics flags.</summary>
    ChartIndividual,
    /// <summary>"АНАЛИТИЧНА ОБОРОТНА ВЕДОМОСТ" — balances and turnovers per account and sub-account.</summary>
    TrialBalance,
    /// <summary>"Хронология" — every posting, one row per debit/credit pair.</summary>
    Journal,
    /// <summary>"ДНЕВНИК ПРОДАЖБИ" — the VAT sales ledger, columns as in the NRA ledger format.</summary>
    SalesLedger,
    /// <summary>"ДНЕВНИК ПОКУПКИ" — the VAT purchase ledger.</summary>
    PurchaseLedger,
}

/// <summary>Common part of every parsed report.</summary>
public abstract class SourceReport
{
    public required ReportKind Kind { get; init; }
    /// <summary>File name without the folder.</summary>
    public required string FileName { get; init; }
    public string? FilePath { get; init; }
    /// <summary>Company name printed in the report title.</summary>
    public string? CompanyName { get; set; }
}

// ---------------------------------------------------------------------- chart of accounts

public sealed class ChartAccount
{
    public required string Account { get; init; }
    public string Name { get; set; } = "";
    /// <summary>"A" active, "P" passive, "AP" active-passive (from "Деф."); null when the report does not say.</summary>
    public string? Definition { get; set; }
    /// <summary>"Вид": true = "Кол." (kept in quantities too), false = "Ст." (value only).</summary>
    public bool? ByQuantity { get; set; }
    /// <summary>"Аналитичност": true = has sub-accounts ("Аналитична"), false = "Крайна".</summary>
    public bool? Analytic { get; set; }
    public string? WriteOffMethod { get; set; }
    public string? RevaluationPeriod { get; set; }
    public required string SourceRef { get; init; }
}

public sealed class ChartSubAccount
{
    public required string Account { get; init; }
    public required string Code { get; init; }
    public string Name { get; set; } = "";
    public required string SourceRef { get; init; }
}

public sealed class ChartReport : SourceReport
{
    /// <summary>EIK printed in every row of the flat list (variant 1).</summary>
    public string? CompanyEik { get; set; }
    /// <summary>"към dd.MM.yyyy" of the individual chart (variant 2).</summary>
    public DateOnly? AsOf { get; set; }
    public List<ChartAccount> Accounts { get; } = new();
    public List<ChartSubAccount> SubAccounts { get; } = new();
}

// ---------------------------------------------------------------------- trial balance

public sealed class TrialBalanceRow
{
    public required string Account { get; init; }
    public string AccountName { get; set; } = "";
    /// <summary>Sub-account code; null for the account (synthetic) row.</summary>
    public string? SubCode { get; init; }
    public string? SubName { get; set; }
    public decimal OpeningDebit { get; init; }
    public decimal OpeningCredit { get; init; }
    public decimal DebitTurnover { get; init; }
    public decimal CreditTurnover { get; init; }
    public decimal ClosingDebit { get; init; }
    public decimal ClosingCredit { get; init; }
    public required string SourceRef { get; init; }

    public bool IsSubAccount => SubCode is not null;
    public decimal OpeningNet => OpeningDebit - OpeningCredit;
    public decimal ClosingNet => ClosingDebit - ClosingCredit;
}

public sealed class TrialBalanceReport : SourceReport
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    /// <summary>"Без нулеви редове" — accounts without balance and turnover are left out.</summary>
    public bool WithoutZeroRows { get; set; }
    public List<TrialBalanceRow> Rows { get; } = new();
    /// <summary>The "Общо:" row: opening Dt/Kt, turnover Dt/Kt, closing Dt/Kt.</summary>
    public decimal[]? Totals { get; set; }
    public string? TotalsRef { get; set; }

    public IEnumerable<TrialBalanceRow> AccountRows => Rows.Where(r => !r.IsSubAccount);
    public IEnumerable<TrialBalanceRow> SubAccountRows => Rows.Where(r => r.IsSubAccount);
}

// ---------------------------------------------------------------------- journal ("Хронология")

/// <summary>How the party identifier ("ИН ЗДДС") arrived in the journal.</summary>
public enum PartyIdForm
{
    None,
    /// <summary>A text such as "RO12345678" or "BG123456789".</summary>
    Text,
    /// <summary>
    /// A long number stored as a floating-point value (e.g. 9.99999999999999E+19): the program's 20-digit
    /// placeholder for parties without an ID. The last digits are lost, so it cannot identify the party.
    /// </summary>
    Mangled,
    /// <summary>A number that fits (e.g. 1111111111) — usually a placeholder typed by hand.</summary>
    Number,
}

/// <summary>One side (debit or credit) of a journal row. The export prints a debit and a credit side next to each other; they are independent lines.</summary>
public sealed class JournalLine
{
    public required long DocId { get; init; }
    /// <summary>"СС" — the article number inside the document; every (ID, СС) balances.</summary>
    public required int Article { get; init; }
    public string Folder { get; init; } = "";
    public int? DocCode { get; init; }
    public string? DocName { get; init; }
    public string? DocNumber { get; init; }
    public DateOnly? DocDate { get; init; }
    public string? PartyId { get; init; }
    public PartyIdForm PartyIdForm { get; init; }
    public string? PartyName { get; init; }
    public DateTime? Posted { get; init; }
    public string? Operation { get; init; }
    /// <summary>'D' or 'C'.</summary>
    public required char Side { get; init; }
    public required string Account { get; init; }
    public string? AccountName { get; init; }
    public string? SubCode { get; init; }
    public string? SubName { get; init; }
    /// <summary>"Партида" — open item number; links a payment to the invoice that opened the item. "0" or empty = none.</summary>
    public string? Lot { get; init; }
    /// <summary>"Колич." — a quantity, or (on currency accounts) the amount in foreign currency.</summary>
    public decimal? Quantity { get; init; }
    /// <summary>"Мярка" — unit, or currency code on currency accounts (often empty).</summary>
    public string? Unit { get; init; }
    public required decimal Amount { get; init; }
    public string? Comment { get; init; }
    /// <summary>0-based row in the sheet.</summary>
    public required int Row { get; init; }
    public required string SourceRef { get; init; }

    public bool IsDebit => Side == 'D';
    public string AccountKey => SubCode is null ? Account : $"{Account}/{SubCode}";
    public string? LotKey => string.IsNullOrEmpty(Lot) || Lot == "0" ? null : $"{Account}/{SubCode}/{Lot}";
}

/// <summary>An article: the lines with the same document ID and "СС". The unit that balances and becomes a SAF-T transaction.</summary>
public sealed class JournalArticle
{
    public required long DocId { get; init; }
    public required int Article { get; init; }
    public List<JournalLine> Lines { get; } = new();

    public JournalLine First => Lines[0];
    public string Key => $"{DocId}-{Article}";
    public string Folder => First.Folder;
    public int? DocCode => First.DocCode;
    public string? DocName => First.DocName;
    public string? DocNumber => Lines.Select(l => l.DocNumber).FirstOrDefault(n => n is not null);
    public DateOnly? DocDate => Lines.Select(l => l.DocDate).FirstOrDefault(d => d is not null);
    public DateTime? Posted => Lines.Select(l => l.Posted).FirstOrDefault(d => d is not null);
    public string? PartyId => Lines.Select(l => l.PartyId).FirstOrDefault(p => p is not null);
    public PartyIdForm PartyIdForm => Lines.Select(l => l.PartyIdForm).FirstOrDefault(p => p != PartyIdForm.None);
    public string? PartyName => Lines.Select(l => l.PartyName).FirstOrDefault(p => p is not null);
    public string? Comment => Lines.Select(l => l.Comment).FirstOrDefault(c => c is not null);
    public decimal Debit => Lines.Where(l => l.IsDebit).Sum(l => l.Amount);
    public decimal Credit => Lines.Where(l => !l.IsDebit).Sum(l => l.Amount);
    public string SourceRef => First.SourceRef;
}

public sealed class JournalReport : SourceReport
{
    public List<JournalLine> Lines { get; } = new();
    public List<JournalArticle> Articles { get; } = new();
    /// <summary>Optional columns found in the header (for the notes; e.g. a second sub-account level).</summary>
    public List<string> ExtraColumns { get; } = new();

    public DateOnly? FirstPosting => Articles.Where(a => a.Posted is not null).Select(a => (DateOnly?)DateOnly.FromDateTime(a.Posted!.Value)).Min();
    public DateOnly? LastPosting => Articles.Where(a => a.Posted is not null).Select(a => (DateOnly?)DateOnly.FromDateTime(a.Posted!.Value)).Max();
}

// ---------------------------------------------------------------------- VAT ledgers

public sealed class VatLedgerRow
{
    public int Seq { get; init; }
    /// <summary>Document type as printed, e.g. "Фактура".</summary>
    public string? DocTypeName { get; init; }
    /// <summary>NRA document type code (01, 02, 03, 09 …) derived from the name; null when unknown.</summary>
    public string? DocType { get; init; }
    /// <summary>Document number as printed (zero-padded to 10 digits in the samples).</summary>
    public string? DocNumber { get; init; }
    public DateOnly? DocDate { get; init; }
    public string? PartyId { get; init; }
    public string? PartyName { get; init; }
    public string? Description { get; init; }
    /// <summary>Amounts by ledger column number ("9" … "25" in sales, "9" … "15" in purchases), only non-zero ones.</summary>
    public Dictionary<string, decimal> Amounts { get; } = new(StringComparer.Ordinal);
    /// <summary>Texts of the other columns ("2", "8a" …) when not empty — kept for the notes.</summary>
    public Dictionary<string, string> Other { get; } = new(StringComparer.Ordinal);
    public required string SourceRef { get; init; }

    public decimal Amount(string column) => Amounts.GetValueOrDefault(column);
}

public sealed class VatLedgerReport : SourceReport
{
    public bool IsSales => Kind == ReportKind.SalesLedger;
    public int? Month { get; set; }
    public int? Year { get; set; }
    /// <summary>The ledger columns in the order of the column-number row ("1", "2" … "8a" …).</summary>
    public List<string> Columns { get; } = new();
    public List<VatLedgerRow> Rows { get; } = new();
    /// <summary>The "Суми дневник" row, by column.</summary>
    public Dictionary<string, decimal> Totals { get; } = new(StringComparer.Ordinal);
    public string? TotalsRef { get; set; }
}
