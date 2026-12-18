using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: the list selection (virtualized, so it cannot be bound), the keyboard focus and screen reader notices.</summary>
public partial class MeasureDetailsPage : Page
{
    private string? _announced;
    private bool _updatingSelectAll;

    public MeasureDetailsPage()
    {
        InitializeComponent();
        ((INotifyCollectionChanged)MeasureList.Items).CollectionChanged += (_, _) => UpdateSelectAll();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        (Root.DataContext as MeasureDetailsViewModel)?.SetSelection(MeasureList.SelectedItems.OfType<DetailsItem>().ToList());
        UpdateSelectAll();
    }

    /// <summary>Checked and Unchecked rather than Click: a screen reader toggles the box without clicking it.</summary>
    private void OnSelectAllToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingSelectAll) return;
        if (MeasureList.SelectedItems.Count == MeasureList.Items.Count) MeasureList.UnselectAll();
        else MeasureList.SelectAll();
        UpdateSelectAll();
    }

    private void UpdateSelectAll()
    {
        _updatingSelectAll = true;
        SelectAll.IsChecked = MeasureList.SelectedItems.Count == 0 ? false
            : MeasureList.SelectedItems.Count == MeasureList.Items.Count ? true
            : null;
        _updatingSelectAll = false;
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        FocusField();
        e.Handled = true;
    }

    /// <summary>The button just used may disappear: the focus goes to the field it changed.</summary>
    private void OnChoiceButtonClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(FocusField, DispatcherPriority.Input);

    private void OnDiscardClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() => MeasureList.Focus(), DispatcherPriority.Input);

    private void FocusField()
    {
        if (Find<ComboBox>(GroupsList) is { } field) field.Focus();
        else MeasureList.Focus();
    }

    /// <summary>Arrows open the closed field instead of replacing every choice at once.</summary>
    private void OnFieldKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || sender is not ComboBox { IsDropDownOpen: false } box) return;
        box.IsDropDownOpen = true;
        e.Handled = true;
    }

    /// <summary>The wheel scrolls the panel instead of silently changing the format of a closed field.</summary>
    private void OnFieldWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox { IsDropDownOpen: false } box) return;
        e.Handled = true;
        (VisualTreeHelper.GetParent(box) as UIElement)?.RaiseEvent(
            new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = box });
    }

    /// <summary>WPF does not announce live regions by itself. The binding also updates when the text is the same.</summary>
    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is not TextBlock text || text.Text == _announced) return;
        _announced = text.Text;
        if (_announced.Length > 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as T ?? Find<T>(child)) is { } found) return found;
        }
        return null;
    }
}
