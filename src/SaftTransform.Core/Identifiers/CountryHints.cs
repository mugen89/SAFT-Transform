using System.Text;

namespace SaftTransform.Core.Identifiers;

/// <summary>A country suggested for a party that has none, and why.</summary>
public sealed record CountryHint(string Country, string ReasonBg, string ReasonEn);

/// <summary>
/// Suggests the country of a party from what its own data says for certain: the prefix of a VAT number, the script of
/// its name (Georgian, Armenian, Greek, Hebrew), letters only one language has (ї є ґ → UA, ѓ ќ ѕ → MK, ł → PL, ő ű → HU …),
/// a legal form only one country uses (ЕООД → BG, Sp. z o.o. → PL, Kft → HU, OÜ → EE, SIA → LV, UAB → LT, ТОВ → UA …),
/// or a valid EGN / EIK with a name in Cyrillic. Forms that many countries use (LLC, Ltd, Inc, GmbH, AG, SRL, S.A., d.o.o.,
/// s.r.o., B.V., ООО) suggest nothing. A hint is offered to the user and never applied by itself.
/// </summary>
public static class CountryHints
{
    public static CountryHint? Suggest(string? name, string? registration, string? vat) =>
        FromVat(vat) ?? FromScript(name) ?? FromLegalForm(name) ?? FromNumbers(name, registration, vat);

    // ------------------------------------------------------------------ VAT number

