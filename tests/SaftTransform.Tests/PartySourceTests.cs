using System.Globalization;
using Microsoft.Data.Sqlite;
using SaftTransform.Core.Lookup;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;

namespace SaftTransform.Tests;

/// <summary>Where a party's EIK, VAT number and address came from: the reports, Excel, by hand, AI, VIES or the register.</summary>
public sealed class PartySourceTests
{
    private const string Eik1 = "999000063";

    private static (ClientDb Db, ClientRecord Client) NewClient(SoftwareAWorkspace w)
    {
        var db = w.NewDb();
        var client = new ClientRecord { Name = "Демо Търговия ЕООД", Eik = "999000009", Profile = SourceWorkflow.Profile };
        db.SaveClient(client);
        return (db, client);
    }

    private static PartyRecord Reload(ClientDb db, long clientId, long id) => db.Parties(clientId).Single(p => p.Id == id);

    [Fact]
    public void A_value_no_step_claims_was_typed_by_hand_and_an_unchanged_one_keeps_its_source()
    {
        using var w = new SoftwareAWorkspace();
        var (db, client) = NewClient(w);
        var p = new PartyRecord { Name = "Алфа Строй", Registration = Eik1, Country = "BG", City = "Пловдив" };
        db.SaveParty(client.Id, p);
        p = Reload(db, client.Id, p.Id);
        Assert.Equal((PartySources.User, "", PartySources.User), (p.RegistrationSource, p.VatSource, p.AddressSource));

        // A step sets the source of what it fills (here the AI); the rest keeps its own.
        p.Vat = "BG" + Eik1;
        p.VatSource = PartySources.Ai;
        db.SaveParties(client.Id, new[] { p });
        p = Reload(db, client.Id, p.Id);
        Assert.Equal((PartySources.User, PartySources.Ai), (p.RegistrationSource, p.VatSource));

        // Changed again with no step saying so: by hand. Emptied: no source.
        p.Vat = "BG999000070";
        p.City = "";
        p.Country = "";
        db.SaveParties(client.Id, new[] { p });
        p = Reload(db, client.Id, p.Id);
        Assert.Equal((PartySources.User, ""), (p.VatSource, p.AddressSource));
    }

    [Fact]
    public void Saving_for_a_workbook_marks_only_the_values_that_changed()
    {
        using var w = new SoftwareAWorkspace();
        var (db, client) = NewClient(w);
        var p = new PartyRecord { Name = "Бета Трейд", Registration = Eik1, RegistrationSource = PartySources.Reports };
        db.SaveParties(client.Id, new[] { p }, PartySources.Reports);
        var copy = Reload(db, client.Id, p.Id);
        copy.Country = "BG";
        copy.City = "Варна";
        db.SaveParties(client.Id, new[] { copy }, PartySources.Excel);
        copy = Reload(db, client.Id, p.Id);
        Assert.Equal((PartySources.Reports, PartySources.Excel), (copy.RegistrationSource, copy.AddressSource));
    }

