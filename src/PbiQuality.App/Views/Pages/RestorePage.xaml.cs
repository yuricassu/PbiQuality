using System.Windows.Controls;
using System.Windows.Data;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

public partial class RestorePage : Page
{
    public RestorePage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Load();
            BackButton.Focus();
        };
        // "Ler de novo" with this page open: the new model compares with the backups again.
        Root.DataContextChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            Load();
            BackButton.Focus(); // the button that restored is gone with the old model
        };
    }

    // LoadAsync never throws: a failure shows on the page.
    private void Load() => _ = (Root.DataContext as RestoreViewModel)?.LoadAsync();

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
