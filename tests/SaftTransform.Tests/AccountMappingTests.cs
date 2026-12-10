using ClosedXML.Excel;
using SaftTransform.Core.Ai;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>
/// The accountant's control over the account mapping, for a chart that does not follow the national one: why a row has
/// its NRA account and how sure that is, the search of the NRA chart, the signs that a mapping is wrong (findings of the
/// monthly file), copying another client's mapping, and the accounts workbook for an AI assistant with its templates.
/// </summary>
public class AccountMappingTests
{
    private static readonly ReferenceData R = ReferenceData.Current;

    private static AccountMap Map(string account, string nra, string name = "", string origin = AccountOrigins.Auto, string analytics = "", string type = "") =>
        new() { Account = account, Name = name, NraAccount = nra, Origin = origin, Analytics = analytics, AccountType = type };

    // ------------------------------------------------------------------ why and how sure

    [Theory]
    [InlineData("411", "Клиенти", "411", NraBasis.SameNumber)]
    [InlineData("4112", "Клиенти в евро", "411", NraBasis.Prefix)]
    [InlineData("602", "Наем на офис", "60202", NraBasis.ByName)]
    [InlineData("602", null, "60212", NraBasis.Other)]
    [InlineData("7031", "Приходи от такси на Фондове", "7031", NraBasis.SameNumber)]
    [InlineData("7031", "Приходи от услуги", "703", NraBasis.Special)]
    [InlineData("8001", "Нещо", null, NraBasis.None)]
    [InlineData("АБВ", "Нещо", null, NraBasis.None)]
    public void A_proposal_says_how_it_was_found(string account, string? name, string? code, NraBasis basis)
    {
        var p = MappingSuggester.ProposeNra(account, name, R);
        Assert.Equal((code, basis), (p.Code, p.Basis));
        Assert.False(string.IsNullOrWhiteSpace(p.ReasonBg));
        Assert.False(string.IsNullOrWhiteSpace(p.ReasonEn));
        // The older call gives the same.
        Assert.Equal((p.Code, p.ReasonBg, p.ReasonEn), MappingSuggester.SuggestNra(account, name, R));
    }

    [Fact]
    public void Why_tells_an_exact_number_from_a_guess_and_from_a_persons_choice()
    {
        MappingCertainty C(AccountMap a, string? origin = null) => AccountAdvice.Why(a, R, origin).Certainty;

        Assert.Equal(MappingCertainty.Exact, C(Map("411", "411", "Клиенти")));
        Assert.Equal(MappingCertainty.ByNumber, C(Map("4112", "411", "Клиенти в евро")));
        Assert.Equal(MappingCertainty.Guess, C(Map("602", "60202", "Наем на офис")));
        Assert.Equal(MappingCertainty.Guess, C(Map("602", "60212")));
        // A sub-account takes its account's proposal by its own name; another NRA account is "as its account".
        Assert.Equal(MappingCertainty.Guess, C(Map("602/1", "60206", "Счетоводни услуги")));
        var sub = AccountAdvice.Why(Map("602/4", "60202", "Нещо"), R);
        Assert.Equal((MappingCertainty.Guess, "като сметка 602"), (sub.Certainty, sub.Bg));
        Assert.Equal(MappingCertainty.Exact, C(Map("411/7", "411", "Иван")));
        // A proposal of an older version that the program would not make any more.
        Assert.Equal(MappingCertainty.Guess, C(Map("602", "60209", "Разходи за външни услуги")));

        // A person's choice, whatever the number: by hand, from a workbook, a copy, an AI's answer.
        foreach (var origin in new[] { AccountOrigins.User, AccountOrigins.Import, AccountOrigins.Copy, AccountOrigins.Ai })
            Assert.Equal(MappingCertainty.Chosen, C(Map("602", "60206", origin: origin)));
        // A change not saved yet counts as its new origin.
        Assert.Equal(MappingCertainty.Chosen, C(Map("602", "60206"), AccountOrigins.User));
        // A guess the user confirmed is the user's choice (checked: no longer to check); an exact number stays exact.
        var confirmed = Map("602", "60202", "Наем на офис");
        confirmed.Confirmed = true;
        var why = AccountAdvice.Why(confirmed, R);
        Assert.Equal(MappingCertainty.Chosen, why.Certainty);
        Assert.StartsWith("потвърдена от Вас (група 602, по името", why.Bg);
        var exact = Map("411", "411", "Клиенти");
        exact.Confirmed = true;
        Assert.Equal(MappingCertainty.Exact, C(exact));

        // None: emptied (with what the program would propose), or an account the NRA chart does not have.
        var empty = AccountAdvice.Why(Map("602", "", "Наем на офис"), R);
        Assert.Equal(MappingCertainty.None, empty.Certainty);
        Assert.StartsWith("няма — предложение на програмата: 60202", empty.Bg);
        var unknown = AccountAdvice.Why(Map("602", "602", "Наем на офис", AccountOrigins.User), R);
        Assert.Equal((MappingCertainty.None, "602 я няма в номенклатурата на НАП"), (unknown.Certainty, unknown.Bg));
    }

