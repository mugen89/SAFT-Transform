using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SaftTransform.Core.Identifiers;
using SaftTransform.Core.Lookup;
using SaftTransform.Core.Reference;
using SaftTransform.Core.Storage;
using SaftTransform.Core.Updates;
using SaftTransform.Core.Validation;

namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>What the issue log shows, and how.</summary>
public sealed class IssueLogOptions
{
    /// <summary>Hide names and numbers (<see cref="LogMasker"/>): on by default, so that the log can be shared.</summary>
    public bool Mask { get; init; } = true;

    public bool Bulgarian { get; init; } = true;

    /// <summary>The program's version, for the header.</summary>
    public string Version { get; init; } = SemVersion.Current.ToString();

    public DateTime Created { get; init; } = DateTime.Now;

    /// <summary>The register's matches of the client's parties (party ID → match), to tell which have a suggestion.</summary>
    public IReadOnlyDictionary<long, RegistryMatch>? Registry { get; init; }
}

/// <summary>
/// The issue log of a monthly file: a Markdown text for working out, away from the program, how to resolve the findings.
/// It has the counts, the findings by kind and by code, the parties without an address (with what their own data says
/// about them), the invoice lines by account with their products, the decisions taken, and every finding.
/// Names and numbers are hidden unless asked otherwise (<see cref="LogMasker"/>).
/// </summary>
public static class IssueLog
{
    /// <summary>The name the log is offered under: without the client's EIK when it is masked.</summary>
    public static string FileName(MonthBuildResult build, bool mask, DateTime created)
    {
        var a = build.Assembled;
        return mask
            ? $"SAF-T-log_{a.Year}-{a.Month:00}_{created.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.md"
            : $"{build.Data.Client.Eik}_{a.Month:00}_{a.Year}_log.md";
    }

