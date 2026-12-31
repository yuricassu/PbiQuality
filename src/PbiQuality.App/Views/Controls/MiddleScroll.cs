using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PbiQuality.App.Views.Controls;

/// <summary>
/// Scrolls with the middle button, as browsers do: a click and then the mouse up or down, until another click or a key; or holding it down while the mouse moves.
/// The further from where it was pressed, the faster.
/// </summary>
internal sealed class MiddleScroll
{
    /// <summary>This close to where it was pressed, nothing moves: a click never scrolls by accident.</summary>
    internal const double Still = 12;

    private readonly Window _window;
    private readonly Func<double> _mouseY;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private ScrollViewer? _area;
    private double _from;
    private double _offset;
    private bool _moved;

    /// <param name="mouseY">Only for the tests: where the mouse is, from the top of the window.</param>
    internal MiddleScroll(Window window, Func<double>? mouseY = null)
    {
        _window = window;
        _mouseY = mouseY ?? (() => Mouse.GetPosition(window).Y);
        _timer = new DispatcherTimer(DispatcherPriority.Render, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(15) };
        _timer.Tick += (_, _) => OnTick();
        window.PreviewMouseDown += OnMouseDown;
        window.PreviewMouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle && _moved) Stop(); };
        window.PreviewMouseWheel += (_, _) => Stop();
        window.PreviewKeyDown += (_, e) =>
        {
            e.Handled = _area is not null && e.Key == Key.Escape; // and not also the question on the screen
            Stop();
        };
        window.LostMouseCapture += (_, _) => Stop();
        window.Deactivated += (_, _) => Stop();
        window.Closed += (_, _) => Stop();
    }

    public static void Attach(Window window) => _ = new MiddleScroll(window);

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_area is not null)
        {
            Stop();
            e.Handled = true; // this click only ends the scrolling
            return;
        }

        if (e.ChangedButton != MouseButton.Middle || AreaOf(e.OriginalSource as DependencyObject) is not { } area) return;
        e.Handled = true;
        if (!Mouse.Capture(_window)) return; // so that it goes on with the mouse out of the area
        (_area, _from, _offset, _moved) = (area, _mouseY(), area.VerticalOffset, false);
        Mouse.OverrideCursor = Cursors.ScrollNS;
        _clock.Restart();
        _timer.Start();
    }

    private void OnTick()
    {
        if (_area is not { } area) return;
        var seconds = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        var distance = _mouseY() - _from;
        _moved |= Math.Abs(distance) > Still;
        Mouse.OverrideCursor = Speed(distance) switch { > 0 => Cursors.ScrollS, < 0 => Cursors.ScrollN, _ => Cursors.ScrollNS };
        // Kept here and not read back: a list that scrolls by rows would drop the fractions, and never leave the place.
        _offset = Next(area, _offset, distance, seconds);
        area.ScrollToVerticalOffset(_offset);
    }

    private void Stop()
    {
        if (_area is null) return;
        _area = null;
        _timer.Stop();
        Mouse.OverrideCursor = null;
        if (_window.IsMouseCaptured) _window.ReleaseMouseCapture();
    }

    /// <summary>The nearest area around what was pressed that has something to scroll.</summary>
    internal static ScrollViewer? AreaOf(DependencyObject? pressed)
    {
        for (var at = pressed; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at)) // a piece of text is not a visual
            if (at is ScrollViewer { ScrollableHeight: > 0 } area && area.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled) return area;
        return null;
    }

    /// <summary>In pixels for each second.</summary>
    internal static double Speed(double distance) => Math.Abs(distance) <= Still ? 0 : (distance - Math.Sign(distance) * Still) * 8;

    /// <summary>Where the area should be after some time. A list may count in rows and not in pixels.</summary>
    internal static double Next(ScrollViewer area, double offset, double distance, double seconds)
    {
        var pixels = area.ViewportHeight > 0 ? area.ActualHeight / area.ViewportHeight : 1;
        return Math.Clamp(offset + Speed(distance) * seconds / Math.Max(1, pixels), 0, area.ScrollableHeight);
    }
}
