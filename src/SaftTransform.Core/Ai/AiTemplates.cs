using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace SaftTransform.Core.Ai;

/// <summary>
/// A prompt for an AI assistant (Claude, ChatGPT …): the text to paste with a file the program exports, or to upload to
/// Claude as a skill. The built-in ones come with the program; the user's own are files in the data folder.
/// </summary>
public sealed class AiTemplate
{
    public string Id { get; set; } = "";
    public int Order { get; set; }

    /// <summary>
    /// What the template is for: <see cref="AiTemplates.Products"/> (CN codes and units) or <see cref="AiTemplates.Parties"/>
    /// (the parties' numbers and addresses). It decides the common rules put in and the gallery it is shown in.
    /// </summary>
    public string Category { get; set; } = AiTemplates.Products;

    public string Title { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string Description { get; set; } = "";
    public string DescriptionEn { get; set; } = "";

    /// <summary>The name of the Claude skill: lowercase letters, digits and hyphens (<see cref="AiTemplates.IsSkillName"/>).</summary>
    public string Skill { get; set; } = "";

    /// <summary>When Claude should use the skill (at most <see cref="AiTemplates.SkillDescriptionMax"/> characters).</summary>
    public string SkillDescription { get; set; } = "";

    /// <summary>The text as written: it may hold <see cref="AiTemplates.CommonRulesTag"/>.</summary>
    public string Body { get; set; } = "";

    public bool BuiltIn { get; init; }

    /// <summary>The file of a user's template.</summary>
    public string? FilePath { get; set; }

    /// <summary>The text to give the assistant: the body with the common rules of its category put in.</summary>
    public string Text => AiTemplates.Expand(Body, Category);

    public string TitleIn(bool bulgarian) => bulgarian || TitleEn.Length == 0 ? Title : TitleEn;

    public string DescriptionIn(bool bulgarian) => bulgarian || DescriptionEn.Length == 0 ? Description : DescriptionEn;
}

/// <summary>The prompt templates: the built-in ones, the user's own (one file each), and the Claude skill made of one.</summary>
public static class AiTemplates
{
    /// <summary>The category of the templates for the products' CN codes and units.</summary>
    public const string Products = "products";

    /// <summary>The category of the templates for the parties' numbers, countries and addresses.</summary>
    public const string Parties = "parties";

    /// <summary>The category of the templates for the accounts' NRA accounts and types.</summary>
    public const string Accounts = "accounts";

    /// <summary>Put into a template's text, it stands for the common rules of its category (the workbook, certainty, saving).</summary>
    public const string CommonRulesTag = "{{ОБЩИ ПРАВИЛА}}";

    /// <summary>The folder of the user's templates, in the data folder (next to the database).</summary>
    public const string FolderName = "AiTemplates";

    /// <summary>The longest skill description claude.ai takes.</summary>
    public const int SkillDescriptionMax = 200;

    private const string ResourcePrefix = "SaftTransform.Core.Resources.";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly Lazy<string> Common = new(() => Resource("ai-common-rules.md").Trim());
    private static readonly Lazy<string> CommonParties = new(() => Resource("ai-common-rules-parties.md").Trim());
    private static readonly Lazy<string> CommonAccounts = new(() => Resource("ai-common-rules-accounts.md").Trim());

