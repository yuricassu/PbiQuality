using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace PbiQuality.App.Views.Pages;

public partial class OverviewPage : Page
{
    private const double FourCardsWidth = 480;

    public OverviewPage() => InitializeComponent();

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is not TextBlock text) return;
        if (IsVisible) LiveText.Announce(text);
        else LiveText.Skip(text); // another page is open: "Subiu 1" would be read over what the user is doing there
    }

    /// <summary>In a small window, two cards per row: with four the longest label is too small to read.</summary>
    private void OnMetricsSizeChanged(object sender, SizeChangedEventArgs e) =>
        ((UniformGrid)sender).Columns = e.NewSize.Width < FourCardsWidth ? 2 : 4;
}
