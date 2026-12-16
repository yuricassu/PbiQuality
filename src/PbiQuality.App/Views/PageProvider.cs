using System.Windows;
using Wpf.Ui.Abstractions;

namespace PbiQuality.App.Views;

/// <summary>
/// Creates each navigation page once, with the window's view model as DataContext.
/// Pages bind to Model.*, so reloading the model refreshes them without recreating them.
/// </summary>
public sealed class PageProvider(object dataContext) : INavigationViewPageProvider
{
    private readonly Dictionary<Type, FrameworkElement> _pages = [];

    public object? GetPage(Type pageType)
    {
        if (!_pages.TryGetValue(pageType, out var page))
        {
            page = (FrameworkElement)Activator.CreateInstance(pageType)!;
            page.DataContext = dataContext;
            _pages[pageType] = page;
        }
        return page;
    }
}
