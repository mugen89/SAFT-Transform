using ClosedXML.Excel;
using SaftTransform.Core.Ai;
using SaftTransform.Core.Lookup;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>
/// Filling in the parties with an AI assistant, after VIES: who is put in the workbook (never natural persons), the
/// workbook read back and checked, the answers applied to empty fields only, the templates, and VIES asked about a
/// Bulgarian company by "BG" + its EIK.
/// </summary>
public class PartyAiTests
{
    private static readonly ReferenceData R = ReferenceData.Current;

    /// <summary>A fictional, valid EGN (born 31.12.2099), as in the demo data.</summary>
    private const string Egn = "9952310000";

    /// <summary>Fictional EIKs with a valid check digit.</summary>
    private const string Eik1 = "999000063";
    private const string Eik2 = "999000070";

    private static readonly AccountMap[] Accounts =
    {
        new() { Account = "401", Name = "Доставчици", NraAccount = "401", Analytics = Analytics.Suppliers },
        new() { Account = "411", Name = "Клиенти", NraAccount = "411", Analytics = Analytics.Customers },
        new() { Account = "422", Name = "Подотчетни лица", NraAccount = "422" },
    };

    private static List<PartyRecord> Parties() => new()
    {
        new() { Id = 1, Name = "Алфа Строй", Registration = Eik1, Country = "BG" },
        new() { Id = 2, Name = "Майкрософт Ирландия" },
        new() { Id = 3, Name = "Иван Петров" },
        new() { Id = 4, Name = "Клиент", Registration = Egn },
        new() { Id = 5, Name = "Мария Стоянова Георгиева" },
        new() { Id = 6, Name = SoftwareADemo.PrivateCustomerName },
        new() { Id = 7, Name = "Бета Трейд", Country = "BG", City = TestValues.DefaultCity, Notes = $"[ТЕСТ държава=BG; град={TestValues.DefaultCity}]" },
        new() { Id = 8, Name = "Сервизна Петров" },
    };

    private static List<PartyKey> Keys() => new()
    {
        new("sub", "401/1", 1),
        new("sub", "411/2", 1),
        new("sub", "401/2", 2),
        new("sub", "422/1", 8),
        new("name", "АЛФА СТРОЙ", 1),
    };

    // ------------------------------------------------------------------ who is put in

    [Theory]
    [InlineData("Иван Петров", true)]
    [InlineData("ПЕТРОВА МАРИЯ ИВАНОВА", true)]
    [InlineData("Ivan Petrov", true)]
    [InlineData("Физическо лице Пример", true)]
    [InlineData("Адвокат Иван Иванов", true)]
    [InlineData("Петров Транс", false)]
    [InlineData("Иван Петров ЕООД", false)]
    [InlineData("ЕТ Иван Петров", false)]
    [InlineData("Майкрософт Ирландия", false)]
    [InlineData("Хотел Марина", false)]
    [InlineData("Google Ireland", false)]
    [InlineData("Алфа Строй 2010", false)]
    [InlineData("Виваком", false)]
    public void A_name_that_reads_as_a_persons_is_told_apart(string name, bool person) =>
        Assert.Equal(person, PartyAiWorkbook.LooksLikePerson(name));

    [Fact]
    public void Natural_persons_are_never_put_in_the_workbook()
    {
        var selection = PartyAiWorkbook.Select(Parties(), Keys(), Accounts);
        // An EGN, a name of a person, "физическо лице", a personnel account (422): left out and counted.
        Assert.Equal(new long[] { 1, 2, 7 }, selection.Parties.Select(p => p.Id));
        Assert.Equal(5, selection.Persons);

        // A company's EIK or VAT number makes a person-like name a firm's (a sole trader, a firm named after its owner).
        var withEik = new PartyRecord { Id = 9, Name = "Иван Петров", Registration = Eik2, Country = "BG" };
        Assert.Single(PartyAiWorkbook.Select(new[] { withEik }, Array.Empty<PartyKey>(), Accounts).Parties);
        var withEgnVat = new PartyRecord { Id = 10, Name = "Иван Петров", Vat = "BG" + Egn };
        Assert.Equal(1, PartyAiWorkbook.Select(new[] { withEgnVat }, Array.Empty<PartyKey>(), Accounts).Persons);
    }

