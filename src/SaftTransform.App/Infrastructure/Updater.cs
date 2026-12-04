using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using SaftTransform.App.Views;
using SaftTransform.Core.Updates;
using TextBlock = System.Windows.Controls.TextBlock;

namespace SaftTransform.App.Infrastructure;

/// <summary>What the updater is doing; the settings page shows it.</summary>
public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Restarting,
    Failed,
}

/// <summary>
/// Finds, downloads and installs new versions from the GitHub releases (<see cref="UpdateService"/>).
/// <list type="bullet">
/// <item>At start it asks whether to install a new version (Settings → Updates → Check at startup).</item>
/// <item>The settings page checks and installs on request; "--update" installs without asking.</item>
/// <item>"--install-update &lt;pid&gt;": the staged new version moves itself into the program's place once that has
/// closed, and starts it with "--after-update", which reports the update.</item>
/// </list>
/// </summary>
public sealed partial class Updater : ObservableObject
{
    public const string UpdateArg = "--update";
    private const string InstallArg = "--install-update";
    private const string AfterArg = "--after-update";

    private Exception? _error;
    private long _done;
    private long _total;

    private Updater() => Loc.Instance.LanguageChanged += (_, _) => OnPropertyChanged(nameof(Status));

    public static Updater Instance { get; } = new();

    /// <summary>The running program file.</summary>
    public static string? ProgramPath => Environment.ProcessPath;

    /// <summary>Only the published single-file program replaces itself; a development build only checks.</summary>
    public static bool Supported => ProgramPath is { } p && UpdateService.IsSingleFile(p);

    public static string CurrentVersion => SemVersion.Current.ToString();

