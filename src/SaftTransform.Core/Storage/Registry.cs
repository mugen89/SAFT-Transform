using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Sources;

namespace SaftTransform.Core.Storage;

/// <summary>
/// A counterparty in the register shared by all clients: who it is (EIK, VAT number, registration number, names) and
/// its address. A client's party without a country or city gets them from here, so each counterparty is filled in once
/// for the whole office, and corrections made in the register reach every client.
/// </summary>
public sealed class RegistryEntry
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>EIK / BULSTAT, or the foreign registration number.</summary>
    public string Registration { get; set; } = "";
    /// <summary>VAT number with the country prefix (EL for Greece).</summary>
    public string Vat { get; set; } = "";
    /// <summary>ISO 3166-1 alpha-2 (BG, RO …).</summary>
    public string Country { get; set; } = "";
    public string City { get; set; } = "";
    public string Street { get; set; } = "";
    public string PostalCode { get; set; } = "";
    /// <summary>Where the address comes from: one of <see cref="RegistrySources"/>.</summary>
    public string Source { get; set; } = "";
    /// <summary>Confirmed by a person in the register or by an official source.</summary>
    public bool Verified { get; set; }
    /// <summary>Last look-up in an official source (UTC); default = never.</summary>
    public DateTime CheckedUtc { get; set; }
    /// <summary>What VIES said at the last look-up: one of <see cref="ViesResults"/>; empty = never asked.</summary>
    public string ViesResult { get; set; } = "";
    /// <summary>The client whose data first gave the address (source <see cref="RegistrySources.Client"/>).</summary>
    public long? OriginClientId { get; set; }
    public string Notes { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }

    /// <summary>Clients with a party linked to the entry (filled when the register is listed).</summary>
    public int ClientCount { get; set; }

    public bool HasAddress => Country.Trim().Length > 0 && City.Trim().Length > 0;

    public RegistryEntry Copy() => (RegistryEntry)MemberwiseClone();

    public override string ToString() => Name;
}

/// <summary>Values of <see cref="RegistryEntry.Source"/>.</summary>
public static class RegistrySources
{
    /// <summary>Learned from a client's party data (Mapping, the parties workbook, the counterparties form).</summary>
    public const string Client = "client";
    /// <summary>Entered or corrected in the register itself.</summary>
    public const string User = "user";
    /// <summary>The EU VAT information exchange system (VIES).</summary>
    public const string Vies = "vies";
}

/// <summary>Values of <see cref="RegistryEntry.ViesResult"/>.</summary>
public static class ViesResults
{
    /// <summary>A valid VAT number.</summary>
    public const string Valid = "valid";
    /// <summary>Not a valid VAT number.</summary>
    public const string Invalid = "invalid";
    /// <summary>A Bulgarian company asked about by "BG" + its EIK: not registered for VAT.</summary>
    public const string NotVatRegistered = "not-vat";
}

/// <summary>How a register entry is found: kinds of identity keys.</summary>
public static class RegistryKinds
{
    /// <summary>Bulgarian EIK / BULSTAT (9 or 13 digits, valid check digit).</summary>
    public const string Eik = "eik";
    /// <summary>VAT number with its country prefix ("DE123456789", "EL…").</summary>
    public const string Vat = "vat";
    /// <summary>Any other registration number as written (upper case, no spaces); it does not say the country.</summary>
    public const string Reg = "reg";
    /// <summary>A name, folded with <see cref="SourceText.NameKey"/>.</summary>
    public const string Name = "name";

    public static bool IsStrong(string kind) => kind is Eik or Vat;
}

/// <summary>How sure a match between a client's party and a register entry is.</summary>
public enum MatchStrength
{
    None,
    /// <summary>Only the name is the same: offered as a suggestion, never applied by itself.</summary>
    Weak,
    /// <summary>The same registration number and the same country or name.</summary>
    Medium,
    /// <summary>The same EIK or VAT number, or the entry the party is linked to.</summary>
    Strong,
}

public sealed record RegistryMatch(RegistryEntry Entry, MatchStrength Strength, string How);

/// <summary>What filling a client's parties from the register did.</summary>
public sealed class RegistryFillResult
{
    /// <summary>Parties that got a country, city, street or postal code from the register.</summary>
    public List<PartyRecord> Filled { get; } = new();
    /// <summary>Parties whose country differs from the register's (left as they are).</summary>
    public List<(PartyRecord Party, RegistryEntry Entry)> Conflicts { get; } = new();
}

