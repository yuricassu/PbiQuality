using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PbiQuality.App.Views;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace PbiQuality.Tests.App;

public class ToggleNameTests
{
    [Fact]
    public void Card_button_gets_the_name_and_follows_its_changes() => OnUiThread(() =>
    {
        var card = new CardExpander { Header = "x" };
        ToggleName.SetText(card, "1 achado ignorado");
        Load(card);
        Assert.Contains("1 achado ignorado", ButtonNames(card));

        ToggleName.SetText(card, "2 achados ignorados");
        Assert.Contains("2 achados ignorados", ButtonNames(card));
    });

    [Fact]
    public void Collapsed_card_already_has_the_name_when_it_shows_up() => OnUiThread(() =>
    {
        var card = new CardExpander { Header = "x", Visibility = Visibility.Collapsed };
        ToggleName.SetText(card, "13 regras sem problema");
        Load(card);
        Assert.Contains("13 regras sem problema", ButtonNames(card));
    });

    [Fact]
    public void Navigation_button_gets_the_name() => OnUiThread(() =>
    {
        var navigation = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsPaneToggleVisible = true };
        ToggleName.SetText(navigation, "Menu de navegação");
        Load(navigation);
        Assert.Contains("Menu de navegação", ButtonNames(navigation));
    });

    [Fact]
    public void Without_the_property_the_card_button_has_no_name() => OnUiThread(() =>
    {
        var card = new CardExpander { Header = "x" };
        Load(card);
        Assert.All(ButtonNames(card), name => Assert.Equal("", name));
    });

    [Fact]
    public void Plain_expander_already_says_its_header() => OnUiThread(() =>
    {
        var expander = new Expander { Header = "Detalhe técnico" };
        Load(expander);
        Assert.Contains("Detalhe técnico", ButtonNames(expander));
    });

    /// <summary>Real WPF-UI templates, no window: the Loaded event is raised by hand.</summary>
    private static void Load(Control control)
    {
        var host = new Grid();
        host.Resources.MergedDictionaries.Add(new ThemesDictionary());
        host.Resources.MergedDictionaries.Add(new ControlsDictionary());
        host.Children.Add(control);
        host.Measure(new Size(800, 600));
        host.Arrange(new Rect(0, 0, 800, 600));
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
    }

    private static List<string> ButtonNames(DependencyObject root)
    {
        var names = new List<string>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase) names.Add(UIElementAutomationPeer.CreatePeerForElement((UIElement)child).GetName());
            names.AddRange(ButtonNames(child));
        }
        return names;
    }

    private static void OnUiThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
