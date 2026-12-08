using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using SaftTransform.Core.Ai;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;

namespace SaftTransform.Tests;

/// <summary>
/// Filling in the products with an AI assistant: the CN list with its chapters and sections, the workbook given to the
/// assistant and read back, and the prompt templates (built-in, the user's own, the Claude skill).
/// </summary>
public class ProductAiTests
{
    private static readonly ReferenceData R = ReferenceData.Current;

    private static readonly AccountMap[] Accounts =
    {
        new() { Account = "702", Name = "Приходи от продажби на стоки" },
        new() { Account = "703", Name = "Приходи от продажби на услуги" },
    };

    // ------------------------------------------------------------------ CN list

    [Fact]
    public void Every_chapter_has_its_name_and_section()
    {
        Assert.True(R.CnChapters.Count >= 90);
        Assert.All(R.CnChapters, c =>
        {
            Assert.Matches("^[0-9]{2}$", c.Code);
            Assert.False(string.IsNullOrWhiteSpace(c.Name));
            Assert.Matches("^[IVXL]+$", c.Group);
            Assert.False(string.IsNullOrWhiteSpace(c.GroupName));
        });
        var live = R.CnChapters.Single(c => c.Code == "01");
        Assert.Equal(("Живи животни", "I"), (live.Name, live.Group));
        Assert.Equal("Живи животни и продукти от животински произход", live.GroupName);
        Assert.Equal("IV", R.CnChapters.Single(c => c.Code == "22").Group);
        Assert.Equal("XVI", R.CnChapters.Single(c => c.Code == "84").Group);
    }

    [Fact]
    public void The_catalog_has_every_code_with_its_heading_chapter_and_section()
    {
        var catalog = CnSearch.Catalog(R);
        Assert.Equal(R.CnCodes.Count, catalog.Count);
        Assert.Equal(catalog.Select(e => e.Code).OrderBy(c => c, StringComparer.Ordinal), catalog.Select(e => e.Code));
        Assert.All(catalog, e =>
        {
            Assert.Equal(e.Code[..4], e.Heading);
            Assert.Equal(e.Code[..2], e.Chapter);
            Assert.NotEqual("", e.ChapterName);
            Assert.NotEqual("", e.Section);
            Assert.InRange(e.Level, 1, 30);
        });
        // The list's own heading column is wrong for some codes: the heading is the code's first four digits.
        var beer = catalog.Single(e => e.Code == "22030001");
        Assert.Equal(("2203", "22", "IV"), (beer.Heading, beer.Chapter, beer.Section));
        Assert.DoesNotContain("Води", beer.HeadingName);
        var milk = catalog.Single(e => e.Code == "04012011");
        Assert.StartsWith("Мляко и сметана", milk.HeadingName);
        Assert.Equal(21, CnSearch.Sections(R).Count);
        Assert.Equal(R.CnChapters.Count, CnSearch.Chapters(R).Count);
    }

    // ------------------------------------------------------------------ the workbook

    private static List<ProductMap> Products() => new()
    {
        new() { ProductCode = "P-1", Account = "702", Description = "Прясно мляко 3% 1 л", GoodsServices = "01" },
        new() { ProductCode = "P-2", Account = "703", Description = "Счетоводно обслужване" },
        new() { ProductCode = "P-3", Account = "702", Description = "К-т Б2", GoodsServices = "01" },
        new() { ProductCode = "P-4", Account = "702", Description = "Бира 0,5 л", GoodsServices = "01", CnCode = "12345678", Uom = "H87" },
        new() { ProductCode = "00123", Account = "702", Description = "Шампоан 400 мл", GoodsServices = "01" },
    };

    private static string Export(List<ProductMap> products)
    {
        var path = Path.Combine(TestSupport.TempFolder(), ProductAiWorkbook.FileName(new DateTime(2026, 12, 8)));
        ProductAiWorkbook.Export(path, products, Accounts, R);
        return path;
    }