    private static readonly Lazy<IReadOnlyList<AiTemplate>> BuiltInList = new(() =>
        typeof(AiTemplates).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix + "ai-template-", StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.Ordinal))
            .Select(n => Parse(Resource(n[ResourcePrefix.Length..]), builtIn: true))
            .OrderBy(t => t.Order).ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToList());

    /// <summary>The common rules of the products' templates (<see cref="CommonRulesTag"/>).</summary>
    public static string CommonRules => Common.Value;

    /// <summary>The common rules of a category's templates.</summary>
    public static string CommonRulesFor(string? category) => CategoryOf(category) switch
    {
        Parties => CommonParties.Value,
        Accounts => CommonAccounts.Value,
        _ => Common.Value,
    };

    /// <summary>The category a template is shown in: <see cref="Parties"/> or <see cref="Accounts"/>, else <see cref="Products"/>.</summary>
    public static string CategoryOf(string? category) => category?.Trim().ToLowerInvariant() switch
    {
        Parties => Parties,
        Accounts => Accounts,
        _ => Products,
    };

    /// <summary>The templates that come with the program.</summary>
    public static IReadOnlyList<AiTemplate> BuiltIn => BuiltInList.Value;

    /// <summary>The folder of the user's templates for the data folder <paramref name="dataFolder"/>.</summary>
    public static string UserFolder(string dataFolder) => Path.Combine(dataFolder, FolderName);

    /// <summary>The built-in templates, then the user's own from <paramref name="userFolder"/> (by title); a file that cannot be read is left out.</summary>
    public static List<AiTemplate> Load(string? userFolder)
    {
        var list = BuiltIn.ToList();
        if (userFolder is null || !Directory.Exists(userFolder)) return list;
        var own = new List<AiTemplate>();
        foreach (var file in Directory.EnumerateFiles(userFolder, "*.md"))
        {
            try
            {
                var t = Parse(File.ReadAllText(file, Encoding.UTF8), builtIn: false);
                t.FilePath = file;
                if (t.Id.Length == 0) t.Id = Path.GetFileNameWithoutExtension(file);
                own.Add(t);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left out: the others still load.
            }
        }
        list.AddRange(own.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase));
        return list;
    }

    /// <summary>The text with the products' common rules put in for <see cref="CommonRulesTag"/>.</summary>
    public static string Expand(string body) => Expand(body, Products);

    /// <summary>The text with the common rules of <paramref name="category"/> put in for <see cref="CommonRulesTag"/>.</summary>
    public static string Expand(string body, string? category) =>
        body.Replace(CommonRulesTag, CommonRulesFor(category), StringComparison.Ordinal).Trim() + "\n";

    // ------------------------------------------------------------------ the file of a template

    /// <summary>Reads a template: front matter (<c>key: value</c> lines between <c>---</c>), then the text.</summary>
    public static AiTemplate Parse(string text, bool builtIn)
    {
        var t = new AiTemplate { BuiltIn = builtIn };
        var s = text.TrimStart('﻿').Replace("\r\n", "\n");
        if (s.StartsWith("---\n", StringComparison.Ordinal))
        {
            var end = s.IndexOf("\n---", 3, StringComparison.Ordinal);
            if (end > 0)
            {
                foreach (var line in s[4..end].Split('\n'))
                {
                    var colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    var key = line[..colon].Trim().ToLowerInvariant();
                    var value = Unquote(line[(colon + 1)..].Trim());
                    switch (key)
                    {
                        case "id": t.Id = value; break;
                        case "order": t.Order = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var o) ? o : 0; break;
                        case "category": t.Category = value; break;
                        case "title": t.Title = value; break;
                        case "title_en": t.TitleEn = value; break;
                        case "description": t.Description = value; break;
                        case "description_en": t.DescriptionEn = value; break;
                        case "skill": t.Skill = value; break;
                        case "skill_description": t.SkillDescription = value; break;
                    }
                }
                var after = s.IndexOf('\n', end + 1);
                s = after < 0 ? "" : s[(after + 1)..];
            }
        }
        t.Body = s.Trim('\n') + "\n";
        if (t.Title.Length == 0) t.Title = FirstHeading(t.Body) ?? t.Id;
        if (t.Skill.Length == 0 || !IsSkillName(t.Skill)) t.Skill = SkillNameOf(t.Title);
        if (t.SkillDescription.Length == 0) t.SkillDescription = t.Description;
        return t;
    }

    /// <summary>The file of a template: front matter, then the text as written.</summary>
    public static string Format(AiTemplate t)
    {
        var sb = new StringBuilder("---\n");
        void Line(string key, string value) => sb.Append(key).Append(": ").Append(Quote(value)).Append('\n');
        Line("id", t.Id);
        if (t.Order != 0) sb.Append("order: ").Append(t.Order.ToString(CultureInfo.InvariantCulture)).Append('\n');
        Line("category", t.Category);
        Line("title", t.Title);
        if (t.TitleEn.Length > 0) Line("title_en", t.TitleEn);
        Line("description", t.Description);
        if (t.DescriptionEn.Length > 0) Line("description_en", t.DescriptionEn);
        Line("skill", t.Skill);
        Line("skill_description", t.SkillDescription);
        sb.Append("---\n").Append(t.Body.Replace("\r\n", "\n").Trim('\n')).Append('\n');
        return sb.ToString();
    }

    /// <summary>Saves a user's template in <paramref name="folder"/> (as "&lt;id&gt;.md"); the skill name follows the title.</summary>
    public static void Save(AiTemplate t, string folder)
    {
        if (t.BuiltIn) throw new InvalidOperationException("A built-in template is not saved: duplicate it first.");
        Directory.CreateDirectory(folder);
        if (t.Id.Length == 0) t.Id = NewId(folder);
        t.Skill = SkillNameOf(t.Title);
        t.FilePath ??= Path.Combine(folder, t.Id + ".md");
        File.WriteAllText(t.FilePath, Format(t).Replace("\n", Environment.NewLine), Utf8);
    }

    /// <summary>Deletes a user's template.</summary>
    public static void Delete(AiTemplate t)
    {
        if (t.BuiltIn || t.FilePath is null) return;
        if (File.Exists(t.FilePath)) File.Delete(t.FilePath);
    }

    /// <summary>A user's copy of a template ("Копие на …"), with the whole text (the common rules put in), saved in <paramref name="folder"/>.</summary>
    public static AiTemplate Duplicate(AiTemplate source, string folder)
    {
        var copy = new AiTemplate
        {
            Id = NewId(folder),
            Category = source.Category,
            // One's own template has one title and description, as written (in Bulgarian, like its text).
            Title = "Копие на " + source.Title,
            Description = source.Description,
            SkillDescription = source.SkillDescription,
            Body = source.Text,
        };
        Save(copy, folder);
        return copy;
    }

    /// <summary>A new template of the user's: a short task to describe, then the common rules; saved in <paramref name="folder"/>.</summary>
    public static AiTemplate New(string folder, string category = Products)
    {
        var kind = CategoryOf(category);
        var t = new AiTemplate
        {
            Id = NewId(folder),
            Category = kind,
            Title = "Мой шаблон",
            Description = "Опишете за какво е шаблонът.",
            Body = kind switch
            {
                Parties => "# Мой шаблон\n\nТи си помощник на счетоводител, който подготвя месечния SAF-T файл за НАП. Прикаченият Excel файл „Контрагенти за AI“ е от програмата за SAF-T: в него са клиенти и доставчици на фирмата, на които липсват номер, държава или адрес.\n\n" +
                           "Опишете тук задачата и особеностите на клиента: с какви фирми работи, от кои държави са, как счетоводителите записват имената им, какво да се пита.\n\n" + CommonRulesTag + "\n",
                Accounts => "# Мой шаблон\n\nТи си помощник на счетоводител, който подготвя месечния SAF-T файл за НАП. Прикаченият Excel файл „Сметки за AI“ е от програмата за SAF-T: в него са сметките на фирмата, за които се избира сметка по сметкоплана на НАП.\n\n" +
                            "Опишете тук задачата и особеностите на сметкоплана на клиента: как са номерирани сметките, кои раздели не следват Националния сметкоплан, какво да се пита.\n\n" + CommonRulesTag + "\n",
                _ => "# Мой шаблон\n\nТи си помощник на счетоводител, който подготвя месечния SAF-T файл за НАП. Прикаченият Excel файл „Продукти за AI“ е от програмата за SAF-T.\n\n" +
                     "Опишете тук задачата и особеностите на клиента: с какво се занимава фирмата, какви са продуктите, какво да се пита.\n\n" + CommonRulesTag + "\n",
            },
        };
        t.SkillDescription = kind switch
        {
            Parties => "Търси официалните данни на контрагентите във файла „Контрагенти за AI“ (SAF-T) и ги попълва по указанията на потребителя.",
            Accounts => "Избира сметки по сметкоплана на НАП във файла „Сметки за AI“ (SAF-T) по указанията на потребителя.",
            _ => "Попълва кодове по КН и мерки във файла „Продукти за AI“ (SAF-T) по указанията на потребителя.",
        };
        Save(t, folder);
        return t;
    }

    private static string NewId(string folder)
    {
        var id = "moy-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var n = 2;
        var candidate = id;
        while (File.Exists(Path.Combine(folder, candidate + ".md"))) candidate = $"{id}-{n++}";
        return candidate;
    }

    // ------------------------------------------------------------------ Claude skill

    /// <summary>
    /// A skill name as claude.ai takes it: at most 64 lowercase letters, digits and hyphens, without the reserved words
    /// "claude" and "anthropic".
    /// </summary>
    public static bool IsSkillName(string? name) =>
        name is { Length: > 0 and <= 64 } && Regex.IsMatch(name, "^[a-z0-9]+(-[a-z0-9]+)*$") &&
        !name.Contains("claude", StringComparison.Ordinal) && !name.Contains("anthropic", StringComparison.Ordinal);

    /// <summary>"Моят шаблон за бира" → "saft-moyat-shablon-za-bira": Bulgarian letters spelled in Latin, at most 64 characters.</summary>
    public static string SkillNameOf(string title)
    {
        var sb = new StringBuilder();
        foreach (var ch in title.ToLowerInvariant())
            sb.Append(Latin.TryGetValue(ch, out var l) ? l : ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch.ToString() : "-");
        var slug = Regex.Replace(sb.ToString(), "(claude|anthropic)", "-");
        slug = Regex.Replace(slug, "-+", "-").Trim('-');
        var name = slug.Length == 0 ? "saft-template" : slug.StartsWith("saft-", StringComparison.Ordinal) ? slug : "saft-" + slug;
        if (name.Length > 64) name = name[..64].TrimEnd('-');
        return name;
    }

    /// <summary>The Bulgarian letters in Latin (the official transliteration).</summary>
    private static readonly Dictionary<char, string> Latin = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y",
        ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
        ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sht", ['ъ'] = "a", ['ь'] = "y", ['ю'] = "yu", ['я'] = "ya",
    };

    /// <summary>The skill's description as claude.ai takes it: one line, no angle brackets, at most <see cref="SkillDescriptionMax"/> characters.</summary>
    public static string SkillDescriptionOf(AiTemplate t)
    {
        var d = Regex.Replace((t.SkillDescription.Length > 0 ? t.SkillDescription : t.Description).Replace('<', '„').Replace('>', '“'), @"\s+", " ").Trim();
        if (d.Length == 0) d = t.Title;
        return d.Length <= SkillDescriptionMax ? d : d[..(SkillDescriptionMax - 1)].TrimEnd() + "…";
    }

    /// <summary>The SKILL.md of a template: its name and description in front matter, then the text.</summary>
    public static string SkillMarkdown(AiTemplate t)
    {
        var name = IsSkillName(t.Skill) ? t.Skill : SkillNameOf(t.Title);
        return $"---\nname: {name}\ndescription: {Quote(SkillDescriptionOf(t), always: true)}\n---\n\n{t.Text}";
    }

    /// <summary>
    /// Writes the template as a Claude skill: a zip with the folder "&lt;name&gt;" holding SKILL.md (UTF-8, no BOM), as
    /// claude.ai's Customize › Skills takes it.
    /// </summary>
    public static void WriteSkillZip(AiTemplate t, string zipPath)
    {
        var name = IsSkillName(t.Skill) ? t.Skill : SkillNameOf(t.Title);
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var entry = zip.CreateEntry($"{name}/SKILL.md", CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), Utf8);
        w.Write(SkillMarkdown(t));
    }

    // ------------------------------------------------------------------ helpers

    private static string Resource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourcePrefix + name)
                      ?? throw new InvalidOperationException($"Resource {name} is missing.");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd().Replace("\r\n", "\n");
    }

    private static string? FirstHeading(string body) =>
        body.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim();

    /// <summary>A front-matter value: quoted (YAML double quotes) when it could be misread, or always.</summary>
    private static string Quote(string value, bool always = false)
    {
        var v = value.Replace("\r", " ").Replace("\n", " ");
        var plain = !always && v.Length > 0 && !v.Contains(": ", StringComparison.Ordinal) && !v.Contains(" #", StringComparison.Ordinal) &&
                    !"\"'[]{}&*!|>%@`#,?-".Contains(v[0]) && !v.EndsWith(':') && v.Trim() == v;
        return plain ? v : "\"" + v.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'");
        return value;
    }
}
