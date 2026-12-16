using System.Windows.Controls;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace PbiQuality.App.Services;

/// <summary>Asks the user before an action that changes the model. Behind an interface so view models stay testable.</summary>
public interface IConfirmationService
{
    Task<bool> ConfirmAsync(string title, string message, string primary, string cancel);
}

/// <summary>A Fluent ContentDialog whose default button is Cancel, so Enter never writes.</summary>
public sealed class ConfirmationService : IConfirmationService
{
    private readonly ContentDialogService _dialogs = new();

    public void SetHost(ContentDialogHost host) => _dialogs.SetDialogHost(host);

    public async Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 520 },
            PrimaryButtonText = primary,
            CloseButtonText = cancel,
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonAppearance = ControlAppearance.Primary,
        };
        return await _dialogs.ShowAsync(dialog, CancellationToken.None) == ContentDialogResult.Primary;
    }
}
