using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;
using PbiQuality.App.Views.Controls;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: the list selection (virtualized, so it cannot be bound), the keyboard focus and screen reader notices.</summary>
public partial class MeasureDetailsPage : Page
{
    public MeasureDetailsPage()
    {
        InitializeComponent();
        _ = new SelectAllBox(SelectAll, MeasureList, OnSelected);
    }

    private void OnSelected()
    {
        if (Root.DataContext is not MeasureDetailsViewModel vm) return;
        vm.SetSelection(MeasureList.SelectedItems.OfType<DetailsItem>().ToList());
        Dispatcher.BeginInvoke(vm.DropStaleRows, DispatcherPriority.Input); // the list cannot lose rows while it reports the selection
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (Root.DataContext is MeasureDetailsViewModel { IsWithoutDescriptionFilter: true } && DescriptionBox.IsVisible) DescriptionBox.Focus();
        else FocusField();
        e.Handled = true;
    }

    /// <summary>The button just used may disappear: the focus goes to the field it changed.</summary>
    private void OnChoiceButtonClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(FocusField, DispatcherPriority.Input);

    private void OnDiscardClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() => MeasureList.Focus(), DispatcherPriority.Input);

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
        if (FormatField.Find<FormatField>(GroupsList) is { } field) field.FocusList();
        else if (StartFormatButton.IsVisible) StartFormatButton.Focus();
        else if (StartDescriptionButton.IsVisible) StartDescriptionButton.Focus();
        else if (DescriptionBox.IsVisible) DescriptionBox.Focus();
        else MeasureList.Focus();
    }

    /// <summary>The button just used may be off now: the focus goes back to the folder.</summary>
    private void OnFolderButtonClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (FolderBox.IsVisible) FolderBox.Focus();
        else MeasureList.Focus(); // the measure left the list
    }, DispatcherPriority.Input);

    private void OnFolderKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Root.DataContext is not MeasureDetailsViewModel vm || !vm.MoveToFolderCommand.CanExecute(null)) return;
        FolderBox.IsDropDownOpen = false;
        vm.MoveToFolderCommand.Execute(null);
        e.Handled = true;
    }

    private void OnFieldKeyDown(object sender, KeyEventArgs e) => FormatField.OpenWithArrows(sender, e);
    private void OnFieldWheel(object sender, MouseWheelEventArgs e) => FormatField.LetScroll(sender, e);

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