    [Fact]
    public void The_role_follows_the_accounts_of_the_sub_accounts()
    {
        var maps = Accounts.ToDictionary(a => a.Account);
        Assert.Equal("клиент и доставчик", PartyAiWorkbook.Role(new[] { "401/1", "411/2" }, maps));
        Assert.Equal("доставчик", PartyAiWorkbook.Role(new[] { "401/2" }, maps));
        // Without what the sub-accounts are, the NRA group tells: 41 customers.
        var plain = new Dictionary<string, AccountMap> { ["4111"] = new() { Account = "4111", NraAccount = "411" } };
        Assert.Equal("клиент", PartyAiWorkbook.Role(new[] { "4111/7" }, plain));
        Assert.Equal("", PartyAiWorkbook.Role(Array.Empty<string>(), maps));
    }

    // ------------------------------------------------------------------ the workbook

    private static string Export(out PartyAiSelection selection)
    {
        var path = Path.Combine(TestSupport.TempFolder(), PartyAiWorkbook.FileName(new DateTime(2026, 2, 3)));
        selection = PartyAiWorkbook.Export(path, Parties(), Keys(), Accounts, R);
        return path;
    }

    /// <summary>Writes an answer into the row of party <paramref name="id"/>: columns D–N in order (null leaves a cell).</summary>
    private static void Answer(string path, long id, params string?[] values)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet(PartyAiWorkbook.PartiesSheet);
        var row = ws.RowsUsed().First(r => r.Cell(1).GetString() == id.ToString(System.Globalization.CultureInfo.InvariantCulture)).RowNumber();
        for (var i = 0; i < values.Length; i++)
            if (values[i] is { } v) ws.Cell(row, 4 + i).SetValue(v);
        wb.Save();
    }

    [Fact]
    public void The_workbook_has_the_parties_their_role_and_what_they_lack_and_nothing_private()
    {
        var path = Export(out var selection);
        Assert.Equal(3, selection.Parties.Count);
        Assert.StartsWith("Контрагенти за AI 2026-02-03", Path.GetFileName(path));
        using var wb = new XLWorkbook(path);
        Assert.Equal(new[] { PartyAiWorkbook.PartiesSheet, PartyAiWorkbook.CountriesSheet, PartyAiWorkbook.GuideSheet, "Списъци" }, wb.Worksheets.Select(w => w.Name));
        var ws = wb.Worksheet(PartyAiWorkbook.PartiesSheet);
        Assert.Equal(PartyAiWorkbook.Headers, Enumerable.Range(1, PartyAiWorkbook.Headers.Count).Select(c => ws.Cell(5, c).GetString()));
        Assert.Equal("1", ws.Cell(6, 1).GetString());
        Assert.Equal(("Алфа Строй", "клиент и доставчик", Eik1, "BG"), (ws.Cell(6, 2).GetString(), ws.Cell(6, 3).GetString(), ws.Cell(6, 4).GetString(), ws.Cell(6, 6).GetString()));
        // The test buttons' city counts as empty: the assistant is asked for the real one.
        Assert.Equal(("Бета Трейд", ""), (ws.Cell(8, 2).GetString(), ws.Cell(8, 7).GetString()));
        // No natural person, no notes, no client name anywhere in the file.
        var text = string.Join("\n", wb.Worksheets.SelectMany(w => w.CellsUsed()).Select(c => c.GetString()));
        foreach (var name in new[] { "Иван Петров", "Мария Стоянова", SoftwareADemo.PrivateCustomerName, Egn, "Сервизна Петров", "[ТЕСТ" })
            Assert.DoesNotContain(name, text);
        Assert.True(wb.Worksheet(PartyAiWorkbook.CountriesSheet).RowsUsed().Count() > 200);
        Assert.True(PartyAiWorkbook.IsAiWorkbook(path));
        Assert.False(ProductAiWorkbook.IsAiWorkbook(path));
    }

    [Fact]
    public void The_answers_are_read_back_and_what_cannot_be_right_is_left_out()
    {
        var path = Export(out _);
        // A Bulgarian company: the number written without "BG", the city with "гр.".
        Answer(path, 1, null, "999000063", null, "гр. София", "ул. Примерна 1", "1000", "„Алфа Строй“ ЕООД", "Висока", "https://portal.registryagency.bg", "", "");
        // A foreign one: Greece's VAT number written with GR, the country from the VAT prefix.
        Answer(path, 2, "", "IE1234567X", "", "Dublin", "One Example Place", "D18 P521", "Microsoft Ireland Operations Limited", "средна", "VIES", "B е преведено", "");
        // Low: not applied, its question goes to the user.
        Answer(path, 7, null, null, null, "Пловдив", null, null, "", "Ниска", "", "Коя фирма — „Бета Трейд“ ЕООД или „Бета Трейд 2“ ООД?", "Бета Трейд ЕООД (Пловдив)");
        var read = PartyAiWorkbook.Read(path, R);
        Assert.DoesNotContain(read.Issues, i => i.Severity <= Severity.Warning && i.Code != "WB-AIP-LOW");
        Assert.Equal(3, read.Rows.Count);

        var alfa = read.Rows[0];
        Assert.Equal((1L, Eik1, "BG" + Eik1, "BG", "София", AiCertainty.High, true), (alfa.PartyId, alfa.Registration, alfa.Vat, alfa.Country, alfa.City, alfa.Certainty, alfa.Apply));
        var ms = read.Rows[1];
        Assert.Equal(("IE1234567X", "IE", AiCertainty.Medium, "Microsoft Ireland Operations Limited"), (ms.Vat, ms.Country, ms.Certainty, ms.OfficialName));
        var beta = read.Rows[2];
        Assert.False(beta.Apply);
        var low = Assert.Single(read.Issues, i => i.Code == "WB-AIP-LOW");
        Assert.Contains("Бета Трейд 2", low.MessageBg);
        Assert.Contains("(Бета Трейд ЕООД (Пловдив))", low.MessageBg);
    }

    [Fact]
    public void Wrong_values_are_reported_and_ignored()
    {
        var path = Export(out _);
        Answer(path, 1, "123456789", "BG999000070", "Bulgaria", null, null, "10000", null, "Висока");
        Answer(path, 2, Egn, "GR123", "GR", null, null, null, null, "може би");
        Answer(path, 7, null, "BG" + Egn, null, null, null, null, null, "Висока");
        using (var wb = new XLWorkbook(path))
        {
            var ws = wb.Worksheet(PartyAiWorkbook.PartiesSheet);
            ws.Cell(9, 1).SetValue("7");
            ws.Cell(9, 2).SetValue("Бета Трейд");
            ws.Cell(10, 7).SetValue("София");
            wb.Save();
        }
        var read = PartyAiWorkbook.Read(path, R);
        string[] Codes(long id) => read.Issues.Where(i => i.Row == read.Rows.FirstOrDefault(r => r.PartyId == id)?.Row).Select(i => i.Code).ToArray();

        // A country that is not ISO; an EIK with a wrong check digit; a Bulgarian postal code of 5 digits.
        Assert.Contains("WB-AIP-COUNTRY", Codes(1));
        Assert.Contains("WB-AIP-EIK", Codes(1));
        Assert.Contains("WB-AIP-POSTAL", Codes(1));
        var alfa = read.Rows.Single(r => r.PartyId == 1);
        // The VAT number proves the country; the wrong EIK and postal code are left out.
        Assert.Equal(("", "BG" + Eik2, "BG", ""), (alfa.Registration, alfa.Vat, alfa.Country, alfa.PostalCode));

        // GR is read as EL; "GR123" has too few digits to be anything but it passes the form; an EGN is never a company's.
        var ms = read.Rows.Single(r => r.PartyId == 2);
        Assert.Equal(("EL123", "GR", AiCertainty.Low, false), (ms.Vat, ms.Country, ms.Certainty, ms.Apply));
        Assert.Contains(read.Issues, i => i.Code == "WB-AIP-CERT");

        // A BG VAT number made of an EGN: a natural person's, ignored.
        Assert.Contains(read.Issues, i => i.Code == "WB-AIP-PERSON" && i.Value == "BG" + Egn);
        Assert.Equal("", read.Rows.Single(r => r.PartyId == 7).Vat);

        // A repeated ID and a row without one.
        Assert.Contains(read.Issues, i => i.Code == "WB-AIP-DUP");
        Assert.Contains(read.Issues, i => i.Code == "WB-AIP-ID");
    }

    [Fact]
    public void An_eik_and_a_bg_vat_number_that_do_not_match_are_both_ignored()
    {
        var path = Export(out _);
        Answer(path, 2, Eik1, "BG" + Eik2, "BG", "Варна", null, null, null, "Висока");
        var read = PartyAiWorkbook.Read(path, R);
        Assert.Contains(read.Issues, i => i.Code == "WB-AIP-EIKVAT");
        var row = read.Rows.Single(r => r.PartyId == 2);
        Assert.Equal(("", "", "BG", "Варна"), (row.Registration, row.Vat, row.Country, row.City));
    }

    [Fact]
    public void A_workbook_that_is_not_the_parties_one_is_refused_with_a_reason()
    {
        var folder = TestSupport.TempFolder();
        var products = Path.Combine(folder, "products.xlsx");
        ProductAiWorkbook.Export(products, new[] { new ProductMap { ProductCode = "P1", Description = "Мляко" } }, Array.Empty<AccountMap>(), R);
        Assert.False(PartyAiWorkbook.IsAiWorkbook(products));
        var read = PartyAiWorkbook.Read(products, R);
        Assert.Empty(read.Rows);
        Assert.Equal("WB-AIP-SHEET", Assert.Single(read.Issues).Code);
    }

    // ------------------------------------------------------------------ applying

    private static AiPartyRow Row(long id, string reg = "", string vat = "", string country = "", string city = "", string street = "", string postal = "",
        AiCertainty certainty = AiCertainty.High, string name = "") =>
        new(6, $"{PartyAiWorkbook.PartiesSheet}!6", id, name, reg, vat, country, city, street, postal, "", certainty, "", "", "") { Apply = certainty != AiCertainty.Low };

    [Fact]
    public void Only_empty_fields_are_filled_and_a_different_value_is_reported()
    {
        var p = new PartyRecord { Id = 1, Name = "Алфа Строй", Registration = Eik1, Country = "BG", City = "Пловдив" };
        var issues = new IssueList();
        var done = PartyAiWorkbook.Apply(p, Row(1, Eik1, "BG" + Eik1, "BG", "София", "ул. Примерна 1", "1000"), issues);
        // The VAT number was empty: filled. The city differs: kept, and the street and postal code of the other city are not taken.
        Assert.Equal(new[] { "vat" }, done.Filled);
        Assert.Equal(("BG" + Eik1, "Пловдив", "", ""), (p.Vat, p.City, p.Street, p.PostalCode));
        var diff = Assert.Single(done.Differs);
        Assert.Equal(("city", "София", "Пловдив"), diff);
        Assert.Contains(issues, i => i.Code == "WB-AIP-DIFF");

        // "гр. Пловдив" is the same place.
        var same = new PartyRecord { Id = 1, Name = "Алфа Строй", Registration = Eik1, Country = "BG", City = "Пловдив" };
        var again = PartyAiWorkbook.Apply(same, Row(1, Eik1, "", "BG", "гр. Пловдив", "ул. Примерна 1"));
        Assert.Empty(again.Differs);
        Assert.Equal(new[] { "street" }, again.Filled);
    }

    [Fact]
    public void Test_values_count_as_empty_and_their_record_goes_with_them()
    {
        var p = Parties().Single(x => x.Id == 7);
        Assert.True(TestValues.Has(p));
        var done = PartyAiWorkbook.Apply(p, Row(7, Eik2, "", "BG", "Варна"));
        Assert.Equal(new[] { "registration", "country", "city" }, done.Filled);
        Assert.Equal(("BG", "Варна", Eik2), (p.Country, p.City, p.Registration));
        // The country the test button put in is the real one now: no test record is left.
        Assert.False(TestValues.Has(p));
        Assert.DoesNotContain("[ТЕСТ", p.Notes);

        PartyAiWorkbook.Undo(p, done);
        Assert.Equal((TestValues.DefaultCity, ""), (p.City, p.Registration));
        Assert.True(TestValues.Has(p));
    }

    [Fact]
    public void Another_companys_numbers_change_nothing()
    {
        var p = new PartyRecord { Id = 1, Name = "Алфа Строй", Registration = Eik1, Country = "BG" };
        var issues = new IssueList();
        var done = PartyAiWorkbook.Apply(p, Row(1, Eik2, "BG" + Eik2, "BG", "Варна"), issues);
        Assert.True(done.OtherCompany);
        Assert.False(done.Changed);
        Assert.Equal(("", ""), (p.City, p.Vat));
        Assert.Contains(issues, i => i.Code == "WB-AIP-OTHER");

        // The same number written otherwise is the same company: a VAT number with its body as the registration.
        var de = new PartyRecord { Id = 2, Name = SoftwareADemo.EuSupplierName, Registration = "123456789" };
        var ok = PartyAiWorkbook.Apply(de, Row(2, "", SoftwareADemo.EuSupplierVat, "DE", "Berlin"));
        Assert.False(ok.OtherCompany);
        Assert.Equal(("DE", "Berlin", SoftwareADemo.EuSupplierVat), (de.Country, de.City, de.Vat));
    }

    [Fact]
    public void Low_certainty_changes_nothing_and_another_name_in_the_file_is_noted()
    {
        var p = new PartyRecord { Id = 2, Name = "Майкрософт Ирландия" };
        var none = PartyAiWorkbook.Apply(p, Row(2, "", "IE1234567X", "IE", "Dublin", certainty: AiCertainty.Low));
        Assert.False(none.Changed);
        Assert.Equal("", p.City);

        var issues = new IssueList();
        PartyAiWorkbook.Apply(p, Row(2, "", "IE1234567X", "IE", "Dublin", name: "Microsoft Ireland Operations Limited"), issues);
        Assert.Equal("Dublin", p.City);
        Assert.Contains(issues, i => i.Code == "WB-AIP-NAME" && i.Severity == Severity.Info);
    }

    [Fact]
    public void A_name_from_vies_is_compared_by_its_words()
    {
        Assert.True(PartyAiWorkbook.SameCompanyName("MICROSOFT IRELAND OPERATIONS LIMITED", "Microsoft Ireland Operations Limited", "Майкрософт Ирландия"));
        Assert.True(PartyAiWorkbook.SameCompanyName("АЛФА СТРОЙ ЕООД", "", "Алфа Строй"));
        Assert.False(PartyAiWorkbook.SameCompanyName("GAMMA HOLDINGS LIMITED", "Microsoft Ireland Operations Limited", "Майкрософт Ирландия"));
        Assert.True(PartyAiWorkbook.SameCompanyName("", "Anything"));
        Assert.True(PartyAiWorkbook.SameCity("гр. София", "СОФИЯ"));
    }

    // ------------------------------------------------------------------ the mini workbooks' import

    [Fact]
    public void The_parties_ai_workbook_imported_as_a_mini_workbook_says_where_it_belongs()
    {
        var path = Export(out _);
        var folder = TestSupport.TempFolder();
        var db = new ClientDb(Path.Combine(folder, "clients.db"));
        var client = new ClientRecord { Name = "Демо", Eik = "999000017", Profile = Core.Sources.SoftwareA.SourceWorkflow.Profile };
        db.SaveClient(client);
        var ex = Assert.Throws<InvalidDataException>(() => ClientWorkbooks.Import(path, db, client.Id, R));
        Assert.Contains("Контрагенти за AI", ex.Message);
        Assert.Contains("4. Импорт от AI", ex.Message);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    // ------------------------------------------------------------------ templates

    [Fact]
    public void The_parties_templates_carry_their_own_rules()
    {
        var all = AiTemplates.BuiltIn.Where(t => t.Category == AiTemplates.Parties).ToList();
        Assert.Equal(new[] { "kontragenti-osnoven", "kontragenti-grad", "kontragenti-chuzhdestranni" }, all.Select(t => t.Id));
        foreach (var t in all)
        {
            Assert.True(t.BuiltIn);
            Assert.All(new[] { t.Title, t.TitleEn, t.Description, t.DescriptionEn, t.SkillDescription }, s => Assert.False(string.IsNullOrWhiteSpace(s)));
            Assert.True(AiTemplates.IsSkillName(t.Skill), t.Skill);
            Assert.True(t.SkillDescription.Length <= AiTemplates.SkillDescriptionMax, $"{t.Id}: {t.SkillDescription.Length}");
            var text = t.Text;
            Assert.DoesNotContain("{{", text);
            // The parties' rules, not the products'.
            Assert.DoesNotContain("КН8", text);
            foreach (var sheet in new[] { PartyAiWorkbook.PartiesSheet, PartyAiWorkbook.CountriesSheet, PartyAiWorkbook.GuideSheet })
                Assert.Contains($"„{sheet}“", text);
            foreach (var word in ProductAiWorkbook.CertaintyWords) Assert.Contains($"„{word}“", text);
            Assert.Contains("D–N", text);
            Assert.Contains("openpyxl", text);
            Assert.Contains("VIES", text);
        }
        // The column letters the rules give are those of the workbook.
        var rules = AiTemplates.CommonRulesFor(AiTemplates.Parties);
        Assert.Contains("A „№“", rules);
        Assert.Contains("D „ЕИК / рег. №“", rules);
        Assert.Contains("K „Сигурност“", rules);
        Assert.StartsWith("№", PartyAiWorkbook.Headers[0]);
        Assert.StartsWith("ЕИК / рег. №", PartyAiWorkbook.Headers[3]);
        Assert.StartsWith("Сигурност", PartyAiWorkbook.Headers[10]);
        Assert.Equal(AiTemplates.Parties, AiTemplates.CategoryOf(" Parties "));
        Assert.Equal(AiTemplates.Products, AiTemplates.CategoryOf("something else"));
    }

    [Fact]
    public void A_new_parties_template_is_about_the_parties_and_keeps_its_category()
    {
        var folder = TestSupport.TempFolder();
        var mine = AiTemplates.New(folder, AiTemplates.Parties);
        Assert.Equal(AiTemplates.Parties, mine.Category);
        Assert.Contains("„Контрагенти за AI“", mine.Body);
        Assert.Contains("Контрагенти за AI", mine.SkillDescription);
        Assert.Contains("„Държави“", mine.Text);
        var copy = AiTemplates.Duplicate(mine, folder);
        Assert.Equal(AiTemplates.Parties, copy.Category);
        var loaded = AiTemplates.Load(folder).Where(t => !t.BuiltIn).ToList();
        Assert.Equal(2, loaded.Count);
        Assert.All(loaded, t => Assert.Equal(AiTemplates.Parties, t.Category));
    }

    // ------------------------------------------------------------------ VIES by EIK

    [Fact]
    public void Vies_is_asked_about_a_bulgarian_company_by_bg_and_its_eik()
    {
        Assert.Equal(("BG", Eik1), ViesLookup.Target(new RegistryEntry { Name = "Алфа Строй ЕООД", Registration = Eik1, Country = "BG" }));
        // The country may be empty when the name says Bulgarian (Cyrillic with a valid EIK).
        Assert.Equal(("BG", Eik1), ViesLookup.Target(new RegistryEntry { Name = "Алфа Строй", Registration = Eik1 }));
        Assert.Equal(("DE", "123456789"), ViesLookup.Target(new RegistryEntry { Name = SoftwareADemo.EuSupplierName, Vat = SoftwareADemo.EuSupplierVat }));
        // Nothing to ask: a foreign number, a branch's 13-digit EIK, a VAT number from outside the EU.
        Assert.Null(ViesLookup.Target(new RegistryEntry { Name = "Example Ltd", Registration = Eik1, Country = "GB" }));
        Assert.Null(ViesLookup.Target(new RegistryEntry { Name = "Алфа Строй", Registration = Eik1 + "0001", Country = "BG" }));
        Assert.Null(ViesLookup.Target(new RegistryEntry { Name = "Example AG", Vat = "CHE123456789", Registration = Eik1, Country = "BG" }));

        // Not registered for VAT: no fault of the entry, and said so.
        var e = new RegistryEntry { Name = "Алфа Строй", Registration = Eik1, Country = "BG" };
        Assert.Equal(ViesOutcome.NotVatRegistered, ViesLookup.Apply(e, ViesClient.Parse("BG", Eik1, 200, """{"valid":false}""")));
        Assert.Contains("не е регистрирана по ДДС", e.Notes);
        Assert.NotEqual(default, e.CheckedUtc);
    }
}
