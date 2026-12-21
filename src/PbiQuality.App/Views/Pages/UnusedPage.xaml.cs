using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concern: the column headers order the list through the view model, so the copy and the CSV follow.</summary>
public partial class UnusedPage : Page
{
    public UnusedPage() => InitializeComponent();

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
