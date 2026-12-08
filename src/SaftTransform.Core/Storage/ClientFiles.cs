using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using SaftTransform.Core.Sources.SoftwareA;

namespace SaftTransform.Core.Storage;

/// <summary>A file kept in a client's folder (see <see cref="ClientFiles"/>).</summary>
public sealed class ArchivedFile
{
    /// <summary>Its sub-folder: "Отчети", "XML" or "Файлове"; for a replaced file "Заменени\yyyyMMdd-HHmmss\Отчети" and so on.</summary>
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The report kind (ChartList, TrialBalance …), the workbook kind (accounts, invoice-lines …) or "xml".</summary>
    public string Kind { get; set; } = "";
    /// <summary>The period as the report or workbook gives it ("01.01.2026 – 31.01.2026", "2026-01"); empty when none.</summary>
    public string Period { get; set; } = "";
    /// <summary>What a newer version replaces: the same kind (for the trial balances, also the same period).</summary>
    public string Slot { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
    public DateTime AddedUtc { get; set; }
    /// <summary>Where the file was copied from.</summary>
    public string From { get; set; } = "";
    /// <summary>When a newer version replaced it (replaced files only).</summary>
    public DateTime? ReplacedUtc { get; set; }

    public bool Replaced => ReplacedUtc is not null;
}

/// <summary>What keeping a month's reports did: the files copied in, those moved to "Заменени", those left for the next build.</summary>
public sealed class KeptReports
{
    public List<ArchivedFile> Added { get; } = new();
    public List<ArchivedFile> Replaced { get; } = new();
    /// <summary>Files changed on disk since they were read: the month was built from what was read, so they are kept after a new reading.</summary>
    public List<string> Skipped { get; } = new();
}

/// <summary>A month's folder ("2026-01"), or the client's own files (Key = "").</summary>
public sealed class ArchivedGroup
{
    public required string Key { get; init; }
    public required string Path { get; init; }
    public List<ArchivedFile> Files { get; init; } = new();

    public bool IsMonth => Key.Length > 0;

