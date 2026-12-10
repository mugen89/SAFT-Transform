using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClosedXML.Excel;
using SaftTransform.Core.Sources;

namespace SaftTransform.Core.Storage;

/// <summary>
/// Whose a workbook written by the program is: the kind, the client's EIK and the month for the workbooks to fill in; for
/// the workbooks given to an AI assistant only a code that means nothing outside the program (<see cref="ClientOptions.FileKey"/>),
/// so they still do not tell an outside service who the client is.
/// </summary>
public sealed record FileStamp
{
    /// <summary>accounts, parties, products, invoice-lines, products-ai, parties-ai, accounts-ai.</summary>
    public string Kind { get; init; } = "";
    public string? Eik { get; init; }
    public string? ClientKey { get; init; }
    /// <summary>The month, "2026-01" (the invoice lines).</summary>
    public string? Period { get; init; }
    public DateTime? Created { get; init; }
}

/// <summary>
/// Reads and writes <see cref="FileStamp"/> as a custom document property: Excel keeps it when the file is edited and
/// saved, and it is not in any sheet the user or an assistant fills in.
/// </summary>
public static class FileStamps
{
    /// <summary>The name of the custom property.</summary>
    public const string Property = "SAF-T Transform";

    public static void Write(XLWorkbook wb, FileStamp stamp)
    {
        var parts = new List<string> { "kind=" + stamp.Kind };
        if (!string.IsNullOrWhiteSpace(stamp.Eik)) parts.Add("eik=" + stamp.Eik.Trim());
        if (!string.IsNullOrWhiteSpace(stamp.ClientKey)) parts.Add("client=" + stamp.ClientKey.Trim());
        if (!string.IsNullOrWhiteSpace(stamp.Period)) parts.Add("period=" + stamp.Period.Trim());
        parts.Add("created=" + (stamp.Created ?? DateTime.Now).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
        if (wb.CustomProperties.Any(p => p.Name == Property)) wb.CustomProperties.Delete(Property);
        wb.CustomProperties.Add(Property, string.Join("; ", parts));
    }

    /// <summary>The stamp of an open workbook; null when it has none.</summary>
    public static FileStamp? Read(XLWorkbook wb) =>
        wb.CustomProperties.FirstOrDefault(p => p.Name == Property)?.GetValue<string>() is { } text ? Parse(text) : null;

    /// <summary>
    /// The stamp of a workbook file, read from its document properties without loading the sheets (fast also for the
    /// large workbooks); null when it has none or the file is not an .xlsx.
    /// </summary>
    public static FileStamp? Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("docProps/custom.xml");
            if (entry is null) return null;
            using var stream = entry.Open();
            var doc = XDocument.Load(stream);
            var property = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "property" && (string?)e.Attribute("name") == Property);
            return property?.Elements().FirstOrDefault()?.Value is { } text ? Parse(text) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static FileStamp? Parse(string text)
    {
        var values = text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First()[1].Trim());
        if (!values.TryGetValue("kind", out var kind) || kind.Length == 0) return null;
        return new FileStamp
        {
            Kind = kind,
            Eik = Value(values, "eik"),
            ClientKey = Value(values, "client"),
            Period = Value(values, "period"),
            Created = Value(values, "created") is { } c && DateTime.TryParseExact(c, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
        };
    }

    private static string? Value(Dictionary<string, string> values, string key) => values.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