    private static CountryHint? FromVat(string? vat)
    {
        var v = new string((vat ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (v.Length < 4 || !char.IsAsciiLetter(v[0]) || !char.IsAsciiLetter(v[1])) return null;
        if (v.StartsWith("CHE", StringComparison.Ordinal) && char.IsAsciiDigit(v[3])) return Vat("CH", "CHE");
        if (!v[2..].Any(char.IsAsciiDigit)) return null;
        var prefix = v[..2];
        if (prefix != "BG" && prefix != "GR" && prefix != "GB" && prefix != "NO" && !PartyId.EuVatPrefixes.Contains(prefix)) return null;
        return Vat(prefix switch { "EL" => "GR", "XI" => "GB", _ => prefix }, prefix);
    }

    private static CountryHint Vat(string country, string prefix) =>
        new(country, $"ДДС номерът започва с {prefix}", $"the VAT number starts with {prefix}");

    // ------------------------------------------------------------------ script and letters

    private static readonly (int From, int To, string Country, string Bg, string En)[] Scripts =
    {
        (0x10A0, 0x10FF, "GE", "грузинска азбука", "Georgian script"),
        (0x1C90, 0x1CBF, "GE", "грузинска азбука", "Georgian script"),
        (0x0530, 0x058F, "AM", "арменска азбука", "Armenian script"),
        (0x0370, 0x03FF, "GR", "гръцка азбука", "Greek script"),
        (0x1F00, 0x1FFF, "GR", "гръцка азбука", "Greek script"),
        (0x0590, 0x05FF, "IL", "иврит", "Hebrew script"),
    };

    /// <summary>Letters of one language only (checked in this order: ə before the Turkish letters Azerbaijani shares).</summary>
    private static readonly (string Letters, string Country, string Bg, string En)[] Letters =
    {
        ("їЇєЄґҐ", "UA", "украински букви", "Ukrainian letters"),
        ("ѓЃќЌѕЅ", "MK", "македонски букви", "Macedonian letters"),
        ("ћЋђЂ", "RS", "сръбски букви", "Serbian letters"),
        ("łŁ", "PL", "полски букви", "Polish letters"),
        ("őŐűŰ", "HU", "унгарски букви", "Hungarian letters"),
        ("řŘůŮěĚ", "CZ", "чешки букви", "Czech letters"),
        ("ľĽĺĹŕŔ", "SK", "словашки букви", "Slovak letters"),
        ("ėĖųŲįĮ", "LT", "литовски букви", "Lithuanian letters"),
        ("ģĢķĶļĻņŅ", "LV", "латвийски букви", "Latvian letters"),
        ("əƏ", "AZ", "азербайджански букви", "Azerbaijani letters"),
        ("ğĞıİ", "TR", "турски букви", "Turkish letters"),
        ("þÞðÐ", "IS", "исландски букви", "Icelandic letters"),
    };

    private static CountryHint? FromScript(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (var (from, to, country, bg, en) in Scripts)
            if (name.Count(ch => ch >= from && ch <= to) >= 2) return new CountryHint(country, $"името е на {bg}", $"the name is in {en}");
        foreach (var (letters, country, bg, en) in Letters)
            if (name.Any(letters.Contains)) return new CountryHint(country, $"името съдържа {bg}", $"the name has {en}");
        return null;
    }

    // ------------------------------------------------------------------ legal form

    private enum Where
    {
        /// <summary>Anywhere in the name: the form is never a word of a name ("ЕООД", "Kft", "Sp. z o.o.").</summary>
        Anywhere,
        /// <summary>The first or the last word ("ТОВ «…»", "SIA …", "… UAB").</summary>
        StartOrEnd,
        /// <summary>The last word only: short forms that could be part of a name elsewhere ("… S.L.", "… Bt.").</summary>
        End,
    }

    /// <summary>The forms, written as <see cref="Words"/> writes a name: upper case, no dots, other signs as spaces.</summary>
    private static readonly (string Form, string Country, Where Where)[] Forms =
    {
        ("ЕООД", "BG", Where.Anywhere), ("АДСИЦ", "BG", Where.Anywhere), ("ДЗЗД", "BG", Where.Anywhere), ("EOOD", "BG", Where.Anywhere),
        ("ЕТ", "BG", Where.StartOrEnd), ("ООД", "BG", Where.End), ("ЕАД", "BG", Where.End), ("АД", "BG", Where.End), ("КДА", "BG", Where.End),
        ("КД", "BG", Where.End), ("СД", "BG", Where.End), ("OOD", "BG", Where.End), ("EAD", "BG", Where.End),
        ("ДООЕЛ", "MK", Where.Anywhere), ("DOOEL", "MK", Where.Anywhere),
        ("ТЗОВ", "UA", Where.Anywhere), ("ПРАТ", "UA", Where.Anywhere), ("ТОВ", "UA", Where.StartOrEnd), ("ПАТ", "UA", Where.StartOrEnd), ("ФОП", "UA", Where.StartOrEnd),
        ("ЧУП", "BY", Where.Anywhere), ("ЧТУП", "BY", Where.Anywhere), ("ОДО", "BY", Where.StartOrEnd),
        ("ТОО", "KZ", Where.StartOrEnd),
        ("ПАО", "RU", Where.StartOrEnd),
        ("SP Z OO", "PL", Where.Anywhere), ("SP J", "PL", Where.End), ("SP K", "PL", Where.End),
        ("KFT", "HU", Where.Anywhere), ("ZRT", "HU", Where.Anywhere), ("NYRT", "HU", Where.Anywhere), ("BT", "HU", Where.End), ("KKT", "HU", Where.End),
        ("OÜ", "EE", Where.Anywhere),
        ("SIA", "LV", Where.StartOrEnd),
        ("UAB", "LT", Where.Anywhere),
        ("SASU", "FR", Where.Anywhere), ("EURL", "FR", Where.Anywhere),
        ("SÀRL", "CH", Where.End),
        ("SÀ RL", "LU", Where.End),
        ("GESMBH", "AT", Where.Anywhere),
        ("UG HAFTUNGSBESCHRÄNKT", "DE", Where.Anywhere),
        ("SLU", "ES", Where.End), ("SAU", "ES", Where.End), ("SL", "ES", Where.End),
        ("LDA", "PT", Where.End),
        ("BVBA", "BE", Where.Anywhere), ("SPRL", "BE", Where.Anywhere),
        ("APS", "DK", Where.Anywhere), ("A S", "DK", Where.End),
        ("OYJ", "FI", Where.Anywhere), ("OY", "FI", Where.StartOrEnd),
        ("AKTIEBOLAG", "SE", Where.Anywhere),
        ("JDOO", "HR", Where.Anywhere),
        ("IKE", "GR", Where.End),
        ("ASA", "NO", Where.End),
        ("EHF", "IS", Where.Anywhere),
        ("LTD ŞTI", "TR", Where.End), ("ŞTI", "TR", Where.End), ("AŞ", "TR", Where.End),
        ("MCHJ", "UZ", Where.Anywhere),
    };

    /// <summary>Cyrillic letters Bulgarian does not have: a name with them is not Bulgarian (Serbian, Macedonian, Russian …).</summary>
    private const string NotBulgarian = "јЈљЉњЊџЏѓЃќЌѕЅћЋђЂїЇєЄґҐіІўЎыЫэЭёЁ";

    /// <summary>Forms many countries use: they suggest no country, but <see cref="LegalForm"/> names them.</summary>
    private static readonly (string Form, Where Where)[] SharedForms =
    {
        ("LLC", Where.End), ("LTD", Where.End), ("LIMITED", Where.End), ("INC", Where.End), ("CORP", Where.End), ("PLC", Where.End),
        ("LLP", Where.End), ("GMBH", Where.End), ("AG", Where.End), ("KG", Where.End), ("SRL", Where.End), ("SARL", Where.End),
        ("SAS", Where.End), ("SA", Where.End), ("SPA", Where.End), ("SRO", Where.End), ("DOO", Where.End), ("BV", Where.End),
        ("NV", Where.End), ("AB", Where.End), ("AS", Where.End), ("JSC", Where.StartOrEnd), ("LTDA", Where.End),
        ("OOO", Where.StartOrEnd), ("ООО", Where.StartOrEnd), ("ЗАО", Where.StartOrEnd), ("ОАО", Where.StartOrEnd), ("АО", Where.StartOrEnd),
    };

    private static CountryHint? FromLegalForm(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var words = Words(name);
        if (words.Count < 2) return null;
        foreach (var (form, country, where) in Forms)
        {
            if (!Has(words, form, where)) continue;
            if (country == "BG" && name.Any(NotBulgarian.Contains)) continue;
            // Danish "A/S" only: "A.S." and "a. s." are the Turkish, Czech and Slovak forms.
            if (form == "A S" && !name.Contains('/')) continue;
            return new CountryHint(country, $"правна форма „{form}“", $"legal form '{form}'");
        }
        return null;
    }

    /// <summary>
    /// The legal form in a name, written as <see cref="Words"/> writes it ("ЕООД", "LLC", "GMBH", "SP Z OO"): one a single
    /// country uses or one many do; null when the name shows none.
    /// </summary>
    public static string? LegalForm(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var words = Words(name);
        if (words.Count < 2) return null;
        foreach (var (form, _, where) in Forms)
            if (Has(words, form, where)) return form;
        foreach (var (form, where) in SharedForms)
            if (Has(words, form, where)) return form;
        return null;
    }

    private static bool Has(List<string> words, string form, Where where)
    {
        var f = form.Split(' ');
        if (f.Length >= words.Count) return false;
        return where switch
        {
            Where.Anywhere => Enumerable.Range(0, words.Count - f.Length + 1).Any(i => At(words, f, i)),
            Where.StartOrEnd => At(words, f, 0) || At(words, f, words.Count - f.Length),
            _ => At(words, f, words.Count - f.Length),
        };
    }

    private static bool At(List<string> words, string[] form, int i) =>
        i >= 0 && i + form.Length <= words.Count && form.Select((w, k) => words[i + k] == w).All(x => x);

    /// <summary>The words of a name: upper case, dots removed ("S.R.L." → "SRL", "Sp. z o.o." → "SP Z OO"), other signs as spaces.</summary>
    private static List<string> Words(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.ToUpperInvariant())
        {
            if (ch == '.') continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    // ------------------------------------------------------------------ EGN / EIK

    private static CountryHint? FromNumbers(string? name, string? registration, string? vat)
    {
        foreach (var raw in new[] { registration, vat })
        {
            var s = (raw ?? "").Trim().Replace(" ", "");
            if (s.Length == 0 || !s.All(char.IsAsciiDigit)) continue;
            if (s.Length == 10 && Egn.IsValid(s)) return new CountryHint("BG", "валидно ЕГН", "a valid EGN");
            if (Eik.IsValid(s) && IsCyrillic(name) && !name!.Any(NotBulgarian.Contains))
                return new CountryHint("BG", "валиден ЕИК и име на кирилица", "a valid EIK and a name in Cyrillic");
        }
        return null;
    }

    private static bool IsCyrillic(string? name)
    {
        var letters = (name ?? "").Where(char.IsLetter).ToList();
        return letters.Count > 0 && letters.Count(ch => ch is >= 'Ѐ' and <= 'ӿ') * 2 > letters.Count;
    }
}
