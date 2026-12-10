using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SaftTransform.Core.Storage;

/// <summary>What saving an entry of the counterparty register did.</summary>
public sealed class RegistrySaveResult
{
    public long Id { get; set; }
    /// <summary>Client parties that took the new address (their field was empty or still the register's old value).</summary>
    public int PartiesUpdated { get; set; }
    /// <summary>EIKs / VAT numbers that already belong to another entry and were not added to this one.</summary>
    public List<string> TakenKeys { get; } = new();
}

/// <summary>What saving a client's parties did to the counterparty register.</summary>
public sealed class PartySaveResult
{
    /// <summary>Register entries that took a correction made by hand in a party (values they had learned from that client).</summary>
    public int RegistryCorrected { get; set; }
    /// <summary>Other parties that took such a correction: those that had the old value from the register (usually other clients').</summary>
    public int PartiesUpdated { get; set; }
    /// <summary>Parties with a value removed by hand that the register still has: the next fill from the register puts it back.</summary>
    public List<PartyRecord> ComesBack { get; } = new();
}

/// <summary>
/// The counterparty register shared by all clients (schema 2): entries, their identity keys, and the link from each
/// client party to its entry. Saving a party teaches the register what the party says (new entries, missing fields);
/// the register's own values are changed in the register, or by hand in a party of the client the register learned
/// them from, and such a change reaches the linked parties.
/// </summary>
public sealed partial class ClientDb
{
    private const string EntryColumns =
        "id, name, registration, vat, country, city, street, postal_code, source, verified, checked_utc, origin_client_id, notes, created_utc, updated_utc, vies_result";

    /// <summary>
    /// Schema 3: where each party's numbers and address came from, and what VIES said about each register entry. For the
    /// data already there: a number printed as the party's ID in the reports came from the reports; an address taken
    /// from an entry VIES filled came from VIES; the rest stays unknown.
    /// </summary>
    private static void AddSources(SqliteConnection c, SqliteTransaction tx)
    {
        Exec(c, """
            ALTER TABLE parties ADD COLUMN reg_source TEXT NOT NULL DEFAULT '';
            ALTER TABLE parties ADD COLUMN vat_source TEXT NOT NULL DEFAULT '';
            ALTER TABLE parties ADD COLUMN address_source TEXT NOT NULL DEFAULT '';
            ALTER TABLE registry ADD COLUMN vies_result TEXT NOT NULL DEFAULT '';
            UPDATE registry SET vies_result = CASE
                WHEN checked_utc = '' THEN ''
                WHEN notes LIKE '%не е регистрирана по ДДС%' THEN 'not-vat'
                WHEN notes LIKE '%невалиден ДДС номер%' THEN 'invalid'
                ELSE 'valid' END;
            UPDATE parties SET address_source = 'vies'
                WHERE trim(city) <> '' AND EXISTS (SELECT 1 FROM registry r WHERE r.id = parties.registry_id AND r.source = 'vies' AND trim(r.city) = trim(parties.city));
            """, tx);
        var printed = new List<(long Party, string Key)>();
        using (var cmd = Cmd(c, "SELECT party_id, key FROM party_keys WHERE kind = 'id'"))
        {
            cmd.Transaction = tx;
            using var r = cmd.ExecuteReader();
            while (r.Read()) printed.Add((r.GetInt64(0), r.GetString(1)));
        }
        var byParty = printed.ToLookup(k => k.Party, k => k.Key);
        var parties = new List<(long Id, string Registration, string Vat)>();
        using (var cmd = Cmd(c, "SELECT id, registration, vat FROM parties WHERE registration <> '' OR vat <> ''"))
        {
            cmd.Transaction = tx;
            using var r = cmd.ExecuteReader();
            while (r.Read()) parties.Add((r.GetInt64(0), r.GetString(1), r.GetString(2)));
        }
        foreach (var (id, registration, vat) in parties)
        {
            var keys = byParty[id].ToList();
            if (keys.Count == 0) continue;
            var reg = registration.Trim().Replace(" ", "").ToUpperInvariant();
            var v = vat.Trim().Replace(" ", "").ToUpperInvariant();
            var regFromReports = reg.Length > 0 && keys.Any(k => k == reg || (k.Length == reg.Length + 2 && k.EndsWith(reg, StringComparison.Ordinal)));
            var vatFromReports = v.Length > 0 && keys.Any(k => k == v);
            if (!regFromReports && !vatFromReports) continue;
            using var upd = Cmd(c, """
                UPDATE parties SET reg_source = CASE WHEN $r THEN 'reports' ELSE reg_source END, vat_source = CASE WHEN $v THEN 'reports' ELSE vat_source END
                WHERE id = $id
                """, ("$r", regFromReports ? 1 : 0), ("$v", vatFromReports ? 1 : 0), ("$id", id));
            upd.Transaction = tx;
            upd.ExecuteNonQuery();
        }
    }

