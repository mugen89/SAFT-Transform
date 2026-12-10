using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>How far the NRA account of a mapping row can be trusted.</summary>
public enum MappingCertainty
{
    /// <summary>No NRA account, or one the NRA chart does not have.</summary>
    None,

    /// <summary>
    /// A guess: by a keyword of the name, the "other" account of a group the NRA has only as five-digit accounts, a
    /// special account set aside, or a proposal the program cannot explain any more. To check.
    /// </summary>
    Guess,

    /// <summary>By the leading digits of the number (4112 → 411).</summary>
    ByNumber,

    /// <summary>The NRA chart has the same number.</summary>
    Exact,

    /// <summary>
    /// Chosen by a person: in the table, in the accounts workbook, copied from another client or taken from an AI's
    /// answer; or a guess the user confirmed.
    /// </summary>
    Chosen,
}

/// <summary>Why a mapping row has its NRA account, and how sure that is.</summary>
public sealed record MappingWhy(MappingCertainty Certainty, string Bg, string En)
{
    public string Text(bool bulgarian) => bulgarian ? Bg : En;
}

/// <summary>Customers or suppliers on an NRA account that is not for them (<see cref="AccountAdvice.PartyMismatch"/>).</summary>
public enum PartyDoubt
{
    /// <summary>The NRA account is not a settlement account (class 4).</summary>
    NotSettlement,

    /// <summary>Customers on the suppliers' group 40.</summary>
    CustomersOnSuppliers,

    /// <summary>Suppliers on the customers' group 41.</summary>
    SuppliersOnCustomers,
}

/// <summary>
/// Advice on a client's account mapping, for the mapping's table and the monthly file: why a row has its NRA account and
/// how far to trust it (<see cref="Why"/>), and the signs that it is wrong: an NRA account of another class
/// (<see cref="ClassMismatch"/>), customers or suppliers on an account that is not for them (<see cref="PartyMismatch"/>),
/// a balance on the side the account's type does not allow (<see cref="WrongSide"/>). The proposals of the program
/// never cross a class; a person's choice (by hand, a workbook, a copy, an AI's answer) can, and the checks are for
/// those, in a chart that does not follow the national one above all.
/// </summary>
public static class AccountAdvice
{
    /// <summary>
    /// Why the row has its NRA account; <paramref name="origin"/> stands for the row's own (a change not saved yet). A guess
    /// the user confirmed is the user's choice: checked, it is no longer to check.
    /// </summary>
    public static MappingWhy Why(AccountMap a, ReferenceData r, string? origin = null)
    {
        var why = Found(a, r, origin);
        return a.Confirmed && why.Certainty == MappingCertainty.Guess
            ? new(MappingCertainty.Chosen, $"потвърдена от Вас ({why.Bg})", $"confirmed by you ({why.En})")
            : why;
    }

    private static MappingWhy Found(AccountMap a, ReferenceData r, string? origin)
    {
        var nra = a.NraAccount.Trim();
        var (number, name) = NumberAndName(a);
        if (nra.Length == 0)
        {
            // Emptied by hand, or nothing found: what the program would propose.
            var p = MappingSuggester.ProposeNra(number, name, r);
            return p.Code is null
                ? new(MappingCertainty.None, "няма — " + p.ReasonBg, "none — " + p.ReasonEn)
                : new(MappingCertainty.None, $"няма — предложение на програмата: {p.Code} ({p.ReasonBg})", $"none — the program proposes {p.Code} ({p.ReasonEn})");
        }
        if (!MappingSuggester.NraCodes(r).Contains(nra)) return new(MappingCertainty.None, $"{nra} я няма в номенклатурата на НАП", $"{nra} is not in the NRA chart");
        switch (origin ?? a.Origin)
        {
            case AccountOrigins.User:
                return new(MappingCertainty.Chosen, "избрана от Вас", "chosen by you");
            case AccountOrigins.Import:
                return new(MappingCertainty.Chosen, "от файла за сметки", "from the accounts workbook");
            case AccountOrigins.Copy:
                return new(MappingCertainty.Chosen, "копирана от друг клиент", "copied from another client");
            case AccountOrigins.Ai:
                return new(MappingCertainty.Chosen, "от отговора на AI", "from the AI's answer");
        }
        var proposal = MappingSuggester.ProposeNra(number, name, r);
        if (proposal.Code == nra) return new(CertaintyOf(proposal.Basis), proposal.ReasonBg, proposal.ReasonEn);
        // A sub-account reported on its own takes its account's NRA account when its name has no keyword.
        if (a.IsSubAccount)
            return new(MappingSuggester.IsFiveDigitGroup(number) ? MappingCertainty.Guess : MappingCertainty.ByNumber, $"като сметка {number}", $"as account {number}");
        // A proposal of an older version of the program: told by how the numbers relate.
        var digits = Digits(number);
        if (digits == nra) return new(MappingCertainty.Exact, "същият номер", "same number");
        if (digits.Length > nra.Length && digits.StartsWith(nra, StringComparison.Ordinal))
            return new(MappingCertainty.ByNumber, $"по първите {nra.Length} цифри", $"by the first {nra.Length} digits");
        return new(MappingCertainty.Guess, "предложение на програмата", "the program's proposal");
    }