/// <summary>
/// The identity keys of a party, strongest first. Natural persons (EGN / LNC, or a BG VAT number built on one) get no
/// keys: their data stays with the client and never goes into the shared register.
/// </summary>
public sealed class PartyIdentity
{
    private PartyIdentity() { }

    /// <summary>A natural person identified by EGN or LNC.</summary>
    public bool IsPerson { get; private init; }

    public IReadOnlyList<(string Kind, string Key)> Keys { get; private init; } = Array.Empty<(string, string)>();

    /// <summary>The country the VAT number proves (its prefix; EL → GR, XI → GB), when it is an EU VAT number.</summary>
    public string? ProvenCountry { get; private init; }

    public string NameKey { get; private init; } = "";

    public IEnumerable<(string Kind, string Key)> StrongKeys => Keys.Where(k => RegistryKinds.IsStrong(k.Kind));

    /// <summary>The numbers a medium match looks for: registration numbers and EIKs not backed by a BG VAT number or country.</summary>
    public IEnumerable<string> Numbers => Keys.Where(k => k.Kind == RegistryKinds.Reg).Select(k => k.Key);

    /// <summary>An EIK, a VAT number or a registration number: the party is more than a name.</summary>
    public bool HasNumbers => Keys.Any(k => k.Kind != RegistryKinds.Name);

    public static PartyIdentity Of(PartyRecord p) => Of(p.Name, p.Registration, p.Vat, p.Country);

    public static PartyIdentity Of(RegistryEntry e) => Of(e.Name, e.Registration, e.Vat, e.Country);

    /// <summary>
    /// The keys of a party. An EIK counts as one (strong) only when the party is Bulgarian (country BG or a BG VAT number):
    /// a foreign 9-digit number passes the EIK check digit about once in eleven, so without that it is only a registration
    /// number. A registration number equal to the body of the VAT number adds nothing.
    /// </summary>
    public static PartyIdentity Of(string? name, string? registration, string? vat, string? country)
    {
        var keys = new List<(string Kind, string Key)>();
        void Key(string kind, string key)
        {
            if (key.Length > 0 && !keys.Contains((kind, key))) keys.Add((kind, key));
        }

        var nameKey = SourceText.NameKey(name);
        var cty = (country ?? "").Trim().ToUpperInvariant();
        var v = Clean(vat, vatNumber: true);
        var reg = Clean(registration, vatNumber: false);
        string? proven = null;
        string? vatBody = null;
        var foreignVat = false;

        if (v.Length > 2 && char.IsAsciiLetter(v[0]) && char.IsAsciiLetter(v[1]) && !IsPlaceholder(v[2..]))
        {
            var prefix = v[..2] == "GR" ? "EL" : v[..2];
            vatBody = v[2..];
            if (prefix == "BG")
            {
                if (vatBody.Length == 10 && vatBody.All(char.IsAsciiDigit) && (Egn.IsValid(vatBody) || Egn.IsValidLnc(vatBody)))
                    return Person(nameKey);
                if (Eik.IsValid(vatBody))
                {
                    Key(RegistryKinds.Eik, vatBody);
                    Key(RegistryKinds.Vat, "BG" + vatBody);
                }
                else Key(RegistryKinds.Vat, "BG" + vatBody);
                proven = "BG";
            }
            else
            {
                Key(RegistryKinds.Vat, prefix + vatBody);
                foreignVat = true;
                if (PartyId.EuVatPrefixes.Contains(prefix)) proven = prefix switch { "EL" => "GR", "XI" => "GB", _ => prefix };
            }
        }
        else if (v.Length > 0 && v.All(char.IsAsciiDigit) && !IsPlaceholder(v))
        {
            // A VAT number without its prefix: only a number.
            vatBody = v;
            Key(RegistryKinds.Reg, v);
        }

        var sameAsVat = vatBody is not null && (reg == vatBody || Clean(reg, vatNumber: true) == v || Clean(reg, vatNumber: true) == "EL" + vatBody);
        if (reg.Length > 0 && !IsPlaceholder(reg) && !sameAsVat)
        {
            var bulgarian = proven == "BG" || cty == "BG";
            if (reg.All(char.IsAsciiDigit))
            {
                if (reg.Length == 10 && (cty is "" or "BG") && !foreignVat && (Egn.IsValid(reg) || Egn.IsValidLnc(reg)))
                    return Person(nameKey);
                if (bulgarian && !foreignVat && Eik.IsValid(reg))
                {
                    Key(RegistryKinds.Eik, reg);
                    // A branch (13 digits) has the VAT number of its company: that key belongs to the company's entry.
                    if (reg.Length == 13) keys.Remove((RegistryKinds.Vat, "BG" + reg[..9]));
                }
                else Key(RegistryKinds.Reg, reg);
            }
            else if (reg.Length > 2 && char.IsAsciiLetter(reg[0]) && char.IsAsciiLetter(reg[1]) &&
                     PartyId.EuVatPrefixes.Contains(reg[..2] == "GR" ? "EL" : reg[..2]) && reg[2..].Any(char.IsAsciiDigit))
                Key(RegistryKinds.Vat, (reg[..2] == "GR" ? "EL" : reg[..2]) + Clean(reg[2..], vatNumber: true));
            else Key(RegistryKinds.Reg, reg);
        }

        if (nameKey.Length >= 3) Key(RegistryKinds.Name, nameKey);
        return new PartyIdentity { Keys = keys, ProvenCountry = proven, NameKey = nameKey };
    }

