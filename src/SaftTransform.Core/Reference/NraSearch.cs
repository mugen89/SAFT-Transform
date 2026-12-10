using System.Runtime.CompilerServices;

namespace SaftTransform.Core.Reference;

/// <summary>An account of the NRA chart found: its code, name, group ("група 41: Клиенти", as the chart writes it) and class ("Раздел 4: …").</summary>
public sealed record NraHit(string Code, string Name, string Group, string Class)
{
    /// <summary>What the account belongs to, under its name: its group ("Група 41: Клиенти"), else its class (the five-digit accounts have no group).</summary>
    public string Caption => Group.Length > 0 ? char.ToUpperInvariant(Group[0]) + Group[1..] : Class;
}

/// <summary>
/// Finds accounts of the NRA chart by the start of the code ("41", "602") or by words of the name and the group ("клиенти",
/// "наем", "разходи заплати"). A word typed matches the start of a word ("наем" finds "наеми"); the accounts whose own
/// name has all the words come first, then those whose group has them. Works like the CN search (<see cref="CnSearch"/>).
/// </summary>
public static class NraSearch
{
    private static readonly ConditionalWeakTable<ReferenceData, Entry[]> Prepared = new();

    /// <summary>An account with the words of its name and of its group and class, each word preceded by a space.</summary>
    private sealed record Entry(NraHit Hit, string NameWords, string Words);

    /// <summary>
    /// The accounts of the query: by the start of the code, in code order; else by every word typed, those whose name
    /// has them all first. Nothing typed: the whole chart, in code order.
    /// </summary>
    public static IReadOnlyList<NraHit> Find(ReferenceData r, string? query, int max = 400)
    {
        var entries = Entries(r);
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0) return entries.Take(max).Select(e => e.Hit).ToList();
        var digits = new string(q.Where(c => c is not (' ' or '.')).ToArray());
        if (digits.All(char.IsAsciiDigit))
            return entries.Where(e => e.Hit.Code.StartsWith(digits, StringComparison.Ordinal)).Take(max).Select(e => e.Hit).ToList();
        var words = WordsOf(q).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => " " + w).ToArray();
        if (words.Length == 0) return Array.Empty<NraHit>();
        return entries.Where(e => words.All(w => e.Words.Contains(w, StringComparison.Ordinal)))
                      .OrderBy(e => words.All(w => e.NameWords.Contains(w, StringComparison.Ordinal)) ? 0 : 1)
                      .ThenBy(e => e.Hit.Code, StringComparer.Ordinal)
                      .Take(max)
                      .Select(e => e.Hit)
                      .ToList();
    }

    /// <summary>An account of the chart; null when the chart does not have it.</summary>
    public static NraHit? Get(ReferenceData r, string? code)
    {
        var c = (code ?? "").Trim();
        return c.Length == 0 ? null : Entries(r).FirstOrDefault(e => e.Hit.Code == c)?.Hit;
    }

    /// <summary>
    /// A query to start the search with from a client account's name: its first two words that say something (not
    /// "сметка", numbers or short words), "" when there are none. "Разходи за наем на офис" → "разходи наем".
    /// </summary>
    public static string QueryOf(string? name)
    {
        var words = WordsOf(name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4 && !w.All(char.IsDigit) && !Ignored.Contains(w))
            .Take(2)
            .Select(w => w.Length > 6 ? w[..6] : w);
        return string.Join(" ", words);
    }

    /// <summary>Words of an account's name that do not tell what it is.</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "сметка", "сметки", "други", "друга", "разни", "общо", "account", "other", "лева", "евро",
    };

    private static Entry[] Entries(ReferenceData r) => Prepared.GetValue(r, Prepare);

    private static Entry[] Prepare(ReferenceData r) =>
        r.Accounts.GroupBy(a => a.Code, StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .Select(a => new Entry(new NraHit(a.Code, a.Name, a.Group ?? "", a.GroupName ?? ""), WordsOf(a.Name), WordsOf($"{a.Name} {a.Group} {a.GroupName}")))
            .ToArray();

    /// <summary>The words of a text in lower case, each preceded by a space (" разходи за наем").</summary>
    private static string WordsOf(string text)
    {
        var b = new System.Text.StringBuilder(text.Length + 1);
        var space = true;
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                if (space) b.Append(' ');
                b.Append(c);
                space = false;
            }
            else space = true;
        }
        return b.ToString();
    }
}