    /// <summary>The certainty of a proposal by the way it was found.</summary>
    public static MappingCertainty CertaintyOf(NraBasis basis) => basis switch
    {
        NraBasis.SameNumber => MappingCertainty.Exact,
        NraBasis.Prefix => MappingCertainty.ByNumber,
        NraBasis.Special or NraBasis.ByName or NraBasis.Other => MappingCertainty.Guess,
        _ => MappingCertainty.None,
    };

    /// <summary>The number a row is proposed by and the name that decides in a five-digit group: a sub-account's ("602/4") are its account's number and its own name.</summary>
    private static (string Number, string Name) NumberAndName(AccountMap a)
    {
        var account = a.Account.Trim();
        var slash = account.IndexOf('/');
        return (slash > 0 ? account[..slash] : account, a.Name);
    }

    private static string Digits(string account) => new(account.TakeWhile(char.IsAsciiDigit).ToArray());

    // ------------------------------------------------------------------ doubts

    /// <summary>
    /// The classes of the client account and of its NRA account when they differ (6 and 7: an expense reported as
    /// income); null when they agree or cannot be compared: an account that does not start with a digit, no NRA
    /// account, or a class the NRA chart does not have (a client's class 8).
    /// </summary>
    public static (char Account, char Nra)? ClassMismatch(AccountMap a, ReferenceData r)
    {
        var account = a.Account.Trim();
        var nra = a.NraAccount.Trim();
        if (account.Length == 0 || nra.Length == 0 || !char.IsAsciiDigit(account[0]) || !char.IsAsciiDigit(nra[0]) || account[0] == nra[0]) return null;
        return MappingSuggester.NraCodes(r).Any(c => c.Length > 0 && c[0] == account[0]) ? (account[0], nra[0]) : null;
    }

    /// <summary>
    /// Sub-accounts reported as customers or suppliers on an NRA account that is not for them: one outside the
    /// settlement accounts (class 4), customers on the suppliers' group 40, suppliers on the customers' group 41.
    /// Null when it fits, or the sub-accounts are not parties.
    /// </summary>
    public static PartyDoubt? PartyMismatch(AccountMap a)
    {
        var nra = a.NraAccount.Trim();
        if (!Analytics.IsParty(a.Analytics) || nra.Length == 0) return null;
        if (!nra.StartsWith('4')) return PartyDoubt.NotSettlement;
        if (a.Analytics == Analytics.Customers && nra.StartsWith("40", StringComparison.Ordinal)) return PartyDoubt.CustomersOnSuppliers;
        if (a.Analytics == Analytics.Suppliers && nra.StartsWith("41", StringComparison.Ordinal)) return PartyDoubt.SuppliersOnCustomers;
        return null;
    }

    /// <summary>
    /// A balance on the side the account's type does not allow: credit (below zero) on an active account, debit (above
    /// zero) on a passive one; the closing balance first, then the opening one. Null when both fit, or the account is
    /// bifunctional. Balances are debit minus credit.
    /// </summary>
    public static (decimal Balance, bool Closing)? WrongSide(string? type, decimal open, decimal close)
    {
        bool Wrong(decimal v) => type switch
        {
            "Active" => v < -0.005m,
            "Passive" => v > 0.005m,
            _ => false,
        };
        if (Wrong(close)) return (close, true);
        if (Wrong(open)) return (open, false);
        return null;
    }

    /// <summary>The type an account is reported with: the row's, else the one its number gives (as the monthly file does).</summary>
    public static string TypeOf(AccountMap a) =>
        a.AccountType.Trim() is { Length: > 0 } t ? t : MappingSuggester.AccountType(NumberAndName(a).Number, null);

    /// <summary>The name of a class of the NRA chart (1 capital and loans … 9 contingent assets and liabilities).</summary>
    public static (string Bg, string En) ClassName(char c) => c switch
    {
        '1' => ("капитал и заеми", "capital and loans"),
        '2' => ("дълготрайни активи", "fixed assets"),
        '3' => ("материални запаси", "inventories"),
        '4' => ("разчети", "settlements"),
        '5' => ("финансови средства", "cash and financial assets"),
        '6' => ("разходи", "expenses"),
        '7' => ("приходи", "income"),
        '9' => ("условни активи и пасиви", "contingent assets and liabilities"),
        _ => ("", ""),
    };

    /// <summary>"активна" / "active" … for the words of the findings.</summary>
    public static (string Bg, string En) TypeName(string? type) => type switch
    {
        "Active" => ("активна", "active"),
        "Passive" => ("пасивна", "passive"),
        "Bifunctional" => ("активно-пасивна", "bifunctional"),
        _ => (type ?? "", type ?? ""),
    };
}