    [Fact]
    public void A_mapping_that_crosses_a_class_or_puts_parties_off_their_accounts_is_doubted()
    {
        Assert.Equal(('7', '6'), AccountAdvice.ClassMismatch(Map("703", "60212"), R));
        Assert.Null(AccountAdvice.ClassMismatch(Map("703", "703"), R));
        // A class the NRA chart does not have, or an account that is not a number: nothing to compare.
        Assert.Null(AccountAdvice.ClassMismatch(Map("8001", "60212"), R));
        Assert.Null(AccountAdvice.ClassMismatch(Map("АБВ", "411"), R));
        Assert.Null(AccountAdvice.ClassMismatch(Map("703", ""), R));

        Assert.Equal(PartyDoubt.CustomersOnSuppliers, AccountAdvice.PartyMismatch(Map("411", "401", analytics: Analytics.Customers)));
        Assert.Equal(PartyDoubt.SuppliersOnCustomers, AccountAdvice.PartyMismatch(Map("401", "411", analytics: Analytics.Suppliers)));
        Assert.Equal(PartyDoubt.NotSettlement, AccountAdvice.PartyMismatch(Map("411", "503", analytics: Analytics.Customers)));
        Assert.Null(AccountAdvice.PartyMismatch(Map("411", "411", analytics: Analytics.Customers)));
        Assert.Null(AccountAdvice.PartyMismatch(Map("498", "498", analytics: Analytics.Suppliers)));
        Assert.Null(AccountAdvice.PartyMismatch(Map("602", "60212", analytics: Analytics.Split)));
    }

    [Theory]
    [InlineData("Active", 0, -10, -10, true)]
    [InlineData("Active", -5, 10, -5, false)]
    [InlineData("Passive", 0, 10, 10, true)]
    [InlineData("Passive", 3, -1, 3, false)]
    public void A_balance_on_the_side_the_type_does_not_allow_is_found(string type, double open, double close, double balance, bool closing) =>
        Assert.Equal(((decimal)balance, closing), AccountAdvice.WrongSide(type, (decimal)open, (decimal)close));

    [Theory]
    [InlineData("Bifunctional", -100, 100)]
    [InlineData("Active", 0, -0.004)]
    [InlineData("Active", 10, 20)]
    [InlineData("Passive", -10, -20)]
    [InlineData("", -10, 20)]
    public void A_balance_that_fits_the_type_is_not_doubted(string type, double open, double close) =>
        Assert.Null(AccountAdvice.WrongSide(type, (decimal)open, (decimal)close));

    // ------------------------------------------------------------------ the monthly file

