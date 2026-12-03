using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SaftTransform.Core.Sources.SoftwareA;

namespace SaftTransform.App.ViewModels.SoftwareA;

/// <summary>
/// The reports of accounting software A that are loaded (for one client) and the month built from them, shared by the
/// pages of the software A group. Other accounting programs get a state of their own.
/// </summary>
public sealed partial class SaState : ObservableObject
{
    public static SaState Current { get; } = new();

    private SaState() { }

    [ObservableProperty]
    private SourceSet? _set;

    /// <summary>The report files of <see cref="Set"/>.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _files = Array.Empty<string>();

    /// <summary>The folder (or "n files") the reports were loaded from.</summary>
    [ObservableProperty]
    private string? _sourceLabel;

    /// <summary>The client the reports were imported into (null = loaded and checked only).</summary>
    [ObservableProperty]
    private long? _clientId;

    [ObservableProperty]
    private MonthBuildResult? _build;

    public event EventHandler? SetChanged;

    public event EventHandler? BuildChanged;

    public void PublishSet(SourceSet set, IReadOnlyList<string> files, long? clientId)
    {
        Set = set;
        Files = files;
        ClientId = clientId;
        SourceLabel = Label(files);
        Build = null;
        SetChanged?.Invoke(this, EventArgs.Empty);
        BuildChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MarkImported(long clientId)
    {
        ClientId = clientId;
        SetChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PublishBuild(MonthBuildResult? build)
    {
        Build = build;
        BuildChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The report files in a folder (the report kinds are recognised by their content).</summary>
    public static IReadOnlyList<string> FilesIn(string folder) => SourceSet.FilesIn(folder).ToList();

    /// <summary>Reads and checks the reports on a worker thread.</summary>
    public static Task<SourceSet> LoadAsync(IReadOnlyList<string> files) => Task.Run(() => SourceSet.Load(files));

    private static string Label(IReadOnlyList<string> files)
    {
        var folders = files.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return folders.Count == 1 ? folders[0] ?? "" : $"{files.Count} files";
    }
}
