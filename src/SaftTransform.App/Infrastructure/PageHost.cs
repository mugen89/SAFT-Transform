using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace SaftTransform.App.Infrastructure;

/// <summary>Creates the pages once and keeps them (their state survives navigation).</summary>
public sealed class PageProvider : IServiceProvider
{
    private readonly Dictionary<Type, object> _pages = new();

    public object? GetService(Type serviceType)
    {
        if (!typeof(FrameworkElement).IsAssignableFrom(serviceType)) return null;
        if (!_pages.TryGetValue(serviceType, out var page))
        {
            page = Activator.CreateInstance(serviceType)!;
            _pages[serviceType] = page;
        }
        return page;
    }

    /// <summary>The page when it was opened already (no page is made).</summary>
    public T? Existing<T>() where T : class => _pages.TryGetValue(typeof(T), out var page) ? page as T : null;
}

/// <summary>
/// The pages scroll by themselves (the issue and nomenclature grids must get a fixed height to virtualise),
/// so the navigation frame's own scroll viewer is switched off for them.
/// </summary>
public static class PageHost
{
    public static void OwnScrolling(Page page)
    {
        page.Loaded += (_, _) =>
        {
            DependencyObject? d = page;
            while (d is not null && d is not NavigationViewContentPresenter) d = VisualTreeHelper.GetParent(d);
            if (d is NavigationViewContentPresenter presenter)
                presenter.SetCurrentValue(NavigationViewContentPresenter.IsDynamicScrollViewerEnabledProperty, false);
        };
    }
}