    /// <summary>Whether test versions are offered (on for a test version until changed in the settings).</summary>
    public static bool IncludePrereleases => AppSettings.Current.IncludePrereleases ?? SemVersion.Current.IsPrerelease;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(Busy), nameof(CanCheck), nameof(CanInstall), nameof(Indeterminate))]
    private UpdateState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(CanInstall), nameof(HasRelease))]
    private ReleaseInfo? _release;

    [ObservableProperty]
    private double _progress;

    public bool Busy => State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Restarting;

    public bool Indeterminate => State != UpdateState.Downloading;

    public bool CanCheck => !Busy;

    public bool HasRelease => Release is not null;

    public bool CanInstall => Release is not null && Supported && !Busy;

    public string Status => State switch
    {
        UpdateState.Checking => Loc.Get("Upd_Checking"),
        UpdateState.UpToDate => Loc.Format("Upd_UpToDate", CurrentVersion),
        UpdateState.Available when Release is not null =>
            Loc.Format("Upd_Available", Release.Version, Date(Release.Published), CurrentVersion) + (Supported ? "" : " " + Loc.Get("Upd_DevBuild")),
        UpdateState.Downloading => Loc.Format("Upd_Downloading", Shell.Size(_done), Shell.Size(_total)),
        UpdateState.Restarting => Loc.Get("Upd_Restarting"),
        UpdateState.Failed => Loc.Format("Upd_Failed", Message(_error)),
        _ => Loc.Format("Upd_Current", CurrentVersion),
    };

    /// <summary>
    /// After the main window opens: reports a finished update, then looks for a new version and offers it
    /// (with "--update", installs it without asking).
    /// </summary>
    public async Task StartAsync(string[] args)
    {
        if (AppSettings.Current.IncludePrereleases is null)
        {
            // Testers keep getting test versions after the official one replaces theirs.
            AppSettings.Current.IncludePrereleases = SemVersion.Current.IsPrerelease;
            AppSettings.Current.Save();
        }
        if (PidAfter(args, AfterArg) is not null)
            Notifier.Success(Loc.Get("Upd_DoneTitle"), Loc.Format("Upd_Done", CurrentVersion));

        var now = args.Any(a => a.Equals(UpdateArg, StringComparison.OrdinalIgnoreCase));
        if (!Supported || (!now && !AppSettings.Current.CheckUpdatesAtStartup)) return;
        if (now) ShowUpdates();
        else await Task.Delay(TimeSpan.FromSeconds(3));

        var release = await CheckAsync(quiet: !now);
        if (release is not null && (now || await AskAsync(release)))
            await InstallAsync();
    }

    /// <summary>Asks GitHub for a newer version. The check at start is quiet: a failure is not shown.</summary>
    public async Task<ReleaseInfo?> CheckAsync(bool quiet = false)
    {
        if (Busy) return null;
        State = UpdateState.Checking;
        try
        {
            Release = await UpdateService.CheckAsync(SemVersion.Current, IncludePrereleases);
            State = Release is null ? UpdateState.UpToDate : UpdateState.Available;
            return Release;
        }
        catch (Exception ex)
        {
            if (ex is not UpdateException) App.Log(ex);
            if (quiet) State = UpdateState.Idle;
            else Fail(ex);
            return null;
        }
    }

    /// <summary>
    /// Downloads and checks <see cref="Release"/>, puts it next to the program and closes the program; the new version
    /// takes its place and starts (<see cref="FinishInstall"/>).
    /// </summary>
    public async Task InstallAsync()
    {
        if (!CanInstall || Release is not { } release || ProgramPath is not { } program) return;
        ShowUpdates();
        if (!UpdateService.CanReplace(program))
        {
            Fail(new UpdateException(Strings.Get("Upd_ReadOnly", true), Strings.Get("Upd_ReadOnly", false)));
            OpenPage(release.PageUrl);
            return;
        }

        _done = 0;
        _total = release.Program.Size;
        Progress = 0;
        State = UpdateState.Downloading;
        try
        {
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                _done = p.Done;
                _total = p.Total;
                Progress = p.Total > 0 ? (double)p.Done / p.Total : 0;
                OnPropertyChanged(nameof(Status));
            });
            using var archive = await UpdateService.DownloadAsync(release, progress);
            State = UpdateState.Restarting;

            // Off the window's thread: the antivirus scans the new program file before it can be read or started.
            await Task.Run(() =>
            {
                var staged = UpdateService.Stage(archive, program, release.Version);
                Start(StartInfo(staged, InstallArg, Environment.ProcessId.ToString(CultureInfo.InvariantCulture)));
            });
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            if (ex is not UpdateException) App.Log(ex);
            UpdateService.CleanUp(program);
            Fail(ex);
        }
    }

    /// <summary>
    /// In the staged new version started with "--install-update &lt;pid&gt;": waits until the old program has closed,
    /// moves itself into its place and starts it. False when the program was not started for this.
    /// </summary>
    public static bool FinishInstall(string[] args)
    {
        if (PidAfter(args, InstallArg) is not { } pid || ProgramPath is not { } self || UpdateService.TargetOf(self) is not { } target)
            return false;
        WaitForExit(pid, TimeSpan.FromSeconds(60));
        bool moved;
        try
        {
            moved = UpdateService.Apply(self, target, TimeSpan.FromSeconds(30));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            MessageBox.Show(Loc.Format("Upd_ApplyFailed", Message(ex)), "SAF-T Transform", MessageBoxButton.OK, MessageBoxImage.Warning);
            try
            {
                // The previous version, as it was.
                if (File.Exists(target)) Start(StartInfo(target));
            }
            catch (Exception again)
            {
                App.Log(again);
            }
            return true;
        }

        try
        {
            Start(StartInfo(target, AfterArg, Environment.ProcessId.ToString(CultureInfo.InvariantCulture)));
        }
        catch (Exception ex)
        {
            // The new version is in place all the same: it starts the next time the program is opened.
            App.Log(ex);
        }

        // Its file is now the program file, and the new version runs from it: this one closes at once.
        if (moved) Environment.Exit(0);
        return true;
    }

    /// <summary>At start: removes in the background what an update left next to the program.</summary>
    public static void CleanUpAtStart()
    {
        if (ProgramPath is not { } program || UpdateService.TargetOf(program) is not null || !Supported) return;
        _ = Task.Run(async () =>
        {
            // A staged program that is still closing cannot be deleted yet.
            for (var i = 0; i < 40; i++)
            {
                UpdateService.CleanUp(program);
                if (!File.Exists(UpdateService.StagedPath(program))) return;
                await Task.Delay(500);
            }
        });
    }

    /// <summary>Opens a release page (or the list of releases) in the browser.</summary>
    public static void OpenPage(string? url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url ?? UpdateService.ReleasesPage) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Notifier.Error(Loc.Get("Common_Error"), ex.Message);
        }
    }

    /// <summary>Opens the settings page at the updates section, where the progress shows.</summary>
    private static void ShowUpdates()
    {
        Navigator.Go(typeof(SettingsPage));
        if (Application.Current.MainWindow is MainWindow window && window.Pages.GetService(typeof(SettingsPage)) is SettingsPage page)
            page.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(page.ShowUpdates));
    }

    private static async Task<bool> AskAsync(ReleaseInfo release)
    {
        while (true)
        {
            var box = new Wpf.Ui.Controls.MessageBox
            {
                Title = Loc.Get("Upd_DialogTitle"),
                Content = new TextBlock { Text = Loc.Format("Upd_DialogText", release.Version, CurrentVersion), TextWrapping = TextWrapping.Wrap, MaxWidth = 520 },
                PrimaryButtonText = Loc.Get("Upd_Install"),
                SecondaryButtonText = Loc.Get("Upd_Notes"),
                CloseButtonText = Loc.Get("Upd_Later"),
            };
            var answer = await box.ShowDialogAsync();
            if (answer != Wpf.Ui.Controls.MessageBoxResult.Secondary) return answer == Wpf.Ui.Controls.MessageBoxResult.Primary;
            OpenPage(release.PageUrl);
        }
    }

    private void Fail(Exception ex)
    {
        _error = ex;
        State = UpdateState.Failed;
        OnPropertyChanged(nameof(Status));
    }

    private static string Message(Exception? ex) =>
        ex is UpdateException u ? Loc.Pick(u.MessageBg, u.Message) : ex?.Message ?? "";

    private static string Date(DateTimeOffset? date) =>
        date?.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "?";

    private static ProcessStartInfo StartInfo(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
        foreach (var a in args) start.ArgumentList.Add(a);
        return start;
    }

    /// <summary>Starts a program, retrying for a few seconds: an antivirus may hold a file it has only just seen.</summary>
    private static void Start(ProcessStartInfo start)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Process.Start(start)?.Dispose();
                return;
            }
            catch (Win32Exception) when (attempt < 5)
            {
                Thread.Sleep(1000);
            }
        }
    }

    private static int? PidAfter(string[] args, string flag)
    {
        var i = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return null;
        return i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : 0;
    }

    private static void WaitForExit(int pid, TimeSpan timeout)
    {
        if (pid <= 0) return;
        try
        {
            using var process = Process.GetProcessById(pid);
            process.WaitForExit(timeout);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Already closed.
        }
    }
}