    public string FullPath(ArchivedFile f) => System.IO.Path.Combine(Path, f.Folder, f.Name);
}

/// <summary>
/// The program's own copy of each client's files, one folder per client and month, so that a client's months are kept
/// apart and a corrected export can be swapped in and compared:
/// <c>&lt;root&gt;\Демо Търговия ЕООД (999000009)\2026-01\Отчети</c> (the reports the month was built from), <c>XML</c> (the files
/// saved), <c>Файлове</c> (the month's workbooks) and <c>Заменени\&lt;time&gt;\…</c> (what newer versions replaced); the
/// client's own workbooks (accounts, parties, products, the AI workbooks) in <c>&lt;client&gt;\Файлове</c>. Each folder has a
/// list of its files (<c>files.json</c>) with where each came from and its SHA-256.
/// </summary>
public sealed class ClientFiles
{
    public const string ReportsFolder = "Отчети";
    public const string XmlFolder = "XML";
    public const string WorkbooksFolder = "Файлове";
    public const string ReplacedFolder = "Заменени";
    public const string XmlKind = "xml";
    private const string Manifest = "files.json";
    private static readonly Regex MonthName = new(@"^\d{4}-\d{2}$", RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public ClientFiles(string root) => Root = root;

    public string Root { get; }

    /// <summary>The default folder: "Клиенти" next to the database's folder (the program's Data folder).</summary>
    public static string DefaultRoot(string dbPath)
    {
        var data = Path.GetDirectoryName(Path.GetFullPath(dbPath))!;
        return Path.Combine(Path.GetDirectoryName(data) ?? data, "Клиенти");
    }

    /// <summary>"Демо Търговия ЕООД (999000009)", without the characters a folder name cannot have.</summary>
    public static string FolderName(ClientRecord c)
    {
        var id = c.Eik.Trim().Length > 0 ? c.Eik.Trim() : $"client{c.Id}";
        var bad = Path.GetInvalidFileNameChars();
        var name = new string(c.Name.Trim().Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
        if (name.Length > 80) name = name[..80].Trim();
        return name.Length == 0 ? id : $"{name} ({id})";
    }

    public static string MonthKey(int year, int month) => $"{year:D4}-{month:D2}";

    /// <summary>"2026-01": a month's folder name.</summary>
    public static bool IsMonthKey(string? s) => s is not null && MonthName.IsMatch(s);

    /// <summary>The client's folder. Named once and kept in the client's options: renaming the client does not move it.</summary>
    public string ClientFolder(ClientDb db, ClientRecord c)
    {
        if (string.IsNullOrWhiteSpace(c.Options.FilesFolder))
        {
            // Saved on the stored record, so that nothing else changed on this one (a form not saved yet) is saved with it.
            var stored = db.Client(c.Id) ?? c;
            if (string.IsNullOrWhiteSpace(stored.Options.FilesFolder))
            {
                stored.Options.FilesFolder = FolderName(stored);
                db.SaveClient(stored);
            }
            c.Options.FilesFolder = stored.Options.FilesFolder;
        }
        return Path.Combine(Root, c.Options.FilesFolder!);
    }

    /// <summary>A month's folder ("2026-01"); with a null month, the client's folder (its own files).</summary>
    public string Folder(ClientDb db, ClientRecord c, string? month) => month is null ? ClientFolder(db, c) : Path.Combine(ClientFolder(db, c), month);

    /// <summary>
    /// Keeps a copy of a file: in <paramref name="month"/>'s folder ("2026-01"; null = the client's own files), sub-folder
    /// <paramref name="folder"/>. The same content kept already is left as it is. The versions it <paramref name="replaces"/>
    /// (by default those of the same <paramref name="slot"/>, which is the kind when not given) and one with the same
    /// name move to "Заменени" first. Returns the entry and the first one it replaced.
    /// </summary>
    public (ArchivedFile File, ArchivedFile? Replaced) Keep(ClientDb db, ClientRecord c, string? month, string folder, string path, string kind, string? period,
        string? slot = null, Func<ArchivedFile, bool>? replaces = null)
    {
        var dir = Folder(db, c, month);
        var files = Read(dir);
        var stamp = Stamp();
        var (entry, replaced, _) = Keep(dir, files, folder, path, kind, period, slot ?? kind, replaces, stamp);
        Write(dir, files);
        return (entry, replaced.FirstOrDefault());
    }

    /// <summary>
    /// Keeps the reports a month was built from (<see cref="SourceWorkflow.FilesForMonth"/>) in its "Отчети" folder: the
    /// folder then holds just those, and the ones the build no longer used move to "Заменени" (together, in one folder).
    /// </summary>
    public KeptReports KeepReports(ClientDb db, ClientRecord c, SourceSet set, int year, int month)
    {
        var result = new KeptReports();
        var dir = Folder(db, c, MonthKey(year, month));
        var files = Read(dir);
        var stamp = Stamp();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in SourceWorkflow.FilesForMonth(set, year, month))
        {
            if (f.Sha256.Length > 0) used.Add(f.Sha256);
            if (!File.Exists(f.Path) || (f.Sha256.Length > 0 && !string.Equals(Sha256Of(f.Path), f.Sha256, StringComparison.OrdinalIgnoreCase)))
            {
                result.Skipped.Add(f.Path);
                continue;
            }
            var (entry, replaced, added) = Keep(dir, files, ReportsFolder, f.Path, f.Kind.ToString(), f.Period, ReportSlot(f.Kind, f.Period), _ => false, stamp);
            used.Add(entry.Sha256);
            if (added) result.Added.Add(entry);
            result.Replaced.AddRange(replaced);
        }
        foreach (var old in files.Where(f => !f.Replaced && f.Folder == ReportsFolder && !used.Contains(f.Sha256)).ToList())
            if (Retire(dir, files, old, stamp)) result.Replaced.Add(old);
        if (result.Added.Count > 0 || result.Replaced.Count > 0) Write(dir, files);
        return result;
    }

    private static (ArchivedFile File, List<ArchivedFile> Replaced, bool Added) Keep(string dir, List<ArchivedFile> files, string folder, string path, string kind,
        string? period, string slot, Func<ArchivedFile, bool>? replaces, string stamp)
    {
        var sha = Sha256Of(path);
        var name = Path.GetFileName(path);
        var copy = Path.Combine(dir, folder, name);
        var current = files.Where(f => !f.Replaced && f.Folder == folder).ToList();
        // The same content is kept already (under this name or another).
        if (current.FirstOrDefault(f => string.Equals(f.Sha256, sha, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(dir, folder, f.Name))) is { } kept)
            return (kept, new List<ArchivedFile>(), false);
        var inPlace = string.Equals(Path.GetFullPath(path), Path.GetFullPath(copy), StringComparison.OrdinalIgnoreCase);
        replaces ??= f => f.Slot == slot;
        var replaced = new List<ArchivedFile>();
        foreach (var old in current.Where(f => replaces(f) || f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            // A kept file changed where it is (opened from the folder and saved): its entry is written anew.
            if (inPlace && old.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                files.Remove(old);
                continue;
            }
            if (Retire(dir, files, old, stamp)) replaced.Add(old);
        }
        Directory.CreateDirectory(Path.Combine(dir, folder));
        if (!inPlace) File.Copy(path, copy, overwrite: true);
        var entry = new ArchivedFile
        {
            Folder = folder, Name = name, Kind = kind, Period = period ?? "", Slot = slot, Sha256 = sha, Size = new FileInfo(copy).Length,
            AddedUtc = DateTime.UtcNow, From = Path.GetFullPath(path),
        };
        files.Add(entry);
        return (entry, replaced, true);
    }

    /// <summary>
    /// Moves a kept file to "Заменени\&lt;stamp&gt;\&lt;its folder&gt;"; false (and out of the list) when the file is gone
    /// from the disk, so nothing is shown that cannot be opened.
    /// </summary>
    private static bool Retire(string dir, List<ArchivedFile> files, ArchivedFile old, string stamp)
    {
        var from = Path.Combine(dir, old.Folder, old.Name);
        if (!File.Exists(from))
        {
            files.Remove(old);
            return false;
        }
        var to = Path.Combine(ReplacedFolder, stamp, old.Folder);
        Directory.CreateDirectory(Path.Combine(dir, to));
        var target = Unique(Path.Combine(dir, to, old.Name));
        File.Move(from, target);
        old.Name = Path.GetFileName(target);
        old.Folder = to;
        old.ReplacedUtc = DateTime.UtcNow;
        return true;
    }

    private static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    /// <summary>What a newer report replaces: the same kind; for the trial balances (the month's and the one before it) the same period too.</summary>
    public static string ReportSlot(ReportKind kind, string? period) => kind == ReportKind.TrialBalance ? $"{kind}|{period}" : kind.ToString();

    /// <summary>The client's months, newest first, then the client's own files (when there are any).</summary>
    public List<ArchivedGroup> Groups(ClientDb db, ClientRecord c)
    {
        var root = ClientFolder(db, c);
        var groups = new List<ArchivedGroup>();
        if (!Directory.Exists(root)) return groups;
        foreach (var dir in Directory.GetDirectories(root).Where(d => MonthName.IsMatch(Path.GetFileName(d))).OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal))
            groups.Add(new ArchivedGroup { Key = Path.GetFileName(dir), Path = dir, Files = Read(dir) });
        var own = Read(root);
        if (own.Count > 0) groups.Add(new ArchivedGroup { Key = "", Path = root, Files = own });
        return groups;
    }

    /// <summary>The files a folder lists; an unreadable list counts as empty (the files stay on disk).</summary>
    public static List<ArchivedFile> Read(string dir)
    {
        var path = Path.Combine(dir, Manifest);
        if (!File.Exists(path)) return new List<ArchivedFile>();
        try
        {
            return JsonSerializer.Deserialize<List<ArchivedFile>>(File.ReadAllText(path), Json) ?? new List<ArchivedFile>();
        }
        catch (JsonException)
        {
            return new List<ArchivedFile>();
        }
    }

    private static void Write(string dir, List<ArchivedFile> files)
    {
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, Manifest + ".tmp");
        File.WriteAllText(tmp, JsonSerializer.Serialize(files, Json));
        File.Move(tmp, Path.Combine(dir, Manifest), overwrite: true);
    }

    public static string Sha256Of(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }
}
