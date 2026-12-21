using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: the column headers order the list through the view model, so the copy and the CSV follow; and the keyboard focus.</summary>
public partial class UnusedPage : Page
{
    private ReportsViewModel? _reports;

    public UnusedPage()
    {
        InitializeComponent();
        // The page is kept, but the view model changes with each reading of the model.
        Loaded += (_, _) => Follow((Root.DataContext as UsageViewModel)?.Reports);
        Unloaded += (_, _) => Follow(null);
        Root.DataContextChanged += (_, _) => { if (IsLoaded) Follow((Root.DataContext as UsageViewModel)?.Reports); };
    }

    private void Follow(ReportsViewModel? reports)
    {
        if (_reports is not null) _reports.FocusRequested -= OnFocusRequested;
        _reports = reports;
        if (_reports is not null) _reports.FocusRequested += OnFocusRequested;
    }

    /// <summary>The button just used may be gone: the focus goes to the row that took its place, or to what is left.</summary>
    private void OnFocusRequested(ReportListChange change, int row) => Dispatcher.BeginInvoke(() =>
    {
        if (!ReportsExpander.IsVisible) ChooseButton.Focus(); // the last one was removed
        else if (!ReportsExpander.IsExpanded) ReportsExpander.Focus();
        else if (change == ReportListChange.Added) AddReportButton.Focus(); // more than one may be added in a row
        else
        {
            ReportItems.UpdateLayout();
            if (ReportItems.ItemContainerGenerator.ContainerFromIndex(Math.Min(row, ReportItems.Items.Count - 1)) is { } next && ButtonOf(next, onlyRemove: change != ReportListChange.Shown) is { } button)
                button.Focus();
            else AddReportButton.Focus();
        }
    }, DispatcherPriority.Input);

    /// <summary>Of a row: the one that removes it, or the first one, which solves its problem.</summary>
    private static Button? ButtonOf(DependencyObject parent, bool onlyRemove)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child is Button { IsVisible: true } button && (!onlyRemove || button.Tag is "Remove") ? button : ButtonOf(child, onlyRemove)) is { } found) return found;
        }
        return null;
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }

    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (Root.DataContext is UsageViewModel vm && Enum.TryParse<UnusedOrder>(e.Column.SortMemberPath, out var order)) vm.OrderBy(order);
    }

    /// <summary>The grid clears the arrows with each new list.</summary>
    private void OnItemsUpdated(object? sender, DataTransferEventArgs e)
    {
        if (Root.DataContext is not UsageViewModel vm) return;
        foreach (var column in UnusedGrid.Columns)
            column.SortDirection = column.SortMemberPath != vm.Order.ToString() ? null
                : vm.IsDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
    }
}
