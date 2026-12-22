using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;
using PbiQuality.App.Views.Controls;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: the list selection (virtualized, so it cannot be bound), the keyboard focus and screen reader notices.</summary>
public partial class StructurePage : Page
{
    public StructurePage()
    {
        InitializeComponent();
        _ = new SelectAllBox(SelectAll, ObjectList, OnSelected);
    }

    private void OnSelected()
    {
        if (Root.DataContext is not StructureViewModel vm) return;
        vm.SetSelection(ObjectList.SelectedItems.OfType<StructureItem>().ToList());
        Dispatcher.BeginInvoke(vm.DropStaleRows, DispatcherPriority.Input); // the list cannot lose rows while it reports the selection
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

    /// <summary>The button just used disappears: the focus goes to what took its place.</summary>
    private void OnFormatButtonClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (FormatField.Find<FormatField>(GroupsList) is { } field) field.FocusList();
        else if (StartFormatButton.IsVisible) StartFormatButton.Focus();
        else ObjectList.Focus();
    }, DispatcherPriority.Input);

    private void FocusField()
    {
        if (HideBox.IsVisible) HideBox.Focus();
        else if (StopBox.IsVisible) StopBox.Focus();
        else if (StartFormatButton.IsVisible) StartFormatButton.Focus();
        else if (DescriptionBox.IsVisible) DescriptionBox.Focus();
        else if (StartDescriptionButton.IsVisible) StartDescriptionButton.Focus();
        else ObjectList.Focus();
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
