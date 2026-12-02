using System.Text;
using SaftTransform.Core.Building;
using SaftTransform.Core.Model;
using SaftTransform.Core.Validation;

namespace SaftTransform.Tests;

internal static class TestSupport
{
    /// <summary>The repository root (the folder with SaftTransform.sln), or null.</summary>
    public static string? RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SaftTransform.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }

    /// <summary>The official NRA sample files (Official Files\Приложение 1), when present.</summary>
    public static IReadOnlyList<string> OfficialSamples()
    {
        var root = RepoRoot();
        if (root is null) return Array.Empty<string>();
        var folder = Path.Combine(root, "Official Files", "Приложение 1");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "VS_SAMPLE_AuditFile_*.xml").OrderBy(p => p).ToArray() : Array.Empty<string>();
    }

    public static string TempFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "SaftTransform.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Builds and returns all issues; the XML is written even when there are errors (the XSD check runs too).</summary>
    public static BuildResult BuildAnyway(AuditFile f) => ReportBuilder.Build(f, new BuildOptions { AllowErrors = true });

    public static bool Has(this IEnumerable<Issue> issues, string code, Severity? severity = null) =>
        issues.Any(i => i.Code == code && (severity is null || i.Severity == severity));

    public static string Describe(this IEnumerable<Issue> issues, Severity minimum = Severity.Warning) =>
        string.Join(Environment.NewLine, issues.Where(i => i.Severity <= minimum).Select(i => i.ToString()));

    /// <summary>XML lines without indentation, optionally without lines matching <paramref name="ignore"/>.</summary>
    public static List<string> Lines(byte[] xml, Func<string, bool>? ignore = null) =>
        Encoding.UTF8.GetString(xml).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && (ignore is null || !ignore(l))).ToList();
}
