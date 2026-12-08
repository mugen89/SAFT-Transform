using System.Numerics;
using System.Text.RegularExpressions;

namespace SaftTransform.Core.Identifiers;

/// <summary>Bulgarian EIK / BULSTAT (9 or 13 digits) checksum.</summary>
public static class Eik
{
    private static readonly int[] W9a = { 1, 2, 3, 4, 5, 6, 7, 8 };
    private static readonly int[] W9b = { 3, 4, 5, 6, 7, 8, 9, 10 };
    private static readonly int[] W13a = { 2, 7, 3, 5 };
    private static readonly int[] W13b = { 4, 9, 5, 7 };

    public static bool IsValid(string? value)
    {
        if (string.IsNullOrEmpty(value) || !value.All(char.IsAsciiDigit)) return false;
        if (value.Length == 9) return Check9(value);
        if (value.Length == 13) return Check9(value[..9]) && Check13(value);
        return false;
    }

    private static bool Check9(string v)
    {
        var d = v.Select(c => c - '0').ToArray();
        int r = Sum(d, 0, W9a) % 11;
        if (r == 10) { r = Sum(d, 0, W9b) % 11; if (r == 10) r = 0; }
        return r == d[8];
    }

    private static bool Check13(string v)
    {
        var d = v.Select(c => c - '0').ToArray();
        int r = Sum(d, 8, W13a) % 11;
        if (r == 10) { r = Sum(d, 8, W13b) % 11; if (r == 10) r = 0; }
        return r == d[12];
    }

    private static int Sum(int[] d, int offset, int[] w)
    {
        int s = 0;
        for (int i = 0; i < w.Length; i++) s += d[offset + i] * w[i];
        return s;
    }
}

/// <summary>Bulgarian personal number (ЕГН) and foreigner number (ЛНЧ).</summary>
public static class Egn
{
    private static readonly int[] W = { 2, 4, 8, 5, 10, 9, 7, 3, 6 };
    private static readonly int[] WLnc = { 21, 19, 17, 13, 11, 9, 7, 3, 1 };

    public static bool IsValid(string? value)
    {
        if (value is null || value.Length != 10 || !value.All(char.IsAsciiDigit)) return false;
        var d = value.Select(c => c - '0').ToArray();
        int s = 0;
        for (int i = 0; i < 9; i++) s += d[i] * W[i];
        int r = s % 11;
        if (r == 10) r = 0;
        if (r != d[9]) return false;

        int yy = d[0] * 10 + d[1], mm = d[2] * 10 + d[3], dd = d[4] * 10 + d[5];
        int year;
        if (mm > 40) { year = 2000 + yy; mm -= 40; }
        else if (mm > 20) { year = 1800 + yy; mm -= 20; }
        else year = 1900 + yy;
        if (mm < 1 || mm > 12) return false;
        return dd >= 1 && dd <= DateTime.DaysInMonth(year, mm);
    }

    public static bool IsValidLnc(string? value)
    {
        if (value is null || value.Length != 10 || !value.All(char.IsAsciiDigit)) return false;
        int s = 0;
        for (int i = 0; i < 9; i++) s += (value[i] - '0') * WLnc[i];
        return s % 10 == value[9] - '0';
    }
}

/// <summary>IBAN (ISO 13616) structure and mod-97 check.</summary>
public static class Iban
{
    public static string Normalize(string value) => new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    /// <summary>Validates the check digits. <paramref name="expectedLength"/> (from the IBAN nomenclature) is checked when given.</summary>
    public static bool IsValid(string? value, int? expectedLength = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var iban = Normalize(value);
        if (iban.Length < 15 || iban.Length > 34) return false;
        if (!char.IsAsciiLetterUpper(iban[0]) || !char.IsAsciiLetterUpper(iban[1]) ||
            !char.IsAsciiDigit(iban[2]) || !char.IsAsciiDigit(iban[3])) return false;
        if (!iban.All(char.IsAsciiLetterOrDigit)) return false;
        if (expectedLength is not null && iban.Length != expectedLength) return false;

        var rearranged = iban[4..] + iban[..4];
        var digits = new System.Text.StringBuilder(rearranged.Length * 2);
        foreach (var c in rearranged)
            digits.Append(char.IsAsciiDigit(c) ? (c - '0').ToString() : (c - 'A' + 10).ToString());
        return BigInteger.Parse(digits.ToString()) % 97 == 1;
    }