    /// <summary>
    /// The client's code for the AI workbooks (<see cref="ClientOptions.FileKey"/>), made and saved the first time: 12
    /// random letters and digits that mean nothing outside the program.
    /// </summary>
    public static string EnsureFileKey(ClientDb db, ClientRecord client)
    {
        if (client.Options.FileKey is { Length: > 0 } key) return key;
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        client.Options.FileKey = new string(Enumerable.Range(0, 12).Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
        db.SaveClient(client);
        return client.Options.FileKey;
    }
}

/// <summary>Values of <see cref="FileStamp.Kind"/>.</summary>
public static class FileKinds
{
    public const string Accounts = "accounts";
    public const string Parties = "parties";
    public const string Products = "products";
    public const string InvoiceLines = "invoice-lines";
    public const string ProductsAi = "products-ai";
    public const string PartiesAi = "parties-ai";
    public const string AccountsAi = "accounts-ai";
}

public enum FileOwnership
{
    /// <summary>The client's own file.</summary>
    Same,
    /// <summary>Another client's file.</summary>
    Other,
    /// <summary>Nothing tells whose the file is.</summary>
    Unknown,
}

/// <summary>Whose a workbook is. <see cref="Stamped"/>: told by the program's stamp (else by the file name or title of an older workbook).</summary>
public sealed record FileOwnerCheck(FileOwnership Ownership, bool Stamped, string? Eik, string? ClientKey, string? Name, string? Period)
{
    /// <summary>The client the file belongs to, among <paramref name="clients"/> (by EIK, code or name); null when not one of them.</summary>
    public ClientRecord? Find(IEnumerable<ClientRecord> clients) => clients.FirstOrDefault(c =>
        (Eik is not null && c.Eik.Trim() == Eik) ||
        (ClientKey is not null && c.Options.FileKey == ClientKey) ||
        (Eik is null && ClientKey is null && Name is not null && FileOwner.SameName(c.Name, Name)));
}

public static class FileOwner
{
    private static readonly Regex EikPrefix = new(@"^(?<eik>\d{9}|\d{13})_", RegexOptions.CultureInvariant);

    /// <summary>
    /// Whose a workbook written by the program is, compared with <paramref name="client"/>: by its stamp (the EIK, or for
    /// an AI workbook the client's code); for a workbook from an older version, by the EIK its file name starts with,
    /// else by the client name in its title. Unknown when nothing tells.
    /// </summary>
    public static FileOwnerCheck Check(string path, ClientRecord client)
    {
        var eik = client.Eik.Trim();
        if (FileStamps.Read(path) is { } stamp)
        {
            if (stamp.ClientKey is { } key)
                // The code is made at the client's first AI export: a client without one did not make this file.
                return new(client.Options.FileKey == key ? FileOwnership.Same : FileOwnership.Other, true, null, key, null, stamp.Period);
            if (stamp.Eik is { } stamped && eik.Length > 0)
                return new(stamped == eik ? FileOwnership.Same : FileOwnership.Other, true, stamped, null, null, stamp.Period);
            return new(FileOwnership.Unknown, true, stamp.Eik, null, null, stamp.Period);
        }
        var (name, period) = ClientWorkbooks.TitleOf(path);
        var m = EikPrefix.Match(Path.GetFileName(path));
        if (m.Success && eik.Length > 0)
            return new(m.Groups["eik"].Value == eik ? FileOwnership.Same : FileOwnership.Other, false, m.Groups["eik"].Value, null, name, period);
        if (name is not null)
            return new(SameName(name, client.Name) ? FileOwnership.Same : FileOwnership.Other, false, null, null, name, period);
        return new(FileOwnership.Unknown, false, null, null, null, period);
    }

    /// <summary>The same company name, the legal form, case, quotes and spaces aside.</summary>
    public static bool SameName(string a, string b) => NameCore(a) == NameCore(b);

    private static readonly Regex LegalForm = new(@"\b(ЕООД|ООД|ЕАД|АД|ЕТ|АДСИЦ|КД|КДА|СД|ДЗЗД|LTD|LIMITED|GMBH|SRL|SARL|SPA|INC|LLC)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string NameCore(string name) => SourceText.NameKey(LegalForm.Replace(name.Replace("\"", " ").Replace("„", " ").Replace("“", " "), " "));
}

/// <summary>A workbook of another client than the one it is imported into.</summary>
public sealed class FileOwnerException : Exception
{
    public FileOwnerException(string path, FileOwnerCheck owner, ClientRecord client)
        : base(MessageFor(path, owner, client))
    {
        Path = path;
        Owner = owner;
    }

    public string Path { get; }

    public FileOwnerCheck Owner { get; }

    private static string MessageFor(string path, FileOwnerCheck owner, ClientRecord client)
    {
        var file = System.IO.Path.GetFileName(path);
        var whose = owner.Eik is not null ? $"ЕИК {owner.Eik}" : owner.Name ?? "?";
        var whoseEn = owner.Eik is not null ? $"EIK {owner.Eik}" : owner.Name ?? "?";
        return $"„{file}“ е на друг клиент ({whose}), а не на „{client.Name}“ — не е внесен. / '{file}' belongs to another client ({whoseEn}), not to '{client.Name}' — it was not imported.";
    }
}
