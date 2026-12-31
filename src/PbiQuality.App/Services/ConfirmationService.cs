using System.Windows.Controls;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace PbiQuality.App.Services;

/// <summary>Asks the user before an action that changes the model. Behind an interface so view models stay testable.</summary>
public interface IConfirmationService
{
    Task<bool> ConfirmAsync(string title, string message, string primary, string cancel);

    /// <summary>The same question about something that is deleted: the button that does it looks like danger.</summary>
    Task<bool> ConfirmDeletionAsync(string title, string message, string primary, string cancel) => ConfirmAsync(title, message, primary, cancel);
}

/// <summary>A Fluent ContentDialog whose default button is Cancel, so Enter never writes.</summary>
public sealed class ConfirmationService : IConfirmationService
{
    /// <summary>The title, the buttons and the margins of the dialog: what is left of a low window is for the text.</summary>
    private const double Around = 300;

    private readonly ContentDialogService _dialogs = new();
    private ContentDialogHost? _host;

    public void SetHost(ContentDialogHost host) => _dialogs.SetDialogHost(_host = host);

    public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => AskAsync(title, message, primary, cancel, ControlAppearance.Primary);

    public Task<bool> ConfirmDeletionAsync(string title, string message, string primary, string cancel) => AskAsync(title, message, primary, cancel, ControlAppearance.Danger);

    private async Task<bool> AskAsync(string title, string message, string primary, string cancel, ControlAppearance appearance)
    {
        // A long list scrolls: the buttons are always on the screen.
        var text = new ScrollViewer
        {
            MaxHeight = Math.Clamp((_host?.ActualHeight ?? 0) - Around, 200, 380), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 520 },
        };
        System.Windows.Automation.AutomationProperties.SetName(text, "Texto da pergunta");
        text.ScrollChanged += (_, _) => text.Focusable = text.ScrollableHeight > 0; // by the keyboard too, when there is more than what is seen
        var dialog = new ContentDialog
        {
            Title = title,
            Content = text,
            PrimaryButtonText = primary,
            CloseButtonText = cancel,
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonAppearance = appearance,
        };
        return await _dialogs.ShowAsync(dialog, CancellationToken.None) == ContentDialogResult.Primary;
    }
}