    /// <summary>
    /// The IBANs in a free text such as an account name, also when glued to other letters ("EURBG80…", "USDSK…") or
    /// spaced irregularly ("BG80BNBG9661 1020 345678"). From each start of two letters and two digits the letters and
    /// digits are read, spaces skipped, up to the country's IBAN length (<paramref name="lengthOf"/>, from the NRA's IBAN
    /// formats; countries without a format are skipped). A run of that length that fails the check comes back with
    /// <see cref="IbanMatch.IsValid"/> false. Without <paramref name="lengthOf"/>, the longest run that passes is taken.
    /// At least half of an IBAN's characters after the country are digits, so words ("BG12 SOFIA OFFICE…") are not one.
    /// </summary>
    public static IEnumerable<IbanMatch> Find(string? text, Func<string, int?>? lengthOf = null)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        // Upper case maps character by character, so the positions stay those of the text.
        var up = text.ToUpperInvariant();
        var i = 0;
        while (i + 4 <= up.Length)
        {
            if (!char.IsAsciiLetterUpper(up[i]) || !char.IsAsciiLetterUpper(up[i + 1]) || !char.IsAsciiDigit(up[i + 2]) || !char.IsAsciiDigit(up[i + 3]))
            {
                i++;
                continue;
            }
            var want = lengthOf?.Invoke(up.Substring(i, 2));
            if (lengthOf is not null && want is null)
            {
                i++;
                continue;
            }
            var value = new System.Text.StringBuilder(34);
            // The lengths of the words read so far (the one being read is not in it yet).
            var words = new List<int>();
            var word = 0;
            IbanMatch? found = null;
            for (var j = i; j < up.Length && value.Length < 34; j++)
            {
                var c = up[j];
                if (c is ' ' or ' ')
                {
                    if (word > 0) words.Add(word);
                    word = 0;
                    continue;
                }
                if (!char.IsAsciiLetterOrDigit(c)) break;
                value.Append(c);
                word++;
                if (want is { } n)
                {
                    if (value.Length < n) continue;
                    var v = value.ToString();
                    var valid = IsValid(v);
                    // One that fails the check is an IBAN with a typing error only as one word or printed in groups of
                    // four; otherwise the words after a shorter number (a VAT number, say) would be taken into it.
                    if (MostlyDigits(v) && (valid || words.All(w => w == 4))) found = new IbanMatch(i, j + 1 - i, v, valid);
                    break;
                }
                if (value.Length >= 15 && MostlyDigits(value.ToString()) && IsValid(value.ToString())) found = new IbanMatch(i, j + 1 - i, value.ToString(), true);
            }
            if (found is null)
            {
                i++;
                continue;
            }
            yield return found;
            i += found.Length;
        }
    }

    private static bool MostlyDigits(string iban) => iban.Skip(2).Count(char.IsAsciiDigit) * 2 >= iban.Length - 2;
}

/// <summary>An IBAN in a text (<see cref="Iban.Find"/>): where it is, the IBAN without spaces, and whether its check digits are right.</summary>
public sealed record IbanMatch(int Index, int Length, string Value, bool IsValid);

/// <summary>Kind of party identifier, from the two-digit prefix defined by NRA.</summary>
public enum PartyIdKind
{
    Invalid,
    /// <summary>"0" — filler when the line relates to the other party type.</summary>
    Zero,
    /// <summary>10 + EIK.</summary>
    BulgarianEik,
    /// <summary>11 + EU country code + VAT number (VIES).</summary>
    EuVat,
    /// <summary>12 + country code + foreign VAT / registry number (non-EU).</summary>
    ForeignId,
    /// <summary>13 + EGN / LNC.</summary>
    PersonalNumber,
    /// <summary>14 + country code + internal code.</summary>
    InternalWithCountry,
    /// <summary>15 + internal code.</summary>
    Internal,
    /// <summary>16 + NRA official number (307...).</summary>
    NraNumber,
}

