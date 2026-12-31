using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using PbiQuality.App.Views.Controls;

namespace PbiQuality.Tests.App;

public class MiddleScrollTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(MiddleScroll.Still, 0)]
    [InlineData(-MiddleScroll.Still, 0)]
    [InlineData(MiddleScroll.Still + 1, 8)]
    [InlineData(-MiddleScroll.Still - 10, -80)]
    public void The_further_the_mouse_the_faster_and_a_click_alone_moves_nothing(double distance, double pixels) => Assert.Equal(pixels, MiddleScroll.Speed(distance));

    [Fact]
    public void It_scrolls_the_nearest_area_with_something_to_scroll_and_stops_at_its_ends() => OnUiThread(() =>
    {
        var word = new Run("palavra");
        var fits = new ScrollViewer { Content = new TextBlock(word) { Height = 1000 }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var page = new ScrollViewer { Content = new StackPanel { Children = { fits } }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        page.Measure(new(300, 200));
        page.Arrange(new(0, 0, 300, 200));
        page.UpdateLayout();

        Assert.Same(page, MiddleScroll.AreaOf(word)); // from a piece of text, and past an area that shows all it has
        Assert.Equal(800, page.ScrollableHeight);
        Assert.Equal(80, MiddleScroll.Next(page, 0, MiddleScroll.Still + 10, 1));
        Assert.Equal(0, MiddleScroll.Next(page, 0, -100, 1));
        Assert.Equal(800, MiddleScroll.Next(page, 790, 100, 1));
        page.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        page.UpdateLayout();
        Assert.Null(MiddleScroll.AreaOf(word));
        Assert.Null(MiddleScroll.AreaOf(null));
    });

    private static void OnUiThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); // WPF controls need it
        thread.Start();
        thread.Join();
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