    private static PartyIdentity Person(string nameKey) => new() { IsPerson = true, NameKey = nameKey };

    private static string Clean(string? s, bool vatNumber)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.Trim().ToUpperInvariant().Replace(" ", "").Replace(" ", "");
        return vatNumber ? t.Replace(".", "").Replace("-", "") : t;
    }

    /// <summary>"0", "1111111111", "BG000000000" and the program's 999…9 + number identify nobody.</summary>
    public static bool IsPlaceholder(string s) =>
        s.Length == 0 || (s.All(char.IsAsciiDigit) && s.Distinct().Count() == 1) || s.StartsWith("999999999999999", StringComparison.Ordinal);
}

/// <summary>The register in memory: entries and their keys, with the matching rules.</summary>
public sealed class RegistryIndex
{
    private readonly Dictionary<long, RegistryEntry> _entries = new();
    private readonly Dictionary<(string Kind, string Key), List<long>> _byKey = new();
    private readonly Dictionary<long, List<(string Kind, string Key)>> _keysOf = new();

    public RegistryIndex(IEnumerable<RegistryEntry> entries, IEnumerable<(string Kind, string Key, long Id)> keys)
    {
        foreach (var e in entries) _entries[e.Id] = e;
        foreach (var (kind, key, id) in keys)
            if (_entries.ContainsKey(id)) AddKey(kind, key, id);
    }

    public IEnumerable<RegistryEntry> Entries => _entries.Values;

    public int Count => _entries.Count;

    public RegistryEntry? Entry(long id) => _entries.GetValueOrDefault(id);

    public IReadOnlyList<(string Kind, string Key)> KeysOf(long id) =>
        _keysOf.TryGetValue(id, out var k) ? k : Array.Empty<(string, string)>();

    /// <summary>The entry that already has this strong key (EIK / VAT number), if any.</summary>
    public long? Owner(string kind, string key) =>
        RegistryKinds.IsStrong(kind) && _byKey.TryGetValue((kind, key), out var ids) && ids.Count > 0 ? ids[0] : null;

    internal void Add(RegistryEntry e) => _entries[e.Id] = e;

    internal bool AddKey(string kind, string key, long id)
    {
        if (!_byKey.TryGetValue((kind, key), out var ids)) _byKey[(kind, key)] = ids = new List<long>();
        if (ids.Contains(id)) return false;
        ids.Add(id);
        if (!_keysOf.TryGetValue(id, out var list)) _keysOf[id] = list = new List<(string, string)>();
        list.Add((kind, key));
        return true;
    }

    internal void Remove(long id)
    {
        _entries.Remove(id);
        if (!_keysOf.Remove(id, out var keys)) return;
        foreach (var k in keys)
            if (_byKey.TryGetValue(k, out var ids)) ids.Remove(id);
    }

    private IEnumerable<RegistryEntry> With(string kind, string key) =>
        _byKey.TryGetValue((kind, key), out var ids) ? ids.Select(i => _entries[i]) : Enumerable.Empty<RegistryEntry>();

