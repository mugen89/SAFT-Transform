using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace SaftTransform.App.Infrastructure;

/// <summary>Light, dark or the Windows theme.</summary>
public static class Themes
{
    private static bool _watching;

    public static event EventHandler? Changed;

    public static void Apply(string? theme, Window window, WindowBackdropType backdrop = WindowBackdropType.Mica)
    {
        if (_watching)
        {
            SystemThemeWatcher.UnWatch(window);
            _watching = false;
        }

        switch (theme)
        {
            case "Dark":
                ApplicationThemeManager.Apply(ApplicationTheme.Dark, backdrop, true);
                break;
            case "System":
                ApplicationThemeManager.ApplySystemTheme(true);
                SystemThemeWatcher.Watch(window, backdrop, true);
                _watching = true;
                break;
            default:
                ApplicationThemeManager.Apply(ApplicationTheme.Light, backdrop, true);
                break;
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }
}
