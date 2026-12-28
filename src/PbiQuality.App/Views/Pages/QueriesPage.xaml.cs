using System.Windows.Controls;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: what is in sight and where the keyboard goes when a link opens a query.</summary>
public partial class QueriesPage : Page
{
    private QueriesViewModel? _queries;

    public QueriesPage()
    {
        InitializeComponent();
        // The page is kept, but the view model changes with each reading of the model.
        Loaded += (_, _) => Follow(Root.DataContext as QueriesViewModel);
        Unloaded += (_, _) => Follow(null);
        Root.DataContextChanged += (_, _) => { if (IsLoaded) Follow(Root.DataContext as QueriesViewModel); };
    }

    private void Follow(QueriesViewModel? queries)
    {
        if (_queries is not null) _queries.Shown -= FocusSelected;
        _queries = queries;
        if (_queries is null) return;
        _queries.Shown += FocusSelected;
        FocusSelected(); // a link of another page
    }

    private void FocusSelected()
    {
        if (_queries?.TakeFocus() != true) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (QueryList.SelectedItem is not { } query) return;
            QueryList.ScrollIntoView(query);
            QueryList.UpdateLayout();
            if (QueryList.ItemContainerGenerator.ContainerFromItem(query) is ListViewItem row) row.Focus();
            else QueryList.Focus();
        }, DispatcherPriority.Input);
    }

    /// <summary>The selected query can be out of sight: after a search, or in a long list.</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (QueryList.SelectedItem is not { } query) return;
        Detail.ScrollToTop();
        Dispatcher.BeginInvoke(() => QueryList.ScrollIntoView(query));
    }
}
