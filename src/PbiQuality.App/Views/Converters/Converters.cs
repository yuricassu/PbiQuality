using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PbiQuality.App.Views.Converters;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Collapses an element when its value is null, an empty string or an empty collection.
/// With ConverterParameter="inverse", shows the element only when the value is empty.
/// </summary>
public sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var isEmpty = value switch
        {
            null => true,
            string s => string.IsNullOrWhiteSpace(s),
            ICollection c => c.Count == 0,
            _ => false,
        };
        var inverse = parameter is string p && p.Equals("inverse", StringComparison.OrdinalIgnoreCase);
        return isEmpty != inverse ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Shows "—" for a missing text, so an empty field reads as "not set" instead of a blank gap.</summary>
public sealed class EmptyToDashConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s && !string.IsNullOrWhiteSpace(s) ? s : "—";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Height of a page with its own scrolling list: the visible area, or more when the notices at the top would leave
/// the list without room (then the whole page scrolls). Values: viewport height, header height. Parameter: another minimum.
/// </summary>
public sealed class PageHeightConverter : IMultiValueConverter
{
    /// <summary>Room for the action bar, filters and a few rows, plus the page margins.</summary>
    public const double MinContent = 448;

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [double viewport, double header] ? Math.Max(viewport, header + (parameter as double? ?? MinContent)) : double.NaN;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