    [Fact]
    public void The_workbook_has_the_products_the_cn_list_the_units_and_the_rules()
    {
        var path = Export(Products());
        Assert.Equal("Продукти за AI 2026-12-08.xlsx", Path.GetFileName(path));
        using var wb = new XLWorkbook(path);
        Assert.Equal(new[] { ProductAiWorkbook.ProductsSheet, ProductAiWorkbook.CnSheet, ProductAiWorkbook.UnitsSheet, ProductAiWorkbook.GuideSheet, "Списъци" },
            wb.Worksheets.Select(w => w.Name));

        var ws = wb.Worksheet(ProductAiWorkbook.ProductsSheet);
        Assert.Equal(ProductAiWorkbook.Headers, Enumerable.Range(1, 11).Select(c => ws.Cell(5, c).GetString()));
        Assert.Equal(("P-1", "702", "Приходи от продажби на стоки", "Прясно мляко 3% 1 л", "01"),
            (ws.Cell(6, 1).GetString(), ws.Cell(6, 2).GetString(), ws.Cell(6, 3).GetString(), ws.Cell(6, 4).GetString(), ws.Cell(6, 5).GetString()));
        Assert.Equal("00123", ws.Cell(10, 1).GetString());
        Assert.Equal("12345678", ws.Cell(9, 6).GetString());
        Assert.True(ws.Cell(11, 1).IsEmpty());

        // The CN list: the NRA's two special codes first, then every code as text, with its leading zero.
        var cn = wb.Worksheet(ProductAiWorkbook.CnSheet);
        Assert.Equal("Код по КН", cn.Cell(1, 7).GetString());
        Assert.Equal(("00000000", "0"), (cn.Cell(2, 7).GetString(), cn.Cell(3, 7).GetString()));
        Assert.Equal(R.CnCodes.Count + 3, cn.LastRowUsed()!.RowNumber());
        var first = cn.Cell(4, 7);
        Assert.True(first.Value.IsText);
        Assert.StartsWith("0", first.GetString());
        Assert.Equal(("I", "01"), (cn.Cell(4, 1).GetString(), cn.Cell(4, 3).GetString()));

        // The units: the common ones first.
        var units = wb.Worksheet(ProductAiWorkbook.UnitsSheet);
        Assert.Equal(("H87", "бройка", "да"), (units.Cell(2, 1).GetString(), units.Cell(2, 2).GetString(), units.Cell(2, 4).GetString()));
        Assert.Equal(R.UnitsOfMeasure.Count + 1, units.LastRowUsed()!.RowNumber());

        // The rules quote the NRA's notes.
        var guide = wb.Worksheet(ProductAiWorkbook.GuideSheet);
        var text = string.Join("\n", Enumerable.Range(1, ProductAiWorkbook.GuideLines.Count).Select(r => guide.Cell(r, 1).GetString()));
        Assert.Contains("Обща категория за попълване на продуктовия код на УСЛУГИ в SAF-T файла: 00000000", text);
        Assert.Contains("се използва код 0 (нула)", text);
        Assert.DoesNotContain("{", text);
    }

