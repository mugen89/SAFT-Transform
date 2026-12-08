using System.IO;
using System.Text.Json;
using SaftTransform.Core.Building;
using SaftTransform.Core.Reference;

namespace SaftTransform.App.Infrastructure;

/// <summary>User settings, stored as JSON in %APPDATA%\SaftTransform\settings.json.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Language { get; set; } = "bg";

    /// <summary>Light, Dark or System.</summary>
    public string Theme { get; set; } = "Light";

    /// <summary>Where the XML files are written; empty = next to the source file.</summary>
    public string? OutputFolder { get; set; }

    /// <summary>
    /// Where the program keeps its copy of each client's files, a folder per client and month (see ClientArchive);
    /// empty = "Клиенти" next to the Data folder.
    /// </summary>
    public string? ClientFilesFolder { get; set; }

    public string? SoftwareCompanyName { get; set; }
    public string? SoftwareId { get; set; }
    public string? SoftwareVersion { get; set; }

    public bool AttachedSignature { get; set; }
    public string? CertificateThumbprint { get; set; }
    public string? LastFolder { get; set; }

    /// <summary>The client selected last (client database).</summary>
    public long? LastClientId { get; set; }

    /// <summary>Ask GitHub for a new version when the program starts.</summary>
    public bool CheckUpdatesAtStartup { get; set; } = true;

    /// <summary>Also offer test versions; empty until the first start, which sets it to whether that version is a test version.</summary>
    public bool? IncludePrereleases { get; set; }

    public static string Folder => ReferenceData.UserFolder;

    public static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
        }
        catch
        {
            Current = new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch
        {
            // Settings are a convenience; a read-only profile must not stop the application.
        }
    }

    /// <summary>Preparation options with the software data (S.H.5–7) from the settings.</summary>
    public PrepareOptions CreatePrepareOptions() => new()
    {
        SoftwareCompanyName = Blank(SoftwareCompanyName),
        SoftwareID = Blank(SoftwareId),
        SoftwareVersion = Blank(SoftwareVersion),
    };

    /// <summary>The output folder for a source file.</summary>
    public string OutputFolderFor(string? sourcePath) =>
        Blank(OutputFolder) ?? (sourcePath is null ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(Path.GetFullPath(sourcePath))!);

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
