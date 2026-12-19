using System.Globalization;
using System.Windows;
using PbiQuality.App.Views.Converters;

namespace PbiQuality.Tests.App;

public class PageHeightConverterTests
{
    [Theory]
    [InlineData(800, 100, 800)] // fits: the page takes the visible area
    [InlineData(478, 216, 664)] // notices at the top: the page grows and scrolls
    public void Keeps_room_for_the_list(double viewport, double header, double expected) =>
        Assert.Equal(expected, new PageHeightConverter().Convert([viewport, header], typeof(double), null, CultureInfo.InvariantCulture));

    [Fact]
    public void Without_a_viewport_the_height_is_automatic() =>
        Assert.Equal(double.NaN, new PageHeightConverter().Convert([DependencyProperty.UnsetValue, 100d], typeof(double), null, CultureInfo.InvariantCulture));
}
