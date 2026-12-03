using System.IO;
using System.Windows;
using System.Windows.Threading;
using SaftTransform.App.Infrastructure;

namespace SaftTransform.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) => { Log(args.Exception); args.SetObserved(); };

        AppSettings.Load();
        Loc.Instance.SetLanguage(AppSettings.Current.Language);

        // The staged new version of an update: it takes the program's place, starts it and closes.
        if (Updater.FinishInstall(e.Args))
        {
            Shutdown();
            return;
        }

        // --screenshots <folder>: renders every page to PNG and exits (used for the documentation).
        string? screenshots = null;
        var i = Array.FindIndex(e.Args, a => a.Equals("--screenshots", StringComparison.OrdinalIgnoreCase));
        if (i >= 0) screenshots = i + 1 < e.Args.Length ? e.Args[i + 1] : Path.Combine(Environment.CurrentDirectory, "screenshots");

        if (screenshots is null) Updater.CleanUpAtStart();
        var window = new MainWindow(screenshots, e.Args);
        MainWindow = window;
        window.Show();
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Log(e.Exception);
        MessageBox.Show(e.Exception.Message, "SAF-T Transform", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public static void Log(Exception ex)
    {
        try
        {
            var folder = Path.Combine(AppSettings.Folder, "logs");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, $"errors_{DateTime.Now:yyyyMM}.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never throw.
        }
    }
}