    private static void CreateRegistry(SqliteConnection c, SqliteTransaction tx)
    {
        Exec(c, """
            CREATE TABLE registry (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL DEFAULT '',
                registration TEXT NOT NULL DEFAULT '',
                vat TEXT NOT NULL DEFAULT '',
                country TEXT NOT NULL DEFAULT '',
                city TEXT NOT NULL DEFAULT '',
                street TEXT NOT NULL DEFAULT '',
                postal_code TEXT NOT NULL DEFAULT '',
                source TEXT NOT NULL DEFAULT '',
                verified INTEGER NOT NULL DEFAULT 0,
                checked_utc TEXT NOT NULL DEFAULT '',
                origin_client_id INTEGER REFERENCES clients(id) ON DELETE SET NULL,
                notes TEXT NOT NULL DEFAULT '',
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL);
            CREATE TABLE registry_keys (
                kind TEXT NOT NULL,
                key TEXT NOT NULL,
                registry_id INTEGER NOT NULL REFERENCES registry(id) ON DELETE CASCADE,
                PRIMARY KEY (kind, key, registry_id));
            CREATE INDEX ix_registry_keys_entry ON registry_keys(registry_id);
            ALTER TABLE parties ADD COLUMN registry_id INTEGER REFERENCES registry(id) ON DELETE SET NULL;
            CREATE INDEX ix_parties_registry ON parties(registry_id);
            """, tx);
    }

    /// <summary>What the clients already know becomes the start of the register (entries and links; no client data changes).</summary>
    private static void StartRegistry(SqliteConnection c, SqliteTransaction tx)
    {
        var index = LoadIndex(c, tx);
        var clientIds = new List<long>();
        using (var cmd = Cmd(c, "SELECT id FROM clients ORDER BY id"))
        {
            cmd.Transaction = tx;
            using var r = cmd.ExecuteReader();
            while (r.Read()) clientIds.Add(r.GetInt64(0));
        }
        foreach (var clientId in clientIds)
            foreach (var p in Parties(c, tx, clientId))
                Learn(c, tx, index, clientId, p);
    }

    // ------------------------------------------------------------------ reading

    private static RegistryIndex LoadIndex(SqliteConnection c, SqliteTransaction? tx)
    {
        var entries = new List<RegistryEntry>();
        using (var cmd = Cmd(c, $"SELECT {EntryColumns} FROM registry"))
        {
            cmd.Transaction = tx;
            using var r = cmd.ExecuteReader();
            while (r.Read()) entries.Add(ReadEntry(r));
        }
        var keys = new List<(string, string, long)>();
        using (var cmd = Cmd(c, "SELECT kind, key, registry_id FROM registry_keys ORDER BY rowid"))
        {
            cmd.Transaction = tx;
            using var r = cmd.ExecuteReader();
            while (r.Read()) keys.Add((r.GetString(0), r.GetString(1), r.GetInt64(2)));
        }
        return new RegistryIndex(entries, keys);
    }

