using System.Windows.Controls;
using System.Windows.Data;

namespace PbiQuality.App.Views.Pages;

public partial class SheetPage : Page
{
    public SheetPage()
    {
        InitializeComponent();
        Loaded += (_, _) => BackButton.Focus();
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