    [Fact]
    public void The_answers_are_read_back_and_only_the_sure_and_valid_ones_applied()
    {
        var products = Products();
        var path = Export(products);
        using (var wb = new XLWorkbook(path))
        {
            var ws = wb.Worksheet(ProductAiWorkbook.ProductsSheet);
            // P-1: the code as a number (Excel dropped its leading zero), the unit in lower case.
            ws.Cell(6, 6).Value = 4012011;
            ws.Cell(6, 7).Value = "kgm";
            ws.Cell(6, 9).Value = "Висока";
            // P-2: a service, the code left out.
            ws.Cell(7, 5).Value = "02";
            ws.Cell(7, 9).Value = "high";
            // P-3: not known.
            ws.Cell(8, 9).Value = "Ниска";
            ws.Cell(8, 10).Value = "Какво е „К-т Б2“?";
            ws.Cell(8, 11).Value = "95059000";
            // P-4: a code that is not in the list.
            ws.Cell(9, 9).Value = "Средна";
            // 00123: the code typed with spaces, the certainty as a percentage, the product code turned into a number.
            ws.Cell(10, 1).Value = 123;
            ws.Cell(10, 6).Value = "3305 10 00";
            ws.Cell(10, 7).Value = "H87";
            ws.Cell(10, 9).Value = "85%";
            ws.Cell(10, 10).Value = "Шампоан.";
            wb.Save();
        }

        var result = ProductAiWorkbook.Read(path, R);
        Assert.Equal(new[] { "P-1", "P-2", "P-3", "P-4", "123" }, result.Rows.Select(r => r.ProductCode));
        var byCode = result.Rows.ToDictionary(r => r.ProductCode);
        Assert.Equal(("04012011", "KGM", AiCertainty.High, true), (byCode["P-1"].CnCode, byCode["P-1"].Uom, byCode["P-1"].Certainty, byCode["P-1"].Apply));
        Assert.True(byCode["P-2"].Apply);
        Assert.Equal((AiCertainty.Low, false, "Какво е „К-т Б2“?"), (byCode["P-3"].Certainty, byCode["P-3"].Apply, byCode["P-3"].Note));
        Assert.False(byCode["P-4"].Apply);
        Assert.Equal(("33051000", AiCertainty.Medium, true), (byCode["123"].CnCode, byCode["123"].Certainty, byCode["123"].Apply));
        Assert.True(result.Issues.Has("WB-AI-LOW"));
        Assert.True(result.Issues.Has("WB-AI-CNNOM"));
        Assert.Contains(result.Issues, i => i.Code == "WB-AI-LOW" && i.MessageBg.Contains("Какво е „К-т Б2“?") && i.MessageBg.Contains("95059000"));

        var match = ProductAiWorkbook.Matcher(products, p => p.ProductCode);
        var changed = result.Rows.Count(row => match(row.ProductCode) is { } p && ProductAiWorkbook.Apply(p, row));
        Assert.Equal(3, changed);
        Assert.Equal(("01", "04012011", "KGM"), (products[0].GoodsServices, products[0].CnCode, products[0].Uom));
        Assert.Equal(("02", "00000000", "H87"), (products[1].GoodsServices, products[1].CnCode, products[1].Uom));
        Assert.Equal(("01", "", ""), (products[2].GoodsServices, products[2].CnCode, products[2].Uom));
        Assert.Equal(("12345678", "H87"), (products[3].CnCode, products[3].Uom));
        Assert.Equal(("01", "33051000", "H87"), (products[4].GoodsServices, products[4].CnCode, products[4].Uom));
        Assert.All(new[] { products[0], products[1], products[4] }, p => Assert.Empty(ProductNeeds.Missing(p, R)));
    }

    [Fact]
    public void A_bad_code_or_unit_is_not_applied_and_a_repeated_product_is_read_once()
    {
        var path = Export(Products());
        using (var wb = new XLWorkbook(path))
        {
            var ws = wb.Worksheet(ProductAiWorkbook.ProductsSheet);
            ws.Cell(6, 6).Value = "0401-20";
            ws.Cell(6, 9).Value = "Висока";
            ws.Cell(7, 7).Value = "БРОЙ";
            ws.Cell(7, 9).Value = "Висока";
            ws.Cell(8, 9).Value = "може би";
            ws.Cell(9, 1).Value = "P-1";
            wb.Save();
        }
        var result = ProductAiWorkbook.Read(path, R);
        Assert.True(result.Issues.Has("WB-AI-CN"));
        Assert.True(result.Issues.Has("WB-AI-UOM"));
        Assert.True(result.Issues.Has("WB-AI-CERT"));
        Assert.True(result.Issues.Has("WB-AI-DUP"));
        Assert.False(result.Rows.Single(r => r.ProductCode == "P-1").Apply);
        Assert.False(result.Rows.Single(r => r.ProductCode == "P-2").UnitOk);
        Assert.Equal(AiCertainty.Low, result.Rows.Single(r => r.ProductCode == "P-3").Certainty);

        var p = new ProductMap { ProductCode = "P-2", Uom = "HUR" };
        ProductAiWorkbook.Apply(p, result.Rows.Single(r => r.ProductCode == "P-2"));
        Assert.Equal("HUR", p.Uom);
    }

