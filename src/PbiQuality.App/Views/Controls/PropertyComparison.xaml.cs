using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace PbiQuality.App.Views.Controls;

/// <summary>Values before and after, one below the other; a DAX, side by side when there is room. Of a comparison of versions and of a proposal of Claude.</summary>
public partial class PropertyComparison : UserControl
{
    private const double SideBySide = 640;

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(PropertyComparison));

    public static readonly DependencyProperty AvailableWidthProperty = DependencyProperty.Register(nameof(AvailableWidth), typeof(double), typeof(PropertyComparison),
        new PropertyMetadata(0d, (d, e) => ((PropertyComparison)d).Columns = (double)e.NewValue >= SideBySide ? 2 : 1));

    public static readonly DependencyProperty BoxMaxHeightProperty = DependencyProperty.Register(nameof(BoxMaxHeight), typeof(double), typeof(PropertyComparison), new PropertyMetadata(360d));

    private static readonly DependencyPropertyKey ColumnsKey = DependencyProperty.RegisterReadOnly(nameof(Columns), typeof(int), typeof(PropertyComparison), new PropertyMetadata(1));
    public static readonly DependencyProperty ColumnsProperty = ColumnsKey.DependencyProperty;

    public PropertyComparison() => InitializeComponent();

    /// <summary>Of <see cref="ViewModels.PropertyLine"/> or <see cref="ViewModels.ProposalLine"/>.</summary>
    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }

    /// <summary>Of the panel it is in.</summary>
    public double AvailableWidth { get => (double)GetValue(AvailableWidthProperty); set => SetValue(AvailableWidthProperty, value); }

    /// <summary>A higher DAX scrolls by itself. The marks of the lines do not follow it: with them, leave it without a limit.</summary>
    public double BoxMaxHeight { get => (double)GetValue(BoxMaxHeightProperty); set => SetValue(BoxMaxHeightProperty, value); }

    public int Columns { get => (int)GetValue(ColumnsProperty); private set => SetValue(ColumnsKey, value); }
}