    private static RegistryEntry ReadEntry(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Name = r.GetString(1), Registration = r.GetString(2), Vat = r.GetString(3), Country = r.GetString(4), City = r.GetString(5),
        Street = r.GetString(6), PostalCode = r.GetString(7), Source = r.GetString(8), Verified = r.GetInt64(9) != 0,
        CheckedUtc = r.GetString(10).Length == 0 ? default : ParseUtc(r.GetString(10)), OriginClientId = r.IsDBNull(11) ? null : r.GetInt64(11),
        Notes = r.GetString(12), CreatedUtc = ParseUtc(r.GetString(13)), UpdatedUtc = ParseUtc(r.GetString(14)), ViesResult = r.GetString(15),
    };

    /// <summary>The whole register with its keys, for matching.</summary>
    public RegistryIndex Registry()
    {
        using var c = Open();
        return LoadIndex(c, null);
    }

    /// <summary>The register's entries by name, each with the number of clients linked to it.</summary>
    public List<RegistryEntry> RegistryEntries()
    {
        using var c = Open();
        var counts = new Dictionary<long, int>();
        using (var cmd = Cmd(c, "SELECT registry_id, COUNT(DISTINCT client_id) FROM parties WHERE registry_id IS NOT NULL GROUP BY registry_id"))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) counts[r.GetInt64(0)] = r.GetInt32(1);
        var list = LoadIndex(c, null).Entries.ToList();
        foreach (var e in list) e.ClientCount = counts.GetValueOrDefault(e.Id);
        return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The client parties linked to an entry, with their client's name.</summary>
    public List<(long ClientId, string ClientName, PartyRecord Party)> PartiesOfEntry(long registryId)
    {
        using var c = Open();
        using var cmd = Cmd(c, $"""
            SELECT p.client_id, cl.name, {PartyColumns("p.")} FROM parties p JOIN clients cl ON cl.id = p.client_id
            WHERE p.registry_id = $r ORDER BY cl.name COLLATE NOCASE
            """, ("$r", registryId));
        using var r = cmd.ExecuteReader();
        var list = new List<(long, string, PartyRecord)>();
        while (r.Read()) list.Add((r.GetInt64(0), r.GetString(1), ReadParty(r, 2)));
        return list;
    }

    /// <summary>
    /// The register entry of every party of the client: strong and medium matches, and with <paramref name="allowWeak"/>
    /// also entries found by name alone (suggestions).
    /// </summary>
    public Dictionary<long, RegistryMatch> RegistryMatches(long clientId, bool allowWeak)
    {
        using var c = Open();
        var index = LoadIndex(c, null);
        var result = new Dictionary<long, RegistryMatch>();
        foreach (var p in Parties(c, null, clientId))
            if (index.Match(p, allowWeak) is { } m) result[p.Id] = m;
        return result;
    }

    // ------------------------------------------------------------------ filling the clients' parties

