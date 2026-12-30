using System.Windows;
using System.Windows.Controls;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Controls;

/// <summary>What the user confirms before a version is sent.</summary>
public partial class SendCard : UserControl
{
    public SendCard() => InitializeComponent();

    /// <summary>Null for what is not here.</summary>
    internal UIElement? For(SharingFocus target) => target switch
    {
        SharingFocus.DoNotSend => DoNotSendButton,
        _ => null,
    };
}
