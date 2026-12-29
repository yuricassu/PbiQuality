using System.Windows.Controls;
using System.Windows.Data;

namespace PbiQuality.App.Views.Pages;

public partial class DeleteColumnsPage : Page
{
    public DeleteColumnsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => BackButton.Focus();
        // After deleting, the button that did it is gone with the old list.
        Root.DataContextChanged += (_, _) => { if (IsLoaded) BackButton.Focus(); };
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
