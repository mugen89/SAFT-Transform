using SaftTransform.Core.Storage;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>What copying another client's account mapping does (<see cref="MappingCopy.Plan"/>).</summary>
public sealed class MappingCopyPlan
{
    /// <summary>This client's rows that take the other client's values, with the other client's row.</summary>
    public List<(AccountMap Row, AccountMap From)> Changes { get; } = new();

    /// <summary>The other client's accounts this client does not have, as new rows (only when asked for).</summary>
    public List<AccountMap> Added { get; } = new();

    /// <summary>Rows set by a person or confirmed, left as they are.</summary>
    public int Kept { get; set; }

    /// <summary>Rows that already have the other client's values.</summary>
    public int Same { get; set; }

    /// <summary>Rows of <see cref="Changes"/> whose name differs from the other client's account of the same number: maybe not the same account.</summary>
    public List<(AccountMap Row, AccountMap From)> NameDiffers { get; } = new();
}

/// <summary>
/// Copies another client's account mapping onto this client's: for clients that keep the same chart (the same
/// accounting firm's template, a group's companies), the NRA accounts chosen by hand for one serve the other. Accounts
/// are matched by their number (sub-accounts reported on their own too, "602/4"). The copied rows are not confirmed:
/// they are reviewed and saved like any change.
/// </summary>
public static class MappingCopy
{
    /// <summary>
    /// The NRA account, type, sub-accounts, currency and meaning of "Колич." of the other client's accounts (<paramref name="from"/>)
    /// for this client's accounts of the same number (<paramref name="to"/>). Rows set by a person or confirmed are kept
    /// unless <paramref name="replaceChosen"/>; with <paramref name="addMissing"/>, the other client's accounts that this
    /// client does not have are added, for its next imports. The other client's rows without an NRA account are not copied.
    /// </summary>
    public static MappingCopyPlan Plan(IReadOnlyCollection<AccountMap> from, IReadOnlyCollection<AccountMap> to, bool replaceChosen, bool addMissing)
    {
        var plan = new MappingCopyPlan();
        var source = from.Where(a => a.NraAccount.Trim().Length > 0)
                         .GroupBy(a => a.Account.Trim(), StringComparer.Ordinal)
                         .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var own = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in to)
        {
            own.Add(row.Account.Trim());
            if (!source.TryGetValue(row.Account.Trim(), out var other)) continue;
            if (SameValues(row, other))
            {
                plan.Same++;
                continue;
            }
            if (!replaceChosen && !MappingSuggester.IsUntouched(row))
            {
                plan.Kept++;
                continue;
            }
            plan.Changes.Add((row, other));
            if (!SameName(row.Name, other.Name)) plan.NameDiffers.Add((row, other));
        }
        if (addMissing)
            foreach (var other in source.Values.Where(a => !own.Contains(a.Account.Trim())).OrderBy(a => a.Account, AccountComparer.Instance))
            {
                var added = new AccountMap { Account = other.Account.Trim(), Name = other.Name, Origin = AccountOrigins.Copy };
                Take(added, other);
                plan.Added.Add(added);
            }
        return plan;
    }

    /// <summary>Puts the other client's values in a row (not confirmed: it is to be reviewed).</summary>
    public static void Take(AccountMap row, AccountMap from)
    {
        row.NraAccount = from.NraAccount.Trim();
        row.AccountType = from.AccountType;
        row.Analytics = from.Analytics;
        row.Currency = from.Currency;
        row.QuantityMeaning = from.QuantityMeaning;
        row.Confirmed = false;
    }

    private static bool SameValues(AccountMap a, AccountMap b) =>
        a.NraAccount.Trim() == b.NraAccount.Trim() && a.AccountType == b.AccountType && a.Analytics == b.Analytics &&
        a.Currency.Trim() == b.Currency.Trim() && a.QuantityMeaning == b.QuantityMeaning;

    /// <summary>The names agree when, without case and spaces, one has the other (the chart cuts names, the journal has them whole).</summary>
    internal static bool SameName(string a, string b)
    {
        static string Key(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var x = Key(a);
        var y = Key(b);
        return x.Length == 0 || y.Length == 0 || x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal);
    }
}
