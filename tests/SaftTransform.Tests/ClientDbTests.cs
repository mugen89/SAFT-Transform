using System.Globalization;
using Microsoft.Data.Sqlite;
using SaftTransform.Core.Model;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;

namespace SaftTransform.Tests;

/// <summary>The client database: schema, round trips, upserts, merges and the cascade on delete.</summary>
public sealed class ClientDbTests : IDisposable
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

    private static readonly string[] ClientTables = { "accounts", "imports", "invoice_lines", "parties", "party_keys", "products", "resolutions" };

    private object? Scalar(string sql)
    {
        using var c = new SqliteConnection($"Data Source={DbPath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private long Count(string table, long clientId) =>
        Convert.ToInt64(Scalar($"SELECT COUNT(*) FROM {table} WHERE client_id = {clientId.ToString(CultureInfo.InvariantCulture)}"), CultureInfo.InvariantCulture);

    private static ClientRecord NewClient(ClientDb db, string name = DemoData.CompanyName, string eik = DemoData.CompanyEik)
    {
        var client = new ClientRecord { Name = name, Eik = eik, Profile = SourceWorkflow.Profile };
        db.SaveClient(client);
        return client;
    }

    [Fact]
    public void New_database_gets_the_schema_and_keeps_its_data_when_reopened()
    {
        var db = new ClientDb(DbPath);

        Assert.Equal(Path.GetFullPath(DbPath), db.Path);
        Assert.True(File.Exists(DbPath));
        Assert.Equal(ClientDb.SchemaVersion, Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture));
        var tables = new List<string>();
        using (var c = new SqliteConnection($"Data Source={DbPath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }
        Assert.Equal(new[] { "accounts", "clients", "imports", "invoice_lines", "parties", "party_keys", "products", "registry", "registry_keys", "resolutions" }, tables);

        var id = NewClient(db).Id;
        var reopened = new ClientDb(DbPath);
        Assert.Equal(DemoData.CompanyName, reopened.Client(id)!.Name);
    }

    [Fact]
    public void Database_of_a_newer_program_is_refused()
    {
        _ = new ClientDb(DbPath);
        Scalar($"PRAGMA user_version = {ClientDb.SchemaVersion + 1}");

        var ex = Assert.Throws<InvalidOperationException>(() => new ClientDb(DbPath));
        Assert.Contains("newer version", ex.Message);
    }

    [Fact]
    public void Client_round_trip_keeps_the_header_and_the_options()
    {
        var db = new ClientDb(DbPath);
        var client = new ClientRecord
        {
            Name = "  " + DemoData.CompanyName + "  ",
            Eik = " " + DemoData.CompanyEik + " ",
            Profile = SourceWorkflow.Profile,
            Notes = "Месечно подаване",
            Header = new Header
            {
                AuditFileDateCreated = new DateOnly(2026, 2, 3),
                TaxAccountingBasis = "A",
                Company = new CompanyHeader
                {
                    RegistrationNumber = DemoData.CompanyEik,
                    Name = DemoData.CompanyName,
                    Addresses = { new Address { StreetName = "ул. „Примерна“", Number = "1", City = "София", PostalCode = "1000", Region = "BG-22", Country = "BG" } },
                    Contacts =
                    {
                        new Contact
                        {
                            ContactPerson = new PersonName { FirstName = "Мария", LastName = "Петрова" },
                            Telephone = { "+359 2 123 4567" }, Email = { "office@demo-targovia.example" },
                        },
                    },
                    BankAccounts = { new BankAccount { IBANNumber = SoftwareADemo.Iban, AccountName = "Разплащателна сметка в евро" } },
                },
                Ownership = new Ownership { IsPartOfGroup = "5" },
            },
            Options = new ClientOptions
            {
                LastFolder = @"C:\Exports\Demo",
                OutputFolder = @"C:\SAF-T",
                QuantityOneWhenUnknown = true,
                JournalIds = { ["Продажби"] = "1", ["Банка"] = "3" },
                TaxCodes = { ["sales:23"] = "100218" },
                CustomerAccountPrefixes = new() { "411", "4111" },
            },
        };

        var id = db.SaveClient(client);

        Assert.True(id > 0);
        Assert.Equal(id, client.Id);
        Assert.NotEqual(default, client.CreatedUtc);
        var loaded = db.Client(id)!;
        Assert.Equal(DemoData.CompanyName, loaded.Name);
        Assert.Equal(DemoData.CompanyEik, loaded.Eik);
        Assert.Equal(SourceWorkflow.Profile, loaded.Profile);
        Assert.Equal("Месечно подаване", loaded.Notes);
        Assert.Equal(client.CreatedUtc, loaded.CreatedUtc, TimeSpan.FromSeconds(1));
        Assert.Equal(DateTimeKind.Utc, loaded.CreatedUtc.Kind);

        var h = loaded.Header;
        Assert.Equal(new DateOnly(2026, 2, 3), h.AuditFileDateCreated);
        Assert.Equal((DemoData.CompanyEik, DemoData.CompanyName), (h.Company.RegistrationNumber, h.Company.Name));
        var address = Assert.Single(h.Company.Addresses);
        Assert.Equal(("ул. „Примерна“", "1", "София", "1000", "BG-22", "BG"), (address.StreetName, address.Number, address.City, address.PostalCode, address.Region, address.Country));
        var contact = Assert.Single(h.Company.Contacts);
        Assert.Equal(("Мария", "Петрова"), (contact.ContactPerson!.FirstName, contact.ContactPerson.LastName));
        Assert.Equal(new[] { "+359 2 123 4567" }, contact.Telephone);
        Assert.Equal(new[] { "office@demo-targovia.example" }, contact.Email);
        Assert.Equal(SoftwareADemo.Iban, Assert.Single(h.Company.BankAccounts).IBANNumber);
        Assert.Equal("5", h.Ownership.IsPartOfGroup);

        var o = loaded.Options;
        Assert.Equal((@"C:\Exports\Demo", @"C:\SAF-T", true), (o.LastFolder, o.OutputFolder, o.QuantityOneWhenUnknown));
        Assert.Equal("1", o.JournalIds["Продажби"]);
        Assert.Equal("3", o.JournalIds["Банка"]);
        Assert.Equal("100218", Assert.Single(o.TaxCodes).Value);
        // Lists are replaced, not added to the defaults.
        Assert.Equal(new[] { "411", "4111" }, o.CustomerAccountPrefixes);
        Assert.Equal(new[] { "401", "402", "403" }, o.SupplierAccountPrefixes);

        // Update.
        loaded.Name = "Демо Търговия 2 ЕООД";
        loaded.Options.QuantityOneWhenUnknown = false;
        Assert.Equal(id, db.SaveClient(loaded));
        var all = db.Clients();
        Assert.Equal("Демо Търговия 2 ЕООД", Assert.Single(all).Name);
        Assert.False(all[0].Options.QuantityOneWhenUnknown);
        Assert.True(all[0].UpdatedUtc >= all[0].CreatedUtc);
    }

    [Fact]
    public void Clients_are_listed_by_name_and_default_options_stay_the_defaults()
    {
        var db = new ClientDb(DbPath);
        NewClient(db, "beta Example Ltd", "999000063");
        NewClient(db, "Alpha Example Ltd", "999000070");

        var clients = db.Clients();

        Assert.Equal(new[] { "Alpha Example Ltd", "beta Example Ltd" }, clients.Select(c => c.Name));
        Assert.All(clients, c => Assert.Equal(new[] { "411", "412", "413" }, c.Options.CustomerAccountPrefixes));
        Assert.All(clients, c => Assert.Empty(c.Options.JournalIds));
        Assert.Null(db.Client(12345));
    }

    [Fact]
    public void SaveAccounts_inserts_and_updates_and_keeps_the_accounting_order()
    {
        var db = new ClientDb(DbPath);
        var c = NewClient(db);
        db.SaveAccounts(c.Id, new[]
        {
            new AccountMap { Account = "602/10", Name = "Други услуги", NraAccount = "60212", AccountType = "Active", Origin = "auto" },
            new AccountMap { Account = " 411 ", Name = "Клиенти", NraAccount = " 411 ", AccountType = "Bifunctional", Analytics = Analytics.Customers, Origin = "auto" },
            new AccountMap { Account = "602/2", Name = "Наем на офис", NraAccount = "60202", AccountType = "Active", Origin = "auto" },
            new AccountMap { Account = "4111", Name = "Клиенти в USD", Currency = " usd ", QuantityMeaning = "currency", Origin = "auto" },
        });

        var accounts = db.Accounts(c.Id);
        Assert.Equal(new[] { "411", "4111", "602/2", "602/10" }, accounts.Select(a => a.Account));
        Assert.Equal("411", accounts[0].NraAccount);
        Assert.Equal(Analytics.Customers, accounts[0].Analytics);
        Assert.Equal(("USD", "currency"), (accounts[1].Currency, accounts[1].QuantityMeaning));
        Assert.True(accounts[2].IsSubAccount);

        db.SaveAccounts(c.Id, new[] { new AccountMap { Account = "411", Name = "Клиенти", NraAccount = "411", AccountType = "Bifunctional", Analytics = Analytics.Customers, Confirmed = true, Origin = "user" } });
        accounts = db.Accounts(c.Id);
        Assert.Equal(4, accounts.Count);
        Assert.Equal((true, "user"), (accounts[0].Confirmed, accounts[0].Origin));
        Assert.False(accounts[1].Confirmed);

        db.DeleteAccount(c.Id, "4111");
        Assert.Equal(new[] { "411", "602/2", "602/10" }, db.Accounts(c.Id).Select(a => a.Account));
    }

    [Fact]
    public void SaveParty_inserts_with_a_new_id_then_updates_the_same_row()
    {
        var db = new ClientDb(DbPath);
        var c = NewClient(db);
        var party = new PartyRecord
        {
            Name = " Клиент Пример ООД ", Registration = " 999000017 ", Vat = "bg999000017", Country = "bg", SaftId = " 10999000017 ", Related = "", Currency = "eur",
        };

        var id = db.SaveParty(c.Id, party);

        Assert.True(id > 0);
        Assert.Equal(id, party.Id);
        var stored = Assert.Single(db.Parties(c.Id));
        Assert.Equal(id, stored.Id);
        Assert.Equal(("Клиент Пример ООД", "999000017", "BG999000017", "BG", "10999000017", "N", "EUR"),
            (stored.Name, stored.Registration, stored.Vat, stored.Country, stored.SaftId, stored.Related, stored.Currency));

        stored.City = "София";
        stored.Confirmed = true;
        stored.Notes = "проверен";
        Assert.Equal(id, db.SaveParty(c.Id, stored));
        var updated = Assert.Single(db.Parties(c.Id));
        Assert.Equal(("София", true, "проверен"), (updated.City, updated.Confirmed, updated.Notes));

        // Several at once: one new, one changed.
        var supplier = new PartyRecord { Name = "Доставчик Пример АД", Vat = "BG999000024", Country = "BG" };
        updated.Street = "ул. „Примерна“ 5";
        db.SaveParties(c.Id, new[] { updated, supplier });
        Assert.True(supplier.Id > id);
        var parties = db.Parties(c.Id);
        Assert.Equal(2, parties.Count);
        Assert.Equal("ул. „Примерна“ 5", parties.Single(p => p.Id == id).Street);

        // A party is changed only under its own client.
        var other = NewClient(db, "Друг Клиент ЕООД", "999000063");
        updated.City = "Варна";
        db.SaveParty(other.Id, updated);
        Assert.Equal("София", db.Parties(c.Id).Single(p => p.Id == id).City);
        Assert.Empty(db.Parties(other.Id));
    }

    [Fact]
    public void Party_keys_move_between_parties_and_merging_keeps_every_key()
    {
        var db = new ClientDb(DbPath);
        var c = NewClient(db);
        var keep = new PartyRecord { Name = "Клиент Пример ООД" };
        var remove = new PartyRecord { Name = "Клиент Пример" };
        db.SaveParty(c.Id, keep);
        db.SaveParty(c.Id, remove);
        db.SetPartyKeys(c.Id, new[]
        {
            new PartyKey(PartyKinds.Sub, "411/1", keep.Id),
            new PartyKey(PartyKinds.Id, "BG999000017", keep.Id),
            new PartyKey(PartyKinds.Sub, "411/7", remove.Id),
            new PartyKey(PartyKinds.Name, "KЛИEHT ПPИMEP", remove.Id),
        });
        Assert.Equal(4, db.PartyKeys(c.Id).Count);

        // An existing key is moved, not duplicated.
        db.SetPartyKeys(c.Id, new[] { new PartyKey(PartyKinds.Id, "BG999000017", remove.Id) });
        var keys = db.PartyKeys(c.Id);
        Assert.Equal(4, keys.Count);
        Assert.Equal(remove.Id, keys.Single(k => k.Kind == PartyKinds.Id).PartyId);

        db.RemovePartyKey(c.Id, PartyKinds.Sub, "411/7");
        Assert.Equal(3, db.PartyKeys(c.Id).Count);

        db.MergeParties(c.Id, keep.Id, remove.Id);
        Assert.Equal(new[] { keep.Id }, db.Parties(c.Id).Select(p => p.Id));
        keys = db.PartyKeys(c.Id);
        Assert.Equal(3, keys.Count);
        Assert.All(keys, k => Assert.Equal(keep.Id, k.PartyId));

        db.MergeParties(c.Id, keep.Id, keep.Id);
        Assert.Single(db.Parties(c.Id));

        // Deleting a party deletes its keys.
        db.DeleteParty(c.Id, keep.Id);
        Assert.Empty(db.Parties(c.Id));
        Assert.Empty(db.PartyKeys(c.Id));
    }

    [Fact]
    public void Products_are_keyed_by_code_without_case_and_code_zero_is_not_stored()
    {
        var db = new ClientDb(DbPath);
        var c = NewClient(db);
        db.SaveProducts(c.Id, new[]
        {
            new ProductMap { ProductCode = " abc-1 ", Account = "702", Description = "Стока", GoodsServices = "01", CnCode = "84713000", Uom = "H87" },
            new ProductMap { ProductCode = "0", Account = "602", Description = "Разходи" },
            new ProductMap { ProductCode = "  ", Description = "Без код" },
            new ProductMap { ProductCode = "S-1", Description = "Услуга", GoodsServices = "02", CnCode = "00000000", Uom = "HUR" },
        });

        var products = db.Products(c.Id);
        // Products with a default account first, then the others by code.
        Assert.Equal(new[] { "abc-1", "S-1" }, products.Select(p => p.ProductCode));

        db.SaveProducts(c.Id, new[] { new ProductMap { ProductCode = "ABC-1", Account = "702", Description = "Стока (нова)", GoodsServices = "01", CnCode = "84713000", Uom = "H87" } });
        products = db.Products(c.Id);
        Assert.Equal(2, products.Count);
        var goods = products.Single(p => p.Account == "702");
        Assert.Equal("Стока (нова)", goods.Description);
        Assert.Equal("abc-1", goods.ProductCode); // the first spelling stays

        db.DeleteProduct(c.Id, "ABC-1");
        Assert.Equal(new[] { "S-1" }, db.Products(c.Id).Select(p => p.ProductCode));
    }

    [Fact]
    public void Resolutions_are_stored_once_per_issue_key()
    {
        var db = new ClientDb(DbPath);
        var c = NewClient(db);
        const string key = "SA-B-TAX|S|101|20260105";

        db.SaveResolution(c.Id, new Resolution { IssueKey = key, Action = Resolutions.Value, Value = "100211", Note = "по фактурата" });
        var r = Assert.Single(db.Resolutions(c.Id));
        Assert.Equal((key, Resolutions.Value, "100211", "по фактурата"), (r.IssueKey, r.Action, r.Value, r.Note));
        Assert.NotEqual(default, r.CreatedUtc);

        db.SaveResolution(c.Id, new Resolution { IssueKey = key });
        r = Assert.Single(db.Resolutions(c.Id));
        Assert.Equal((Resolutions.Ignore, ""), (r.Action, r.Value));

        db.DeleteResolution(c.Id, key);
        Assert.Empty(db.Resolutions(c.Id));
    }

    private static InvoiceLineData Line(string side, string number, int day, int lineNo, decimal amount, decimal? quantity = null, decimal? price = null) => new()
    {
        Side = side, DocNumber = number, DocDate = new DateOnly(2026, 1, day), LineNo = lineNo, Account = "702", ProductCode = "702", Description = "Стока",
        Quantity = quantity, Uom = quantity is null ? "" : "H87", UnitPrice = price, Amount = amount, TaxCode = "100211",
    };

    [Fact]
    public void SaveInvoiceLines_replaces_the_lines_of_each_document_it_gets()
    {
        var db = new ClientDb(DbPath);
        var c = NewClient(db);
        db.SaveInvoiceLines(c.Id, new[] { Line("S", "101", 5, 1, 1200m, 2.5m, 480m), Line("S", "101", 5, 2, 800m), Line("S", "102", 14, 1, 1500m) });

        var lines = db.InvoiceLines(c.Id);
        Assert.Equal(3, lines.Count);
        var first = lines.Single(l => l.DocNumber == "101" && l.LineNo == 1);
        Assert.Equal((2.5m, "H87", 480m, 1200m), (first.Quantity, first.Uom, first.UnitPrice, first.Amount));
        Assert.Equal(new DateOnly(2026, 1, 5), first.DocDate);
        var second = lines.Single(l => l.DocNumber == "101" && l.LineNo == 2);
        Assert.Null(second.Quantity);
        Assert.Null(second.UnitPrice);

        // Document 101 again, now with one line; 102 is not touched.
        db.SaveInvoiceLines(c.Id, new[] { Line("S", "101", 5, 1, 2000m, 10m, 200m) });
        lines = db.InvoiceLines(c.Id);
        Assert.Equal(2, lines.Count);
        Assert.Equal(2000m, lines.Single(l => l.DocNumber == "101").Amount);
        Assert.Equal(1500m, lines.Single(l => l.DocNumber == "102").Amount);

        // The same number in the other ledger or on another date is another document.
        db.SaveInvoiceLines(c.Id, new[] { Line("P", "101", 5, 1, 50m), Line("S", "101", 6, 1, 70m) });
        lines = db.InvoiceLines(c.Id);
        Assert.Equal(4, lines.Count);
        Assert.Equal(2000m, lines.Single(l => l.Side == "S" && l.DocNumber == "101" && l.DocDate.Day == 5).Amount);

        db.DeleteInvoiceLines(c.Id);
        Assert.Empty(db.InvoiceLines(c.Id));
    }

    [Fact]
    public void Import_history_lists_the_newest_first()
    {
        var db = new ClientDb(DbPath);
        var c = NewClient(db);
        db.AddImports(c.Id, new[]
        {
            new ImportRecord { FileName = "journal.xlsx", Kind = "Journal", Period = "05.01.2026 – 31.01.2026", Records = 14 },
            new ImportRecord { FileName = "sales.xlsx", Kind = "SalesLedger", Period = "01.2026", Records = 5, Warnings = 1 },
        });

        var imports = db.Imports(c.Id);

        Assert.Equal(new[] { "sales.xlsx", "journal.xlsx" }, imports.Select(i => i.FileName));
        Assert.Equal(("SalesLedger", "01.2026", 5, 1), (imports[0].Kind, imports[0].Period, imports[0].Records, imports[0].Warnings));
        Assert.NotEqual(default, imports[0].ImportedUtc);
        Assert.Single(db.Imports(c.Id, limit: 1));
    }

    private static void Fill(ClientDb db, long clientId, string tag)
    {
        db.SaveAccounts(clientId, new[] { new AccountMap { Account = "411", Name = "Клиенти", NraAccount = "411", Analytics = Analytics.Customers } });
        var party = new PartyRecord { Name = "Клиент Пример " + tag };
        db.SaveParty(clientId, party);
        db.SetPartyKeys(clientId, new[] { new PartyKey(PartyKinds.Sub, "411/1", party.Id) });
        db.SaveProducts(clientId, new[] { new ProductMap { ProductCode = "P-" + tag, Account = "702" } });
        db.SaveResolution(clientId, new Resolution { IssueKey = "SA-X-VAT|SalesLedger|202601" });
        db.AddImports(clientId, new[] { new ImportRecord { FileName = "journal.xlsx" } });
        db.SaveInvoiceLines(clientId, new[] { Line("S", "101", 5, 1, 100m) });
    }

    [Fact]
    public void DeleteClient_removes_everything_of_that_client_only()
    {
        var db = new ClientDb(DbPath);
        var keep = NewClient(db, "Друг Клиент ЕООД", "999000063");
        var gone = NewClient(db);
        Fill(db, keep.Id, "1");
        Fill(db, gone.Id, "2");
        foreach (var table in ClientTables) Assert.Equal(1L, Count(table, gone.Id));

        db.DeleteClient(gone.Id);

        Assert.Null(db.Client(gone.Id));
        Assert.Equal(new[] { keep.Id }, db.Clients().Select(c => c.Id));
        foreach (var table in ClientTables)
        {
            Assert.Equal(0L, Count(table, gone.Id));
            Assert.Equal(1L, Count(table, keep.Id));
        }
        var data = db.Load(keep.Id);
        Assert.Equal((1, 1, 1, 1, 1, 1), (data.Accounts.Count, data.Parties.Count, data.PartyKeys.Count, data.Products.Count, data.Resolutions.Count, data.InvoiceLines.Count));
        Assert.Throws<InvalidOperationException>(() => db.Load(gone.Id));
    }
}
