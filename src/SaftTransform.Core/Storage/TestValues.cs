using System.Text.RegularExpressions;

namespace SaftTransform.Core.Storage;

/// <summary>
/// The country and city the red test buttons put into parties, so a month can be built and checked while the real
/// addresses are still missing. They are recorded in the party's notes ("[ТЕСТ държава=BG; град=ТЕСТ]") and count as
/// empty everywhere except in the XML: the shared register never learns them, the register's real data replaces them,
/// and the monthly file warns about them (SA-B-TEST). A field the user changes is no longer a test value.
/// </summary>
public static class TestValues
{
    /// <summary>The city the test button offers: plainly not a real one.</summary>
    public const string DefaultCity = "ТЕСТ";

    private const string CountryPart = "държава";
    private const string CityPart = "град";
    private static readonly Regex Marker = new(@"\[ТЕСТ(?<parts>[^\]]*)\]", RegexOptions.CultureInvariant);

    /// <summary>The values the test button put in (null where it put none).</summary>
    public static (string? Country, string? City) Recorded(string? notes)
    {
        var m = Marker.Match(notes ?? "");
        if (!m.Success) return (null, null);
        string? country = null, city = null;
        foreach (var part in m.Groups["parts"].Value.Split(';'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2 || kv[1].Trim().Length == 0) continue;
            if (kv[0].Trim() == CountryPart) country = kv[1].Trim();
            else if (kv[0].Trim() == CityPart) city = kv[1].Trim();
        }
        return (country, city);
    }

    private static bool Same(string value, string? recorded) =>
        recorded is not null && value.Trim().Length > 0 && string.Equals(value.Trim(), recorded, StringComparison.OrdinalIgnoreCase);

    /// <summary>The party's country is still the one the test button put in.</summary>
    public static bool IsTestCountry(PartyRecord p) => Same(p.Country, Recorded(p.Notes).Country);

    /// <summary>The party's city is still the one the test button put in.</summary>
    public static bool IsTestCity(PartyRecord p) => Same(p.City, Recorded(p.Notes).City);

    /// <summary>The party has a country or city put in by the test button.</summary>
    public static bool Has(PartyRecord p) => IsTestCountry(p) || IsTestCity(p);

    /// <summary>
    /// Puts the test values into the party's empty country and city (and into those that are test values already) and
    /// records them in the notes. False when the party has a real country and city (nothing changes).
    /// </summary>
    public static bool Fill(PartyRecord p, string country, string city)
    {
        country = country.Trim().ToUpperInvariant();
        city = Clean(city);
        var testCountry = IsTestCountry(p);
        var testCity = IsTestCity(p);
        var setCountry = country.Length > 0 && (p.Country.Trim().Length == 0 || testCountry);
        var setCity = city.Length > 0 && (p.City.Trim().Length == 0 || testCity);
        if (!setCountry && !setCity) return false;
        var keptCountry = testCountry ? p.Country.Trim() : null;
        var keptCity = testCity ? p.City.Trim() : null;
        if (setCountry) p.Country = country;
        if (setCity) p.City = city;
        Write(p, setCountry ? country : keptCountry, setCity ? city : keptCity);
        return true;
    }

    /// <summary>Empties the fields that still hold test values and removes the record from the notes. False when there was no record.</summary>
    public static bool Clear(PartyRecord p)
    {
        if (!Marker.IsMatch(p.Notes ?? "")) return false;
        if (IsTestCountry(p)) p.Country = "";
        if (IsTestCity(p)) p.City = "";
        Write(p, null, null);
        return true;
    }

    /// <summary>The party as the register sees it: a copy with the test values empty (the party itself when it has none).</summary>
    public static PartyRecord Real(PartyRecord p)
    {
        if (!Has(p)) return p;
        var q = p.Copy();
        if (IsTestCountry(p)) q.Country = "";
        if (IsTestCity(p)) q.City = "";
        return q;
    }

    /// <summary>
    /// Takes into the party the address found for <paramref name="real"/>, its copy without test values: what the copy
    /// has replaces the party's values, the test values not replaced stay, and the notes keep the record of those only.
    /// </summary>
    public static void Merge(PartyRecord p, PartyRecord real)
    {
        if (ReferenceEquals(p, real)) return;
        var (country, city) = Recorded(p.Notes);
        var keepCountry = IsTestCountry(p) && real.Country.Trim().Length == 0;
        var keepCity = IsTestCity(p) && real.City.Trim().Length == 0;
        if (real.Country.Trim().Length > 0) p.Country = real.Country;
        if (real.City.Trim().Length > 0) p.City = real.City;
        p.Street = real.Street;
        p.PostalCode = real.PostalCode;
        p.RegistryId = real.RegistryId;
        Write(p, keepCountry ? country : null, keepCity ? city : null);
    }

    /// <summary>Keeps the record in the notes in step with the values: a field the user changed is no longer recorded.</summary>
    public static void Tidy(PartyRecord p)
    {
        if (!Marker.IsMatch(p.Notes ?? "")) return;
        var (country, city) = Recorded(p.Notes);
        Write(p, IsTestCountry(p) ? country : null, IsTestCity(p) ? city : null);
    }

    private static void Write(PartyRecord p, string? country, string? city)
    {
        var had = Marker.IsMatch(p.Notes ?? "");
        if (!had && country is null && city is null) return;
        var notes = had ? Marker.Replace(p.Notes ?? "", "").Trim() : (p.Notes ?? "").Trim();
        if (country is null && city is null)
        {
            p.Notes = notes;
            return;
        }
        var parts = new List<string>();
        if (country is not null) parts.Add($"{CountryPart}={country}");
        if (city is not null) parts.Add($"{CityPart}={city}");
        var marker = $"[ТЕСТ {string.Join("; ", parts)}]";
        p.Notes = notes.Length == 0 ? marker : $"{marker} {notes}";
    }

    /// <summary>A city that fits the record: the signs the record uses are left out.</summary>
    private static string Clean(string city) => new string(city.Where(ch => ch is not (';' or '=' or '[' or ']')).ToArray()).Trim();
}
