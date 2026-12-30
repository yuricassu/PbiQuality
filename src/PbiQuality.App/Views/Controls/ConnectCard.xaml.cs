using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Controls;

/// <summary>Connects a file to a repository, or says why it cannot be.</summary>
public partial class ConnectCard : UserControl
{
    public ConnectCard() => InitializeComponent();

    /// <summary>Null for what is not here.</summary>
    internal UIElement? For(SharingFocus target) => target switch
    {
        SharingFocus.Address => AddressBox,
        SharingFocus.Next => NextButton.IsVisible ? NextButton : GiveUpButton,
        SharingFocus.Folder => FolderBox.IsVisible ? FolderBox : FirstFolder(),
        SharingFocus.CloseBlock => CloseBlockButton,
        _ => null,
    };

    /// <summary>The chosen one, or the first.</summary>
    private UIElement? FirstFolder()
    {
        if (FolderList.DataContext is not ConnectViewModel { HasFolders: true } card) return null;
        var item = card.Folders.FirstOrDefault(f => f.IsChosen) ?? FolderList.Items[0];
        FolderList.UpdateLayout();
        return FolderList.ItemContainerGenerator.ContainerFromItem(item) is ContentPresenter { } row && VisualTreeHelper.GetChildrenCount(row) > 0
            && VisualTreeHelper.GetChild(row, 0) is RadioButton choice ? choice : FinishButton;
    }
}
