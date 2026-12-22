using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PbiQuality.App.Views.Controls;

/// <summary>The list of formats, the box of the one typed by the user and its example (<see cref="ViewModels.FormatGroup"/>), for measures and columns.</summary>
public partial class FormatField : UserControl
{
    public FormatField() => InitializeComponent();

    /// <summary>The keyboard goes to the list of formats.</summary>
    public void FocusList() => Field.Focus();

    private void OnKeyDown(object sender, KeyEventArgs e) => OpenWithArrows(sender, e);
    private void OnWheel(object sender, MouseWheelEventArgs e) => LetScroll(sender, e);

    /// <summary>Arrows open the closed list instead of replacing every choice at once.</summary>
    internal static void OpenWithArrows(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End) || sender is not ComboBox { IsDropDownOpen: false } box) return;
        box.IsDropDownOpen = true;
        e.Handled = true;
    }

    /// <summary>The wheel scrolls the panel instead of silently changing the choice of a closed list.</summary>
    internal static void LetScroll(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox { IsDropDownOpen: false } box) return;
        e.Handled = true;
        (VisualTreeHelper.GetParent(box) as UIElement)?.RaiseEvent(
            new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = box });
    }

    /// <summary>The button just used disappears: the focus goes to the field it changed.</summary>
    private void OnUseSuggestionClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(FocusList, DispatcherPriority.Input);

    private void OnUseFixClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        OwnBox.Focus();
        OwnBox.CaretIndex = OwnBox.Text.Length;
    }, DispatcherPriority.Input);

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }

    internal static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as T ?? Find<T>(child)) is { } found) return found;
        }
        return null;
    }
}
