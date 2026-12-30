using System.Windows;
using System.Windows.Controls;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Controls;

/// <summary>The line about GitHub at the top of "Versões": a link while it is off; the repository, the list and the options when connected.</summary>
public partial class SharingBar : UserControl
{
    public SharingBar() => InitializeComponent();

    /// <summary>Null for what is not here.</summary>
    internal UIElement? For(SharingFocus target) => target switch
    {
        SharingFocus.Start => StartButton,
        SharingFocus.Options => OptionsButton,
        SharingFocus.Refresh => RefreshButton,
        _ => null,
    };

    private void OnOptionsClick(object sender, RoutedEventArgs e)
    {
        OptionsButton.ContextMenu!.PlacementTarget = OptionsButton;
        OptionsButton.ContextMenu.IsOpen = true;
    }
}