    [Theory]
    [InlineData("Висока", AiCertainty.High)]
    [InlineData("висока", AiCertainty.High)]
    [InlineData("High", AiCertainty.High)]
    [InlineData("95%", AiCertainty.High)]
    [InlineData("Средна", AiCertainty.Medium)]
    [InlineData("medium", AiCertainty.Medium)]
    [InlineData("0,7", AiCertainty.Medium)]
    [InlineData("Ниска", AiCertainty.Low)]
    [InlineData("LOW", AiCertainty.Low)]
    [InlineData("30", AiCertainty.Low)]
    [InlineData("", AiCertainty.None)]
    public void Certainty_is_read_from_words_and_numbers(string text, AiCertainty expected)
    {
        Assert.Equal(expected, ProductAiWorkbook.ParseCertainty(text, out var known));
        Assert.True(known);
    }

    [Fact]
    public void The_ai_workbook_is_told_apart_from_the_products_workbook()
    {
        var ai = Export(Products());
        var folder = TestSupport.TempFolder();
        var plain = Path.Combine(folder, "products.xlsx");
        var client = new ClientRecord { Id = 1, Name = "Демо ЕООД", Eik = "000000000" };
        ClientWorkbooks.ExportProducts(plain, client, Products(), Accounts, Array.Empty<string>(), R);

        Assert.True(ProductAiWorkbook.IsAiWorkbook(ai));
        Assert.False(ProductAiWorkbook.IsAiWorkbook(plain));
        Assert.Null(ClientWorkbooks.KindOf(ai));
        var db = new ClientDb(Path.Combine(folder, "clients.db"));
        var ex = Assert.Throws<InvalidDataException>(() => ClientWorkbooks.Import(ai, db, 1, R));
        Assert.Contains("3. Импорт от AI", ex.Message);

        Assert.Null(ClientWorkbooks.KindOf(ai, out var isAi));
        Assert.True(isAi);
        Assert.Equal(WorkbookKind.Products, ClientWorkbooks.KindOf(plain, out var plainAi));
        Assert.False(plainAi);
        Assert.Contains(ProductAiWorkbook.ProductsSheet, ProductAiWorkbook.SheetNames(ai)!);

        // An assistant that wrote the workbook anew, with another sheet name and the header one row lower: found by its headers.
        var renamed = Path.Combine(folder, "answer.xlsx");
        using (var src = new XLWorkbook(ai))
        using (var copy = new XLWorkbook())
        {
            var from = src.Worksheet(ProductAiWorkbook.ProductsSheet);
            var to = copy.Worksheets.Add("Sheet1");
            for (var r = 5; r <= 10; r++)
                for (var c = 1; c <= 11; c++)
                    to.Cell(r + 1, c).Value = from.Cell(r, c).Value;
            to.Cell(7, 9).Value = "Висока";
            to.Cell(7, 6).Value = "04012011";
            copy.SaveAs(renamed);
        }
        Assert.True(ProductAiWorkbook.IsAiWorkbook(renamed));
        var read = ProductAiWorkbook.Read(renamed, R);
        Assert.Equal(5, read.Rows.Count);
        Assert.Equal(("P-1", "04012011", true), (read.Rows[0].ProductCode, read.Rows[0].CnCode, read.Rows[0].Apply));
        // Only P-1 was answered: the other rows are as exported, so applying them changes nothing.
        Assert.Equal(new[] { true, false, false, false, false }, read.Rows.Select(r => r.Answered));
        var products = Products();
        var match = ProductAiWorkbook.Matcher(products, p => p.ProductCode);
        Assert.All(read.Rows.Skip(1), row => Assert.False(ProductAiWorkbook.Apply(match(row.ProductCode)!, row)));

        // The workbook given to the assistant names no client.
        using var wb = new XLWorkbook(ai);
        Assert.DoesNotContain(wb.Worksheets.SelectMany(w => w.CellsUsed()), c => c.GetString().Contains("Демо", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ templates

    [Fact]
    public void The_built_in_templates_are_complete_and_name_the_workbook_as_it_is()
    {
        var all = AiTemplates.BuiltIn.Where(t => t.Category == AiTemplates.Products).ToList();
        Assert.Equal(new[] { "kn-osnoven", "kn-magazin", "kn-smetka", "kn-proverka" }, all.Select(t => t.Id));
        // Every built-in template, of any category, has a skill name of its own.
        Assert.Equal(AiTemplates.BuiltIn.Count, AiTemplates.BuiltIn.Select(t => t.Skill).Distinct().Count());
        foreach (var t in all)
        {
            Assert.True(t.BuiltIn);
            Assert.Equal(AiTemplates.Products, t.Category);
            Assert.All(new[] { t.Title, t.TitleEn, t.Description, t.DescriptionEn, t.SkillDescription }, s => Assert.False(string.IsNullOrWhiteSpace(s)));
            Assert.True(AiTemplates.IsSkillName(t.Skill), t.Skill);
            Assert.True(t.SkillDescription.Length <= AiTemplates.SkillDescriptionMax, $"{t.Id}: {t.SkillDescription.Length}");
            Assert.Equal(t.SkillDescription, AiTemplates.SkillDescriptionOf(t));

            var text = t.Text;
            Assert.DoesNotContain("{{", text);
            foreach (var sheet in new[] { ProductAiWorkbook.ProductsSheet, ProductAiWorkbook.CnSheet, ProductAiWorkbook.UnitsSheet, ProductAiWorkbook.GuideSheet })
                Assert.Contains($"„{sheet}“", text);
            foreach (var word in ProductAiWorkbook.CertaintyWords) Assert.Contains($"„{word}“", text);
            Assert.Contains("E, F, G, I, J и K", text);
            Assert.Contains("openpyxl", text);
        }
    }

    [Fact]
    public void Every_code_and_unit_the_templates_name_is_in_the_nra_lists()
    {
        var text = AiTemplates.CommonRules + string.Concat(AiTemplates.BuiltIn.Where(t => t.Category == AiTemplates.Products).Select(t => t.Body)) +
                   string.Concat(ProductAiWorkbook.GuideLines);
        var codes = Regex.Matches(text, @"(?<![\d])\d{8}(?![\d])").Select(m => m.Value).Distinct().ToList();
        Assert.Contains("22030001", codes);
        Assert.All(codes.Where(c => c != ProductNeeds.ServiceCn), c => Assert.True(R.Contains(ListNames.CnCodes, c), c));
        foreach (var unit in new[] { "H87", "KGM", "LTR", "MTR", "MTK", "MTQ", "SET", "PR", "KWH", "HUR" })
        {
            Assert.Contains(unit, text);
            Assert.True(R.Contains(ListNames.UnitsOfMeasure, unit), unit);
        }
        // The column letters the rules give are those of the workbook.
        Assert.Contains("A „Код на продукта“", AiTemplates.CommonRules);
        Assert.StartsWith("Код на продукта", ProductAiWorkbook.Headers[0]);
        Assert.StartsWith("Код по КН", ProductAiWorkbook.Headers[5]);
        Assert.StartsWith("Сигурност", ProductAiWorkbook.Headers[8]);
    }

    [Fact]
    public void A_template_becomes_a_claude_skill_zip_with_its_folder()
    {
        var t = AiTemplates.BuiltIn[0];
        var zipPath = Path.Combine(TestSupport.TempFolder(), t.Skill + ".zip");
        AiTemplates.WriteSkillZip(t, zipPath);

        using var zip = ZipFile.OpenRead(zipPath);
        var entry = Assert.Single(zip.Entries);
        Assert.Equal($"{t.Skill}/SKILL.md", entry.FullName);
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var bytes = ms.ToArray();
        Assert.NotEqual(0xEF, bytes[0]);
        var md = Encoding.UTF8.GetString(bytes);
        Assert.StartsWith($"---\nname: {t.Skill}\ndescription: \"", md);
        Assert.Contains("\n---\n\n# ", md);
        Assert.Contains("## Общи правила", md);
    }

    [Theory]
    [InlineData("Моят шаблон за Claude: бира и вино", "saft-moyat-shablon-za-bira-i-vino")]
    [InlineData("Щайга ябълки", "saft-shtayga-yabalki")]
    [InlineData("saft-cn", "saft-cn")]
    [InlineData("!!!", "saft-template")]
    public void A_skill_name_is_made_of_the_title(string title, string name)
    {
        Assert.Equal(name, AiTemplates.SkillNameOf(title));
        Assert.True(AiTemplates.IsSkillName(name));
    }

    [Theory]
    [InlineData("saft-cn-codes", true)]
    [InlineData("Saft", false)]
    [InlineData("a--b", false)]
    [InlineData("-a", false)]
    [InlineData("claude-codes", false)]
    [InlineData("anthropic", false)]
    public void Skill_names_follow_claude_rules(string name, bool ok) => Assert.Equal(ok, AiTemplates.IsSkillName(name));

    [Fact]
    public void A_long_title_still_makes_a_valid_skill_name()
    {
        var name = AiTemplates.SkillNameOf(string.Join(" ", Enumerable.Repeat("дълго заглавие", 10)));
        Assert.True(name.Length <= 64);
        Assert.True(AiTemplates.IsSkillName(name), name);
    }

    [Fact]
    public void The_users_own_templates_are_kept_in_files()
    {
        var folder = Path.Combine(TestSupport.TempFolder(), AiTemplates.FolderName);
        var mine = AiTemplates.New(folder);
        Assert.True(File.Exists(mine.FilePath));
        Assert.Contains(AiTemplates.CommonRulesTag, mine.Body);
        Assert.Contains("## Общи правила", mine.Text);

        mine.Title = "Хранителни стоки: \"пакетирани\"";
        mine.Description = "За магазин за хранителни стоки.";
        mine.Body = "# Храни\n\nСамо пакетирани храни.\n\n" + AiTemplates.CommonRulesTag;
        AiTemplates.Save(mine, folder);
        Assert.Equal("saft-hranitelni-stoki-paketirani", mine.Skill);

        var copy = AiTemplates.Duplicate(AiTemplates.BuiltIn[1], folder);
        Assert.Equal("Копие на " + AiTemplates.BuiltIn[1].Title, copy.Title);
        Assert.DoesNotContain(AiTemplates.CommonRulesTag, copy.Body);
        Assert.Equal(AiTemplates.BuiltIn[1].Text, copy.Text);

        var loaded = AiTemplates.Load(folder);
        Assert.Equal(AiTemplates.BuiltIn.Select(t => t.Id), loaded.Take(AiTemplates.BuiltIn.Count).Select(t => t.Id));
        var back = loaded.Single(t => t.Id == mine.Id);
        Assert.False(back.BuiltIn);
        Assert.Equal((mine.Title, mine.Description, mine.Skill), (back.Title, back.Description, back.Skill));
        Assert.Equal(mine.Body.Trim(), back.Body.Trim());
        Assert.Contains(loaded, t => t.Id == copy.Id);

        AiTemplates.Delete(back);
        Assert.DoesNotContain(AiTemplates.Load(folder), t => t.Id == mine.Id);
        Assert.Throws<InvalidOperationException>(() => AiTemplates.Save(AiTemplates.BuiltIn[0], folder));
    }
}
