using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SaftTransform.Core.Building;

namespace SaftTransform.App.Infrastructure;

/// <summary>The file being worked on and the latest check, shared by the pages.</summary>
public sealed partial class AppState : ObservableObject
{
    public static AppState Current { get; } = new();

    private AppState() { }

    [ObservableProperty]
    private string? _sourcePath;

    [ObservableProperty]
    private LoadResult? _loaded;

    [ObservableProperty]
    private BuildResult? _result;

    [ObservableProperty]
    private DateTime? _checkedAt;

    /// <summary>The last XML file written by the application.</summary>
    [ObservableProperty]
    private string? _xmlPath;

    /// <summary>Raised after a new check (on the UI thread).</summary>
    public event EventHandler? ResultChanged;

    public void Publish(string path, LoadResult load, BuildResult result)
    {
        SourcePath = path;
        Loaded = load;
        Result = result;
        CheckedAt = DateTime.Now;
        ResultChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Loads, prepares, validates and writes the XML (in memory) on a worker thread.</summary>
    public static Task<(LoadResult Load, BuildResult Build)> CheckAsync(string path, bool allowErrors = true) =>
        Task.Run(() =>
        {
            var load = ReportBuilder.Load(path);
            var build = ReportBuilder.Build(load.File, new BuildOptions
            {
                AllowErrors = allowErrors,
                Prepare = AppSettings.Current.CreatePrepareOptions(),
            }, earlierIssues: load.Issues);
            return (load, build);
        });

    public static bool IsSupportedSource(string? path) =>
        path is not null && Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm" or ".xml";
}
