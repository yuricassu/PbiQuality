using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Controls;

/// <summary>"Conexão", in the page "Claude": how the link is, what was read, and the question before the user allows it.</summary>
public partial class ClaudeCard : UserControl
{
    /// <summary>What the window has around the card: its title, the head of the page, the footer and a margin.</summary>
    private const double Around = 264;

    private ClaudeViewModel? _claude;
    private Window? _window;

    public ClaudeCard()
    {
        InitializeComponent();
        PreviewKeyDown += (_, e) => e.Handled = e is { Key: Key.Enter or Key.Space, IsRepeat: true }; // held down, it would open the question and answer it
        Loaded += (_, _) => Follow(DataContext as ClaudeViewModel, Window.GetWindow(this));
        Unloaded += (_, _) => Follow(null, null);
        DataContextChanged += (_, _) => { if (IsLoaded) Follow(DataContext as ClaudeViewModel, _window); };
    }

    private void Follow(ClaudeViewModel? claude, Window? window)
    {
        if (_claude is not null) _claude.FocusRequested -= OnFocusRequested;
        if (_window is not null) _window.SizeChanged -= OnWindowSizeChanged;
        (_claude, _window) = (claude, window);
        if (_claude is not null) _claude.FocusRequested += OnFocusRequested;
        if (_window is null) return;
        _window.SizeChanged += OnWindowSizeChanged;
        FitWindow();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e) => FitWindow();

    /// <summary>The page around it has no height of its own: without a limit, the buttons of the question would be out of sight.</summary>
    private void FitWindow() => Question.MaxHeight = Math.Max(320, _window!.ActualHeight - Around);

    private void OnFocusRequested(ClaudeFocus target) => Dispatcher.BeginInvoke(() =>
    {
        UIElement element = target switch
        {
            ClaudeFocus.Cancel => CancelButton,
            ClaudeFocus.TurnOff => TurnOffButton,
            _ => TurnOnButton,
        };
        element.Focus();
        UpdateLayout(); // the question is taller than what was here
        BringIntoView();
    }, DispatcherPriority.Input);

    private void OnNews(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) Dispatcher.BeginInvoke(() => LiveText.Announce(text), DispatcherPriority.Background); // after the focus, which would cut it
    }
}
