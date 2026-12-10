using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SaftTransform.Core.Model;

namespace SaftTransform.Core.Storage;

/// <summary>
/// The client database (SQLite): clients with their header data, and per client the account map, parties and how they
/// appear in the reports, products, decisions about findings, imported invoice-line details and the import history;
/// and the counterparty register shared by all clients (ClientDb.Registry.cs).
/// It lives in a "Data" folder next to the program, so the program and its data can be copied together.
/// </summary>
public sealed partial class ClientDb
{
    /// <summary>1: clients and their data. 2: the shared counterparty register and the parties' link to it.</summary>
    public const int SchemaVersion = 3;
    public const string FileName = "SaftTransform.db";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public ClientDb(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        Migrate();
    }

    public string Path { get; }

    /// <summary>True when the database is next to the program (portable); false when it had to go to the user profile.</summary>
    public bool IsPortable { get; private init; } = true;

    /// <summary>"Data\SaftTransform.db" next to the executable.</summary>
    public static string PortablePath => System.IO.Path.Combine(AppContext.BaseDirectory, "Data", FileName);

    /// <summary>Used when the program folder cannot be written to (e.g. Program Files).</summary>
    public static string ProfilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SaftTransform", "Data", FileName);

    /// <summary>Opens the portable database, or the one in the user profile when the program folder is read-only.</summary>
    public static ClientDb OpenDefault()
    {
        try
        {
            if (CanWrite(System.IO.Path.GetDirectoryName(PortablePath)!)) return new ClientDb(PortablePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            // Fall back to the profile below.
        }
        return new ClientDb(ProfilePath) { IsPortable = false };
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = System.IO.Path.Combine(folder, $".write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path, ForeignKeys = true, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        c.Open();
        return c;
    }

    // ------------------------------------------------------------------ schema

    private void Migrate()
    {
        using var c = Open();
        var version = Convert.ToInt32(Scalar(c, "PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
            throw new InvalidOperationException($"The database '{Path}' was created by a newer version of the program (schema {version}).");
        if (version == SchemaVersion) return;
        using var tx = c.BeginTransaction();
        if (version < 1)
        {
            Exec(c, """
                CREATE TABLE clients (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    eik TEXT NOT NULL DEFAULT '',
                    profile TEXT NOT NULL DEFAULT '',
                    header_json TEXT NOT NULL DEFAULT '{}',
                    options_json TEXT NOT NULL DEFAULT '{}',
                    notes TEXT NOT NULL DEFAULT '',
                    created_utc TEXT NOT NULL,
                    updated_utc TEXT NOT NULL);
                CREATE TABLE accounts (
                    client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE CASCADE,
                    account TEXT NOT NULL,
                    name TEXT NOT NULL DEFAULT '',
                    nra_account TEXT NOT NULL DEFAULT '',
                    account_type TEXT NOT NULL DEFAULT '',
                    analytics TEXT NOT NULL DEFAULT '',
                    currency TEXT NOT NULL DEFAULT '',
                    quantity_meaning TEXT NOT NULL DEFAULT '',
                    confirmed INTEGER NOT NULL DEFAULT 0,
                    origin TEXT NOT NULL DEFAULT '',
                    PRIMARY KEY (client_id, account));
                CREATE TABLE parties (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE CASCADE,
                    name TEXT NOT NULL,
                    registration TEXT NOT NULL DEFAULT '',
                    vat TEXT NOT NULL DEFAULT '',
                    country TEXT NOT NULL DEFAULT '',
                    city TEXT NOT NULL DEFAULT '',
                    street TEXT NOT NULL DEFAULT '',
                    postal_code TEXT NOT NULL DEFAULT '',
                    saft_id TEXT NOT NULL DEFAULT '',
                    related TEXT NOT NULL DEFAULT 'N',
                    internal_code TEXT NOT NULL DEFAULT '',
                    currency TEXT NOT NULL DEFAULT '',
                    confirmed INTEGER NOT NULL DEFAULT 0,
                    notes TEXT NOT NULL DEFAULT '');
                CREATE INDEX ix_parties_client ON parties(client_id);
                CREATE TABLE party_keys (
                    client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE CASCADE,
                    kind TEXT NOT NULL,
                    key TEXT NOT NULL,
                    party_id INTEGER NOT NULL REFERENCES parties(id) ON DELETE CASCADE,
                    PRIMARY KEY (client_id, kind, key));
                CREATE TABLE products (
                    client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE CASCADE,
                    product_code TEXT NOT NULL COLLATE NOCASE,
                    account TEXT NOT NULL DEFAULT '',
                    description TEXT NOT NULL DEFAULT '',
                    goods_services TEXT NOT NULL DEFAULT '',
                    cn_code TEXT NOT NULL DEFAULT '',
                    uom TEXT NOT NULL DEFAULT '',
                    product_group TEXT NOT NULL DEFAULT '',
                    PRIMARY KEY (client_id, product_code));
                CREATE TABLE resolutions (
                    client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE CASCADE,
                    issue_key TEXT NOT NULL,
                    action TEXT NOT NULL,
                    value TEXT NOT NULL DEFAULT '',
                    note TEXT NOT NULL DEFAULT '',
                    created_utc TEXT NOT NULL,
                    PRIMARY KEY (client_id, issue_key));
                CREATE TABLE imports (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE CASCADE,
                    imported_utc TEXT NOT NULL,
                    file_name TEXT NOT NULL,
                    file_path TEXT NOT NULL DEFAULT '',
                    kind TEXT NOT NULL DEFAULT '',
                    period TEXT NOT NULL DEFAULT '',
                    sha256 TEXT NOT NULL DEFAULT '',
                    records INTEGER NOT NULL DEFAULT 0,
                    errors INTEGER NOT NULL DEFAULT 0,
                    warnings INTEGER NOT NULL DEFAULT 0);
                CREATE INDEX ix_imports_client ON imports(client_id);
                CREATE TABLE invoice_lines (
                    client_id INTEGER NOT NULL REFERENCES clients(id) ON DELETE CASCADE,
                    side TEXT NOT NULL,
                    doc_number TEXT NOT NULL,
                    doc_date TEXT NOT NULL,
                    line_no INTEGER NOT NULL,
                    account TEXT NOT NULL DEFAULT '',
                    product_code TEXT NOT NULL DEFAULT '',
                    description TEXT NOT NULL DEFAULT '',
                    quantity TEXT,
                    uom TEXT NOT NULL DEFAULT '',
                    unit_price TEXT,
                    amount TEXT,
                    tax_code TEXT NOT NULL DEFAULT '',
                    PRIMARY KEY (client_id, side, doc_number, doc_date, line_no));
                """, tx);
        }
        if (version < 2) CreateRegistry(c, tx);
        if (version < 3) AddSources(c, tx);
        // After the columns of schema 3: the register is read and written with them.
        if (version < 2) StartRegistry(c, tx);
        Exec(c, $"PRAGMA user_version = {SchemaVersion}", tx);
        tx.Commit();
    }

    // ------------------------------------------------------------------ clients

    public List<ClientRecord> Clients()
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id, name, eik, profile, header_json, options_json, notes, created_utc, updated_utc FROM clients ORDER BY name COLLATE NOCASE");
        using var r = cmd.ExecuteReader();
        var list = new List<ClientRecord>();
        while (r.Read()) list.Add(ReadClient(r));
        return list;
    }

    public ClientRecord? Client(long id)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id, name, eik, profile, header_json, options_json, notes, created_utc, updated_utc FROM clients WHERE id = $id", ("$id", id));
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadClient(r) : null;
    }

    private static ClientRecord ReadClient(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Name = r.GetString(1),
        Eik = r.GetString(2),
        Profile = r.GetString(3),
        Header = Deserialize<Header>(r.GetString(4)) ?? new Header(),
        Options = Deserialize<ClientOptions>(r.GetString(5)) ?? new ClientOptions(),
        Notes = r.GetString(6),
        CreatedUtc = ParseUtc(r.GetString(7)),
        UpdatedUtc = ParseUtc(r.GetString(8)),
    };

    /// <summary>Inserts (Id = 0) or updates the client and returns its ID.</summary>
    public long SaveClient(ClientRecord client)
    {
        using var c = Open();
        var now = DateTime.UtcNow;
        client.UpdatedUtc = now;
        if (client.Id == 0)
        {
            client.CreatedUtc = now;
            using var ins = Cmd(c, """
                INSERT INTO clients (name, eik, profile, header_json, options_json, notes, created_utc, updated_utc)
                VALUES ($name, $eik, $profile, $header, $options, $notes, $created, $updated);
                SELECT last_insert_rowid();
                """, ClientParams(client));
            client.Id = Convert.ToInt64(ins.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        else
        {
            using var upd = Cmd(c, """
                UPDATE clients SET name = $name, eik = $eik, profile = $profile, header_json = $header, options_json = $options,
                    notes = $notes, updated_utc = $updated WHERE id = $id
                """, ClientParams(client).Append(("$id", client.Id)).ToArray());
            upd.ExecuteNonQuery();
        }
        return client.Id;
    }

    private static (string, object?)[] ClientParams(ClientRecord client) => new (string, object?)[]
    {
        ("$name", client.Name.Trim()),
        ("$eik", client.Eik.Trim()),
        ("$profile", client.Profile),
        ("$header", JsonSerializer.Serialize(client.Header, Json)),
        ("$options", JsonSerializer.Serialize(client.Options, Json)),
        ("$notes", client.Notes),
        ("$created", FormatUtc(client.CreatedUtc)),
        ("$updated", FormatUtc(client.UpdatedUtc)),
    };

    /// <summary>Deletes the client and everything stored for it.</summary>
    public void DeleteClient(long id)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM clients WHERE id = $id", ("$id", id));
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ accounts

    public List<AccountMap> Accounts(long clientId)
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            SELECT account, name, nra_account, account_type, analytics, currency, quantity_meaning, confirmed, origin
            FROM accounts WHERE client_id = $c
            """, ("$c", clientId));
        using var r = cmd.ExecuteReader();
        var list = new List<AccountMap>();
        while (r.Read())
            list.Add(new AccountMap
            {
                Account = r.GetString(0), Name = r.GetString(1), NraAccount = r.GetString(2), AccountType = r.GetString(3), Analytics = r.GetString(4),
                Currency = r.GetString(5), QuantityMeaning = r.GetString(6), Confirmed = r.GetInt64(7) != 0, Origin = r.GetString(8),
            });
        return list.OrderBy(a => a.Account, AccountComparer.Instance).ToList();
    }

    /// <summary>Inserts or replaces the given accounts (others stay as they are).</summary>
    public void SaveAccounts(long clientId, IEnumerable<AccountMap> accounts)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var a in accounts)
        {
            using var cmd = Cmd(c, """
                INSERT INTO accounts (client_id, account, name, nra_account, account_type, analytics, currency, quantity_meaning, confirmed, origin)
                VALUES ($c, $a, $n, $nra, $t, $an, $cur, $q, $conf, $o)
                ON CONFLICT (client_id, account) DO UPDATE SET name = $n, nra_account = $nra, account_type = $t, analytics = $an,
                    currency = $cur, quantity_meaning = $q, confirmed = $conf, origin = $o
                """, ("$c", clientId), ("$a", a.Account.Trim()), ("$n", a.Name), ("$nra", a.NraAccount.Trim()), ("$t", a.AccountType), ("$an", a.Analytics),
                ("$cur", a.Currency.Trim().ToUpperInvariant()), ("$q", a.QuantityMeaning), ("$conf", a.Confirmed ? 1 : 0), ("$o", a.Origin));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void DeleteAccount(long clientId, string account)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM accounts WHERE client_id = $c AND account = $a", ("$c", clientId), ("$a", account));
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ parties

    public List<PartyRecord> Parties(long clientId)
    {
        using var c = Open();
        return Parties(c, null, clientId);
    }

    private static string PartyColumns(string alias) => string.Join(", ",
        new[]
            {
                "id", "name", "registration", "vat", "country", "city", "street", "postal_code", "saft_id", "related", "internal_code", "confirmed", "notes", "currency",
                "registry_id", "reg_source", "vat_source", "address_source",
            }
            .Select(col => alias + col));

    private static List<PartyRecord> Parties(SqliteConnection c, SqliteTransaction? tx, long clientId)
    {
        using var cmd = Cmd(c, $"SELECT {PartyColumns("")} FROM parties WHERE client_id = $c ORDER BY name COLLATE NOCASE", ("$c", clientId));
        cmd.Transaction = tx;
        using var r = cmd.ExecuteReader();
        var list = new List<PartyRecord>();
        while (r.Read()) list.Add(ReadParty(r, 0));
        return list;
    }

    /// <summary>A party from the columns of <see cref="PartyColumns"/>, starting at column <paramref name="at"/>.</summary>
    private static PartyRecord ReadParty(SqliteDataReader r, int at) => new()
    {
        Id = r.GetInt64(at), Name = r.GetString(at + 1), Registration = r.GetString(at + 2), Vat = r.GetString(at + 3), Country = r.GetString(at + 4),
        City = r.GetString(at + 5), Street = r.GetString(at + 6), PostalCode = r.GetString(at + 7), SaftId = r.GetString(at + 8), Related = r.GetString(at + 9),
        InternalCode = r.GetString(at + 10), Confirmed = r.GetInt64(at + 11) != 0, Notes = r.GetString(at + 12), Currency = r.GetString(at + 13),
        RegistryId = r.IsDBNull(at + 14) ? null : r.GetInt64(at + 14), RegistrationSource = r.GetString(at + 15), VatSource = r.GetString(at + 16),
        AddressSource = r.GetString(at + 17),
    };

    /// <summary>
    /// Inserts (Id = 0) or updates the party, as typed in by hand, and returns its ID; the shared counterparty register
    /// learns from it (see <see cref="SaveParties"/>).
    /// </summary>
    public long SaveParty(long clientId, PartyRecord p)
    {
        SaveParties(clientId, new[] { p });
        return p.Id;
    }

    /// <summary>
    /// Saves several parties in one transaction; the shared counterparty register learns from them. <paramref name="by"/>
    /// is the source of every value that changes (<see cref="PartySources"/>: the reports, the parties workbook); without
    /// it a changed value keeps the source the step that changed it set, or, with none set, was typed in by hand. Without
    /// it, too, a corrected address reaches the register where the register learned the old value from this client.
    /// </summary>
    public PartySaveResult SaveParties(long clientId, IEnumerable<PartyRecord> parties, string? by = null)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var index = LoadIndex(c, tx);
        var result = new PartySaveResult();
        foreach (var p in parties)
        {
            if (!SaveParty(c, tx, clientId, p, by, out var stored)) continue;
            var byHand = by is null && stored is not null;
            if (byHand) CorrectRegistry(c, tx, index, clientId, stored!, p, result);
            Learn(c, tx, index, clientId, p);
            if (byHand && ComesBack(index, stored!, p)) result.ComesBack.Add(p);
        }
        tx.Commit();
        return result;
    }

    /// <summary>
    /// Inserts or updates the party; false when the party belongs to another client (nothing written).
    /// <paramref name="stored"/> is the party as it was stored (null for a new one).
    /// </summary>
    private static bool SaveParty(SqliteConnection c, SqliteTransaction? tx, long clientId, PartyRecord p, string? by, out PartyRecord? stored)
    {
        TestValues.Tidy(p);
        stored = p.Id == 0 ? null : StoredParty(c, tx, clientId, p.Id);
        if (p.Id != 0 && stored is null) return false;
        p.RegistrationSource = SourceOf(stored?.Registration, stored?.RegistrationSource, p.Registration, p.RegistrationSource, by);
        p.VatSource = SourceOf(stored?.Vat, stored?.VatSource, p.Vat, p.VatSource, by);
        p.AddressSource = SourceOf(stored is null ? null : AddressKey(stored), stored?.AddressSource, AddressKey(p), p.AddressSource, by);
        var args = new (string, object?)[]
        {
            ("$c", clientId), ("$n", p.Name.Trim()), ("$reg", p.Registration.Trim()), ("$vat", p.Vat.Trim().ToUpperInvariant()), ("$cty", p.Country.Trim().ToUpperInvariant()),
            ("$city", p.City.Trim()), ("$st", p.Street.Trim()), ("$pc", p.PostalCode.Trim()), ("$sid", p.SaftId.Trim().ToUpperInvariant()),
            ("$rel", string.IsNullOrWhiteSpace(p.Related) ? "N" : p.Related.Trim().ToUpperInvariant()), ("$ic", p.InternalCode.Trim()), ("$conf", p.Confirmed ? 1 : 0),
            ("$notes", p.Notes), ("$cur", p.Currency.Trim().ToUpperInvariant()), ("$id", p.Id),
            ("$rs", p.RegistrationSource), ("$vs", p.VatSource), ("$as", p.AddressSource),
        };
        if (p.Id == 0)
        {
            using var ins = Cmd(c, """
                INSERT INTO parties (client_id, name, registration, vat, country, city, street, postal_code, saft_id, related, internal_code, confirmed, notes, currency,
                    reg_source, vat_source, address_source)
                VALUES ($c, $n, $reg, $vat, $cty, $city, $st, $pc, $sid, $rel, $ic, $conf, $notes, $cur, $rs, $vs, $as);
                SELECT last_insert_rowid();
                """, args);
            ins.Transaction = tx;
            p.Id = Convert.ToInt64(ins.ExecuteScalar(), CultureInfo.InvariantCulture);
            return true;
        }
        else
        {
            using var upd = Cmd(c, """
                UPDATE parties SET name = $n, registration = $reg, vat = $vat, country = $cty, city = $city, street = $st, postal_code = $pc,
                    saft_id = $sid, related = $rel, internal_code = $ic, confirmed = $conf, notes = $notes, currency = $cur,
                    reg_source = $rs, vat_source = $vs, address_source = $as
                WHERE id = $id AND client_id = $c
                """, args);
            upd.Transaction = tx;
            return upd.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>The party as stored (for the sources of what changes); null when it is not the client's.</summary>
    private static PartyRecord? StoredParty(SqliteConnection c, SqliteTransaction? tx, long clientId, long id)
    {
        using var cmd = Cmd(c, $"SELECT {PartyColumns("")} FROM parties WHERE id = $id AND client_id = $c", ("$id", id), ("$c", clientId));
        cmd.Transaction = tx;
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadParty(r, 0) : null;
    }

    /// <summary>The address as one value, to see whether it changed; empty without any part.</summary>
    internal static string AddressKey(PartyRecord p)
    {
        var parts = new[] { p.Country.Trim().ToUpperInvariant(), p.City.Trim(), p.Street.Trim(), p.PostalCode.Trim() };
        return parts.All(x => x.Length == 0) ? "" : string.Join("|", parts);
    }

    /// <summary>
    /// The source of a value when the party is saved: none for an empty value; an unchanged value keeps its source; a
    /// changed or new one gets <paramref name="by"/>, or the source a step set on the party, or else "by hand".
    /// </summary>
    internal static string SourceOf(string? was, string? wasSource, string now, string nowSource, string? by)
    {
        if (now.Trim().Length == 0) return "";
        if (was is not null && string.Equals(was.Trim(), now.Trim(), StringComparison.OrdinalIgnoreCase))
            return nowSource.Length > 0 ? nowSource : wasSource ?? "";
        if (by is not null) return by;
        if (was is null) return nowSource.Length > 0 ? nowSource : PartySources.User;
        return nowSource.Length > 0 && nowSource != (wasSource ?? "") ? nowSource : PartySources.User;
    }

    public void DeleteParty(long clientId, long partyId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM parties WHERE id = $id AND client_id = $c", ("$id", partyId), ("$c", clientId));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Moves every report key of <paramref name="removeId"/> to <paramref name="keepId"/> and deletes the first party.</summary>
    public void MergeParties(long clientId, long keepId, long removeId)
    {
        if (keepId == removeId) return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var move = Cmd(c, "UPDATE party_keys SET party_id = $keep WHERE client_id = $c AND party_id = $remove", ("$keep", keepId), ("$c", clientId), ("$remove", removeId)))
        {
            move.Transaction = tx;
            move.ExecuteNonQuery();
        }
        using (var del = Cmd(c, "DELETE FROM parties WHERE id = $remove AND client_id = $c", ("$remove", removeId), ("$c", clientId)))
        {
            del.Transaction = tx;
            del.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public List<PartyKey> PartyKeys(long clientId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT kind, key, party_id FROM party_keys WHERE client_id = $c", ("$c", clientId));
        using var r = cmd.ExecuteReader();
        var list = new List<PartyKey>();
        while (r.Read()) list.Add(new PartyKey(r.GetString(0), r.GetString(1), r.GetInt64(2)));
        return list;
    }

    /// <summary>Links report keys to parties (an existing key is moved to the new party).</summary>
    public void SetPartyKeys(long clientId, IEnumerable<PartyKey> keys)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var k in keys)
        {
            using var cmd = Cmd(c, """
                INSERT INTO party_keys (client_id, kind, key, party_id) VALUES ($c, $k, $key, $p)
                ON CONFLICT (client_id, kind, key) DO UPDATE SET party_id = $p
                """, ("$c", clientId), ("$k", k.Kind), ("$key", k.Key), ("$p", k.PartyId));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void RemovePartyKey(long clientId, string kind, string key)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM party_keys WHERE client_id = $c AND kind = $k AND key = $key", ("$c", clientId), ("$k", kind), ("$key", key));
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ products

    public List<ProductMap> Products(long clientId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT product_code, account, description, goods_services, cn_code, uom, product_group FROM products WHERE client_id = $c", ("$c", clientId));
        using var r = cmd.ExecuteReader();
        var list = new List<ProductMap>();
        while (r.Read())
            list.Add(new ProductMap
            {
                ProductCode = r.GetString(0), Account = r.GetString(1), Description = r.GetString(2), GoodsServices = r.GetString(3),
                CnCode = r.GetString(4), Uom = r.GetString(5), ProductGroup = r.GetString(6),
            });
        // Products with a default account first, in account order; then the rest by code.
        return list.OrderBy(p => p.Account.Length == 0).ThenBy(p => p.Account, AccountComparer.Instance).ThenBy(p => p.ProductCode, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void SaveProducts(long clientId, IEnumerable<ProductMap> products)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in products.Where(p => p.ProductCode.Trim().Length > 0 && p.ProductCode.Trim() != "0"))
        {
            using var cmd = Cmd(c, """
                INSERT INTO products (client_id, product_code, account, description, goods_services, cn_code, uom, product_group)
                VALUES ($c, $pc, $a, $d, $gs, $cn, $u, $g)
                ON CONFLICT (client_id, product_code) DO UPDATE SET account = $a, description = $d, goods_services = $gs, cn_code = $cn, uom = $u, product_group = $g
                """, ("$c", clientId), ("$a", p.Account.Trim()), ("$pc", p.ProductCode.Trim()), ("$d", p.Description.Trim()), ("$gs", p.GoodsServices.Trim()),
                ("$cn", p.CnCode.Trim()), ("$u", p.Uom.Trim()), ("$g", p.ProductGroup.Trim()));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void DeleteProduct(long clientId, string productCode)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM products WHERE client_id = $c AND product_code = $p", ("$c", clientId), ("$p", productCode.Trim()));
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ resolutions

    public List<Resolution> Resolutions(long clientId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT issue_key, action, value, note, created_utc FROM resolutions WHERE client_id = $c", ("$c", clientId));
        using var r = cmd.ExecuteReader();
        var list = new List<Resolution>();
        while (r.Read())
            list.Add(new Resolution { IssueKey = r.GetString(0), Action = r.GetString(1), Value = r.GetString(2), Note = r.GetString(3), CreatedUtc = ParseUtc(r.GetString(4)) });
        return list;
    }

    public void SaveResolution(long clientId, Resolution res)
    {
        using var c = Open();
        if (res.CreatedUtc == default) res.CreatedUtc = DateTime.UtcNow;
        using var cmd = Cmd(c, """
            INSERT INTO resolutions (client_id, issue_key, action, value, note, created_utc) VALUES ($c, $k, $a, $v, $n, $t)
            ON CONFLICT (client_id, issue_key) DO UPDATE SET action = $a, value = $v, note = $n, created_utc = $t
            """, ("$c", clientId), ("$k", res.IssueKey), ("$a", res.Action), ("$v", res.Value), ("$n", res.Note), ("$t", FormatUtc(res.CreatedUtc)));
        cmd.ExecuteNonQuery();
    }

    public void DeleteResolution(long clientId, string issueKey)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM resolutions WHERE client_id = $c AND issue_key = $k", ("$c", clientId), ("$k", issueKey));
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ import history

    public void AddImports(long clientId, IEnumerable<ImportRecord> records)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var i in records)
        {
            using var cmd = Cmd(c, """
                INSERT INTO imports (client_id, imported_utc, file_name, file_path, kind, period, sha256, records, errors, warnings)
                VALUES ($c, $t, $f, $p, $k, $per, $sha, $rec, $e, $w)
                """, ("$c", clientId), ("$t", FormatUtc(i.ImportedUtc == default ? DateTime.UtcNow : i.ImportedUtc)), ("$f", i.FileName), ("$p", i.FilePath), ("$k", i.Kind),
                ("$per", i.Period), ("$sha", i.Sha256), ("$rec", i.Records), ("$e", i.Errors), ("$w", i.Warnings));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public List<ImportRecord> Imports(long clientId, int limit = 200)
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            SELECT id, imported_utc, file_name, file_path, kind, period, sha256, records, errors, warnings FROM imports
            WHERE client_id = $c ORDER BY id DESC LIMIT $l
            """, ("$c", clientId), ("$l", limit));
        using var r = cmd.ExecuteReader();
        var list = new List<ImportRecord>();
        while (r.Read())
            list.Add(new ImportRecord
            {
                Id = r.GetInt64(0), ImportedUtc = ParseUtc(r.GetString(1)), FileName = r.GetString(2), FilePath = r.GetString(3), Kind = r.GetString(4),
                Period = r.GetString(5), Sha256 = r.GetString(6), Records = r.GetInt32(7), Errors = r.GetInt32(8), Warnings = r.GetInt32(9),
            });
        return list;
    }

    // ------------------------------------------------------------------ invoice lines (mini import)

    public List<InvoiceLineData> InvoiceLines(long clientId)
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            SELECT side, doc_number, doc_date, line_no, account, product_code, description, quantity, uom, unit_price, amount, tax_code
            FROM invoice_lines WHERE client_id = $c ORDER BY side, doc_date, doc_number, line_no
            """, ("$c", clientId));
        using var r = cmd.ExecuteReader();
        var list = new List<InvoiceLineData>();
        while (r.Read())
            list.Add(new InvoiceLineData
            {
                Side = r.GetString(0), DocNumber = r.GetString(1), DocDate = DateOnly.ParseExact(r.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                LineNo = r.GetInt32(3), Account = r.GetString(4), ProductCode = r.GetString(5), Description = r.GetString(6), Quantity = Dec(r, 7), Uom = r.GetString(8),
                UnitPrice = Dec(r, 9), Amount = Dec(r, 10), TaxCode = r.GetString(11),
            });
        return list;
    }

    /// <summary>Replaces the stored lines of every document that appears in <paramref name="lines"/>.</summary>
    public void SaveInvoiceLines(long clientId, IEnumerable<InvoiceLineData> lines)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var all = lines.ToList();
        foreach (var doc in all.Select(l => (l.Side, l.DocNumber, l.DocDate)).Distinct())
        {
            using var del = Cmd(c, "DELETE FROM invoice_lines WHERE client_id = $c AND side = $s AND doc_number = $n AND doc_date = $d",
                ("$c", clientId), ("$s", doc.Side), ("$n", doc.DocNumber), ("$d", doc.DocDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            del.Transaction = tx;
            del.ExecuteNonQuery();
        }
        foreach (var l in all)
        {
            using var cmd = Cmd(c, """
                INSERT OR REPLACE INTO invoice_lines (client_id, side, doc_number, doc_date, line_no, account, product_code, description, quantity, uom, unit_price, amount, tax_code)
                VALUES ($c, $s, $n, $d, $ln, $a, $pc, $desc, $q, $u, $up, $amt, $tc)
                """, ("$c", clientId), ("$s", l.Side), ("$n", l.DocNumber), ("$d", l.DocDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("$ln", l.LineNo),
                ("$a", l.Account), ("$pc", l.ProductCode), ("$desc", l.Description), ("$q", DecText(l.Quantity)), ("$u", l.Uom), ("$up", DecText(l.UnitPrice)),
                ("$amt", DecText(l.Amount)), ("$tc", l.TaxCode));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void DeleteInvoiceLines(long clientId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "DELETE FROM invoice_lines WHERE client_id = $c", ("$c", clientId));
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Everything stored for a client, loaded at once (for the assembler).</summary>
    public ClientData Load(long clientId)
    {
        var client = Client(clientId) ?? throw new InvalidOperationException($"Client {clientId} does not exist.");
        return new ClientData
        {
            Client = client,
            Accounts = Accounts(clientId),
            Parties = Parties(clientId),
            PartyKeys = PartyKeys(clientId),
            Products = Products(clientId),
            Resolutions = Resolutions(clientId),
            InvoiceLines = InvoiceLines(clientId),
        };
    }

    private static SqliteCommand Cmd(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = Cmd(c, sql);
        return cmd.ExecuteScalar();
    }

    private static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = Cmd(c, sql);
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    private static T? Deserialize<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }

    private static string FormatUtc(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static DateTime ParseUtc(string s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : default;

    private static decimal? Dec(SqliteDataReader r, int i) =>
        r.IsDBNull(i) ? null : decimal.TryParse(r.GetString(i), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static object? DecText(decimal? d) => d?.ToString(CultureInfo.InvariantCulture);
}

/// <summary>All stored data of one client.</summary>
public sealed class ClientData
{
    public required ClientRecord Client { get; init; }
    public List<AccountMap> Accounts { get; init; } = new();
    public List<PartyRecord> Parties { get; init; } = new();
    public List<PartyKey> PartyKeys { get; init; } = new();
    public List<ProductMap> Products { get; init; } = new();
    public List<Resolution> Resolutions { get; init; } = new();
    public List<InvoiceLineData> InvoiceLines { get; init; } = new();
}

/// <summary>Orders account codes the way accountants read them: 401 &lt; 4011 &lt; 4012 &lt; 402, "602/2" &lt; "602/10".</summary>
public sealed class AccountComparer : IComparer<string>
{
    public static readonly AccountComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        var xs = x.Split('/');
        var ys = y.Split('/');
        var c = string.CompareOrdinal(xs[0], ys[0]);
        if (c != 0) return c;
        for (var i = 1; i < Math.Max(xs.Length, ys.Length); i++)
        {
            if (i >= xs.Length) return -1;
            if (i >= ys.Length) return 1;
            c = long.TryParse(xs[i], out var a) && long.TryParse(ys[i], out var b) ? a.CompareTo(b) : string.CompareOrdinal(xs[i], ys[i]);
            if (c != 0) return c;
        }
        return 0;
    }
}