    [Fact]
    public void Parties_imported_from_the_reports_have_their_numbers_from_the_reports()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var db = w.NewDb();
        var (client, _) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set);
        var withNumbers = db.Parties(client.Id).Where(p => p.Registration.Length > 0 || p.Vat.Length > 0).ToList();
        Assert.NotEmpty(withNumbers);
        Assert.All(withNumbers.Where(p => p.Registration.Length > 0), p => Assert.Equal(PartySources.Reports, p.RegistrationSource));
        Assert.All(withNumbers.Where(p => p.Vat.Length > 0), p => Assert.Equal(PartySources.Reports, p.VatSource));
    }

    [Fact]
    public void What_the_AI_fills_is_marked_and_undone_with_the_values()
    {
        var p = new PartyRecord { Id = 1, Name = "Алфа Строй", Registration = Eik1, RegistrationSource = PartySources.Reports };
        var row = new AiPartyRow(6, $"{PartyAiWorkbook.PartiesSheet}!6", 1, "", Eik1, "BG" + Eik1, "BG", "Пловдив", "ул. Примерна 1", "4000", "", AiCertainty.High, "", "", "")
        {
            Apply = true,
        };
        var done = PartyAiWorkbook.Apply(p, row);
        Assert.Equal((PartySources.Reports, PartySources.Ai, PartySources.Ai), (p.RegistrationSource, p.VatSource, p.AddressSource));
        PartyAiWorkbook.Undo(p, done);
        Assert.Equal((PartySources.Reports, "", ""), (p.RegistrationSource, p.VatSource, p.AddressSource));
    }

    [Fact]
    public void An_address_VIES_gave_the_register_reaches_the_party_as_from_VIES()
    {
        using var w = new SoftwareAWorkspace();
        var (db, client) = NewClient(w);
        var p = new PartyRecord { Name = "Алфа Строй", Registration = Eik1, Vat = "BG" + Eik1, Country = "BG" };
        db.SaveParties(client.Id, new[] { p }, PartySources.Reports);
        var e = db.Registry().Match(Reload(db, client.Id, p.Id), allowWeak: false)!.Entry;
        var answer = ViesClient.Parse("BG", Eik1, 200,
            $$"""{"countryCode":"BG","vatNumber":"{{Eik1}}","valid":true,"name":"АЛФА СТРОЙ ЕООД","address":"ул.ПРИМЕРНА №1 гр.ПЛОВДИВ 4000"}""");
        Assert.Equal(ViesOutcome.Filled, ViesLookup.Apply(e, answer));
        Assert.Equal(ViesResults.Valid, e.ViesResult);
        db.SaveRegistryEntry(e);
        var after = Reload(db, client.Id, p.Id);
        Assert.Equal(("Пловдив", PartySources.Vies), (after.City, after.AddressSource));
        Assert.Equal(ViesResults.Valid, db.RegistryEntries().Single(x => x.Id == e.Id).ViesResult);
    }

    [Fact]
    public void Upgrading_a_version_2_database_finds_the_numbers_printed_in_the_reports_and_the_VIES_answers()
    {
        using var w = new SoftwareAWorkspace();
        var path = Path.Combine(w.Root, "db", "clients.db");
        long fromReports, typed, invalid;
        {
            var (db, client) = NewClient(w);
            var a = new PartyRecord { Name = "Алфа Строй", Registration = Eik1, Vat = "BG" + Eik1, Country = "BG" };
            var b = new PartyRecord { Name = "Бета Трейд", Registration = "999000070", Country = "BG" };
            db.SaveParties(client.Id, new[] { a, b });
            db.SetPartyKeys(client.Id, new[] { new PartyKey(PartyKinds.Id, "BG" + Eik1, a.Id) });
            fromReports = a.Id;
            typed = b.Id;
            var entry = db.Registry().Match(Reload(db, client.Id, b.Id), allowWeak: false)!.Entry;
            entry.CheckedUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            entry.Notes = "VIES 2026-12-01: невалиден ДДС номер / not a valid VAT number";
            db.SaveRegistryEntry(entry);
            invalid = entry.Id;
        }
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            // Back to schema 2: without the columns schema 3 adds.
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE parties DROP COLUMN reg_source;
                ALTER TABLE parties DROP COLUMN vat_source;
                ALTER TABLE parties DROP COLUMN address_source;
                ALTER TABLE registry DROP COLUMN vies_result;
                PRAGMA user_version = 2;
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var upgraded = new ClientDb(path);
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            Assert.Equal((long)ClientDb.SchemaVersion, Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        var clientId = upgraded.Clients().Single().Id;
        var a2 = Reload(upgraded, clientId, fromReports);
        var b2 = Reload(upgraded, clientId, typed);
        Assert.Equal((PartySources.Reports, PartySources.Reports), (a2.RegistrationSource, a2.VatSource));
        Assert.Equal("", b2.RegistrationSource);
        Assert.Equal(ViesResults.Invalid, upgraded.RegistryEntries().Single(e => e.Id == invalid).ViesResult);
    }
}
