using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using SaftTransform.Core.Lookup;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Storage;

namespace SaftTransform.Tests;

/// <summary>The VIES connector on canned answers: no test here reaches the network.</summary>
public sealed class ViesTests : IDisposable
{
    private readonly string _folder = TestSupport.TempFolder();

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

    /// <summary>Answers every request with the given status and JSON, and keeps what was asked.</summary>
    private sealed class Canned : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _json;

        public Canned(HttpStatusCode status, string json)
        {
            _status = status;
            _json = json;
        }

        public List<(HttpMethod Method, string Url, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Method, request.RequestUri!.ToString(), body));
            return new HttpResponseMessage(_status) { Content = new StringContent(_json, Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>A synthetic Bulgarian answer in the form VIES gives (capitals, province, settlement, postal code last).</summary>
    private const string BgAnswer = """
        {"countryCode":"BG","vatNumber":"999000024","requestDate":"2026-12-07T09:30:00.000Z","valid":true,
         "requestIdentifier":"","name":"ДОСТАВЧИК ПРИМЕР АД","address":"ул. ПРИМЕРНА №5 вх.А ет.2 обл.ПЛОВДИВ, гр.ПЛОВДИВ 4000",
         "traderName":"","traderStreet":"","traderPostalCode":"","traderCity":"","traderCompanyType":""}
        """;

    [Fact]
    public async Task A_check_posts_the_country_and_number_and_reads_the_answer()
    {
        var handler = new Canned(HttpStatusCode.OK, BgAnswer);
        using var vies = new ViesClient(handler);
        var r = await vies.CheckAsync("BG", "999000024");

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://ec.europa.eu/taxation_customs/vies/rest-api/check-vat-number", request.Url);
        Assert.Equal("""{"countryCode":"BG","vatNumber":"999000024"}""", request.Body);

        Assert.True(r.Answered);
        Assert.True(r.Valid);
        Assert.Equal(("BG", "ДОСТАВЧИК ПРИМЕР АД"), (r.Country, r.Name));
        Assert.Equal(new DateTime(2026, 12, 7, 9, 30, 0, DateTimeKind.Utc), r.RequestDateUtc);
        Assert.Equal(new ViesAddress("Пловдив", "ул. Примерна №5 вх.А ет.2", "4000"), r.Parsed);

        using var test = new ViesClient(new Canned(HttpStatusCode.OK, BgAnswer), testService: true);
        await test.CheckAsync("BG", "100");
    }

    [Fact]
    public async Task The_test_service_is_a_separate_address()
    {
        var handler = new Canned(HttpStatusCode.OK, """{"countryCode":"DE","vatNumber":"100","valid":true,"name":"John Doe","address":"123 Main St, Anytown, UK"}""");
        using var vies = new ViesClient(handler, testService: true);
        var r = await vies.CheckAsync("DE", "100");
        Assert.EndsWith("/rest-api/check-vat-test-service", Assert.Single(handler.Requests).Url);
        Assert.Equal(new ViesAddress("Anytown", "123 Main St", ""), r.Parsed);
    }

    [Fact]
    public void Undisclosed_values_errors_and_failures_are_told_apart()
    {
        var hidden = ViesClient.Parse("DE", "123456789", 200, """{"countryCode":"DE","vatNumber":"123456789","valid":true,"name":"---","address":"---"}""");
        Assert.True(hidden.Answered && hidden.Valid);
        Assert.Equal(("", ""), (hidden.Name, hidden.Address));
        Assert.Null(hidden.Parsed);

        var invalid = ViesClient.Parse("BG", "200", 200, """{"countryCode":"BG","vatNumber":"200","valid":false,"name":"---","address":"---"}""");
        Assert.True(invalid.Answered);
        Assert.False(invalid.Valid);

        // Errors come with HTTP 200 as well.
        var busy = ViesClient.Parse("BG", "600", 200, """{"actionSucceed":false,"errorWrappers":[{"error":"MS_MAX_CONCURRENT_REQ"}]}""");
        Assert.False(busy.Answered);
        Assert.Equal("MS_MAX_CONCURRENT_REQ", busy.Error);
        Assert.Contains("busy", ViesClient.Describe(busy.Error).En);

        var bad = ViesClient.Parse("BG", "x", 400, """{"actionSucceed":false,"errorWrappers":[{"error":"INVALID_INPUT","message":"VOW-ERR-2500"}]}""");
        Assert.Equal("INVALID_INPUT", bad.Error);
        Assert.Equal("HTTP_502", ViesClient.Parse("BG", "1", 502, "<html>Bad gateway</html>").Error);
        Assert.Equal("BAD_ANSWER", ViesClient.Parse("BG", "1", 200, "not json").Error);
    }

    [Theory]
    [InlineData("el 123.456.789", "EL", "123456789")]
    [InlineData("GR123456789", "EL", "123456789")]
    [InlineData("BG999000024", "BG", "999000024")]
    [InlineData("XI123456789", "XI", "123456789")]
    public void Eu_vat_numbers_are_split_into_the_vies_country_and_number(string vat, string country, string number) =>
        Assert.Equal((country, number), ViesClient.Split(vat));

    [Theory]
    [InlineData("")]
    [InlineData("CHE-123.456.789")]
    [InlineData("GB123456789")]
    [InlineData("123456789")]
    [InlineData("DEABC")]
    public void Other_numbers_are_not_sent_to_vies(string vat) => Assert.Null(ViesClient.Split(vat));

    [Theory]
    [InlineData("BG", "ул. ПЪРВА №1 обл.СОФИЯ, с.ПРИМЕРНО", "Примерно", "ул. Първа №1", "")]
    [InlineData("BG", "бул. ПРИМЕРЕН №10 обл.ВЕЛИКО ТЪРНОВО, общ.ВЕЛИКО ТЪРНОВО, гр.ВЕЛИКО ТЪРНОВО 5000", "Велико Търново", "бул. Примерен №10", "5000")]
    [InlineData("BG", "обл.СОФИЯ (СТОЛИЦА), гр.СОФИЯ 1000 ул. ПРИМЕРНА №1", "София", "ул. Примерна №1", "1000")]
    [InlineData("DE", "Musterstraße 1\n10115 Berlin", "Berlin", "Musterstraße 1", "10115")]
    [InlineData("NL", "VOORBEELDSTRAAT 1\n1012 AB AMSTERDAM", "Amsterdam", "Voorbeeldstraat 1", "1012 AB")]
    [InlineData("PL", "UL. PRZYKŁADOWA 1\n00-950 WARSZAWA", "Warszawa", "UL. Przykładowa 1", "00-950")]
    [InlineData("FR", "1 RUE EXEMPLE, 75008 PARIS", "Paris", "1 Rue Exemple", "75008")]
    [InlineData("LV", "Piemēra iela 1, Rīga, LV-1050", "Rīga", "Piemēra iela 1", "LV-1050")]
    [InlineData("IE", "1 Example Road\nDublin 2", "Dublin 2", "1 Example Road", "")]
    public void Addresses_are_split_into_city_street_and_postal_code(string country, string address, string city, string street, string postalCode) =>
        Assert.Equal(new ViesAddress(city, street, postalCode), ViesAddressParser.Parse(country, address));

    [Fact]
    public void An_answer_fills_the_empty_address_of_an_entry_and_reaches_its_parties()
    {
        var db = new ClientDb(Path.Combine(_folder, "clients.db"));
        var client = new ClientRecord { Name = "Клиент А ЕООД", Eik = "999000063" };
        db.SaveClient(client);
        db.SaveParty(client.Id, new PartyRecord { Name = SoftwareADemo.SupplierName, Vat = "BG" + SoftwareADemo.SupplierEik, Country = "BG" });
        var entry = db.RegistryEntries().Single();
        var r = ViesClient.Parse("BG", SoftwareADemo.SupplierEik, 200, BgAnswer);

        Assert.False(ViesLookup.CheckedRecently(entry, DateTime.UtcNow));
        Assert.Equal(ViesOutcome.Filled, ViesLookup.Apply(entry, r));
        Assert.Equal(("Пловдив", "ул. Примерна №5 вх.А ет.2", "4000", RegistrySources.Vies, true), (entry.City, entry.Street, entry.PostalCode, entry.Source, entry.Verified));
        Assert.StartsWith("VIES 2026-12-07: ул. ПРИМЕРНА", entry.Notes);
        Assert.True(ViesLookup.CheckedRecently(entry, new DateTime(2026, 12, 7, 20, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(1, db.SaveRegistryEntry(entry).PartiesUpdated);
        var party = db.Parties(client.Id).Single();
        Assert.Equal(("Пловдив", "4000"), (party.City, party.PostalCode));

        // Another city in VIES is noted, not applied; a second check keeps one VIES line in the notes.
        entry = db.RegistryEntries().Single();
        entry.City = "Асеновград";
        Assert.Equal(ViesOutcome.Differs, ViesLookup.Apply(entry, r));
        Assert.Equal("Асеновград", entry.City);
        Assert.Single(entry.Notes.Split('\n'), l => l.StartsWith("VIES ", StringComparison.Ordinal));

        var hidden = new RegistryEntry { Name = "Example Trading GmbH", Vat = "DE123456789" };
        Assert.Equal(ViesOutcome.NoAddress, ViesLookup.Apply(hidden, ViesClient.Parse("DE", "123456789", 200, """{"valid":true,"name":"---","address":"---"}""")));
        Assert.Equal(("DE", "", false), (hidden.Country, hidden.City, hidden.Verified));
        Assert.Equal(ViesOutcome.Invalid, ViesLookup.Apply(new RegistryEntry(), ViesClient.Parse("BG", "200", 200, """{"valid":false}""")));
        var unchecked_ = new RegistryEntry();
        Assert.Equal(ViesOutcome.Failed, ViesLookup.Apply(unchecked_, ViesClient.Parse("BG", "300", 200, """{"actionSucceed":false,"errorWrappers":[{"error":"MS_UNAVAILABLE"}]}""")));
        Assert.Equal(default, unchecked_.CheckedUtc);
    }
}
