using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: the selection of objects (virtualized, so it cannot be bound), the keyboard focus and the wheel.</summary>
public partial class RulesPage : Page
{
    private RulesViewModel? _rules;
    private bool _isRestoringSelection;

    public RulesPage()
    {
        InitializeComponent();
        // The page is kept, but the view model changes with each reading of the model.
        Loaded += (_, _) => Follow(Root.DataContext as RulesViewModel);
        Unloaded += (_, _) => Follow(null);
        Root.DataContextChanged += (_, _) => { if (IsLoaded) Follow(Root.DataContext as RulesViewModel); };
    }

    private void Follow(RulesViewModel? rules)
    {
        if (_rules is not null)
        {
            _rules.IgnoredListRequested -= ShowIgnoredList;
            _rules.IgnoreEnded -= OnIgnoreEnded;
            _rules.ResolvedListRequested -= ShowResolvedList;
            _rules.SelectionRestored -= RestoreSelection;
        }
        _rules = rules;
        if (_rules is not null)
        {
            _rules.IgnoredListRequested += ShowIgnoredList;
            _rules.IgnoreEnded += OnIgnoreEnded;
            _rules.ResolvedListRequested += ShowResolvedList;
            if (_rules.IsResolvedRequested) ShowResolvedList(); // asked for on another page
            _rules.SelectionRestored += RestoreSelection;
            RestoreSelection(_rules.Selection); // new results may have come while the page was not on screen
        }
    }

    private void ShowIgnoredList() => Dispatcher.BeginInvoke(() =>
    {
        IgnoredExpander.BringIntoView();
        IgnoredExpander.Focus();
    }, DispatcherPriority.Input);

    private void ShowResolvedList()
    {
        _rules?.ResolvedListShown();
        Dispatcher.BeginInvoke(() =>
        {
            ResolvedExpander.BringIntoView();
            ResolvedExpander.Focus();
        }, DispatcherPriority.Input);
    }

    private void OnObjectSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isRestoringSelection) (Root.DataContext as RulesViewModel)?.SetSelection(ObjectList.SelectedItems.OfType<FindingRow>());
    }

    /// <summary>The view model already knows the selection: only the list has to show it.</summary>
    private void RestoreSelection(IReadOnlyList<FindingRow> rows)
    {
        _isRestoringSelection = true;
        try
        {
            if (rows.Count > 0 && rows.Count == ObjectList.Items.Count) ObjectList.SelectAll(); // there may be thousands
            else
            {
                ObjectList.UnselectAll();
                foreach (var row in rows) ObjectList.SelectedItems.Add(row);
            }
        }
        finally
        {
            _isRestoringSelection = false;
        }
    }

    /// <summary>The button just used may be gone or disabled: puts the focus, and the page, where the result is.</summary>
    private void OnIgnoreEnded(IgnoreOutcome outcome, int row) => Dispatcher.BeginInvoke(() =>
    {
        switch (outcome)
        {
            case IgnoreOutcome.Ignored:
                UndoIgnoreButton.Focus();
                IgnoreNoticeCard.BringIntoView();
                break;
            case IgnoreOutcome.Restored: // stays there: more than one may be restored in a row
                IgnoredList.UpdateLayout();
                if (IgnoredList.ItemContainerGenerator.ContainerFromIndex(Math.Min(row, IgnoredList.Items.Count - 1)) is { } next
                    && Find<Button>(next) is { } button) button.Focus();
                else FocusRules();
                break;
            case IgnoreOutcome.Failed when ReasonBox.IsVisible:
                ConfirmIgnoreButton.Focus();
                break;
            case IgnoreOutcome.Failed:
                FocusRules();
                TopErrorCard.BringIntoView();
                break;
            default:
                FocusRules();
                IgnoreNoticeCard.BringIntoView();
                break;
        }
    }, DispatcherPriority.Input);

    private void FocusRules()
    {
        if (RuleList.ItemContainerGenerator.ContainerFromItem(RuleList.SelectedItem) is ListViewItem item) item.Focus();
        else RuleList.Focus();
    }

    /// <summary>The focus enters the field with the question, and does not get lost when it is cancelled.</summary>
    private void OnReasonPanelVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) Dispatcher.BeginInvoke(() =>
        {
            ReasonBox.Focus();
            ((FrameworkElement)sender).BringIntoView(); // the buttons too, not only the field
        }, DispatcherPriority.Input);
        else if (IsVisible && ((UIElement)sender).IsKeyboardFocusWithin)
            Dispatcher.BeginInvoke(() =>
            {
                if (IgnoreButton is { IsVisible: true, IsEnabled: true }) IgnoreButton.Focus();
                else if (ObjectList.IsVisible) ObjectList.Focus();
            }, DispatcherPriority.Input);
    }

    private void OnReasonKeyDown(object sender, KeyEventArgs e)
    {
        if (Root.DataContext is not RulesViewModel rules) return;
        if (e.Key != Key.Enter) return;
        if (rules.ConfirmIgnoreCommand.CanExecute(null)) rules.ConfirmIgnoreCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>Esc cancels from the field and also from its buttons.</summary>
    private void OnReasonPanelKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Root.DataContext is not RulesViewModel rules) return;
        if (rules.CancelIgnoreCommand.CanExecute(null)) rules.CancelIgnoreCommand.Execute(null);
        e.Handled = true;
    }

    private void OnSuggestionClick(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        ReasonBox.Focus();
        ReasonBox.CaretIndex = ReasonBox.Text.Length;
    }, DispatcherPriority.Input);

    /// <summary>At the end of an inner list, the wheel goes on scrolling the page.</summary>
    private void OnInnerListWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not UIElement list || Find<ScrollViewer>(list) is not { } scroll) return;
        var atEnd = e.Delta > 0 ? scroll.VerticalOffset <= 0 : scroll.VerticalOffset >= scroll.ScrollableHeight;
        if (!atEnd) return;
        e.Handled = true;
        (VisualTreeHelper.GetParent(list) as UIElement)?.RaiseEvent(
            new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = list });
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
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
