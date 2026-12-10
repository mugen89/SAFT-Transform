using System.Globalization;
using Microsoft.Data.Sqlite;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>
/// The counterparty register shared by all clients: identity keys, what saving a party teaches it, filling a client's
/// parties from it, corrections made in the register, suggestions by name, and the upgrade of a version 1 database.
/// </summary>
public sealed class RegistryTests : IDisposable
{
    private readonly string _folder = TestSupport.TempFolder();

    private string DbPath => Path.Combine(_folder, "data", "clients.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
            // The temp folder is cleaned up by the system.
        }
    }

    private static ClientRecord NewClient(ClientDb db, string name, string eik)
    {
        var client = new ClientRecord { Name = name, Eik = eik, Profile = SourceWorkflow.Profile };
        db.SaveClient(client);
        return client;
    }

    /// <summary>A fictional, valid EGN (born 31.12.2099), as in the demo data.</summary>
    private const string Egn = "9952310000";

    // ------------------------------------------------------------------ identity

    [Fact]
    public void Identity_keys_trust_an_eik_only_for_bulgarian_parties_and_leave_persons_out()
    {
        var bg = PartyIdentity.Of(SoftwareADemo.CustomerName, SoftwareADemo.CustomerEik, "bg " + SoftwareADemo.CustomerEik, "BG");
        Assert.False(bg.IsPerson);
        Assert.Equal("BG", bg.ProvenCountry);
        Assert.Equal(new[] { ("eik", SoftwareADemo.CustomerEik), ("vat", "BG" + SoftwareADemo.CustomerEik), ("name", SourceText.NameKey(SoftwareADemo.CustomerName)) },
            bg.Keys.Select(k => (k.Kind, k.Key)));

        // The registration number of a German company equals its VAT body: only the VAT number is a key, even though
        // "123456789" happens to pass the EIK check digit.
        var de = PartyIdentity.Of(SoftwareADemo.EuSupplierName, "123456789", SoftwareADemo.EuSupplierVat, "DE");
        Assert.Equal("DE", de.ProvenCountry);
        Assert.DoesNotContain(de.Keys, k => k.Kind is "eik" or "reg");
        Assert.Contains(("vat", "DE123456789"), de.Keys);

        Assert.Equal(("vat", "EL123456789"), PartyIdentity.Of("Greek Trade AE", "", "GR 123.456.789", "").Keys[0]);
        Assert.Equal("GR", PartyIdentity.Of("Greek Trade AE", "", "EL123456789", "").ProvenCountry);

        // Without a Bulgarian country or VAT number a valid-looking EIK is only a registration number.
        Assert.Equal(("reg", SoftwareADemo.SupplierEik), PartyIdentity.Of("Alpha Trade LLC", SoftwareADemo.SupplierEik, "", "").Keys[0]);
        Assert.Equal(("eik", SoftwareADemo.SupplierEik), PartyIdentity.Of(SoftwareADemo.SupplierName, SoftwareADemo.SupplierEik, "", "BG").Keys[0]);

        // Persons and placeholders.
        Assert.True(PartyIdentity.Of("Иван Петров", Egn, "", "BG").IsPerson);
        Assert.True(PartyIdentity.Of("Иван Петров", "", "BG" + Egn, "").IsPerson);
        Assert.Empty(PartyIdentity.Of("Иван Петров", Egn, "", "BG").Keys);
        var placeholder = PartyIdentity.Of(SoftwareADemo.PrivateCustomerName, SoftwareADemo.PrivateCustomerId, "BG000000000", "");
        Assert.False(placeholder.HasNumbers);
        Assert.Equal("name", Assert.Single(placeholder.Keys).Kind);
    }

    // ------------------------------------------------------------------ learning and filling

    [Fact]
    public void A_party_filled_in_once_gives_its_address_to_the_same_counterparty_of_another_client()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        var b = NewClient(db, "Клиент Б ЕООД", "999000070");

        db.SaveParty(a.Id, new PartyRecord
        {
            Name = SoftwareADemo.SupplierName, Registration = SoftwareADemo.SupplierEik, Vat = "BG" + SoftwareADemo.SupplierEik, Country = "BG",
            City = "Пловдив", Street = "ул. „Примерна“ 7", PostalCode = "4000",
        });
        var entry = Assert.Single(db.RegistryEntries());
        Assert.Equal((SoftwareADemo.SupplierName, "BG", "Пловдив", "ул. „Примерна“ 7", "4000"), (entry.Name, entry.Country, entry.City, entry.Street, entry.PostalCode));
        Assert.Equal((RegistrySources.Client, a.Id, false, 1), (entry.Source, entry.OriginClientId, entry.Verified, entry.ClientCount));

        // The same supplier at client B, as an import creates it: the VAT number only. Saving it links it to the entry.
        var atB = new PartyRecord { Name = "ДОСТАВЧИК ПРИМЕР", Vat = "BG" + SoftwareADemo.SupplierEik, Country = "BG" };
        db.SaveParty(b.Id, atB);
        Assert.Equal(entry.Id, db.Parties(b.Id).Single().RegistryId);
        Assert.Equal(2, Assert.Single(db.RegistryEntries()).ClientCount);
        Assert.Equal("", db.Parties(b.Id).Single().City);

        var fill = db.FillFromRegistry(b.Id);
        var filled = Assert.Single(fill.Filled);
        Assert.Equal(atB.Id, filled.Id);
        var stored = db.Parties(b.Id).Single();
        Assert.Equal(("BG", "Пловдив", "ул. „Примерна“ 7", "4000"), (stored.Country, stored.City, stored.Street, stored.PostalCode));
        Assert.Empty(db.FillFromRegistry(b.Id).Filled);

        // A client's own value is never replaced, and does not replace the register's (corrections go to the register).
        stored.City = "Асеновград";
        stored.Street = "";
        db.SaveParty(b.Id, stored);
        Assert.Empty(db.FillFromRegistry(b.Id).Filled);
        Assert.Equal(("Асеновград", ""), (db.Parties(b.Id).Single().City, db.Parties(b.Id).Single().Street));
        Assert.Equal("Пловдив", db.RegistryEntries().Single().City);
    }

    [Fact]
    public void A_correction_in_the_register_reaches_the_parties_that_still_have_the_old_value()
    {
        var db = new ClientDb(DbPath);
        var clients = new[] { NewClient(db, "Клиент А ЕООД", "999000063"), NewClient(db, "Клиент Б ЕООД", "999000070"), NewClient(db, "Клиент В ЕООД", "999000087") };
        var vat = "BG" + SoftwareADemo.LandlordEik;
        db.SaveParty(clients[0].Id, new PartyRecord { Name = SoftwareADemo.LandlordName, Vat = vat, Country = "BG", City = "София" });
        db.SaveParty(clients[1].Id, new PartyRecord { Name = SoftwareADemo.LandlordName, Vat = vat, Country = "BG" });
        db.FillFromRegistry(clients[1].Id);
        db.SaveParty(clients[2].Id, new PartyRecord { Name = SoftwareADemo.LandlordName, Vat = vat, Country = "BG", City = "Перник" });
        Assert.Equal("София", db.Parties(clients[1].Id).Single().City);

        var entry = db.RegistryEntries().Single();
        entry.City = "Пловдив";
        entry.PostalCode = "4000";
        entry.Source = RegistrySources.User;
        entry.Verified = true;
        var saved = db.SaveRegistryEntry(entry);

        Assert.Equal(2, saved.PartiesUpdated);
        Assert.Equal(("Пловдив", "4000"), (db.Parties(clients[0].Id).Single().City, db.Parties(clients[0].Id).Single().PostalCode));
        Assert.Equal("Пловдив", db.Parties(clients[1].Id).Single().City);
        Assert.Equal(("Перник", ""), (db.Parties(clients[2].Id).Single().City, db.Parties(clients[2].Id).Single().PostalCode));
        var reloaded = db.RegistryEntries().Single();
        Assert.Equal((true, RegistrySources.User, 3), (reloaded.Verified, reloaded.Source, reloaded.ClientCount));
    }

    [Fact]
    public void A_value_typed_by_hand_and_removed_again_leaves_the_register_too()
    {
        // As a tester did before there were test buttons: "Test" typed as the city, learned by the register, and given to
        // the same supplier at another client.
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        var b = NewClient(db, "Клиент Б ЕООД", "999000070");
        var atA = new PartyRecord { Name = SoftwareADemo.EuSupplierName, Vat = SoftwareADemo.EuSupplierVat, Country = "DE", City = "Test" };
        db.SaveParty(a.Id, atA);
        db.SaveParty(b.Id, new PartyRecord { Name = SoftwareADemo.EuSupplierName, Vat = SoftwareADemo.EuSupplierVat, Country = "DE" });
        db.FillFromRegistry(b.Id);
        Assert.Equal("Test", db.Parties(b.Id).Single().City);
        var entry = db.RegistryEntries().Single();
        Assert.Equal(("Test", RegistrySources.Client, a.Id), (entry.City, entry.Source, entry.OriginClientId));

        // Emptied by hand where the register learned it: it leaves the register and the other client, and stays empty.
        var p = db.Parties(a.Id).Single();
        p.City = "";
        var saved = db.SaveParties(a.Id, new[] { p });
        Assert.Equal((1, 1), (saved.RegistryCorrected, saved.PartiesUpdated));
        Assert.Empty(saved.ComesBack);
        entry = db.RegistryEntries().Single();
        Assert.Equal(("DE", "", RegistrySources.Client, a.Id), (entry.Country, entry.City, entry.Source, entry.OriginClientId));
        Assert.Empty(db.FillFromRegistry(a.Id).Filled);
        Assert.Empty(db.FillFromRegistry(b.Id).Filled);
        Assert.Equal(("DE", ""), (db.Parties(a.Id).Single().Country, db.Parties(a.Id).Single().City));
        Assert.Equal(("DE", ""), (db.Parties(b.Id).Single().Country, db.Parties(b.Id).Single().City));

        // The real city typed in later is learned as before and reaches the other client at its next fill.
        p = db.Parties(a.Id).Single();
        p.City = "München";
        Assert.Equal(0, db.SaveParties(a.Id, new[] { p }).RegistryCorrected);
        Assert.Equal("München", db.RegistryEntries().Single().City);
        Assert.Single(db.FillFromRegistry(b.Id).Filled);
        Assert.Equal("München", db.Parties(b.Id).Single().City);

        // A correction of it reaches the register too, and the other client, which had it from the register.
        p = db.Parties(a.Id).Single();
        p.City = "Berlin";
        saved = db.SaveParties(a.Id, new[] { p });
        Assert.Equal((1, 1), (saved.RegistryCorrected, saved.PartiesUpdated));
        Assert.Equal("Berlin", db.RegistryEntries().Single().City);
        Assert.Equal("Berlin", db.Parties(b.Id).Single().City);

        // Without a country and a city the entry has no address left, and so no client it came from; the VAT number
        // still proves the country, as for an entry added without an address.
        p = db.Parties(a.Id).Single();
        (p.Country, p.City) = ("", "");
        db.SaveParties(a.Id, new[] { p });
        entry = db.RegistryEntries().Single();
        Assert.Equal(("DE", "", "", (long?)null), (entry.Country, entry.City, entry.Source, entry.OriginClientId));
    }

    [Fact]
    public void A_value_from_vies_another_client_or_a_checked_entry_stays_and_comes_back()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        var b = NewClient(db, "Клиент Б ЕООД", "999000070");
        var vat = "BG" + SoftwareADemo.SupplierEik;
        db.SaveParty(a.Id, new PartyRecord { Name = SoftwareADemo.SupplierName, Vat = vat, Country = "BG", City = "Пловдив" });
        db.SaveParty(b.Id, new PartyRecord { Name = SoftwareADemo.SupplierName, Vat = vat, Country = "BG" });
        db.FillFromRegistry(b.Id);

        // Client B had the city from the register, which learned it from client A: emptying it at B changes nothing there.
        var p = db.Parties(b.Id).Single();
        p.City = "";
        var saved = db.SaveParties(b.Id, new[] { p });
        Assert.Equal(0, saved.RegistryCorrected);
        Assert.Equal(p.Id, Assert.Single(saved.ComesBack).Id);
        Assert.Equal("Пловдив", db.RegistryEntries().Single().City);
        Assert.Single(db.FillFromRegistry(b.Id).Filled);
        Assert.Equal("Пловдив", db.Parties(b.Id).Single().City);

        // An entry marked as checked keeps its value even against the client it came from.
        var entry = db.RegistryEntries().Single();
        entry.Verified = true;
        db.SaveRegistryEntry(entry);
        p = db.Parties(a.Id).Single();
        p.City = "";
        saved = db.SaveParties(a.Id, new[] { p });
        Assert.Equal((0, 1), (saved.RegistryCorrected, saved.ComesBack.Count));
        Assert.Equal("Пловдив", db.RegistryEntries().Single().City);

        // As does a value typed in the register (its source is then the register's own).
        entry = db.RegistryEntries().Single();
        (entry.Verified, entry.City, entry.Source) = (false, "Асеновград", RegistrySources.User);
        db.SaveRegistryEntry(entry);
        p = db.Parties(a.Id).Single();
        Assert.Equal("Асеновград", p.City);
        p.City = "";
        saved = db.SaveParties(a.Id, new[] { p });
        Assert.Equal((0, 1), (saved.RegistryCorrected, saved.ComesBack.Count));

        // The imports never correct the register, even where it learned the value from the same client.
        var landlord = new PartyRecord { Name = SoftwareADemo.LandlordName, Vat = "BG" + SoftwareADemo.LandlordEik, Country = "BG", City = "Перник" };
        db.SaveParty(a.Id, landlord);
        landlord.City = "";
        Assert.Equal(0, db.SaveParties(a.Id, new[] { landlord }, PartySources.Reports).RegistryCorrected);
        Assert.Equal("Перник", db.RegistryEntries().Single(e => e.Name == SoftwareADemo.LandlordName).City);
    }

    [Fact]
    public void A_correction_reaches_only_the_other_clients_parties_that_took_the_value_from_the_register()
    {
        var db = new ClientDb(DbPath);
        var clients = new[] { NewClient(db, "Клиент А ЕООД", "999000063"), NewClient(db, "Клиент Б ЕООД", "999000070"), NewClient(db, "Клиент В ЕООД", "999000087") };
        var vat = "BG" + SoftwareADemo.CustomerEik;
        db.SaveParty(clients[0].Id, new PartyRecord { Name = SoftwareADemo.CustomerName, Vat = vat, Country = "BG", City = "Тест" });
        // Client B takes the city from the register; client C's own import printed the same word.
        db.SaveParty(clients[1].Id, new PartyRecord { Name = SoftwareADemo.CustomerName, Vat = vat, Country = "BG" });
        db.FillFromRegistry(clients[1].Id);
        db.SaveParties(clients[2].Id, new[] { new PartyRecord { Name = SoftwareADemo.CustomerName, Vat = vat, Country = "BG", City = "Тест" } }, PartySources.Reports);

        var p = db.Parties(clients[0].Id).Single();
        p.City = "Варна";
        var saved = db.SaveParties(clients[0].Id, new[] { p });
        Assert.Equal((1, 1), (saved.RegistryCorrected, saved.PartiesUpdated));
        Assert.Equal("Варна", db.Parties(clients[1].Id).Single().City);
        Assert.Equal("Тест", db.Parties(clients[2].Id).Single().City);
    }

    [Fact]
    public void A_registration_number_matches_with_the_same_country_or_name_and_a_name_alone_is_only_a_suggestion()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        var b = NewClient(db, "Клиент Б ЕООД", "999000070");
        db.SaveParties(a.Id, new[]
        {
            new PartyRecord { Name = "Beta Logistics LLC", Registration = "404012345", Country = "GE", City = "Batumi" },
            new PartyRecord { Name = "Alpha Trade LLC", Country = "GE", City = "Tbilisi" },
        });
        Assert.Equal(2, db.RegistryEntries().Count);

        var sameName = new PartyRecord { Name = "BETA LOGISTICS LLC", Registration = "404012345" };
        var otherName = new PartyRecord { Name = "Gamma Oil LLC", Registration = "404012345" };
        var nameOnly = new PartyRecord { Name = "ALPHA TRADE LLC" };
        db.SaveParties(b.Id, new[] { sameName, otherName, nameOnly });
        // Another name with the same number is another company: an entry of its own. A name without an address adds nothing.
        Assert.Equal(3, db.RegistryEntries().Count);

        var fill = db.FillFromRegistry(b.Id);
        Assert.Equal(new[] { sameName.Id }, fill.Filled.Select(p => p.Id));
        var parties = db.Parties(b.Id).ToDictionary(p => p.Id);
        Assert.Equal(("GE", "Batumi"), (parties[sameName.Id].Country, parties[sameName.Id].City));
        Assert.Equal("", parties[otherName.Id].City);
        Assert.Equal("", parties[nameOnly.Id].City);

        var matches = db.RegistryMatches(b.Id, allowWeak: true);
        var suggestion = matches[nameOnly.Id];
        Assert.Equal((MatchStrength.Weak, "Tbilisi"), (suggestion.Strength, suggestion.Entry.City));
        Assert.False(db.RegistryMatches(b.Id, allowWeak: false).ContainsKey(nameOnly.Id));

        Assert.Equal(1, db.AcceptRegistry(b.Id, new[] { (nameOnly.Id, suggestion.Entry.Id) }));
        var accepted = db.Parties(b.Id).Single(p => p.Id == nameOnly.Id);
        Assert.Equal(("GE", "Tbilisi", suggestion.Entry.Id), (accepted.Country, accepted.City, accepted.RegistryId));
        Assert.Equal(3, db.RegistryEntries().Count);
        Assert.Equal(2, db.RegistryEntries().Single(e => e.Id == suggestion.Entry.Id).ClientCount);
    }

    [Fact]
    public void Natural_persons_stay_with_their_client()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        db.SaveParties(a.Id, new[]
        {
            new PartyRecord { Name = "Иван Петров Иванов", Registration = Egn, Country = "BG", City = "София" },
            new PartyRecord { Name = "Иван Петров Иванов", Vat = "BG" + Egn, Country = "BG", City = "София" },
        });
        Assert.Empty(db.RegistryEntries());
        Assert.All(db.Parties(a.Id), p => Assert.Null(p.RegistryId));
    }

    [Fact]
    public void A_party_saved_under_another_client_does_not_touch_the_register()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        var b = NewClient(db, "Клиент Б ЕООД", "999000070");
        var party = new PartyRecord { Name = SoftwareADemo.CustomerName, Vat = "BG" + SoftwareADemo.CustomerEik, Country = "BG", City = "София" };
        db.SaveParty(a.Id, party);
        party.City = "Варна";
        db.SaveParty(b.Id, party);
        Assert.Equal("София", db.RegistryEntries().Single().City);
        Assert.Equal(1, db.RegistryEntries().Single().ClientCount);
    }

    [Fact]
    public void Deleting_an_entry_keeps_the_parties_and_their_data()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        db.SaveParty(a.Id, new PartyRecord { Name = SoftwareADemo.CustomerName, Vat = "BG" + SoftwareADemo.CustomerEik, Country = "BG", City = "София" });
        db.DeleteRegistryEntry(db.RegistryEntries().Single().Id);
        Assert.Empty(db.RegistryEntries());
        var p = db.Parties(a.Id).Single();
        Assert.Equal(("София", (long?)null), (p.City, p.RegistryId));
    }

    // ------------------------------------------------------------------ upgrade

    /// <summary>The schema of version 1 (1.1.0-beta.1 … beta.3), to test the upgrade.</summary>
    private const string Version1 = """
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
        """;

    [Fact]
    public void Upgrading_a_version_1_database_starts_the_register_from_the_clients_parties()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        using (var c = new SqliteConnection($"Data Source={DbPath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = Version1 + """
                INSERT INTO clients (id, name, eik, created_utc, updated_utc) VALUES (1, 'Клиент А ЕООД', '999000063', '2026-12-01T00:00:00Z', '2026-12-01T00:00:00Z');
                INSERT INTO clients (id, name, eik, created_utc, updated_utc) VALUES (2, 'Клиент Б ЕООД', '999000070', '2026-12-01T00:00:00Z', '2026-12-01T00:00:00Z');
                INSERT INTO parties (client_id, name, registration, vat, country, city) VALUES (1, 'Доставчик Пример АД', '999000024', 'BG999000024', 'BG', 'Пловдив');
                INSERT INTO parties (client_id, name, registration, vat, country, city) VALUES (2, 'Доставчик Пример АД', '', 'BG999000024', 'BG', '');
                INSERT INTO parties (client_id, name, registration, vat, country, city) VALUES (2, 'Иван Петров Иванов', '9952310000', '', 'BG', 'София');
                PRAGMA user_version = 1;
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var db = new ClientDb(DbPath);

        using (var c = new SqliteConnection($"Data Source={DbPath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            Assert.Equal((long)ClientDb.SchemaVersion, Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        var entry = Assert.Single(db.RegistryEntries());
        Assert.Equal(("Доставчик Пример АД", "Пловдив", 2), (entry.Name, entry.City, entry.ClientCount));
        // The upgrade only links: client B's party gets the city when its data is filled from the register (import or build).
        var atB = db.Parties(2).Single(p => p.Vat.Length > 0);
        Assert.Equal(("", entry.Id), (atB.City, atB.RegistryId));
        Assert.Null(db.Parties(2).Single(p => p.Vat.Length == 0).RegistryId);
        Assert.Equal("Пловдив", Assert.Single(db.FillFromRegistry(2).Filled).City);
    }

    // ------------------------------------------------------------------ the monthly file

    [Fact]
    public void A_month_takes_the_addresses_another_client_filled_in_and_groups_what_is_still_missing()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var db = w.NewDb();
        var (first, _) = SourceWorkflow.FindOrCreateClient(db, set);
        var second = NewClient(db, "Втори Клиент ЕООД", "999000063");
        SourceWorkflow.Import(db, first, set);
        var imported = SourceWorkflow.Import(db, second, set);
        Assert.Equal(0, imported.AddressesFromRegistry);

        // Before: every party of the second client lacks a city; the findings fall into the "party address" group.
        var before = SourceWorkflow.BuildMonth(db, second.Id, set, 2026, 1);
        Assert.Equal(6, before.Assembled.MissingAddress.Count);
        var groups = IssueGroups.Split(before.Build.Issues);
        var address = groups.Single(g => g.Group == IssueGroups.PartyAddress).Issues;
        Assert.Contains(address, i => i.Code == "SA-B-PARTY-ADDR");
        Assert.Contains(address, i => i.Code == "REQ" && i.Field == "City" && i.Sheet == SoftwareADemo.SupplierName);
        Assert.Contains(groups, g => g.Group == IssueGroups.Header && g.Issues.Any(i => i.Code == "HDR-ADDR"));
        Assert.DoesNotContain(before.Build.Issues, i => i.Code == "SA-B-PARTY-REG");

        // The first client's parties are filled in (as in Mapping or the counterparty register).
        foreach (var p in db.Parties(first.Id))
        {
            p.City = p.Country == "DE" ? "Berlin" : "София";
            if (p.Country.Length == 0) p.Country = "BG";
            db.SaveParty(first.Id, p);
        }

        var after = SourceWorkflow.BuildMonth(db, second.Id, set, 2026, 1);
        var info = after.Build.Issues.Single(i => i.Code == "SA-B-PARTY-REG");
        Assert.Equal(Severity.Info, info.Severity);
        Assert.StartsWith("5 parties", info.MessageEn);
        // The private customer is known only by its name: a suggestion, not filled by itself.
        var left = Assert.Single(after.Assembled.MissingAddress);
        Assert.Equal(SoftwareADemo.PrivateCustomerName, left.Name);
        Assert.Equal(MatchStrength.Weak, db.RegistryMatches(second.Id, allowWeak: true)[left.Id].Strength);
        var stillMissing = IssueGroups.Split(after.Build.Issues).Single(g => g.Group == IssueGroups.PartyAddress).Issues;
        // What is left is the private customer: its own record, and the billing address of its invoice (a ledger row).
        Assert.All(stillMissing.Where(i => i.Code == "REQ" && i.Field is "City" or "Country"), i => Assert.Equal(SoftwareADemo.PrivateCustomerName, i.Sheet));
        Assert.All(stillMissing.Where(i => i.Code == "REQ" && i.Field is "BillingCity" or "BillingCountry"), i => Assert.Equal(SoftwareADemo.SalesLedgerFile, i.Sheet));
        Assert.Equal("Berlin", db.Parties(second.Id).Single(p => p.Country == "DE").City);

        // The red test button fills the rest for a trial run: no address findings, a warning instead.
        Assert.Equal(1, db.FillTestValues(second.Id, new[] { left.Id }, "BG", TestValues.DefaultCity));
        var trial = SourceWorkflow.BuildMonth(db, second.Id, set, 2026, 1);
        Assert.Empty(trial.Assembled.MissingAddress);
        Assert.Equal(left.Id, Assert.Single(trial.Assembled.TestAddress).Id);
        var test = trial.Build.Issues.Single(i => i.Code == "SA-B-TEST");
        Assert.Equal(Severity.Warning, test.Severity);
        Assert.Contains(SoftwareADemo.PrivateCustomerName, test.MessageEn);
        Assert.DoesNotContain(IssueGroups.Split(trial.Build.Issues), g => g.Group == IssueGroups.PartyAddress && g.Issues.Any(i => i.Severity == Severity.Error));
        Assert.DoesNotContain(db.RegistryEntries(), e => e.City == TestValues.DefaultCity);

        Assert.Equal(1, db.ClearTestValues(second.Id));
        var again = SourceWorkflow.BuildMonth(db, second.Id, set, 2026, 1);
        Assert.False(again.Build.Issues.Has("SA-B-TEST"));
        Assert.Single(again.Assembled.MissingAddress);
    }

    // ------------------------------------------------------------------ test values

    [Fact]
    public void Test_values_fill_the_chosen_parties_stay_out_of_the_register_and_come_off_again()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        var b = NewClient(db, "Клиент Б ЕООД", "999000070");
        var supplier = new PartyRecord { Name = SoftwareADemo.SupplierName, Vat = "BG" + SoftwareADemo.SupplierEik, Country = "BG" };
        var foreign = new PartyRecord { Name = "Alpha Trade LLC", Registration = "404012345", Notes = "от договора" };
        var done = new PartyRecord { Name = SoftwareADemo.CustomerName, Vat = "BG" + SoftwareADemo.CustomerEik, Country = "BG", City = "София" };
        db.SaveParties(a.Id, new[] { supplier, foreign, done });
        var before = db.RegistryEntries().Select(e => (e.Name, e.Country, e.City)).ToList();

        Assert.Equal(2, db.FillTestValues(a.Id, new[] { supplier.Id, foreign.Id, done.Id }, "ge", " Тест-град "));
        var parties = db.Parties(a.Id).ToDictionary(p => p.Id);
        // Only empty fields are filled: the supplier keeps its own country, the complete party is left alone.
        Assert.Equal(("BG", "Тест-град", "[ТЕСТ град=Тест-град]"), (parties[supplier.Id].Country, parties[supplier.Id].City, parties[supplier.Id].Notes));
        Assert.Equal(("GE", "Тест-град", "[ТЕСТ държава=GE; град=Тест-град] от договора"), (parties[foreign.Id].Country, parties[foreign.Id].City, parties[foreign.Id].Notes));
        Assert.Equal(("BG", "София", ""), (parties[done.Id].Country, parties[done.Id].City, parties[done.Id].Notes));
        Assert.True(TestValues.IsTestCountry(parties[foreign.Id]) && TestValues.IsTestCity(parties[foreign.Id]));
        Assert.False(TestValues.IsTestCountry(parties[supplier.Id]));

        // Saving them again (as Mapping does) teaches the register nothing of the test values.
        db.SaveParties(a.Id, parties.Values);
        Assert.Equal(before, db.RegistryEntries().Select(e => (e.Name, e.Country, e.City)).ToList());

        // Another client has the real city: it replaces the test value at the next fill (import or build).
        db.SaveParty(b.Id, new PartyRecord { Name = SoftwareADemo.SupplierName, Vat = "BG" + SoftwareADemo.SupplierEik, Country = "BG", City = "Пловдив" });
        Assert.Equal(new[] { supplier.Id }, db.FillFromRegistry(a.Id).Filled.Select(p => p.Id));
        var real = db.Parties(a.Id).Single(p => p.Id == supplier.Id);
        Assert.Equal(("Пловдив", ""), (real.City, real.Notes));

        // A test value the user overwrites is theirs: the record keeps only the country, and the register learns the city.
        var f = db.Parties(a.Id).Single(p => p.Id == foreign.Id);
        f.City = "Batumi";
        db.SaveParty(a.Id, f);
        f = db.Parties(a.Id).Single(p => p.Id == foreign.Id);
        Assert.Equal("[ТЕСТ държава=GE] от договора", f.Notes);
        var entry = db.RegistryEntries().Single(e => e.Name == "Alpha Trade LLC");
        Assert.Equal(("", "Batumi"), (entry.Country, entry.City));

        // Removing the test values empties what is still a test value, and only that.
        Assert.Equal(1, db.ClearTestValues(a.Id));
        f = db.Parties(a.Id).Single(p => p.Id == foreign.Id);
        Assert.Equal(("", "Batumi", "от договора"), (f.Country, f.City, f.Notes));
        Assert.Equal(0, db.ClearTestValues(a.Id));
    }

    [Fact]
    public void A_register_correction_replaces_test_values_too()
    {
        var db = new ClientDb(DbPath);
        var a = NewClient(db, "Клиент А ЕООД", "999000063");
        var party = new PartyRecord { Name = SoftwareADemo.LandlordName, Vat = "BG" + SoftwareADemo.LandlordEik, Country = "BG" };
        db.SaveParty(a.Id, party);
        db.FillTestValues(a.Id, new[] { party.Id }, "BG", TestValues.DefaultCity);

        var entry = db.RegistryEntries().Single();
        entry.City = "Перник";
        Assert.Equal(1, db.SaveRegistryEntry(entry).PartiesUpdated);
        var p = db.Parties(a.Id).Single();
        Assert.Equal(("BG", "Перник", ""), (p.Country, p.City, p.Notes));
    }

    // ------------------------------------------------------------------ country hints

    [Theory]
    [InlineData("Alpha Trade Sp. z o.o.", "", "", "PL")]
    [InlineData("Beta Kft.", "", "", "HU")]
    [InlineData("Gamma OÜ", "", "", "EE")]
    [InlineData("SIA Delta", "", "", "LV")]
    [InlineData("UAB Epsilon", "", "", "LT")]
    [InlineData("Zeta A/S", "", "", "DK")]
    [InlineData("ТОВ «Зета»", "", "", "UA")]
    [InlineData("Бета ДООЕЛ Скопје", "", "", "MK")]
    [InlineData("Ѓорѓи Трејд", "", "", "MK")]
    [InlineData("შპს ალფა", "", "", "GE")]
    [InlineData("Άλφα Εμπορική", "", "", "GR")]
    [InlineData("Клиент Пример ЕООД", "", "", "BG")]
    [InlineData("„Доставчик Пример“ АД", "", "", "BG")]
    [InlineData("Alpha Trade", "", "el 123 456 789", "GR")]
    [InlineData("Alpha Trade", "", "XI123456789", "GB")]
    [InlineData("Alpha AG", "", "CHE-123.456.789", "CH")]
    [InlineData("Пример", "999000017", "", "BG")]
    [InlineData("Иван Петров", "9952310000", "", "BG")]
    public void A_country_is_suggested_from_what_only_one_country_uses(string name, string registration, string vat, string country)
    {
        var hint = Core.Identifiers.CountryHints.Suggest(name, registration, vat);
        Assert.NotNull(hint);
        Assert.Equal(country, hint.Country);
        Assert.False(string.IsNullOrWhiteSpace(hint.ReasonBg));
        Assert.False(string.IsNullOrWhiteSpace(hint.ReasonEn));
    }

    [Theory]
    [InlineData("Eta Logistics LLC")]
    [InlineData("Theta GmbH")]
    [InlineData("Iota S.R.L.")]
    [InlineData("Kappa d.o.o.")]
    [InlineData("Lambda Ltd")]
    [InlineData("ООО «Ромашка»")]
    [InlineData("Јавно претпријатие АД")]
    [InlineData("Wellness Spa")]
    [InlineData("SL Logistics")]
    [InlineData("Mu Trading Inc.")]
    [InlineData("Nu Trading A.S.")]
    [InlineData("Xi Logistika a. s.")]
    public void Forms_that_many_countries_use_suggest_nothing(string name) =>
        Assert.Null(Core.Identifiers.CountryHints.Suggest(name, "", ""));

    [Fact]
    public void Findings_fall_into_the_groups_that_have_a_form_to_fix_them()
    {
        Issue I(string code, string? sheet = null, string? field = null, string? key = null) =>
            new(Severity.Error, code, "", "") { Sheet = sheet, Field = field, Key = key };

        Assert.Equal(IssueGroups.PartyAddress, IssueGroups.Of(I("REQ", "Alpha Trade LLC", "City")));
        Assert.Equal(IssueGroups.PartyAddress, IssueGroups.Of(I("REQ", "Клиенти", "Country")));
        Assert.Equal(IssueGroups.PartyAddress, IssueGroups.Of(I("SA-B-PARTY-ADDR")));
        Assert.Equal(IssueGroups.Header, IssueGroups.Of(I("REQ", "Фирма", "City")));
        Assert.Equal(IssueGroups.Header, IssueGroups.Of(I("HDR-CONTACT", "Фирма")));
        Assert.Equal(IssueGroups.Other, IssueGroups.Of(I("XSD", "XML", "City")));
        Assert.Equal(IssueGroups.NraAccount, IssueGroups.Of(I("SA-B-NRA")));
        Assert.Equal(IssueGroups.NraAccount, IssueGroups.Of(I("REQ", "Alpha Trade LLC", "AccountID")));
        Assert.Equal(IssueGroups.TaxCodes, IssueGroups.Of(I("SA-B-INV-COLS", key: Assembler.TaxDecisionKey(true, "12", new DateOnly(2026, 1, 5)))));
        Assert.Equal(IssueGroups.Other, IssueGroups.Of(I("GL-BALANCE")));
        // The invoice lines' required fields: the product with the products, quantity and price with the quantities.
        Assert.Equal(IssueGroups.Products, IssueGroups.Of(I("REQ", SoftwareADemo.JournalFile, "ProductCode")));
        Assert.Equal(IssueGroups.Quantities, IssueGroups.Of(I("REQ", SoftwareADemo.JournalFile, "Quantity")));
        Assert.Equal(IssueGroups.Quantities, IssueGroups.Of(I("REQ", SoftwareADemo.SalesLedgerFile, "UnitPrice")));
    }
}