    /// <summary>
    /// Gives the client's parties what the register knows: the empty country, city, street and postal code of every
    /// party with a strong or medium match (same EIK / VAT number, or registration number with the same country or name),
    /// and links the party to its entry. Values the client has are never changed.
    /// </summary>
    public RegistryFillResult FillFromRegistry(long clientId)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var index = LoadIndex(c, tx);
        var result = new RegistryFillResult();
        foreach (var p in Parties(c, tx, clientId))
        {
            // Test values (the red test buttons) count as empty: the register's data replaces them.
            var real = TestValues.Real(p);
            if (index.Match(real, allowWeak: false) is not { } m) continue;
            if (p.RegistryId != m.Entry.Id) Link(c, tx, p, m.Entry.Id);
            real.RegistryId = p.RegistryId;
            if (RegistryIndex.FillParty(real, m.Entry, out var conflict))
            {
                TestValues.Merge(p, real);
                UpdateAddress(c, tx, p, AddressSourceOf(m.Entry));
                result.Filled.Add(p);
            }
            else if (conflict && !real.HasAddress) result.Conflicts.Add((p, m.Entry));
        }
        tx.Commit();
        return result;
    }

    /// <summary>Takes the address of the given entries into the parties (accepted suggestions), links them, and teaches the register.</summary>
    public int AcceptRegistry(long clientId, IEnumerable<(long PartyId, long RegistryId)> choices)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var index = LoadIndex(c, tx);
        var parties = Parties(c, tx, clientId).ToDictionary(p => p.Id);
        var count = 0;
        foreach (var (partyId, registryId) in choices)
        {
            if (!parties.TryGetValue(partyId, out var p) || index.Entry(registryId) is not { } e) continue;
            var real = TestValues.Real(p);
            if (!RegistryIndex.FillParty(real, e, out _) && p.RegistryId == e.Id) continue;
            TestValues.Merge(p, real);
            UpdateAddress(c, tx, p, AddressSourceOf(e));
            Link(c, tx, p, e.Id);
            Learn(c, tx, index, clientId, p);
            count++;
        }
        tx.Commit();
        return count;
    }

    /// <summary>A party's address source when it takes the address of a register entry.</summary>
    private static string AddressSourceOf(RegistryEntry e) => e.Source == RegistrySources.Vies ? PartySources.Vies : PartySources.Registry;

    /// <summary>Writes the party's address and notes; <paramref name="source"/> (when given) becomes the address's source.</summary>
    private static void UpdateAddress(SqliteConnection c, SqliteTransaction tx, PartyRecord p, string? source = null)
    {
        if (source is not null) p.AddressSource = AddressKey(p).Length == 0 ? "" : source;
        using var cmd = Cmd(c, "UPDATE parties SET country = $cty, city = $city, street = $st, postal_code = $pc, notes = $notes, address_source = $as WHERE id = $id",
            ("$cty", p.Country.Trim().ToUpperInvariant()), ("$city", p.City.Trim()), ("$st", p.Street.Trim()), ("$pc", p.PostalCode.Trim()), ("$notes", p.Notes),
            ("$as", p.AddressSource), ("$id", p.Id));
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    private static void Link(SqliteConnection c, SqliteTransaction? tx, PartyRecord p, long? registryId)
    {
        if (p.Id == 0) return;
        using var cmd = Cmd(c, "UPDATE parties SET registry_id = $r WHERE id = $id", ("$r", registryId), ("$id", p.Id));
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
        p.RegistryId = registryId;
    }

    // ------------------------------------------------------------------ test values

    /// <summary>
    /// The red test buttons: puts <paramref name="country"/> and <paramref name="city"/> into the empty country and city of
    /// the given parties (see <see cref="TestValues"/>). The register does not learn them. Returns the parties changed.
    /// </summary>
    public int FillTestValues(long clientId, IEnumerable<long> partyIds, string country, string city)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var ids = partyIds.ToHashSet();
        var count = 0;
        foreach (var p in Parties(c, tx, clientId).Where(p => ids.Contains(p.Id)))
        {
            if (!TestValues.Fill(p, country, city)) continue;
            UpdateAddress(c, tx, p);
            count++;
        }
        tx.Commit();
        return count;
    }

    /// <summary>Removes the test values of the given parties (all the client's parties when null). Returns the parties changed.</summary>
    public int ClearTestValues(long clientId, IEnumerable<long>? partyIds = null)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var ids = partyIds?.ToHashSet();
        var count = 0;
        foreach (var p in Parties(c, tx, clientId).Where(p => ids is null || ids.Contains(p.Id)))
        {
            if (!TestValues.Clear(p)) continue;
            UpdateAddress(c, tx, p);
            count++;
        }
        tx.Commit();
        return count;
    }

    // ------------------------------------------------------------------ learning from the clients

    /// <summary>
    /// A party's address changed by hand (<paramref name="before"/> as it was stored, <paramref name="after"/> as it is
    /// saved). When the register learned the old value from this client, and the entry is not marked as checked, the
    /// register takes the change, an emptied value included: otherwise it would fill the old value in again at the next
    /// import, build or opening of the register. The other parties that took the old value from the register get the
    /// change too, as after a correction in the register. A value the register has from VIES, from the register itself or
    /// from another client stays: that is corrected in the register. Test values are left out (the register never has them).
    /// </summary>
    private static void CorrectRegistry(SqliteConnection c, SqliteTransaction tx, RegistryIndex index, long clientId, PartyRecord before, PartyRecord after, PartySaveResult result)
    {
        var was = TestValues.Real(before);
        var now = TestValues.Real(after);
        if (index.Match(was, allowWeak: false)?.Entry is not { } entry) return;
        if (entry.Source != RegistrySources.Client || entry.OriginClientId != clientId || entry.Verified) return;
        // A party with another country than the entry's has an address of its own (as when the register fills a party).
        if (was.Country.Trim().Length > 0 && entry.Country.Trim().Length > 0 && !SameText(was.Country, entry.Country)) return;
        var old = entry.Copy();
        var sameCity = SameText(was.City, entry.City);
        var changed = false;
        void Take(string from, string to, Func<string> get, Action<string> set)
        {
            // Only a value the entry has from the party: a field the entry lacks is learned as before.
            if (from.Trim().Length == 0 || SameText(from, to) || !SameText(get(), from)) return;
            set(to.Trim());
            changed = true;
        }
        Take(was.Country, now.Country, () => entry.Country, v => entry.Country = v.ToUpperInvariant());
        Take(was.City, now.City, () => entry.City, v => entry.City = v);
        // The street and the postal code belong to the city.
        if (sameCity)
        {
            Take(was.Street, now.Street, () => entry.Street, v => entry.Street = v);
            Take(was.PostalCode, now.PostalCode, () => entry.PostalCode, v => entry.PostalCode = v);
        }
        if (!changed) return;
        // Without a country and a city the entry has no address left to come from anyone (as when it was added without one).
        if (entry.Country.Trim().Length == 0 && entry.City.Trim().Length == 0)
        {
            entry.Source = "";
            entry.OriginClientId = null;
        }
        entry.UpdatedUtc = DateTime.UtcNow;
        UpdateEntry(c, tx, entry);
        result.RegistryCorrected++;
        // Only the parties whose address came from the register: what another client imported or typed in stays.
        result.PartiesUpdated += Propagate(c, tx, old, entry, p => p.AddressSource is PartySources.Registry or PartySources.Vies);
    }

    /// <summary>
    /// A value removed by hand from the party (<paramref name="before"/> as it was stored, <paramref name="after"/> as it
    /// is saved) that the register still has: the next fill from the register puts it back.
    /// </summary>
    private static bool ComesBack(RegistryIndex index, PartyRecord before, PartyRecord after)
    {
        var was = TestValues.Real(before);
        var now = TestValues.Real(after);
        static bool Emptied(string from, string to) => from.Trim().Length > 0 && to.Trim().Length == 0;
        var emptied = new[] { Emptied(was.Country, now.Country), Emptied(was.City, now.City), Emptied(was.Street, now.Street), Emptied(was.PostalCode, now.PostalCode) };
        if (!emptied.Any(e => e) || index.Match(now, allowWeak: false)?.Entry is not { } entry) return false;
        var probe = now.Copy();
        if (!RegistryIndex.FillParty(probe, entry, out _)) return false;
        var filled = new[] { probe.Country, probe.City, probe.Street, probe.PostalCode };
        return emptied.Zip(filled).Any(x => x.First && x.Second.Trim().Length > 0);
    }

    private static bool SameText(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What a saved party teaches the register. Natural persons (EGN / LNC) are left out. A party with an EIK, VAT or
    /// registration number is found (or added) by it; a party known only by its name is shared only when it has an
    /// address, and only with an entry that is also known only by that name. An existing entry gets only the fields it
    /// does not have: its own values are changed in the register (or see <see cref="CorrectRegistry"/>).
    /// </summary>
    private static void Learn(SqliteConnection c, SqliteTransaction? tx, RegistryIndex index, long clientId, PartyRecord party)
    {
        if (party.Id == 0) return;
        // Test values (the red test buttons) are never learned: the register sees the party without them.
        var p = TestValues.Real(party);
        LearnFrom(c, tx, index, clientId, p);
        party.RegistryId = p.RegistryId;
    }

    private static void LearnFrom(SqliteConnection c, SqliteTransaction? tx, RegistryIndex index, long clientId, PartyRecord p)
    {
        var id = PartyIdentity.Of(p);
        if (id.IsPerson)
        {
            if (p.RegistryId is not null) Link(c, tx, p, null);
            return;
        }
        var hasAddress = p.Country.Trim().Length > 0 || p.City.Trim().Length > 0;
        var target = index.Match(p, allowWeak: false)?.Entry;
        if (target is null && !id.HasNumbers)
        {
            if (!hasAddress || id.NameKey.Length < 3) return;
            var named = index.Entries.Where(e => index.KeysOf(e.Id).Contains((RegistryKinds.Name, id.NameKey)) &&
                                                 index.KeysOf(e.Id).All(k => k.Kind == RegistryKinds.Name)).ToList();
            if (named.Count > 1) return;
            target = named.FirstOrDefault();
        }

        var now = DateTime.UtcNow;
        if (target is null)
        {
            target = new RegistryEntry
            {
                Name = p.Name.Trim(), Registration = PartyIdentity.IsPlaceholder(p.Registration.Trim()) ? "" : p.Registration.Trim(),
                Vat = p.Vat.Trim().ToUpperInvariant(), Country = p.Country.Trim().ToUpperInvariant(), City = p.City.Trim(), Street = p.Street.Trim(),
                PostalCode = p.PostalCode.Trim(), Source = hasAddress ? RegistrySources.Client : "", OriginClientId = hasAddress ? clientId : null,
                CreatedUtc = now, UpdatedUtc = now,
            };
            if (target.Country.Length == 0 && id.ProvenCountry is { } proven) target.Country = proven;
            InsertEntry(c, tx, target);
            index.Add(target);
        }
        else if (FillGaps(target, p, id))
        {
            if (target.Source.Length == 0 && hasAddress)
            {
                target.Source = RegistrySources.Client;
                target.OriginClientId = clientId;
            }
            target.UpdatedUtc = now;
            UpdateEntry(c, tx, target);
        }

        foreach (var (kind, key) in id.Keys)
        {
            if (index.Owner(kind, key) is { } owner && owner != target.Id) continue;
            if (index.AddKey(kind, key, target.Id)) InsertKey(c, tx, kind, key, target.Id);
        }
        if (p.RegistryId != target.Id) Link(c, tx, p, target.Id);
    }

    /// <summary>The entry's empty fields from the party (the address only when the countries agree).</summary>
    private static bool FillGaps(RegistryEntry e, PartyRecord p, PartyIdentity id)
    {
        var changed = false;
        void Set(Func<string> get, Action<string> set, string value)
        {
            if (get().Trim().Length > 0 || value.Trim().Length == 0) return;
            set(value.Trim());
            changed = true;
        }
        Set(() => e.Name, v => e.Name = v, p.Name);
        if (!PartyIdentity.IsPlaceholder(p.Registration.Trim())) Set(() => e.Registration, v => e.Registration = v, p.Registration);
        Set(() => e.Vat, v => e.Vat = v.ToUpperInvariant(), p.Vat);
        var country = p.Country.Trim().ToUpperInvariant();
        if (country.Length == 0) country = id.ProvenCountry ?? "";
        if (e.Country.Trim().Length > 0 && country.Length > 0 && !string.Equals(e.Country.Trim(), country, StringComparison.OrdinalIgnoreCase)) return changed;
        var sameCity = e.City.Trim().Length == 0 || string.Equals(e.City.Trim(), p.City.Trim(), StringComparison.OrdinalIgnoreCase);
        Set(() => e.Country, v => e.Country = v.ToUpperInvariant(), country);
        Set(() => e.City, v => e.City = v, p.City);
        if (sameCity)
        {
            Set(() => e.Street, v => e.Street = v, p.Street);
            Set(() => e.PostalCode, v => e.PostalCode = v, p.PostalCode);
        }
        return changed;
    }

    // ------------------------------------------------------------------ editing the register

    /// <summary>
    /// Adds (Id = 0) or changes an entry in the register. A changed address reaches every linked party whose field is
    /// empty or still holds the entry's old value (a value a client changed for itself stays).
    /// </summary>
    public RegistrySaveResult SaveRegistryEntry(RegistryEntry e)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var index = LoadIndex(c, tx);
        var result = new RegistrySaveResult();
        var old = e.Id == 0 ? null : index.Entry(e.Id)?.Copy();
        var now = DateTime.UtcNow;
        Normalize(e);
        e.UpdatedUtc = now;
        if (old is null)
        {
            e.CreatedUtc = now;
            InsertEntry(c, tx, e);
            index.Add(e);
        }
        else UpdateEntry(c, tx, e);
        result.Id = e.Id;

        foreach (var (kind, key) in PartyIdentity.Of(e).Keys)
        {
            if (index.Owner(kind, key) is { } owner && owner != e.Id)
            {
                result.TakenKeys.Add(key);
                continue;
            }
            if (index.AddKey(kind, key, e.Id)) InsertKey(c, tx, kind, key, e.Id);
        }

        if (old is not null) result.PartiesUpdated = Propagate(c, tx, old, e);
        tx.Commit();
        return result;
    }

    /// <summary>
    /// The new address of an entry in its linked parties (those <paramref name="only"/> accepts, when given), field by
    /// field where the party's field is empty or still the old value. A party with a country of its own is left alone,
    /// and one with a city of its own keeps its street and postal code too (they belong to that city).
    /// </summary>
    private static int Propagate(SqliteConnection c, SqliteTransaction tx, RegistryEntry old, RegistryEntry e, Func<PartyRecord, bool>? only = null)
    {
        static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        static bool Own(string value, string was, string now) => value.Trim().Length > 0 && !Same(value, was) && !Same(value, now);
        var count = 0;
        foreach (var party in PartiesLinkedTo(c, tx, e.Id))
        {
            if (only is not null && !only(party)) continue;
            // Test values (the red test buttons) count as empty: the register's value replaces them.
            var testCountry = TestValues.IsTestCountry(party);
            var testCity = TestValues.IsTestCity(party);
            var p = party.Copy();
            if (testCountry) p.Country = "";
            if (testCity) p.City = "";
            if (Own(p.Country, old.Country, e.Country)) continue;
            var ownCity = Own(p.City, old.City, e.City);
            var changed = false;
            void Take(Func<string> get, Action<string> set, string was, string now)
            {
                var v = get().Trim();
                if (Same(v, now) || (v.Length > 0 && !Same(v, was))) return;
                set(now.Trim());
                changed = true;
            }
            Take(() => p.Country, v => p.Country = v.ToUpperInvariant(), old.Country, e.Country);
            Take(() => p.City, v => p.City = v, old.City, e.City);
            if (!ownCity)
            {
                Take(() => p.Street, v => p.Street = v, old.Street, e.Street);
                Take(() => p.PostalCode, v => p.PostalCode = v, old.PostalCode, e.PostalCode);
            }
            if (!changed) continue;
            // A test value the register has nothing for stays (and stays recorded).
            if (testCountry && p.Country.Trim().Length == 0) p.Country = party.Country;
            if (testCity && p.City.Trim().Length == 0) p.City = party.City;
            TestValues.Tidy(p);
            UpdateAddress(c, tx, p, AddressSourceOf(e));
            count++;
        }
        return count;
    }

    private static List<PartyRecord> PartiesLinkedTo(SqliteConnection c, SqliteTransaction? tx, long registryId)
    {
        using var cmd = Cmd(c, $"SELECT {PartyColumns("")} FROM parties WHERE registry_id = $r", ("$r", registryId));
        cmd.Transaction = tx;
        using var r = cmd.ExecuteReader();
        var list = new List<PartyRecord>();
        while (r.Read()) list.Add(ReadParty(r, 0));
        return list;
    }

    /// <summary>Removes an entry (its keys go with it; the parties keep their data and lose the link).</summary>
    public void DeleteRegistryEntry(long id)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM registry WHERE id = $id", ("$id", id));
        cmd.ExecuteNonQuery();
    }

    private static void Normalize(RegistryEntry e)
    {
        e.Name = e.Name.Trim();
        e.Registration = e.Registration.Trim().Replace(" ", "");
        e.Vat = e.Vat.Trim().Replace(" ", "").ToUpperInvariant();
        e.Country = e.Country.Trim().ToUpperInvariant();
        e.City = e.City.Trim();
        e.Street = e.Street.Trim();
        e.PostalCode = e.PostalCode.Trim();
    }

    private static (string, object?)[] EntryParams(RegistryEntry e) => new (string, object?)[]
    {
        ("$n", e.Name), ("$reg", e.Registration), ("$vat", e.Vat), ("$cty", e.Country), ("$city", e.City), ("$st", e.Street), ("$pc", e.PostalCode),
        ("$src", e.Source), ("$ver", e.Verified ? 1 : 0), ("$chk", e.CheckedUtc == default ? "" : FormatUtc(e.CheckedUtc)), ("$oc", e.OriginClientId),
        ("$notes", e.Notes), ("$cr", FormatUtc(e.CreatedUtc == default ? DateTime.UtcNow : e.CreatedUtc)), ("$up", FormatUtc(e.UpdatedUtc == default ? DateTime.UtcNow : e.UpdatedUtc)),
        ("$vr", e.ViesResult ?? ""), ("$id", e.Id),
    };

    private static void InsertEntry(SqliteConnection c, SqliteTransaction? tx, RegistryEntry e)
    {
        using var cmd = Cmd(c, """
            INSERT INTO registry (name, registration, vat, country, city, street, postal_code, source, verified, checked_utc, origin_client_id, notes, created_utc, updated_utc, vies_result)
            VALUES ($n, $reg, $vat, $cty, $city, $st, $pc, $src, $ver, $chk, $oc, $notes, $cr, $up, $vr);
            SELECT last_insert_rowid();
            """, EntryParams(e));
        cmd.Transaction = tx;
        e.Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void UpdateEntry(SqliteConnection c, SqliteTransaction? tx, RegistryEntry e)
    {
        using var cmd = Cmd(c, """
            UPDATE registry SET name = $n, registration = $reg, vat = $vat, country = $cty, city = $city, street = $st, postal_code = $pc, source = $src,
                verified = $ver, checked_utc = $chk, origin_client_id = $oc, notes = $notes, updated_utc = $up, vies_result = $vr
            WHERE id = $id
            """, EntryParams(e));
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    private static void InsertKey(SqliteConnection c, SqliteTransaction? tx, string kind, string key, long id)
    {
        using var cmd = Cmd(c, "INSERT OR IGNORE INTO registry_keys (kind, key, registry_id) VALUES ($k, $key, $id)", ("$k", kind), ("$key", key), ("$id", id));
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }
}
