using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: the list selection (virtualized, so it cannot be bound), the keyboard focus and screen reader notices.</summary>
public partial class StructurePage : Page
{
    private bool _updatingSelectAll;

    public StructurePage()
    {
        InitializeComponent();
        ((INotifyCollectionChanged)ObjectList.Items).CollectionChanged += (_, _) => UpdateSelectAll();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Root.DataContext is StructureViewModel vm)
        {
            vm.SetSelection(ObjectList.SelectedItems.OfType<StructureItem>().ToList());
            Dispatcher.BeginInvoke(vm.DropStaleRows, DispatcherPriority.Input); // the list cannot lose rows while it reports the selection
        }
        UpdateSelectAll();
    }

    /// <summary>Checked and Unchecked rather than Click: a screen reader toggles the box without clicking it.</summary>
    private void OnSelectAllToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingSelectAll) return;
        if (ObjectList.SelectedItems.Count == ObjectList.Items.Count) ObjectList.UnselectAll();
        else ObjectList.SelectAll();
        UpdateSelectAll();
    }

    private void UpdateSelectAll()
    {
        _updatingSelectAll = true;
        SelectAll.IsChecked = ObjectList.SelectedItems.Count == 0 ? false
            : ObjectList.SelectedItems.Count == ObjectList.Items.Count ? true
            : null;
        _updatingSelectAll = false;
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (Root.DataContext is StructureViewModel { IsWithoutDescriptionFilter: true } && DescriptionBox.IsVisible) DescriptionBox.Focus();
        else FocusField();
        e.Handled = true;
    }

    private void OnEditDescriptionClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (DescriptionBox.IsVisible)
        {
            DescriptionBox.Focus();
            DescriptionBox.CaretIndex = DescriptionBox.Text.Length;
        }
        else StartDescriptionButton.Focus();
    }, DispatcherPriority.Input);

    private void FocusField()
    {
        if (HideBox.IsVisible) HideBox.Focus();
        else if (StopBox.IsVisible) StopBox.Focus();
        else if (DescriptionBox.IsVisible) DescriptionBox.Focus();
        else if (StartDescriptionButton.IsVisible) StartDescriptionButton.Focus();
        else ObjectList.Focus();
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
