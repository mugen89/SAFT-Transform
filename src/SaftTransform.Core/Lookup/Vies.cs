using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Storage;

namespace SaftTransform.Core.Lookup;

/// <summary>An address VIES returned, split into the SAF-T fields (best effort: the user checks it).</summary>
public sealed record ViesAddress(string City, string Street, string PostalCode);

/// <summary>What VIES answered for one VAT number.</summary>
public sealed class ViesResult
{
    /// <summary>VIES country code (EL for Greece, XI for Northern Ireland).</summary>
    public string CountryCode { get; init; } = "";
    public string VatNumber { get; init; } = "";
    public bool Valid { get; init; }
    /// <summary>Why the number could not be checked (MS_UNAVAILABLE, TIMEOUT, NETWORK …); null when VIES answered.</summary>
    public string? Error { get; init; }
    /// <summary>The name VIES gave; empty when the country does not disclose it ("---").</summary>
    public string Name { get; init; } = "";
    /// <summary>The address as VIES gave it; empty when the country does not disclose it (Germany and Spain never do).</summary>
    public string Address { get; init; } = "";
    public DateTime RequestDateUtc { get; init; }
    public ViesAddress? Parsed { get; init; }

    public bool Answered => Error is null;

    /// <summary>ISO country of the number (EL → GR, XI → GB).</summary>
    public string Country => CountryCode switch { "EL" => "GR", "XI" => "GB", _ => CountryCode };
}

/// <summary>
/// The EU VAT information exchange system (VIES) of the European Commission: checks a VAT number and, where the member
/// state discloses them, returns the name and address. Documented REST endpoint, no key. Used only when the user asks,
/// one number at a time; the service blocks addresses that check the same number more than once a day.
/// </summary>
public sealed class ViesClient : IDisposable
{
    public static readonly Uri BaseUri = new("https://ec.europa.eu/taxation_customs/vies/rest-api/");

    private readonly HttpClient _http;
    private readonly bool _testService;

