using SaftTransform.Core.Reference;
using SaftTransform.Core.Samples;
using SaftTransform.Core.Sources.SoftwareA;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

/// <summary>The client's products as a month needs them: what is added at once, its defaults, what is still to fill in.</summary>
public class ProductNeedsTests
{
    private static readonly AccountMap[] Accounts =
    {
        new() { Account = "702", Name = "Приходи от продажби на стоки" },
        new() { Account = "7031", Name = "Приходи от услуги", NraAccount = "703" },
        new() { Account = "7031/1", Name = "Абонаменти" },
        new() { Account = "7099", Name = "Продажба на продукция", NraAccount = "701" },
        new() { Account = "304", Name = "Стоки" },
        new() { Account = "704", Name = "Наеми" },
        new() { Account = "709", Name = "Други" },
        new() { Account = "601", Name = "Материали" },
    };

    [Theory]
    [InlineData("702", "01")]
    [InlineData("304", "01")]
    [InlineData("7099", "01")]   // the NRA account says products (701), whatever the client's number
    [InlineData("7031", "02")]
    [InlineData("7031/1", "02")] // a sub-account takes its base account's NRA account
    [InlineData("704", "02")]
    [InlineData("709", "02")]
    [InlineData("601", "")]
    public void The_kind_follows_the_nra_account(string account, string kind) => Assert.Equal(kind, ProductNeeds.KindOf(account, Accounts));