    /// <summary>The entry has strong keys and none of them is the party's (another company with the same name or number).</summary>
    private bool Conflicts(RegistryEntry e, PartyIdentity id)
    {
        var mine = id.StrongKeys.ToList();
        if (mine.Count == 0) return false;
        var theirs = KeysOf(e.Id).Where(k => RegistryKinds.IsStrong(k.Kind)).ToList();
        return theirs.Count > 0 && !theirs.Intersect(mine).Any();
    }

    private bool HasName(RegistryEntry e, string nameKey) => nameKey.Length > 0 && KeysOf(e.Id).Contains((RegistryKinds.Name, nameKey));

    private static bool CountryDiffers(RegistryEntry e, string country) =>
        country.Length > 0 && e.Country.Trim().Length > 0 && !string.Equals(e.Country.Trim(), country, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The register entry of a party: the entry it is linked to; else by EIK or VAT number (strong); else by registration
    /// number with the same country or name (medium); else, when <paramref name="allowWeak"/>, by name alone (weak, only
    /// when all entries with that name agree on the country and city). Natural persons are never matched.
    /// </summary>
    public RegistryMatch? Match(PartyRecord p, bool allowWeak)
    {
        var id = PartyIdentity.Of(p);
        if (id.IsPerson) return null;
        var country = p.Country.Trim().ToUpperInvariant();
        if (country.Length == 0 && id.ProvenCountry is { } proven) country = proven;

        if (p.RegistryId is { } linked && _entries.TryGetValue(linked, out var l) && !Conflicts(l, id))
            return new RegistryMatch(l, MatchStrength.Strong, "link");

        foreach (var (kind, key) in id.StrongKeys)
            if (With(kind, key).FirstOrDefault() is { } e)
                return new RegistryMatch(e, MatchStrength.Strong, kind);

        foreach (var number in id.Numbers)
        {
            var candidates = With(RegistryKinds.Reg, number).Concat(With(RegistryKinds.Eik, number)).Distinct()
                .Where(e => !Conflicts(e, id) && !CountryDiffers(e, country))
                .Where(e => (country.Length > 0 && e.Country.Trim().Equals(country, StringComparison.OrdinalIgnoreCase)) || HasName(e, id.NameKey))
                .ToList();
            if (candidates.Count == 1) return new RegistryMatch(candidates[0], MatchStrength.Medium, RegistryKinds.Reg);
        }

        if (!allowWeak || id.NameKey.Length < 3) return null;
        var named = With(RegistryKinds.Name, id.NameKey).Where(e => !Conflicts(e, id) && !CountryDiffers(e, country)).ToList();
        if (named.Count == 0) return null;
        var first = named[0];
        bool Same(RegistryEntry e) =>
            string.Equals(e.Country.Trim(), first.Country.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.City.Trim(), first.City.Trim(), StringComparison.OrdinalIgnoreCase);
        return named.All(Same) ? new RegistryMatch(named.OrderByDescending(e => e.HasAddress).First(), MatchStrength.Weak, RegistryKinds.Name) : null;
    }

    /// <summary>
    /// Copies the register's address into the empty fields of a party: the country, the city, and the street and postal
    /// code when the party has no city or the same one. Returns false (nothing changed) when the countries differ.
    /// </summary>
    public static bool FillParty(PartyRecord p, RegistryEntry e, out bool conflict)
    {
        conflict = p.Country.Trim().Length > 0 && e.Country.Trim().Length > 0 &&
                   !string.Equals(p.Country.Trim(), e.Country.Trim(), StringComparison.OrdinalIgnoreCase);
        if (conflict) return false;
        var changed = false;
        var sameCity = p.City.Trim().Length == 0 || string.Equals(p.City.Trim(), e.City.Trim(), StringComparison.OrdinalIgnoreCase);
        if (p.Country.Trim().Length == 0 && e.Country.Trim().Length > 0) { p.Country = e.Country.Trim().ToUpperInvariant(); changed = true; }
        if (p.City.Trim().Length == 0 && e.City.Trim().Length > 0) { p.City = e.City.Trim(); changed = true; }
        if (sameCity && p.Street.Trim().Length == 0 && e.Street.Trim().Length > 0) { p.Street = e.Street.Trim(); changed = true; }
        if (sameCity && p.PostalCode.Trim().Length == 0 && e.PostalCode.Trim().Length > 0) { p.PostalCode = e.PostalCode.Trim(); changed = true; }
        return changed;
    }
}