public sealed record PartyIdCheck(PartyIdKind Kind, bool IsValid, string? ProblemBg, string? ProblemEn, bool ChecksumWarning = false);

/// <summary>
/// Customer / supplier / owner identifiers (CustomerID, SupplierID, OwnerID ...) as defined in the NRA
/// Structure Definition, e.g. 10 + EIK, 11 + EL123456789, 13 + EGN.
/// </summary>
public static class PartyId
{
    /// <summary>EU member states other than Bulgaria, as used in VAT numbers (Greece = EL, Northern Ireland = XI).</summary>
    public static readonly IReadOnlySet<string> EuVatPrefixes = new HashSet<string>(StringComparer.Ordinal)
    {
        "AT", "BE", "CY", "CZ", "DE", "DK", "EE", "EL", "ES", "FI", "FR", "HR", "HU", "IE", "IT",
        "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK", "XI",
    };

    private static readonly Regex CountryThenCode = new("^[A-Z]{2}[A-Za-z0-9+*.\\-/_]+$", RegexOptions.CultureInvariant);

    public static string FromEik(string eik) => "10" + eik.Trim();

    /// <summary>Builds an ID from a raw registration number; returns null when the type cannot be inferred.</summary>
    public static string? Suggest(string? raw, string? countryCode = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var v = raw.Trim().Replace(" ", "");
        var upper = v.ToUpperInvariant();
        if (upper.StartsWith("BG", StringComparison.Ordinal) && upper.Length is 11 or 15 && Eik.IsValid(upper[2..])) return "10" + upper[2..];
        if (upper.StartsWith("BG", StringComparison.Ordinal) && upper.Length == 12 && Egn.IsValid(upper[2..])) return "13" + upper[2..];
        if (v.All(char.IsAsciiDigit))
        {
            if (Eik.IsValid(v)) return "10" + v;
            if (v.Length == 10 && (Egn.IsValid(v) || Egn.IsValidLnc(v))) return "13" + v;
            return null;
        }
        if (upper.Length > 2 && EuVatPrefixes.Contains(upper[..2])) return "11" + upper;
        if (upper.Length > 2 && upper.StartsWith("GR", StringComparison.Ordinal)) return "11EL" + upper[2..];
        if (!string.IsNullOrEmpty(countryCode) && countryCode!.Length == 2 && !EuVatPrefixes.Contains(countryCode) && countryCode != "BG")
            return "12" + countryCode.ToUpperInvariant() + upper;
        return null;
    }