    [Fact]
    public void A_month_gets_a_product_for_every_account_and_code_without_one_with_defaults()
    {
        var products = new[] { new ProductMap { ProductCode = "P-1", Account = "704", Description = "Наем", GoodsServices = "02", CnCode = "00000000", Uom = "MON" } };
        var unknown = new Dictionary<string, (string Account, string Description)>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-2"] = ("702", "Монитор 24\""),
            ["X-1"] = ("7031/1", ""),
            ["p-1"] = ("702", "taken: the code exists, whatever its case"),
        };
        var made = ProductNeeds.ForMonth(new[] { "7031/1", "702", "704", "?", "", "702" }, unknown, products, Accounts);

        Assert.Equal(new[] { "702", "7031/1", "X-1", "X-2" }, made.Select(p => p.ProductCode));
        var goods = made[0];
        Assert.Equal(("702", "Приходи от продажби на стоки", "01", "", ""), (goods.Account, goods.Description, goods.GoodsServices, goods.CnCode, goods.Uom));
        // Services are complete at once: CN code 00000000 and the unit "piece".
        var service = made[1];
        Assert.Equal(("7031/1", "Абонаменти", "02", "00000000", "H87"), (service.Account, service.Description, service.GoodsServices, service.CnCode, service.Uom));
        Assert.Empty(ProductNeeds.Missing(service, ReferenceData.Current));
        // A code of the imported lines is used only by its code: the account keeps its own default product.
        var line = made[3];
        Assert.Equal(("", "Монитор 24\"", "01"), (line.Account, line.Description, line.GoodsServices));
        Assert.Equal("Абонаменти", made[2].Description);
        Assert.Equal(new[] { "CnCode", "Uom" }, ProductNeeds.Missing(line, ReferenceData.Current));
    }

    [Fact]
    public void Services_get_their_cn_code_and_unit_but_nothing_is_overwritten()
    {
        var service = new ProductMap { ProductCode = "S", Description = "Услуга", GoodsServices = "02", Uom = "HUR" };
        Assert.True(ProductNeeds.FillDefaults(service));
        Assert.Equal(("00000000", "HUR"), (service.CnCode, service.Uom));
        Assert.False(ProductNeeds.FillDefaults(service));

        // 00000000 typed in makes the product a service.
        var typed = new ProductMap { ProductCode = "T", CnCode = "00000000" };
        Assert.True(ProductNeeds.FillDefaults(typed));
        Assert.Equal(("02", "H87"), (typed.GoodsServices, typed.Uom));

        var goods = new ProductMap { ProductCode = "G", GoodsServices = "01" };
        Assert.False(ProductNeeds.FillDefaults(goods));
        Assert.Equal(("", ""), (goods.CnCode, goods.Uom));
    }

    [Theory]
    [InlineData("Стока", "01", "84713000", "H87", "")]
    [InlineData("Стока", "01", "0", "KGM", "")]                   // goods outside the CN
    [InlineData("", "01", "84713000", "H87", "Description")]
    [InlineData("Стока", "01", "", "", "CnCode Uom")]
    [InlineData("Стока", "01", "8471300", "H87", "CnCode")]       // 7 digits
    [InlineData("Стока", "01", "00000000", "H87", "CnCode")]      // services' code on goods
    [InlineData("Услуга", "02", "84713000", "H87", "CnCode")]     // a goods code on a service
    [InlineData("Стока", "01", "99999999", "H87", "CnCode")]      // not in the CN8 list
    [InlineData("Стока", "01", "84713000", "бр.", "Uom")]         // not an NRA unit
    [InlineData("Услуга", "02", "00000000", "H87", "")]
    public void What_a_product_lacks(string description, string kind, string cn, string unit, string missing)
    {
        var p = new ProductMap { ProductCode = "X", Description = description, GoodsServices = kind, CnCode = cn, Uom = unit };
        Assert.Equal(missing, string.Join(" ", ProductNeeds.Missing(p, ReferenceData.Current)));
    }

    [Theory]
    [InlineData("2203 00 01", "22030001")]
    [InlineData(" 2203.00.01 ", "22030001")]
    [InlineData("0", "0")]
    [InlineData("2203", "2203")]
    public void A_typed_cn_code_loses_its_spaces_and_dots(string typed, string clean) => Assert.Equal(clean, ProductNeeds.CleanCn(typed));

    [Fact]
    public void Cn_codes_are_found_by_the_start_of_the_code_or_by_words()
    {
        var r = ReferenceData.Current;
        var byCode = CnSearch.Find(r, "0401 10");
        Assert.NotEmpty(byCode);
        Assert.All(byCode, h => Assert.StartsWith("040110", h.Code));
        // Words are looked for in the name and the heading's name, all of them, in any case.
        var byWords = CnSearch.Find(r, "МЛЯКО сметана");
        Assert.Contains(byWords, h => h.Code.StartsWith("0401", StringComparison.Ordinal));
        Assert.All(byWords, h => Assert.Contains("мляко", h.Text, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(CnSearch.Find(r, ""));
        // A word typed is the start of a word: "бира" (beer) is not found inside "събира" (collects).
        Assert.NotEmpty(CnSearch.Find(r, "бира"));
        Assert.All(CnSearch.Find(r, "бира"), h => Assert.Matches(@"(^|[^\p{L}])бира", h.Text.ToLowerInvariant()));
        // The codes whose heading has the word come first: milk before the fish roe named with it.
        Assert.StartsWith("040", CnSearch.Find(r, "мляко")[0].Code);
        Assert.True(CnSearch.Find(r, "0", max: 10).Count == 10);

        // A code with its heading: "Други" alone would not say what it is.
        var other = CnSearch.Get(r, "04011090");
        Assert.NotNull(other);
        Assert.Equal("Други", other!.Name);
        Assert.StartsWith("Мляко и сметана", other.Heading);
        Assert.Null(CnSearch.Get(r, "99999999"));
    }

    [Fact]
    public void A_heading_is_named_only_by_codes_that_start_with_it()
    {
        // The NRA list puts some codes under the heading before theirs (2203 under 2202): they get no heading rather than a wrong one.
        var r = ReferenceData.Current;
        foreach (var item in r.CnCodes.Where(c => c.Group is { Length: 4 } g && !c.Code.StartsWith(g, StringComparison.Ordinal)).Take(50))
        {
            var hit = CnSearch.Get(r, item.Code);
            Assert.NotNull(hit);
            Assert.NotEqual(item.GroupName?.Trim(), hit!.Heading);
        }
    }

    [Fact]
    public void The_month_names_the_codes_of_its_imported_lines_that_the_products_lack()
    {
        using var w = new SoftwareAWorkspace();
        var set = w.Load();
        var db = w.NewDb();
        var (client, _) = SourceWorkflow.FindOrCreateClient(db, set);
        SourceWorkflow.Import(db, client, set);
        var first = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        Assert.Empty(first.Assembled.UnknownProducts);

        // One line of a sales invoice names a code of its own.
        var line = first.Assembled.InvoiceLines.First(l => l.Line.Side == "S" && l.Line.Account == "702");
        var document = InvoiceLineEdits.DocumentOf(line);
        var edited = first.Assembled.InvoiceLines.Where(l => InvoiceLineEdits.DocumentOf(l) == document)
            .Select(l => ReferenceEquals(l, line)
                ? new EditedLine(l, 2m, "H87", InvoiceLineEdits.PriceOf(l.Line.Amount, 2m), "NEW-1", "Монитор")
                : new EditedLine(l, l.Line.Quantity, l.Line.Uom, l.Line.UnitPrice, l.Line.ProductCode, l.Line.Description)).ToList();
        var (store, problems) = InvoiceLineEdits.ToStore(edited, ReferenceData.Current);
        Assert.Empty(problems);
        db.SaveInvoiceLines(client.Id, store);

        var month = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        var unknown = Assert.Single(month.Assembled.UnknownProducts);
        Assert.Equal(("NEW-1", "702", "Монитор"), (unknown.Key, unknown.Value.Account, unknown.Value.Description));
        Assert.True(month.Assembled.Issues.Has("SA-B-PRODUCT-CODE", Severity.Warning));

        // Everything the month needs at once: once filled in and saved, the next build has none of it.
        var data = db.Load(client.Id);
        var made = ProductNeeds.ForMonth(month.Assembled.MissingProducts.Keys, month.Assembled.UnknownProducts, data.Products, data.Accounts);
        Assert.Equal(new[] { "702", "703", "NEW-1" }, made.Select(p => p.ProductCode));
        foreach (var p in made.Where(p => ProductNeeds.Missing(p, ReferenceData.Current).Count > 0))
        {
            p.CnCode = "84713000";
            p.Uom = "H87";
        }
        Assert.All(made, p => Assert.Empty(ProductNeeds.Missing(p, ReferenceData.Current)));
        db.SaveProducts(client.Id, made);

        var done = SourceWorkflow.BuildMonth(db, client.Id, set, SoftwareADemo.Year, SoftwareADemo.Month);
        Assert.Empty(done.Assembled.MissingProducts);
        Assert.Empty(done.Assembled.UnknownProducts);
        Assert.False(done.Assembled.Issues.Has("SA-B-PRODUCT"));
        Assert.False(done.Assembled.Issues.Has("SA-B-PRODUCT-CODE"));
        Assert.DoesNotContain(done.Build.Issues, i => i.Code is "CN-FORMAT" or "CN-NOM" or "CN-SERVICE" or "UOM-NOM" or "UOM-MISSING" ||
                                                      (i.Code == "REQ" && i.Field is "ProductCommodityCode" or "UOMBase" or "UOMStandard" or "ProductCode"));
    }
}