    /// <param name="handler">For tests: answers instead of the network.</param>
    /// <param name="testService">Use VIES's test service (numbers 100 = valid, 200 = invalid, 300 = unavailable …).</param>
    public ViesClient(HttpMessageHandler? handler = null, bool testService = false)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = BaseUri;
        _http.Timeout = TimeSpan.FromSeconds(40);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SAF-T-Transform");
        _testService = testService;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>VIES country code and number of an EU VAT number ("EL", "123456789"); null when it is not one.</summary>
    public static (string Country, string Number)? Split(string? vat)
    {
        var v = new string((vat ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (v.Length < 4 || !char.IsAsciiLetter(v[0]) || !char.IsAsciiLetter(v[1])) return null;
        var prefix = v[..2] == "GR" ? "EL" : v[..2];
        if (prefix != "BG" && !PartyId.EuVatPrefixes.Contains(prefix)) return null;
        var number = v[2..];
        return number.Any(char.IsAsciiDigit) ? (prefix, number) : null;
    }

    public async Task<ViesResult> CheckAsync(string countryCode, string vatNumber, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { countryCode, vatNumber });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.PostAsync(_testService ? "check-vat-test-service" : "check-vat-number", content, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return Parse(countryCode, vatNumber, (int)response.StatusCode, text);
        }
        catch (HttpRequestException ex)
        {
            return Failed(countryCode, vatNumber, "NETWORK", ex.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed(countryCode, vatNumber, "TIMEOUT", null);
        }
    }

    /// <summary>Reads VIES's answer. Errors come with HTTP 200 too ("actionSucceed": false, "errorWrappers": [{ "error": … }]).</summary>
    public static ViesResult Parse(string countryCode, string vatNumber, int status, string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return Failed(countryCode, vatNumber, status == 200 ? "BAD_ANSWER" : $"HTTP_{status}", null);
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Failed(countryCode, vatNumber, "BAD_ANSWER", null);
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            bool? Bool(string name) => root.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

            string? error = null;
            if (root.TryGetProperty("errorWrappers", out var wrappers) && wrappers.ValueKind == JsonValueKind.Array)
                foreach (var w in wrappers.EnumerateArray())
                    if (w.ValueKind == JsonValueKind.Object && w.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                    {
                        error = e.GetString();
                        break;
                    }
            if (error is null && Bool("actionSucceed") == false) error = "FAILED";
            if (error is null && Str("userError") is { } userError && userError != "VALID" && userError != "INVALID") error = userError;
            if (error is null && status != 200) error = $"HTTP_{status}";
            if (error is not null) return Failed(countryCode, vatNumber, error, Str("message"));

            var valid = Bool("valid") ?? Bool("isValid") ?? false;
            var name = Disclosed(Str("name"));
            var address = Disclosed(Str("address"));
            var date = DateTime.TryParse(Str("requestDate"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                ? d : DateTime.UtcNow;
            return new ViesResult
            {
                CountryCode = countryCode, VatNumber = vatNumber, Valid = valid, Name = name, Address = address, RequestDateUtc = date,
                Parsed = valid && address.Length > 0 ? ViesAddressParser.Parse(countryCode, address) : null,
            };
        }
    }

    /// <summary>"---" means the member state does not disclose the value.</summary>
    private static string Disclosed(string? s)
    {
        var t = (s ?? "").Trim();
        return t.Trim('-').Length == 0 ? "" : t;
    }

    private static ViesResult Failed(string countryCode, string vatNumber, string error, string? detail) => new()
    {
        CountryCode = countryCode, VatNumber = vatNumber, Error = error, Address = detail ?? "", RequestDateUtc = DateTime.UtcNow,
    };

    /// <summary>The reason in words, in Bulgarian and English.</summary>
    public static (string Bg, string En) Describe(string? error) => error switch
    {
        null => ("", ""),
        "INVALID_INPUT" => ("номерът не е във вид, който VIES приема", "the number is not in a form VIES accepts"),
        "SERVICE_UNAVAILABLE" or "MS_UNAVAILABLE" or "TIMEOUT" =>
            ("услугата на държавата не отговаря в момента — опитайте по-късно", "the member state's service is not answering — try later"),
        _ when error.Contains("MAX_CONCURRENT", StringComparison.Ordinal) =>
            ("VIES е претоварен — опитайте след малко", "VIES is busy — try again in a moment"),
        "VAT_BLOCKED" or "IP_BLOCKED" => ("VIES отказа заявката", "VIES refused the request"),
        "NETWORK" => ("няма връзка с VIES", "VIES cannot be reached"),
        _ => (error, error),
    };
}

/// <summary>
/// Splits a VIES address into city, street and postal code. Bulgarian answers are one line in capitals: street, then
/// "обл.ПРОВИНЦИЯ,", then "гр./с.СЕЛИЩЕ" and the 4-digit postal code. Most other countries give lines with
/// "postal code city" (or "city postal code") on the last one.
/// </summary>
public static class ViesAddressParser
{
    private static readonly Regex Settlement = new(
        @"(?:^|[\s,])(?:гр|с)\.\s*(?<name>[^,\d]+?)(?:\s+(?<pc>\d{4})\b|\s*(?=,|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TrailingBgPostcode = new(@"(?:^|[\s,])(?<pc>\d{4})\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex Region = new(@"(?:^|[\s,])(?:обл|общ)\.\s*[^,]*,?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant);

    private const string Postcode = @"(?:[A-Z]{1,2}-)?\d{2,3}[\d \-]*\d(?: ?[A-Z]{2}(?=\s|$))?";
    private static readonly Regex PostcodeFirst = new($@"^(?<pc>{Postcode})\s+(?<city>\p{{L}}.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex PostcodeLast = new($@"^(?<city>.*\p{{L}})[\s,]+(?<pc>{Postcode})$", RegexOptions.CultureInvariant);
    private static readonly Regex PostcodeOnly = new($@"^{Postcode}$", RegexOptions.CultureInvariant);
    private static readonly Regex CountryCode = new(@"^[A-Z]{2,3}$", RegexOptions.CultureInvariant);

    public static ViesAddress Parse(string viesCountry, string address)
    {
        var text = address.Replace("\r", "").Trim();
        return viesCountry == "BG" ? Bulgarian(text) : Other(text);
    }

    private static ViesAddress Bulgarian(string text)
    {
        var line = Spaces.Replace(text, " ").Trim();
        string city = "", pc = "";
        var settlements = Settlement.Matches(line);
        if (settlements.Count > 0)
        {
            var m = settlements[^1];
            city = Capitalize(m.Groups["name"].Value.Trim());
            pc = m.Groups["pc"].Value;
            line = line[..m.Index] + " " + line[(m.Index + m.Length)..];
        }
        if (pc.Length == 0 && TrailingBgPostcode.Match(line) is { Success: true } p)
        {
            pc = p.Groups["pc"].Value;
            line = line[..p.Index];
        }
        line = Region.Replace(line, " ");
        return new ViesAddress(city, Capitalize(Spaces.Replace(line, " ").Trim(' ', ',')), pc);
    }

    private static ViesAddress Other(string text)
    {
        var parts = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (parts.Count == 1) parts = parts[0].Split(',').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        // A last part that is only a country code ("UK", "DE") says nothing new.
        if (parts.Count > 1 && CountryCode.IsMatch(parts[^1])) parts.RemoveAt(parts.Count - 1);
        if (parts.Count == 0) return new ViesAddress("", "", "");

        string city, pc = "";
        var last = parts[^1];
        var streetParts = parts.Count - 1;
        if (PostcodeFirst.Match(last) is { Success: true } a)
        {
            city = a.Groups["city"].Value;
            pc = a.Groups["pc"].Value;
        }
        else if (PostcodeLast.Match(last) is { Success: true } b)
        {
            city = b.Groups["city"].Value;
            pc = b.Groups["pc"].Value;
        }
        else if (parts.Count > 1 && PostcodeOnly.IsMatch(last))
        {
            // "Rīga" / "LV-1050": the postal code on a line of its own after the city.
            pc = last;
            city = parts[^2];
            streetParts = parts.Count - 2;
        }
        else city = last;
        var street = string.Join(", ", parts.Take(streetParts));
        return new ViesAddress(Capitalize(city.Trim(' ', ',')), Capitalize(street), pc.Trim());
    }

    /// <summary>Words written in capitals get a capital first letter only ("ПЛОВДИВ" → "Пловдив"); short ones ("УЛ", "№5А") stay.</summary>
    public static string Capitalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        var word = new StringBuilder();
        void Flush()
        {
            if (word.Length == 0) return;
            var w = word.ToString();
            var letters = w.Count(char.IsLetter);
            sb.Append(letters >= 3 && w.Where(char.IsLetter).All(char.IsUpper)
                ? char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()
                : w);
            word.Clear();
        }
        foreach (var ch in s)
        {
            if (char.IsLetter(ch)) word.Append(ch);
            else
            {
                Flush();
                sb.Append(ch);
            }
        }
        Flush();
        return sb.ToString();
    }
}

/// <summary>What a VIES answer did to a register entry.</summary>
public enum ViesOutcome
{
    /// <summary>The entry got its city (and street, postal code) from VIES.</summary>
    Filled,
    /// <summary>VIES agrees with the entry (missing street or postal code may have been added).</summary>
    Same,
    /// <summary>VIES gives another city: kept in the notes for the user to decide, the entry is not changed.</summary>
    Differs,
    /// <summary>The number is valid but the country does not disclose the address (Germany, Spain …).</summary>
    NoAddress,
    /// <summary>VIES says the number is not a valid VAT number.</summary>
    Invalid,
    /// <summary>A Bulgarian company asked about by "BG" + its EIK (it has no VAT number) is not registered for VAT.</summary>
    NotVatRegistered,
    /// <summary>The number could not be checked (see <see cref="ViesResult.Error"/>).</summary>
    Failed,
}

public static class ViesLookup
{
    /// <summary>An entry checked less than a day ago is not checked again (VIES blocks repeated checks of a number).</summary>
    public static bool CheckedRecently(RegistryEntry e, DateTime nowUtc) => e.CheckedUtc != default && nowUtc - e.CheckedUtc < TimeSpan.FromHours(24);

    /// <summary>
    /// What VIES is asked about an entry: its EU VAT number; for a Bulgarian company with an EIK and no VAT number,
    /// "BG" + the EIK, which is its VAT number when it is registered for VAT. Null when there is nothing to ask (no number,
    /// a VAT number from outside the EU, a 13-digit EIK of a branch, or a number that is not shown to be Bulgarian).
    /// </summary>
    public static (string Country, string Number)? Target(RegistryEntry e)
    {
        if (ViesClient.Split(e.Vat) is { } vat) return vat;
        if (e.Vat.Trim().Length > 0) return null;
        var reg = e.Registration.Trim();
        if (reg.Length != 9 || !Eik.IsValid(reg)) return null;
        var country = e.Country.Trim().ToUpperInvariant();
        var bulgarian = country == "BG" || (country.Length == 0 && CountryHints.Suggest(e.Name, e.Registration, e.Vat)?.Country == "BG");
        return bulgarian ? ("BG", reg) : null;
    }

    /// <summary>
    /// Takes VIES's answer into a register entry: the address fills the entry's empty city, street and postal code (a city
    /// that differs from the entry's is only noted), the check date and source are recorded, and VIES's own text is kept
    /// in the notes. Save the entry afterwards (<see cref="ClientDb.SaveRegistryEntry"/>) so linked parties get it.
    /// </summary>
    public static ViesOutcome Apply(RegistryEntry e, ViesResult r)
    {
        if (!r.Answered) return ViesOutcome.Failed;
        e.CheckedUtc = r.RequestDateUtc == default ? DateTime.UtcNow : r.RequestDateUtc;
        var day = e.CheckedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!r.Valid)
        {
            // Asked by "BG" + the EIK (the entry has no VAT number): the company is not registered for VAT, no fault of the entry.
            if (e.Vat.Trim().Length == 0 && r.CountryCode == "BG" && r.VatNumber == e.Registration.Trim())
            {
                Note(e, $"VIES {day}: BG{r.VatNumber} — не е регистрирана по ДДС / not registered for VAT");
                e.ViesResult = ViesResults.NotVatRegistered;
                return ViesOutcome.NotVatRegistered;
            }
            Note(e, $"VIES {day}: невалиден ДДС номер / not a valid VAT number");
            e.ViesResult = ViesResults.Invalid;
            return ViesOutcome.Invalid;
        }
        e.ViesResult = ViesResults.Valid;
        if (e.Name.Trim().Length == 0 && r.Name.Length > 0) e.Name = r.Name;
        if (e.Country.Trim().Length == 0) e.Country = r.Country;
        if (r.Parsed is not { } a || a.City.Length == 0)
        {
            Note(e, r.Address.Length > 0 ? $"VIES {day}: {Flat(r.Address)}" : $"VIES {day}: валиден, без адрес / valid, no address");
            return ViesOutcome.NoAddress;
        }
        Note(e, $"VIES {day}: {Flat(r.Address)}");
        if (!string.Equals(e.Country.Trim(), r.Country, StringComparison.OrdinalIgnoreCase)) return ViesOutcome.Differs;
        var city = e.City.Trim();
        if (city.Length > 0 && !string.Equals(city, a.City, StringComparison.OrdinalIgnoreCase)) return ViesOutcome.Differs;
        var filled = city.Length == 0;
        if (filled) e.City = a.City;
        if (e.Street.Trim().Length == 0 && a.Street.Length > 0) e.Street = a.Street;
        if (e.PostalCode.Trim().Length == 0 && a.PostalCode.Length > 0) e.PostalCode = a.PostalCode;
        e.Verified = true;
        if (filled) e.Source = RegistrySources.Vies;
        return filled ? ViesOutcome.Filled : ViesOutcome.Same;
    }

    private static string Flat(string address) => string.Join(", ", address.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

    /// <summary>Keeps one "VIES …" line in the notes: the newest.</summary>
    private static void Note(RegistryEntry e, string line)
    {
        var lines = (e.Notes ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0 && !l.StartsWith("VIES ", StringComparison.Ordinal)).ToList();
        lines.Insert(0, line);
        e.Notes = string.Join("\n", lines);
    }
}