    public static PartyIdCheck Check(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return new(PartyIdKind.Invalid, false, "Липсва идентификатор.", "Identifier is missing.");
        id = id.Trim();
        if (id == "0") return new(PartyIdKind.Zero, true, null, null);
        if (id.Length < 3 || !char.IsAsciiDigit(id[0]) || !char.IsAsciiDigit(id[1]))
            return Bad(PartyIdKind.Invalid, "Идентификаторът трябва да започва с двуцифрен тип (10–16), напр. 10 + ЕИК.",
                "The identifier must start with a two-digit type (10–16), e.g. 10 + EIK.");

        var body = id[2..];
        switch (id[..2])
        {
            case "10":
                if (body.StartsWith("BG", StringComparison.OrdinalIgnoreCase))
                    return Bad(PartyIdKind.BulgarianEik, "След тип 10 се посочва само ЕИК, без префикс „BG“ (напр. 10123456789).",
                        "Type 10 is followed by the EIK only, without the \"BG\" prefix (e.g. 10123456789).");
                if (!body.All(char.IsAsciiDigit) || body.Length is not (9 or 13))
                    return Bad(PartyIdKind.BulgarianEik, "ЕИК след тип 10 трябва да е 9 или 13 цифри.", "The EIK after type 10 must have 9 or 13 digits.");
                return Eik.IsValid(body)
                    ? new(PartyIdKind.BulgarianEik, true, null, null)
                    : new(PartyIdKind.BulgarianEik, true, "Контролната цифра на ЕИК не съвпада — проверете номера.",
                        "The EIK check digit does not match — please verify the number.", ChecksumWarning: true);
            case "11":
            {
                if (body.Length < 4 || !CountryThenCode.IsMatch(body))
                    return Bad(PartyIdKind.EuVat, "Тип 11: код на държава (2 букви) + ДДС номер, напр. 11EL123456789.",
                        "Type 11: country code (2 letters) + VAT number, e.g. 11EL123456789.");
                var cc = body[..2];
                if (cc == "BG")
                    return Bad(PartyIdKind.EuVat, "Тип 11 е за държави членки, различни от България. За български лица използвайте 10 + ЕИК.",
                        "Type 11 is for EU member states other than Bulgaria. Use 10 + EIK for Bulgarian parties.");
                if (cc == "GR")
                    return Bad(PartyIdKind.EuVat, "За Гърция ДДС префиксът е „EL“, не „GR“.", "Greece uses the VAT prefix \"EL\", not \"GR\".");
                if (!EuVatPrefixes.Contains(cc))
                    return Bad(PartyIdKind.EuVat, $"„{cc}“ не е държава членка на ЕС. За трети държави използвайте тип 12.",
                        $"\"{cc}\" is not an EU member state. Use type 12 for non-EU countries.");
                return new(PartyIdKind.EuVat, true, null, null);
            }
            case "12":
            case "14":
            {
                var kind = id[..2] == "12" ? PartyIdKind.ForeignId : PartyIdKind.InternalWithCountry;
                if (body.Length < 3 || !CountryThenCode.IsMatch(body))
                    return Bad(kind, $"Тип {id[..2]}: код на държава (2 букви) + код, напр. {id[..2]}TR123005284.",
                        $"Type {id[..2]}: country code (2 letters) + code, e.g. {id[..2]}TR123005284.");
                if (kind == PartyIdKind.ForeignId && (body[..2] == "BG" || EuVatPrefixes.Contains(body[..2])))
                    return Bad(kind, "Тип 12 е за лица извън България и ЕС. За ЕС използвайте тип 11.",
                        "Type 12 is for parties outside Bulgaria and the EU. Use type 11 for EU parties.");
                return new(kind, true, null, null);
            }
            case "13":
                if (body.Length != 10 || !body.All(char.IsAsciiDigit))
                    return Bad(PartyIdKind.PersonalNumber, "Тип 13 + ЕГН/ЛНЧ (10 цифри).", "Type 13 + EGN/LNC (10 digits).");
                return Egn.IsValid(body) || Egn.IsValidLnc(body)
                    ? new(PartyIdKind.PersonalNumber, true, null, null)
                    : new(PartyIdKind.PersonalNumber, true, "Контролната цифра на ЕГН/ЛНЧ не съвпада — проверете номера.",
                        "The EGN/LNC check digit does not match — please verify the number.", ChecksumWarning: true);
            case "15":
                return new(PartyIdKind.Internal, true, null, null);
            case "16":
                return body.StartsWith("307", StringComparison.Ordinal)
                    ? new(PartyIdKind.NraNumber, true, null, null)
                    : Bad(PartyIdKind.NraNumber, "Тип 16 се следва от служебен номер от НАП, започващ с 307.",
                        "Type 16 is followed by an NRA official number starting with 307.");
            default:
                return Bad(PartyIdKind.Invalid, "Неизвестен тип на идентификатора — допустими са 10, 11, 12, 13, 14, 15, 16.",
                    "Unknown identifier type — allowed are 10, 11, 12, 13, 14, 15, 16.");
        }

        static PartyIdCheck Bad(PartyIdKind k, string bg, string en) => new(k, false, bg, en);
    }
}