    [Fact]
    public void Mappings_that_look_wrong_are_findings_that_open_their_row_and_can_be_acknowledged()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var db = w.NewDb();
        var (client, created) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set, created: created);
        MonthBuildResult Build() => SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);

        // The program's own proposals never look wrong.
        var before = Build();
        Assert.DoesNotContain(before.Build.Issues, i => FixTargets.DoubtCodes.Contains(i.Code));

        // An income account on an expense account, customers on the suppliers' account, an active account with a debit
        // balance at the end of the month made passive.
        var accounts = db.Accounts(client.Id).ToList();
        var debit = before.Assembled.File.MasterFiles.GeneralLedgerAccounts
            .First(g => g.ClosingDebitBalance > 0 && accounts.Any(a => a.Account == g.TaxpayerAccountID && a.AccountType == "Active")).TaxpayerAccountID!;
        foreach (var a in accounts)
        {
            if (a.Account == "703") (a.NraAccount, a.Origin) = ("60212", AccountOrigins.User);
            if (a.Account == "411") (a.NraAccount, a.Origin) = ("401", AccountOrigins.User);
            if (a.Account == debit) (a.AccountType, a.Origin) = ("Passive", AccountOrigins.User);
        }
        db.SaveAccounts(client.Id, accounts);

        var month = Build();
        var issues = month.Build.Issues;
        var cls = Assert.Single(issues, i => i.Code == "SA-B-ACC-CLASS");
        Assert.Equal((Severity.Warning, "703", "NraAccount", "SA-B-ACC-CLASS|703|60212"), (cls.Severity, cls.Sheet, cls.Field, cls.Key));
        Assert.Contains("раздел 7 (приходи)", cls.MessageBg);
        Assert.Contains("раздел 6 (разходи)", cls.MessageBg);
        var party = Assert.Single(issues, i => i.Code == "SA-B-ACC-PARTY");
        Assert.Equal(("411", "NraAccount", $"SA-B-ACC-PARTY|411|401|{Analytics.Customers}"), (party.Sheet, party.Field, party.Key));
        Assert.Contains("група 40", party.MessageBg);
        var side = Assert.Single(issues, i => i.Code == "SA-B-ACC-SIDE");
        Assert.Equal((debit, "AccountType", $"SA-B-ACC-SIDE|{debit}|Passive"), (side.Sheet, side.Field, side.Key));
        Assert.Contains("дебитно", side.MessageBg);

        // Each opens its row in the mapping, at the NRA account or the type, and is fixed with the other accounts.
        foreach (var i in new[] { cls, party, side })
        {
            Assert.Equal(IssueGroups.NraAccount, IssueGroups.Of(i));
            var target = FixTargets.Of(i, month);
            Assert.Equal((FixPlace.Account, i.Sheet, i.Field, false), (target.Place, target.Account, target.Field, target.All));
        }

        // Acknowledged, the finding stays as information, for this mapping only.
        db.SaveResolution(client.Id, new Resolution { IssueKey = cls.Key!, Note = "проверено" });
        var after = Build().Build.Issues;
        Assert.Equal(Severity.Info, Assert.Single(after, i => i.Code == "SA-B-ACC-CLASS").Severity);
        Assert.Equal(Severity.Warning, Assert.Single(after, i => i.Code == "SA-B-ACC-PARTY").Severity);
        accounts.Single(a => a.Account == "703").NraAccount = "60909";
        db.SaveAccounts(client.Id, accounts);
        Assert.Equal(Severity.Warning, Assert.Single(Build().Build.Issues, i => i.Code == "SA-B-ACC-CLASS").Severity);
    }

    // ------------------------------------------------------------------ the NRA chart's search

    [Fact]
    public void The_nra_chart_is_searched_by_number_or_by_words()
    {
        var all = NraSearch.Find(R, "", 1000);
        Assert.Equal(R.Accounts.Select(a => a.Code).Distinct().Count(), all.Count);
        Assert.Equal(all.Select(h => h.Code).Order(StringComparer.Ordinal), all.Select(h => h.Code));

        var byNumber = NraSearch.Find(R, "41");
        Assert.Contains(byNumber, h => h.Code == "411");
        Assert.All(byNumber, h => Assert.StartsWith("41", h.Code));
        Assert.Equal(new[] { "60202" }, NraSearch.Find(R, "602 02").Select(h => h.Code));

        // Words: the start of a word, all of them; the accounts whose name has them come first.
        var rent = NraSearch.Find(R, "разход наем");
        Assert.Equal(new[] { "60202", "60204" }, rent.Take(2).Select(h => h.Code));
        Assert.All(NraSearch.Find(R, "наем"), h => Assert.Contains("наем", (h.Name + " " + h.Group).ToLowerInvariant()));
        var customers = NraSearch.Find(R, "клиенти");
        Assert.Contains(customers, h => h.Code == "411");
        Assert.Empty(NraSearch.Find(R, "ябълкови дървета"));

        var hit = NraSearch.Get(R, "60202")!;
        Assert.StartsWith("Разходи за наем", hit.Name);
        // The five-digit accounts have no group of their own: their class is shown under the name.
        Assert.Equal(("", hit.Class), (hit.Group, hit.Caption));
        Assert.StartsWith("Раздел 6", hit.Class);
        Assert.StartsWith("Група 41", NraSearch.Get(R, "411")!.Caption);
        Assert.Null(NraSearch.Get(R, "602"));

        // The search starts from the account's name: its first two words that say something.
        Assert.Equal("разход наем", NraSearch.QueryOf("Разходи за наем на офис"));
        Assert.Equal("", NraSearch.QueryOf("Сметка 1234"));
        Assert.Equal("", NraSearch.QueryOf(null));
    }

    // ------------------------------------------------------------------ another client's mapping

    [Fact]
    public void Another_clients_mapping_is_copied_by_number_onto_the_untouched_rows()
    {
        var from = new[]
        {
            Map("602", "60212", "Разходи за външни услуги", AccountOrigins.User, Analytics.Split, "Active"),
            Map("602/2", "60202", "Наем на офис", AccountOrigins.User, type: "Active"),
            Map("411", "411", "Клиенти", analytics: Analytics.Customers, type: "Bifunctional"),
            Map("709", "709", "Други приходи", AccountOrigins.User, type: "Passive"),
            Map("799", "", "Без сметка по НАП"),
        };
        var to = new[]
        {
            Map("602", "60209", "Разходи за външни услуги", analytics: Analytics.Split, type: "Active"),
            Map("602/2", "60202", "Наем", type: "Active"),
            Map("411", "411", "Клиенти", AccountOrigins.User, Analytics.Customers, "Active"),
            Map("799", "799", "Друго"),
        };
        to[0].Confirmed = true;

        // By default, rows set by a person or confirmed stay as they are.
        var plan = MappingCopy.Plan(from, to, replaceChosen: false, addMissing: false);
        Assert.Empty(plan.Changes);
        Assert.Equal((2, 1, 0), (plan.Kept, plan.Same, plan.Added.Count));

        // Replacing them too, and adding the other client's accounts this one does not have.
        plan = MappingCopy.Plan(from, to, replaceChosen: true, addMissing: true);
        Assert.Equal(new[] { "602", "411" }, plan.Changes.Select(c => c.Row.Account));
        Assert.Equal((0, 1), (plan.Kept, plan.Same));
        var added = Assert.Single(plan.Added);
        Assert.Equal(("709", "709", "Passive", AccountOrigins.Copy, false), (added.Account, added.NraAccount, added.AccountType, added.Origin, added.Confirmed));
        // "Наем" is in "Наем на офис": the same account; the source row without an NRA account is not copied.
        Assert.Empty(plan.NameDiffers);

        var (row, other) = plan.Changes[0];
        MappingCopy.Take(row, other);
        Assert.Equal(("60212", Analytics.Split, false), (row.NraAccount, row.Analytics, row.Confirmed));

        // A name that differs is pointed out: maybe not the same account.
        var differs = MappingCopy.Plan(new[] { Map("609", "60901", "Командировки") }, new[] { Map("609", "60909", "Глоби") }, false, false);
        Assert.Single(differs.Changes);
        Assert.Single(differs.NameDiffers);
        Assert.True(MappingCopy.SameName("Разходи за ВЪНШНИ услуги", "разходи за външни услуги и др."));
    }

    // ------------------------------------------------------------------ the workbook for an AI assistant

    private static readonly AccountMap[] AiAccounts =
    {
        Map("411", "411", "Клиенти", analytics: Analytics.Customers, type: "Bifunctional"),
        Map("503/1", "503", "Сметка BG80BNBG96611020345679", type: "Active"),
        Map("612", "60212", "Разходи по договори"),
        Map("615", "60212", "Наеми"),
        Map("690", "", "Глоби"),
    };

    private static string ExportAi(string? key = "k1")
    {
        var path = Path.Combine(TestSupport.TempFolder(), AccountAiWorkbook.FileName(new DateTime(2026, 2, 3)));
        AccountAiWorkbook.Export(path, AiAccounts, R, key);
        return path;
    }

    private static void Answer(string path, string account, string? nra, string? type, string certainty, string note = "", string other = "") =>
        SoftwareAWorkspace.Edit(path, ws =>
        {
            var row = SoftwareAWorkspace.FindRow(ws, 6, (1, account));
            if (nra is not null) ws.Cell(row, 6).Value = nra;
            if (type is not null) ws.Cell(row, 7).Value = type;
            ws.Cell(row, 8).Value = certainty;
            ws.Cell(row, 9).Value = note;
            ws.Cell(row, 10).Value = other;
        }, AccountAiWorkbook.AccountsSheet);

    [Fact]
    public void The_accounts_workbook_has_the_accounts_why_and_the_chart_and_nothing_private()
    {
        var path = ExportAi();
        Assert.Equal("Сметки за AI 2026-02-03.xlsx", Path.GetFileName(path));
        using (var wb = new XLWorkbook(path))
        {
            Assert.Equal(new[] { AccountAiWorkbook.AccountsSheet, AccountAiWorkbook.ChartSheet, AccountAiWorkbook.GuideSheet, "Списъци" }, wb.Worksheets.Select(x => x.Name));
            var ws = wb.Worksheet(AccountAiWorkbook.AccountsSheet);
            Assert.Equal(AccountAiWorkbook.Headers, Enumerable.Range(1, AccountAiWorkbook.Headers.Count).Select(c => ws.Cell(5, c).GetString()));
            Assert.Equal(("411", "Клиенти", "клиенти", "411", "същият номер", "411", "Активно-пасивна"),
                (ws.Cell(6, 1).GetString(), ws.Cell(6, 2).GetString(), ws.Cell(6, 3).GetString(), ws.Cell(6, 4).GetString(), ws.Cell(6, 5).GetString(), ws.Cell(6, 6).GetString(), ws.Cell(6, 7).GetString()));
            // An IBAN in a name is masked.
            Assert.Equal("Сметка [IBAN]", ws.Cell(7, 2).GetString());
            Assert.DoesNotContain("BG80BNBG", string.Join("\n", wb.Worksheets.SelectMany(x => x.CellsUsed()).Select(c => c.GetString())));
            Assert.True(wb.Worksheet(AccountAiWorkbook.ChartSheet).RowsUsed().Count() > 300);
        }
        Assert.Equal((FileKinds.AccountsAi, "k1"), (FileStamps.Read(path)!.Kind, FileStamps.Read(path)!.ClientKey));
        Assert.True(AccountAiWorkbook.IsAiWorkbook(path));
        Assert.False(ProductAiWorkbook.IsAiWorkbook(path));
        Assert.False(PartyAiWorkbook.IsAiWorkbook(path));
    }

    [Fact]
    public void The_answers_are_read_back_and_only_the_sure_ones_on_the_chart_are_applied()
    {
        var path = ExportAi();
        Answer(path, "411", null, null, "Висока");
        Answer(path, "612", "60201 — Разходи за подизпълнители", "Активна", "Средна", "по договори с подизпълнители");
        Answer(path, "615", "60202", "А", "Ниска", "Наеми на какво?", "60202, 60204");
        Answer(path, "690", "60213", "Активна", "Висока");
        var read = AccountAiWorkbook.Read(path, R);

        Assert.Equal(5, read.Rows.Count);
        var rows = read.Rows.ToDictionary(r => r.Account);
        Assert.Equal(("411", "Bifunctional", AiCertainty.High, true), (rows["411"].NraAccount, rows["411"].AccountType, rows["411"].Certainty, rows["411"].Apply));
        Assert.Equal(("60201", "Active", true), (rows["612"].NraAccount, rows["612"].AccountType, rows["612"].Apply));
        Assert.False(rows["615"].Apply);
        Assert.False(rows["690"].Apply);
        // Not answered: as exported, nothing of the assistant's own.
        Assert.False(rows["503/1"].Answered);
        Assert.True(rows["503/1"].Apply);
        var low = Assert.Single(read.Issues, i => i.Code == "WB-AIA-LOW");
        Assert.Contains("Наеми на какво? (60202, 60204)", low.MessageBg);
        Assert.Equal("60213", Assert.Single(read.Issues, i => i.Code == "WB-AIA-NRA").Value);

        // Applied: the NRA account and the type, when given; a row that may not be applied changes nothing.
        var a = Map("612", "60212", "Разходи по договори");
        Assert.True(AccountAiWorkbook.Apply(a, rows["612"]));
        Assert.Equal(("60201", "Active"), (a.NraAccount, a.AccountType));
        Assert.False(AccountAiWorkbook.Apply(a, rows["612"]));
        var b = Map("615", "60212", "Наеми");
        Assert.False(AccountAiWorkbook.Apply(b, rows["615"]));
        Assert.Equal("60212", b.NraAccount);
    }

    [Fact]
    public void Wrong_values_in_the_accounts_workbook_are_reported()
    {
        var path = ExportAi();
        Answer(path, "411", null, "някакъв", "може би");
        SoftwareAWorkspace.Edit(path, ws =>
        {
            ws.Cell(11, 1).Value = "411";
            ws.Cell(11, 8).Value = "Висока";
            ws.Cell(12, 6).Value = "60212";
            ws.Cell(12, 8).Value = "Висока";
        }, AccountAiWorkbook.AccountsSheet);
        var read = AccountAiWorkbook.Read(path, R);
        var codes = read.Issues.Select(i => i.Code).ToList();
        foreach (var code in new[] { "WB-AIA-TYPE", "WB-AIA-CERT", "WB-AIA-DUP", "WB-AIA-CODE" }) Assert.Contains(code, codes);
        var row = read.Rows.Single(r => r.Account == "411");
        Assert.Equal(("", AiCertainty.Low, false), (row.AccountType, row.Certainty, row.Apply));
    }

    [Theory]
    [InlineData("Активна", "Active")]
    [InlineData("пасивна", "Passive")]
    [InlineData("Активно-пасивна", "Bifunctional")]
    [InlineData("А/П", "Bifunctional")]
    [InlineData("active", "Active")]
    [InlineData("П", "Passive")]
    [InlineData("", "")]
    [InlineData("някакъв", null)]
    public void The_type_is_read_in_the_words_an_assistant_may_use(string text, string? type) =>
        Assert.Equal(type, AccountAiWorkbook.ParseType(text));

    [Fact]
    public void Another_workbook_is_refused_and_the_accounts_one_says_where_it_belongs()
    {
        var folder = TestSupport.TempFolder();
        var products = Path.Combine(folder, "products.xlsx");
        ProductAiWorkbook.Export(products, new[] { new ProductMap { ProductCode = "P1", Description = "Мляко" } }, Array.Empty<AccountMap>(), R);
        Assert.False(AccountAiWorkbook.IsAiWorkbook(products));
        Assert.Equal("WB-AIA-SHEET", Assert.Single(AccountAiWorkbook.Read(products, R).Issues).Code);

        // Not stamped with a client's code: another client's file is refused before its kind is looked at.
        var path = ExportAi(key: null);
        var db = new ClientDb(Path.Combine(folder, "clients.db"));
        var client = new ClientRecord { Name = "Демо", Eik = "999000017", Profile = SourceWorkflow.Profile };
        db.SaveClient(client);
        var ex = Assert.Throws<InvalidDataException>(() => ClientWorkbooks.Import(path, db, client.Id, R));
        Assert.Contains("„Сметки за AI“", ex.Message);
        Assert.Contains("3. Импорт от AI", ex.Message);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    [Fact]
    public void The_accounts_templates_carry_their_own_rules()
    {
        var all = AiTemplates.BuiltIn.Where(t => t.Category == AiTemplates.Accounts).ToList();
        Assert.Equal(new[] { "smetki-osnoven", "smetki-nestandarten" }, all.Select(t => t.Id));
        foreach (var t in all)
        {
            Assert.All(new[] { t.Title, t.TitleEn, t.Description, t.DescriptionEn, t.SkillDescription }, s => Assert.False(string.IsNullOrWhiteSpace(s)));
            Assert.True(AiTemplates.IsSkillName(t.Skill), t.Skill);
            Assert.True(t.SkillDescription.Length <= AiTemplates.SkillDescriptionMax, $"{t.Id}: {t.SkillDescription.Length}");
            var text = t.Text;
            Assert.DoesNotContain("{{", text);
            Assert.DoesNotContain("КН8", text);
            foreach (var sheet in new[] { AccountAiWorkbook.AccountsSheet, AccountAiWorkbook.ChartSheet, AccountAiWorkbook.GuideSheet })
                Assert.Contains($"„{sheet}“", text);
            foreach (var word in ProductAiWorkbook.CertaintyWords.Concat(AccountAiWorkbook.TypeWords)) Assert.Contains($"„{word}“", text);
            Assert.Contains("F–J", text);
            Assert.Contains("openpyxl", text);
        }
        Assert.Equal(AiTemplates.Accounts, AiTemplates.CategoryOf(" Accounts "));

        var folder = TestSupport.TempFolder();
        var mine = AiTemplates.New(folder, AiTemplates.Accounts);
        Assert.Equal(AiTemplates.Accounts, mine.Category);
        Assert.Contains("„Сметки за AI“", mine.Body);
        Assert.Contains("Сметки за AI", mine.SkillDescription);
        Assert.Contains("„Сметкоплан на НАП“", mine.Text);
        Assert.Equal(AiTemplates.Accounts, Assert.Single(AiTemplates.Load(folder), t => !t.BuiltIn).Category);
    }
}
