using System.Runtime.CompilerServices;

namespace SaftTransform.Core.Reference;

/// <summary>One CN8 code found: its 4-digit heading's name (when the NRA list gives it reliably) and its own name.</summary>
public sealed record CnHit(string Code, string Heading, string Name)
{
    /// <summary>"Heading › name", or the name alone.</summary>
    public string Text => Heading.Length > 0 ? $"{Heading} › {Name}" : Name;
}

/// <summary>
/// Finds CN8 codes in the NRA list (NC8_TARIC) by the start of the code or by words of the name. The list has only the
/// 8-digit codes: their names are often "Други" (other) or a detail of the level above, so the heading's name is
/// searched and shown with them. The NRA list gives some codes the heading before theirs (2203 under 2202): a heading's
/// name is taken only from codes that start with it. A word typed matches the start of a word ("мляк" finds "мляко",
/// "бира" does not find "събира"); codes whose heading has all the words come first.
/// </summary>
public static class CnSearch
{
    private static readonly ConditionalWeakTable<ReferenceData, Entry[]> Prepared = new();

    /// <summary>A code with the words of its heading and of the whole text, each word preceded by a space (" мляко и сметана").</summary>
    private sealed record Entry(CnHit Hit, string HeadingWords, string Words);

    /// <summary>
    /// The codes of the query: by the start of the code ("0401", "2203 00"), in code order; else by every word typed, the
    /// codes whose heading has them all first.
    /// </summary>
    public static IReadOnlyList<CnHit> Find(ReferenceData r, string? query, int max = 300)
    {
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0) return Array.Empty<CnHit>();
        var entries = Entries(r);
        var digits = new string(q.Where(c => c is not (' ' or '.')).ToArray());
        if (digits.Length > 0 && digits.All(char.IsAsciiDigit))
            return entries.Where(e => e.Hit.Code.StartsWith(digits, StringComparison.Ordinal)).Take(max).Select(e => e.Hit).ToList();
        var words = WordsOf(q).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => " " + w).ToArray();
        if (words.Length == 0) return Array.Empty<CnHit>();
        return entries.Where(e => words.All(w => e.Words.Contains(w, StringComparison.Ordinal)))
                      .OrderBy(e => words.All(w => e.HeadingWords.Contains(w, StringComparison.Ordinal)) ? 0 : 1)
                      .ThenBy(e => e.Hit.Code, StringComparer.Ordinal)
                      .Take(max)
                      .Select(e => e.Hit)
                      .ToList();
    }

    /// <summary>A code of the list with its heading and name; null when the list does not have it.</summary>
    public static CnHit? Get(ReferenceData r, string? code)
    {
        var c = (code ?? "").Trim();
        if (c.Length != 8) return null;
        var entries = Entries(r);
        var lo = 0;
        var hi = entries.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var cmp = string.CompareOrdinal(entries[mid].Hit.Code, c);
            if (cmp == 0) return entries[mid].Hit;
            if (cmp < 0) lo = mid + 1;
            else hi = mid - 1;
        }
        return null;
    }

    private static Entry[] Entries(ReferenceData r) => Prepared.GetValue(r, Prepare);

    /// <summary>The words of a text in lower case, each preceded by a space; punctuation separates words.</summary>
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

    private static Entry[] Prepare(ReferenceData r)
    {
        var headings = r.CnCodes.Where(c => c.Group is { Length: 4 } g && c.Code.StartsWith(g, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(c.GroupName))
                            .GroupBy(c => c.Group!, StringComparer.Ordinal)
                            .ToDictionary(g => g.Key, g => g.First().GroupName!.Trim(), StringComparer.Ordinal);
        return r.CnCodes.Where(c => c.Code.Length == 8)
                .Select(c =>
                {
                    var heading = headings.GetValueOrDefault(c.Code[..4]) ?? "";
                    var name = c.Name.TrimStart('-', ' ', '–').Trim();
                    return new Entry(new CnHit(c.Code, heading, name), WordsOf(heading), WordsOf($"{heading} {name}"));
                })
                .GroupBy(e => e.Hit.Code, StringComparer.Ordinal)
                .Select(g => g.First())
                .OrderBy(e => e.Hit.Code, StringComparer.Ordinal)
                .ToArray();
    }
}
