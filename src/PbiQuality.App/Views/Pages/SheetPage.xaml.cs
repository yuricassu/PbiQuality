using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace PbiQuality.App.Views.Pages;

public partial class SheetPage : Page
{
    public SheetPage()
    {
        InitializeComponent();
        Loaded += (_, _) => BackButton.Focus();
        // The button that chose the file is gone: without this the keyboard would be left outside the page.
        RowList.IsVisibleChanged += (_, _) =>
        {
            if (RowList.IsVisible) Dispatcher.BeginInvoke(() => { if (!IsKeyboardFocusWithin) RowList.Focus(); }, DispatcherPriority.Input);
        };
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