    public static string Write(MonthBuildResult build, IssueLogOptions? options = null)
    {
        var o = options ?? new IssueLogOptions();
        var bg = o.Bulgarian;
        string T(string b, string e) => bg ? b : e;
        var a = build.Assembled;
        var r = build.Build;
        var data = build.Data;
        var client = data.Client;
        var issues = r.Issues.Select((issue, i) => (issue, i)).OrderBy(x => x.issue.Severity).ThenBy(x => x.i).Select(x => x.issue).ToList();
        // Parties with test values have no real address either: the log lists them with the missing ones.
        var unresolved = a.MissingAddress.Concat(a.TestAddress).DistinctBy(p => p.Id > 0 ? $"#{p.Id}" : p.Name).ToList();
        var m = new LogMasker(client, data.Parties.Concat(unresolved.Where(p => p.Id == 0)), bg, o.Mask, data.Accounts, build.Sources);
        var md = new Markdown();

        // ------------------------------------------------------------------ header
        md.Heading(1, T("SAF-T Transform — дневник на бележките", "SAF-T Transform — issue log"));
        md.Item($"**{T("Програма", "Program")}:** SAF-T Transform {o.Version}".TrimEnd());
        md.Item($"**{T("Създаден", "Created")}:** {o.Created.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}");
        md.Item($"**{T("Клиент", "Client")}:** " + (o.Mask
            ? T($"{m.Company} (клиент № {client.Id} в базата)", $"{m.Company} (client no. {client.Id} in the database)")
            : client.ToString()));
        md.Item($"**{T("Месец", "Month")}:** {a.Month:00}.{a.Year}");
        md.Item($"**{T("Източник", "Source")}:** {T("счетоводен софтуер А", "accounting software A")} ({SourceWorkflow.Profile})");
        md.Item($"**{T("Скрити данни", "Hidden data")}:** " + (o.Mask
            ? T("имената и номерата (ЕИК, ЕГН, ЛНЧ, ДДС номера, IBAN, e-mail, телефони). P-12 е контрагентът със запис № 12 в базата, „#P-12“ — неговият регистрационен номер, „BG#P-12“ — ДДС номерът му. Сумите, сметките, датите, номерата на документите и заместителите като BG000000000 са запазени.",
                "names and numbers (EIK, EGN, LNC, VAT numbers, IBAN, e-mail, phones). P-12 is the party stored as record 12, '#P-12' its registration number and 'BG#P-12' its VAT number. Amounts, accounts, dates, document numbers and placeholders such as BG000000000 are kept.")
            : T("няма — файлът съдържа данни на клиента.", "none — the file holds the client's data.")));
        if (o.Mask)
        {
            md.Line();
            md.Line(T("> Прегледайте файла, преди да го изпратите: текст от документите може да съдържа имена, които програмата не познава.",
                "> Look through the file before sending it: text from the documents may contain names the program does not know."));
        }

        // ------------------------------------------------------------------ summary
        md.Heading(2, T("Обобщение", "Summary"));
        md.Item($"{T("Грешки", "Errors")}: {N(r.Issues.ErrorCount)} · {T("Предупреждения", "Warnings")}: {N(r.Issues.WarningCount)} · {T("Информация", "Info")}: {N(r.Issues.InfoCount)}");
        var schemaErrors = r.SchemaErrors.Count(e => !e.IsWarning);
        md.Item($"{T("XSD схема", "XSD schema")}: " + (r.Xml is null ? T("няма XML (спрян от грешките)", "no XML (stopped by the errors)")
            : r.XsdValid ? T("валиден", "valid") : T($"невалиден ({N(schemaErrors)} грешки)", $"invalid ({N(schemaErrors)} errors)")));
        md.Item(T($"Съдържание: {N(a.Transactions)} статии, {N(a.Lines)} реда ({N(a.SkippedZeroLines)} нулеви реда пропуснати); фактури: {N(a.SalesInvoices)} продажби, {N(a.PurchaseInvoices)} покупки; {N(a.Payments)} плащания; {N(a.Customers)} клиенти, {N(a.Suppliers)} доставчици; {N(a.Accounts)} сметки; {N(a.Products)} продукта",
            $"Content: {N(a.Transactions)} entries, {N(a.Lines)} lines ({N(a.SkippedZeroLines)} zero lines left out); invoices: {N(a.SalesInvoices)} sales, {N(a.PurchaseInvoices)} purchases; {N(a.Payments)} payments; {N(a.Customers)} customers, {N(a.Suppliers)} suppliers; {N(a.Accounts)} accounts; {N(a.Products)} products"));
        md.Item(T($"Контрагенти без населено място или държава: {N(a.MissingAddress.Count)}; с тестови стойности: {N(a.TestAddress.Count)}",
            $"Parties without a city or country: {N(a.MissingAddress.Count)}; with test values: {N(a.TestAddress.Count)}"));
        var noQuantity = a.InvoiceLines.Count(l => l.Line.Quantity is null);
        md.Item(T($"Редове на фактури: {N(a.InvoiceLines.Count)}, без количество: {N(noQuantity)}; „Количество 1, когато липсва“: {(client.Options.QuantityOneWhenUnknown ? "включено" : "изключено")}",
            $"Invoice lines: {N(a.InvoiceLines.Count)}, without a quantity: {N(noQuantity)}; 'Quantity 1 when unknown': {(client.Options.QuantityOneWhenUnknown ? "on" : "off")}"));

        // ------------------------------------------------------------------ by kind and by code
        md.Heading(2, T("По вид", "By kind"));
        var kinds = issues.GroupBy(IssueGroups.Of)
            .Select(g => (Group: g.Key, E: g.Count(i => i.Severity == Severity.Error), W: g.Count(i => i.Severity == Severity.Warning), I: g.Count(i => i.Severity == Severity.Info)))
            .OrderBy(k => k.Group == IssueGroups.Other).ThenByDescending(k => k.E).ThenByDescending(k => k.W).ThenByDescending(k => k.I);
        md.Table(new[] { T("Вид", "Kind"), T("Грешки", "Errors"), T("Предупреждения", "Warnings"), T("Информация", "Info"), T("Къде се поправя", "Where it is fixed") },
            kinds.Select(k => new[] { Pick(IssueGroups.Title(k.Group)), N(k.E), N(k.W), N(k.I), Pick(IssueGroups.FixedIn(k.Group)) }));
        md.Line(T("REQ и XSD бележките спират на 100 от вид; последният ред, „… и още N“, казва колко са останалите. Всички контрагенти без адрес са в раздела за тях.",
            "REQ and XSD findings stop at 100 per kind; the last line, '… and N more', tells how many are left. All parties without an address are in their section."));

        md.Heading(2, T("По код", "By code"));
        var codes = issues.GroupBy(i => (i.Severity, Code: CodeOf(i)))
            .OrderBy(g => g.Key.Severity).ThenByDescending(g => g.Count()).ThenBy(g => g.Key.Code, StringComparer.Ordinal);
        md.Table(new[] { T("Код", "Code"), T("Ниво", "Level"), T("Брой", "Count"), T("Вид", "Kind"), T("Първата бележка", "The first finding") },
            codes.Select(g => new[] { g.Key.Code, Level(g.Key.Severity), N(g.Count()), Pick(IssueGroups.Title(IssueGroups.Of(g.First()))), Short(m.Mask(g.First().Message(bg)), 240) }));

        // ------------------------------------------------------------------ parties, products, decisions
        if (unresolved.Count > 0) Parties(md, a, unresolved, m, o, T, N);
        Products(md, build, m, T, N);
        if (data.Resolutions.Count > 0)
        {
            md.Heading(2, T($"Решения по бележки ({N(data.Resolutions.Count)})", $"Decisions on findings ({N(data.Resolutions.Count)})"));
            md.Table(new[] { T("Бележка (ключ)", "Finding (key)"), T("Решение", "Decision"), T("Стойност", "Value"), T("Бележка", "Note") },
                data.Resolutions.OrderBy(x => x.IssueKey, StringComparer.Ordinal).Select(x => new[]
                {
                    m.Mask(x.IssueKey), x.Action == Resolutions.Value ? T("стойност", "a value") : T("прието", "acknowledged"), m.Mask(x.Value), m.Mask(x.Note),
                }));
        }

        // ------------------------------------------------------------------ every finding
        md.Heading(2, T($"Всички бележки ({N(issues.Count)})", $"Every finding ({N(issues.Count)})"));
        md.Table(new[] { "#", T("Ниво", "Level"), T("Код", "Code"), T("Вид", "Kind"), T("Място", "Location"), T("Описание", "Description"), T("Стойност", "Value") },
            issues.Select((i, k) => new[]
            {
                N(k + 1), Level(i.Severity), CodeOf(i), Pick(IssueGroups.Title(IssueGroups.Of(i))), m.Mask(Location(i)), m.Mask(i.Message(bg)), m.Mask(i.Value),
            }));
        return md.ToString();

        string Pick((string Bg, string En) text) => bg ? text.Bg : text.En;
        string Level(Severity s) => s switch { Severity.Error => T("грешка", "error"), Severity.Warning => T("предупреждение", "warning"), _ => T("информация", "info") };
    }

    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture).Replace(",", " ");

    /// <summary>A required-field or schema finding is told apart by its field: "REQ City", "XSD Amount".</summary>
    private static string CodeOf(Issue i) => i.Code is "REQ" or "XSD" && !string.IsNullOrEmpty(i.Field) ? $"{i.Code} {i.Field}" : i.Code;

    private static string Location(Issue i) => i.Field is { Length: > 0 } f && i.Sheet is not null ? $"{i.Location} · {f}" : i.Location;

    private static string Short(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private static void Parties(Markdown md, AssembleResult a, IReadOnlyList<PartyRecord> parties, LogMasker m, IssueLogOptions o,
        Func<string, string, string> T, Func<int, string> N)
    {
        var bg = o.Bulgarian;
        var rows = parties.Select(p => new PartyFacts(p, m, o.Registry, bg)).ToList();
        var title = T($"Контрагенти без населено място или държава ({N(a.MissingAddress.Count)})", $"Parties without a city or country ({N(a.MissingAddress.Count)})");
        if (a.TestAddress.Count > 0) title += T($" и с тестови стойности ({N(a.TestAddress.Count)})", $" and with test values ({N(a.TestAddress.Count)})");
        md.Heading(2, title);
        md.Line(T("Какво казват собствените им данни — за да се види откъде може да дойде адресът.",
            "What their own data says — to see where the address could come from."));
        md.Line();
        int Count(Func<PartyFacts, bool> f) => rows.Count(f);
        md.Table(new[] { T("Признак", "Trait"), T("Брой", "Count") }, new[]
        {
            new[] { T("без държава", "no country"), N(Count(f => f.P.Country.Trim().Length == 0)) },
            new[] { T("без населено място", "no city"), N(Count(f => f.P.City.Trim().Length == 0)) },
            new[] { T("с тестови стойности", "with test values"), N(Count(f => f.Test)) },
            new[] { T("ДДС номер, който VIES проверява (BG и ЕС)", "a VAT number VIES checks (BG and the EU)"), N(Count(f => f.Vies)) },
            new[] { T("от тях DE или ES (VIES не дава адрес)", "of them DE or ES (VIES gives no address)"), N(Count(f => f.Vies && f.Prefix is "DE" or "ES")) },
            new[] { T("друг ДДС номер", "another VAT number"), N(Count(f => f.HasVat && !f.Vies)) },
            new[] { T("валиден ЕИК", "a valid EIK"), N(Count(f => f.Kind == RegKind.Eik)) },
            new[] { T("ЕГН или ЛНЧ (физическо лице)", "an EGN or LNC (a natural person)"), N(Count(f => f.Kind == RegKind.Person)) },
            new[] { T("друг регистрационен номер", "another registration number"), N(Count(f => f.Kind == RegKind.Other)) },
            new[] { T("заместител вместо номер", "a placeholder instead of a number"), N(Count(f => f.Kind == RegKind.Placeholder || f.VatPlaceholder)) },
            new[] { T("номер, общ с друг контрагент", "a number shared with another party"), N(Count(f => f.SharedReg || f.SharedVat)) },
            new[] { T("без никакъв номер", "no number at all"), N(Count(f => !f.HasVat && f.Kind is RegKind.None or RegKind.Placeholder)) },
            new[] { T("с подсказка за държавата", "with a country hint"), N(Count(f => f.Hint is not null)) },
            new[] { T("с предложение от регистъра (по име)", "with a suggestion from the register (by name)"), N(Count(f => f.Register == Reg.Suggestion)) },
            new[] { T("в регистъра, но и там без адрес", "in the register, but without an address there too"), N(Count(f => f.Register == Reg.NoAddress)) },
        });
        md.Item($"{T("Правни форми", "Legal forms")}: {Histogram(rows.Select(f => f.Form ?? T("(няма)", "(none)")))}");
        md.Item($"{T("Писменост на името", "Script of the name")}: {Histogram(rows.Select(f => f.Script))}");
        md.Item($"{T("Префикс на ДДС номера", "VAT number prefix")}: {Histogram(rows.Where(f => f.HasVat).Select(f => f.Prefix.Length > 0 ? f.Prefix : T("(без)", "(none)")))}");
        md.Item($"{T("Държава (когато има)", "Country (when given)")}: {Histogram(rows.Where(f => !TestValues.IsTestCountry(f.P)).Select(f => f.P.Country.Trim().ToUpperInvariant()).Where(c => c.Length > 0))}");
        md.Item($"{T("Подсказки за държава", "Country hints")}: {Histogram(rows.Where(f => f.Hint is not null).Select(f => f.Hint!.Country))}");
        md.Line();
        md.Table(new[]
            {
                T("Контрагент", "Party"), T("Държава", "Country"), T("Населено място", "City"), T("Рег. номер", "Reg. number"), T("ДДС номер", "VAT number"),
                T("Правна форма", "Legal form"), T("Писменост", "Script"), T("Подсказка за държава", "Country hint"), T("Регистър", "Register"),
            },
            rows.OrderBy(f => f.P.Id).Select(f => new[]
            {
                o.Mask ? m.Label(f.P) : $"{f.P.Name} ({m.Label(f.P)})",
                Dash(f.P.Country) + (TestValues.IsTestCountry(f.P) ? T(" (тест)", " (test)") : ""),
                Dash(f.P.City) + (TestValues.IsTestCity(f.P) ? T(" (тест)", " (test)") : ""),
                f.RegText, f.VatText, f.Form ?? "—", f.Script,
                f.Hint is { } h ? $"{h.Country} ({(bg ? h.ReasonBg : h.ReasonEn)})" : "—",
                f.Register switch
                {
                    Reg.Suggestion => T("предложение по име", "a suggestion by name"),
                    Reg.NameNoAddress => T("същото име, без адрес", "the same name, no address"),
                    Reg.WithAddress => T("в регистъра, с адрес", "in the register, with an address"),
                    Reg.NoAddress => T("в регистъра, без адрес", "in the register, no address"),
                    _ => "—",
                },
            }));
    }

    private static void Products(Markdown md, MonthBuildResult build, LogMasker m, Func<string, string, string> T, Func<int, string> N)
    {
        var a = build.Assembled;
        var data = build.Data;
        var maps = new ClientMaps(data);
        var accounts = data.Accounts.GroupBy(x => x.Account, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var products = data.Products;
        md.Heading(2, T("Редове на фактурите и продукти", "Invoice lines and products"));
        md.Item(T($"Продукти на клиента: {N(products.Count)} — стоки (01): {N(products.Count(p => p.GoodsServices == "01"))}, услуги (02): {N(products.Count(p => p.GoodsServices == "02"))}, без вид: {N(products.Count(p => p.GoodsServices.Trim().Length == 0))}; без код по КН: {N(products.Count(p => p.CnCode.Trim().Length == 0))}; без мярка: {N(products.Count(p => p.Uom.Trim().Length == 0))}",
            $"The client's products: {N(products.Count)} — goods (01): {N(products.Count(p => p.GoodsServices == "01"))}, services (02): {N(products.Count(p => p.GoodsServices == "02"))}, no type: {N(products.Count(p => p.GoodsServices.Trim().Length == 0))}; no CN code: {N(products.Count(p => p.CnCode.Trim().Length == 0))}; no unit: {N(products.Count(p => p.Uom.Trim().Length == 0))}"));
        if (a.MissingProducts.Count > 0)
            md.Item(T("Сметки с редове без продукт: ", "Accounts with lines without a product: ") +
                    string.Join(", ", a.MissingProducts.OrderBy(x => x.Key, AccountComparer.Instance).Select(x => $"{x.Key} ({N(x.Value)})")));
        if (a.InvoiceLines.Count == 0) return;
        md.Line();
        var groups = a.InvoiceLines.Select(x => x.Line).GroupBy(l => (l.Side, l.Account))
            .OrderBy(g => g.Key.Side, StringComparer.Ordinal).ThenBy(g => g.Key.Account, AccountComparer.Instance);
        md.Table(new[]
            {
                T("Страна", "Side"), T("Сметка", "Account"), T("По НАП", "NRA"), T("Име на сметката", "Account name"), T("Редове", "Lines"),
                T("Без количество", "No quantity"), T("Продукт", "Product"), T("Вид", "Type"), T("Код по КН", "CN code"), T("Мярка", "Unit"),
            },
            groups.Select(g =>
            {
                var (account, sub) = Split(g.Key.Account);
                var codes = g.Select(l => l.ProductCode.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var product = codes.Count == 1 ? maps.ProductByCode(codes[0]) : codes.Count == 0 ? maps.Product(account, sub) : null;
                var name = codes.Count > 1 ? T($"{codes.Count} различни кода", $"{codes.Count} different codes")
                    : codes.Count == 1 && codes[0] == "0" ? T("0 — без продукт (НАП го позволява за тези редове)", "0 — no product (the NRA allows it for these lines)")
                    : product is null ? (codes.Count == 1 ? T($"{codes[0]} (не е сред продуктите)", $"{codes[0]} (not among the products)") : "—")
                    : $"{product.ProductCode} — {m.Mask(product.Description)}";
                var map = accounts.GetValueOrDefault(g.Key.Account) ?? accounts.GetValueOrDefault(account);
                return new[]
                {
                    g.Key.Side == "P" ? T("покупки", "purchases") : T("продажби", "sales"), Dash(g.Key.Account), Dash(map?.NraAccount), m.Mask(map?.Name ?? ""),
                    N(g.Count()), N(g.Count(l => l.Quantity is null)), name, Dash(product?.GoodsServices), Dash(product?.CnCode), Dash(product?.Uom),
                };
            }));
    }

    private static (string Account, string? Sub) Split(string account)
    {
        var i = account.IndexOf('/');
        return i < 0 ? (account, null) : (account[..i], account[(i + 1)..]);
    }

    private static string Histogram(IEnumerable<string> values)
    {
        var groups = values.GroupBy(v => v, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        if (groups.Count == 0) return "—";
        return string.Join(", ", groups.Take(12).Select(g => $"{g.Key} {g.Count()}")) + (groups.Count > 12 ? $", … (+{groups.Count - 12})" : "");
    }

    private static string Dash(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s.Trim();

    /// <summary>A number with only its letters and digits, in upper case: "bg 123-456-789" → "BG123456789".</summary>
    internal static string Compact(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>"0", "1111111111", "BG000000000", "N/A" and the program's 999…9 + number identify nobody.</summary>
    internal static bool Placeholder(string compact)
    {
        if (PartyIdentity.IsPlaceholder(compact)) return true;
        var digits = new string(compact.Where(char.IsAsciiDigit).ToArray());
        return compact.Length - digits.Length <= 3 && PartyIdentity.IsPlaceholder(digits);
    }

    private enum RegKind { None, Eik, Person, Placeholder, Other }

    private enum Reg { None, Suggestion, NameNoAddress, WithAddress, NoAddress }

    /// <summary>What a party's own data says: the kind of its numbers, its legal form, the script of its name, hints.</summary>
    private sealed class PartyFacts
    {
        public PartyFacts(PartyRecord p, LogMasker m, IReadOnlyDictionary<long, RegistryMatch>? registry, bool bg)
        {
            string T(string b, string e) => bg ? b : e;
            P = p;
            Test = TestValues.Has(p);
            var reg = Compact(p.Registration);
            Kind = reg.Length == 0 ? RegKind.None
                : Placeholder(reg) ? RegKind.Placeholder
                : reg.Length == 10 && reg.All(char.IsAsciiDigit) && (Egn.IsValid(reg) || Egn.IsValidLnc(reg)) ? RegKind.Person
                : Eik.IsValid(reg) ? RegKind.Eik
                : RegKind.Other;
            SharedReg = Kind != RegKind.Placeholder && m.Owners(reg) > 1;
            RegText = Kind switch
            {
                RegKind.None => "—",
                RegKind.Placeholder => T("заместител", "placeholder"),
                RegKind.Person => Egn.IsValid(reg) ? T("ЕГН", "EGN") : T("ЛНЧ", "LNC"),
                RegKind.Eik => T($"ЕИК ({reg.Length} цифри)", $"EIK ({reg.Length} digits)"),
                _ => reg.All(char.IsAsciiDigit) ? T($"{reg.Length} цифри, не е ЕИК", $"{reg.Length} digits, not an EIK") : T($"{reg.Length} знака", $"{reg.Length} characters"),
            } + (SharedReg ? T(", общ с друг", ", shared") : "");

            var vat = Compact(p.Vat);
            VatPlaceholder = vat.Length > 0 && Placeholder(vat);
            HasVat = vat.Length > 0 && !VatPlaceholder;
            Prefix = HasVat && vat.Length > 2 && char.IsAsciiLetter(vat[0]) && char.IsAsciiLetter(vat[1]) ? vat[..2] : "";
            Vies = HasVat && ViesClient.Split(vat) is not null;
            SharedVat = HasVat && m.Owners(vat) > 1;
            VatText = vat.Length == 0 ? "—"
                : VatPlaceholder ? T("заместител", "placeholder")
                : (Prefix.Length == 0 ? T($"без префикс, {vat.Length} знака", $"no prefix, {vat.Length} characters") : $"{Prefix} + {vat.Length - 2}")
                  + (Vies ? " (VIES)" : "") + (SharedVat ? T(", общ с друг", ", shared") : "");

            Form = CountryHints.LegalForm(p.Name);
            Script = ScriptOf(p.Name, bg);
            Hint = p.Country.Trim().Length == 0 || TestValues.IsTestCountry(p) ? CountryHints.Suggest(p.Name, p.Registration, p.Vat) : null;
            if (registry is not null && p.Id > 0 && registry.TryGetValue(p.Id, out var match) && match.Strength != MatchStrength.None)
                Register = match.Strength == MatchStrength.Weak
                    ? match.Entry.HasAddress ? Reg.Suggestion : Reg.NameNoAddress
                    : match.Entry.HasAddress ? Reg.WithAddress : Reg.NoAddress;
        }

        public PartyRecord P { get; }
        public bool Test { get; }
        public RegKind Kind { get; }
        public bool SharedReg { get; }
        public string RegText { get; }
        public bool HasVat { get; }
        public bool VatPlaceholder { get; }
        public string Prefix { get; }
        public bool Vies { get; }
        public bool SharedVat { get; }
        public string VatText { get; }
        public string? Form { get; }
        public string Script { get; }
        public CountryHint? Hint { get; }
        public Reg Register { get; }
    }

    private static string ScriptOf(string name, bool bg)
    {
        int cyrillic = 0, latin = 0, other = 0;
        string? otherName = null;
        foreach (var ch in name)
        {
            if (!char.IsLetter(ch)) continue;
            if (ch is >= 'Ѐ' and <= 'ӿ') cyrillic++;
            else if (ch < 'ɐ') latin++;
            else
            {
                other++;
                otherName ??= ch switch
                {
                    >= 'Ⴀ' and <= 'ჿ' or >= 'Ა' and <= 'Ჿ' => bg ? "грузинска" : "Georgian",
                    >= 'Ͱ' and <= 'Ͽ' or >= 'ἀ' and <= '῿' => bg ? "гръцка" : "Greek",
                    >= '԰' and <= '֏' => bg ? "арменска" : "Armenian",
                    >= '֐' and <= '׿' => bg ? "иврит" : "Hebrew",
                    >= '؀' and <= 'ۿ' => bg ? "арабска" : "Arabic",
                    _ => bg ? "друга" : "other",
                };
            }
        }
        if (other > cyrillic && other > latin) return otherName!;
        if (cyrillic > 0 && latin > 0) return bg ? "смесена" : "mixed";
        if (cyrillic > 0) return bg ? "кирилица" : "Cyrillic";
        if (latin > 0) return bg ? "латиница" : "Latin";
        return "—";
    }

    /// <summary>A small Markdown writer: headings, list items and tables (each cell on one line, "|" escaped).</summary>
    private sealed class Markdown
    {
        private static readonly Regex Breaks = new(@"\s*\r?\n\s*", RegexOptions.CultureInvariant);
        private readonly StringBuilder _sb = new();
        private bool _blank = true;

        public void Heading(int level, string text)
        {
            if (!_blank) Line();
            _sb.Append('#', level).Append(' ').AppendLine(text);
            Line();
        }

        public void Item(string text)
        {
            _sb.Append("- ").AppendLine(Cell(text));
            _blank = false;
        }

        public void Line(string text = "")
        {
            _sb.AppendLine(text);
            _blank = text.Length == 0;
        }

        public void Table(IReadOnlyList<string> head, IEnumerable<IReadOnlyList<string>> rows)
        {
            if (!_blank) Line();
            _sb.Append("| ").Append(string.Join(" | ", head.Select(Cell))).AppendLine(" |");
            _sb.Append('|').Append(string.Concat(head.Select(_ => "---|"))).AppendLine();
            foreach (var row in rows) _sb.Append("| ").Append(string.Join(" | ", row.Select(Cell))).AppendLine(" |");
            Line();
        }

        private static string Cell(string? s) => string.IsNullOrEmpty(s) ? "" : Breaks.Replace(s, " ").Replace("|", "\\|").Trim();

        public override string ToString() => _sb.ToString();
    }
}

/// <summary>
/// Hides in a text what identifies the client and the firms and people it deals with, so that the text can be shared.
/// First what the program knows, matched word by word (case, spacing and punctuation between the words do not matter):
/// the company (name, EIK, VAT numbers, bank accounts, contacts, owners), every party (its name becomes P-&lt;record&gt;,
/// the same in every log; its numbers #P-… and BG#P-…; a number several parties share names them all), and the names
/// the reports give people and firms: the parties of the journal and the VAT ledgers, and the sub-accounts of the
/// accounts kept by person or firm, also those the chart lists without a movement in the month. Then by pattern: e-mail
/// addresses, IBANs, VAT numbers, and valid EGN, LNC and EIK numbers. Amounts, account numbers and names, dates,
/// document numbers and placeholders such as BG000000000 stay.
/// </summary>
public sealed class LogMasker
{
    private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly Regex EmailPattern = new(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+", RegexOptions.CultureInvariant);
    private static readonly Regex IbanPattern = new(@"(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?:[ ]?[A-Z0-9]{4}){2,7}(?:[ ]?[A-Z0-9]{1,3})?(?![A-Za-z0-9])", RegexOptions.CultureInvariant);
    private static readonly Regex VatPattern = new(
        @"(?<![\p{L}\p{N}])(?:(?<p>AT)U\d{8}|(?<p>ES)[A-Z]\d{7}[0-9A-Z]|(?<p>FR)[0-9A-Z]{2}\d{9}|(?<p>CHE|BG|AT|BE|CY|CZ|DE|DK|EE|EL|GR|ES|FI|FR|HR|HU|IE|IT|LT|LU|LV|MT|NL|PL|PT|RO|SE|SI|SK|XI|GB|NO)[ -]?\d[0-9A-Z]{7,11})(?![\p{L}\p{N}])",
        RegexOptions.CultureInvariant);
    private static readonly Regex DigitsPattern = new(@"(?<!\d)\d{9,13}(?!\d)", RegexOptions.CultureInvariant);
    private static readonly Regex PrefixThenDigits = new(@"^(?<p>[A-Z]{2,3})(?<n>\d{6,})$", RegexOptions.CultureInvariant);
    private static readonly Regex IbanStart = new(@"^[A-Z]{2}\d{2}[A-Z]{4}\d{4}", RegexOptions.CultureInvariant);

    private readonly bool _bg;
    /// <summary>The known names and numbers by their first word; the longest first.</summary>
    private readonly Dictionary<string, List<(string[] Words, string Label)>> _byFirst = new(StringComparer.Ordinal);
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _owners = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _byId = new();
    private readonly Dictionary<string, string> _byName = new(StringComparer.Ordinal);

    public LogMasker(ClientRecord client, IEnumerable<PartyRecord> parties, bool bulgarian, bool on = true, IEnumerable<AccountMap>? accounts = null,
        SourceSet? sources = null)
    {
        _bg = bulgarian;
        On = on;
        var list = parties.ToList();

        // Labels, and the parties behind each number (the log's tables use them also when nothing is hidden).
        foreach (var p in list)
        {
            var label = Label(p);
            foreach (var number in new[] { IssueLog.Compact(p.Registration), IssueLog.Compact(p.Vat) }.Distinct(StringComparer.Ordinal))
            {
                if (number.Length == 0 || IssueLog.Placeholder(number)) continue;
                if (!_owners.TryGetValue(number, out var labels)) _owners[number] = labels = new List<string>();
                if (!labels.Contains(label)) labels.Add(label);
            }
        }
        if (!on) return;

        // The company: what it is called, its numbers, the people of its header.
        var h = client.Header;
        Company = T("[фирмата]", "[the company]");
        AddName(client.Name, Company, 3);
        AddName(h.Company.Name, Company, 3);
        AddNumber(client.Eik, T("[ЕИК на фирмата]", "[company EIK]"));
        AddNumber(h.Company.RegistrationNumber, T("[ЕИК на фирмата]", "[company EIK]"));
        foreach (var t in h.Company.TaxRegistrations)
        {
            AddNumber(t.TaxRegistrationNumber, T("[ДДС номер на фирмата]", "[company VAT number]"));
            AddNumber(t.TaxNumber, T("[данъчен номер на фирмата]", "[company tax number]"));
        }
        foreach (var b in h.Company.BankAccounts)
        {
            AddNumber(b.IBANNumber, "[IBAN]");
            AddNumber(b.AccountNumber, T("[банкова сметка]", "[bank account]"));
        }
        foreach (var c in h.Company.Contacts)
        {
            if (c.ContactPerson is { } person)
                AddName(string.Join(" ", new[] { person.FirstName, person.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))), T("[лице за контакт]", "[contact person]"), 3);
            foreach (var phone in c.Telephone) AddNumber(phone, T("[телефон]", "[phone]"));
            AddNumber(c.Fax, T("[факс]", "[fax]"));
            foreach (var site in c.Website) AddName(site, T("[уебсайт]", "[website]"), 4);
        }
        foreach (var owner in h.Ownership.BeneficialOwners)
        {
            AddName(owner.NameCyrillicBG, T("[собственик]", "[owner]"), 3);
            AddName(owner.NameLatinForeign, T("[собственик]", "[owner]"), 3);
            AddNumber(owner.EGN, T("[ЕГН]", "[EGN]"));
        }
        foreach (var owner in h.Ownership.UltimateOwners)
        {
            AddName(owner.NameCyrillicBG, T("[собственик]", "[owner]"), 3);
            AddName(owner.NameCyrillicForeign, T("[собственик]", "[owner]"), 3);
            AddName(owner.NameLatinForeign, T("[собственик]", "[owner]"), 3);
            AddNumber(owner.UICBG, T("[ЕИК на собственик]", "[owner EIK]"));
        }

        // The parties: the name becomes the label; short names (НАП, ДДС …) would hide the program's own words.
        foreach (var p in list) AddName(p.Name, Label(p), 4);
        foreach (var (number, labels) in _owners)
        {
            var who = "#" + string.Join("/", labels.Take(3)) + (labels.Count > 3 ? "/…" : "");
            AddNumber(number, VatPrefix(number) + who);
            // The digits of a VAT number stand alone too (a foreign registration number, an EIK without "BG").
            var digits = PrefixThenDigits.Match(number);
            if (digits.Success) AddNumber(digits.Groups["n"].Value, who);
        }

        // The names the reports give people and firms: the parties of the journal and the VAT ledgers, and the
        // sub-accounts of the accounts kept by person or firm, which the chart lists also when they had no movement in
        // the month. A name the chart cut at 20 characters takes the label of the party whose name it starts.
        var maps = (accounts ?? Array.Empty<AccountMap>()).ToList();
        var nra = maps.GroupBy(a => a.Account, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().NraAccount, StringComparer.Ordinal);
        var stored = list.Select(p => (Compact: IssueLog.Compact(p.Name), Label: Label(p))).Where(x => x.Compact.Length >= 4).ToList();
        string NameLabel(string name)
        {
            var c = IssueLog.Compact(name);
            foreach (var (compact, label) in stored)
                if (compact == c || (c.Length >= 12 && compact.StartsWith(c, StringComparison.Ordinal))) return label;
            return T("[лице или фирма]", "[person or firm]");
        }
        void SubAccount(string account, string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || !ByPersonOrFirm(account, nra)) return;
            var words = Words(name);
            // "Доставчици в USD", "2024": the account's own words name nobody; one short word could be the program's.
            if (words.All(Generic) || (words.Length == 1 && words[0].Length < 5)) return;
            AddName(name, NameLabel(name), 5);
        }
        foreach (var map in maps.Where(a => a.Account.Contains('/'))) SubAccount(map.Account, map.Name);
        if (sources is not null)
        {
            var names = sources.JournalLines.Select(l => l.PartyName)
                .Concat(sources.SalesLedgers.Concat(sources.PurchaseLedgers).SelectMany(x => x.Rows).Select(r => r.PartyName));
            foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal))
                AddName(name, NameLabel(name!), 4);
            var subAccounts = sources.Charts.SelectMany(c => c.SubAccounts).Select(s => (s.Account, s.Name))
                .Concat(sources.TrialBalances.SelectMany(t => t.Rows).Where(r => r.SubCode is not null).Select(r => (r.Account, Name: r.SubName ?? "")))
                .Concat(sources.JournalLines.Where(l => l.SubCode is not null).Select(l => (l.Account, Name: l.SubName ?? "")));
            foreach (var (account, name) in subAccounts.Distinct()) SubAccount(account, name);
        }

        foreach (var candidates in _byFirst.Values) candidates.Sort((x, y) => y.Words.Length.CompareTo(x.Words.Length));
    }

    /// <summary>False: nothing is hidden (the labels still serve the tables).</summary>
    public bool On { get; }

    /// <summary>The company, as a masked log names it.</summary>
    public string Company { get; } = "";

    /// <summary>The party's label: P-&lt;record&gt;, or P-new&lt;n&gt; for a party that is not stored yet.</summary>
    public string Label(PartyRecord p)
    {
        if (p.Id > 0)
        {
            if (!_byId.TryGetValue(p.Id, out var label)) _byId[p.Id] = label = $"P-{p.Id}";
            return label;
        }
        var key = string.Join(" ", Words(p.Name));
        if (!_byName.TryGetValue(key, out var name)) _byName[key] = name = $"P-new{_byName.Count + 1}";
        return name;
    }

    /// <summary>How many of the parties have this registration or VAT number.</summary>
    public int Owners(string? number) => _owners.TryGetValue(IssueLog.Compact(number), out var labels) ? labels.Count : 0;

    public string Mask(string? text)
    {
        if (string.IsNullOrEmpty(text) || !On) return text ?? "";
        var s = MaskIbans(EmailPattern.Replace(text, "[e-mail]"));
        if (_byFirst.Count > 0) s = Known(s);
        s = VatPattern.Replace(s, x => IssueLog.Placeholder(IssueLog.Compact(x.Value)) ? x.Value : x.Groups["p"].Value + "•••");
        return DigitsPattern.Replace(s, x => IssueLog.Placeholder(x.Value) ? x.Value : Number(x.Value) ?? x.Value);
    }

    /// <summary>Replaces the known names and numbers, word by word.</summary>
    private string Known(string text)
    {
        var tokens = Word.Matches(text);
        if (tokens.Count == 0) return text;
        var words = tokens.Select(t => t.Value.ToUpperInvariant()).ToArray();
        var sb = new StringBuilder(text.Length);
        var last = 0;
        for (var i = 0; i < words.Length; i++)
        {
            var (label, end) = Find(words, tokens, i);
            if (label is null) continue;
            sb.Append(text, last, tokens[i].Index - last).Append(label);
            last = tokens[end].Index + tokens[end].Length;
            i = end;
        }
        return last == 0 ? text : sb.Append(text, last, text.Length - last).ToString();
    }

    private (string? Label, int End) Find(string[] words, MatchCollection tokens, int i)
    {
        if (_byFirst.TryGetValue(words[i], out var candidates))
        {
            foreach (var (seq, label) in candidates)
                if (Same(words, tokens, i, seq) == seq.Length) return (label, i + seq.Length - 1);

            // A name cut short (the program keeps the first 20 characters of a sub-account's name): two whole words or
            // more, or whole words and the start of the next one; at least 12 characters. The longest such match wins.
            (string? Label, int End) best = (null, i);
            foreach (var (seq, label) in candidates)
            {
                if (seq.Length < 2) continue;
                var k = Same(words, tokens, i, seq);
                int end;
                if (k < seq.Length && i + k < words.Length && Near(tokens, i + k) && words[i + k].Length < seq[k].Length && seq[k].StartsWith(words[i + k], StringComparison.Ordinal))
                    end = i + k;
                else if (k >= 2) end = i + k - 1;
                else continue;
                if (tokens[end].Index + tokens[end].Length - tokens[i].Index >= 12 && (best.Label is null || end > best.End)) best = (label, end);
            }
            if (best.Label is not null) return best;
        }

        // "BG123456789" where only "123456789" is known: the prefix stays.
        var m = PrefixThenDigits.Match(words[i]);
        if (m.Success && _byFirst.TryGetValue(m.Groups["n"].Value, out var numbers) && numbers.FirstOrDefault(x => x.Words.Length == 1) is { Label: { } known })
            return (known.StartsWith('#') ? m.Groups["p"].Value + known : known, i);
        return (null, i);
    }

    /// <summary>How many words of <paramref name="seq"/> follow one another in the text from word <paramref name="i"/>.</summary>
    private static int Same(string[] words, MatchCollection tokens, int i, string[] seq)
    {
        var k = 0;
        while (k < seq.Length && i + k < words.Length && words[i + k] == seq[k] && (k == 0 || Near(tokens, i + k))) k++;
        return k;
    }

    /// <summary>Word <paramref name="j"/> follows the one before it closely: a space, a dash, quotes.</summary>
    private static bool Near(MatchCollection tokens, int j) => tokens[j].Index - (tokens[j - 1].Index + tokens[j - 1].Length) <= 4;

    /// <summary>
    /// IBANs, also glued to other letters ("EURBG80…") or spaced irregularly (<see cref="Iban.Find"/>, at the country's
    /// length, valid or not), then what still looks like one standing alone (<see cref="LooksLikeIban"/>).
    /// </summary>
    private static string MaskIbans(string s)
    {
        var found = Iban.Find(s, c => ReferenceData.Current.Find(ListNames.IbanFormats, c)?.Number).ToList();
        if (found.Count > 0)
        {
            var b = new StringBuilder(s);
            foreach (var m in found.OrderByDescending(m => m.Index)) b.Remove(m.Index, m.Length).Insert(m.Index, "[IBAN]");
            s = b.ToString();
        }
        return IbanPattern.Replace(s, x => LooksLikeIban(x.Value) ? "[IBAN]" : x.Value);
    }

    /// <summary>A valid IBAN, or the start of one cut short: two letters, two digits, a bank code of four letters, digits.</summary>
    private static bool LooksLikeIban(string value)
    {
        var c = Iban.Normalize(value);
        return c.Length is >= 15 and <= 34 && (Iban.IsValid(c) || IbanStart.IsMatch(c));
    }

    /// <summary>
    /// The NRA account groups kept by person or firm: capital (10), loans (15), deposits (16), impairments and
    /// provisions (25, 26), suppliers (40), customers (41), personnel and partners (42), correspondents (48), other
    /// debtors and creditors (49).
    /// </summary>
    private static readonly HashSet<string> PersonGroups = new(StringComparer.Ordinal) { "10", "15", "16", "25", "26", "40", "41", "42", "48", "49" };

    /// <summary>The account (or the one a sub-account belongs to) is in a group kept by person or firm; by its NRA account when mapped.</summary>
    private static bool ByPersonOrFirm(string account, IReadOnlyDictionary<string, string> nra)
    {
        var slash = account.IndexOf('/');
        var code = nra.TryGetValue(account, out var own) && own.Length >= 2 ? own
            : slash > 0 && nra.TryGetValue(account[..slash], out var parent) && parent.Length >= 2 ? parent
            : account;
        return code.Length >= 2 && PersonGroups.Contains(code[..2]);
    }

    /// <summary>The words of the NRA's account names, and a few more: a sub-account named only with them names nobody.</summary>
    private static readonly Lazy<HashSet<string>> GenericWords = new(() =>
    {
        var words = ReferenceData.Current.Accounts.SelectMany(a => Words(a.Name)).ToHashSet(StringComparer.Ordinal);
        words.UnionWith(new[] { "РАЗНИ", "ОБЩО", "КЛИЕНТ", "ДОСТАВЧИК", "АВАНС", "АВАНСИ", "ЛВ", "ЛЕВА", "ЕВРО", "EUR", "USD", "BGN" });
        return words;
    });

    private static bool Generic(string word) => word.All(char.IsDigit) || GenericWords.Value.Contains(word);

    private static string VatPrefix(string number)
    {
        if (number.StartsWith("CHE", StringComparison.Ordinal) && number.Length > 3 && char.IsAsciiDigit(number[3])) return "CHE";
        if (number.Length < 4 || !char.IsAsciiLetter(number[0]) || !char.IsAsciiLetter(number[1])) return "";
        var p = number[..2];
        return p is "BG" or "GB" or "NO" or "GR" || PartyId.EuVatPrefixes.Contains(p) ? p : "";
    }

    private string? Number(string digits) => digits.Length switch
    {
        10 when Egn.IsValid(digits) => T("[ЕГН]", "[EGN]"),
        10 when Egn.IsValidLnc(digits) => T("[ЛНЧ]", "[LNC]"),
        9 or 13 when Eik.IsValid(digits) => T("[ЕИК]", "[EIK]"),
        _ => null,
    };

    private string T(string bg, string en) => _bg ? bg : en;

    private static string[] Words(string? text) => Word.Matches((text ?? "").ToUpperInvariant()).Select(x => x.Value).ToArray();

    private void AddName(string? text, string label, int min)
    {
        var words = Words(text);
        var key = string.Join(" ", words);
        if (key.Length < min || !key.Any(char.IsLetter) || !_keys.Add(key)) return;
        Add(words, label);
    }

    private void AddNumber(string? text, string label)
    {
        var key = IssueLog.Compact(text);
        if (key.Length < 5 || !key.Any(char.IsDigit) || IssueLog.Placeholder(key) || !_keys.Add(key)) return;
        Add(new[] { key }, label);
    }

    private void Add(string[] words, string label)
    {
        if (!_byFirst.TryGetValue(words[0], out var list)) _byFirst[words[0]] = list = new List<(string[], string)>();
        list.Add((words, label));
    }
}
