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
    private readonly ContentDialogService _dialogs = new();

    public void SetHost(ContentDialogHost host) => _dialogs.SetDialogHost(host);

    public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => AskAsync(title, message, primary, cancel, ControlAppearance.Primary);

    public Task<bool> ConfirmDeletionAsync(string title, string message, string primary, string cancel) => AskAsync(title, message, primary, cancel, ControlAppearance.Danger);

    private async Task<bool> AskAsync(string title, string message, string primary, string cancel, ControlAppearance appearance)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            // A long list scrolls: the buttons are always on the screen.
            Content = new ScrollViewer
            {
                MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
                Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 520 },
            },
            PrimaryButtonText = primary,
            CloseButtonText = cancel,
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonAppearance = appearance,
        };
        return await _dialogs.ShowAsync(dialog, CancellationToken.None) == ContentDialogResult.Primary;
    }
}
