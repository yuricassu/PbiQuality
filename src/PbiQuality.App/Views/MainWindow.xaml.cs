using System.ComponentModel;
using System.Windows.Threading;
using PbiQuality.Analysis.Overview;
using PbiQuality.App.ViewModels;
using PbiQuality.App.Views.Controls;
using PbiQuality.App.Views.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace PbiQuality.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;
    private bool _navigated;

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        SystemThemeWatcher.Watch(this);
        RootNavigation.SetPageProviderService(new PageProvider(vm));

        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.NavigateRequested += area => RootNavigation.Navigate(PageFor(area));
        vm.FormatPageRequested += () => RootNavigation.Navigate(typeof(FormatPage));
        vm.DetailsPageRequested += () => RootNavigation.Navigate(typeof(MeasureDetailsPage));
        vm.ProposalsPageRequested += () => RootNavigation.Navigate(typeof(ProposalsPage));
        vm.StructurePageRequested += () => RootNavigation.Navigate(typeof(StructurePage));
        // Not in the menu: the item of the page the user came from stays marked.
        vm.RestorePageRequested += () => RootNavigation.NavigateWithHierarchy(typeof(RestorePage));
        vm.DeletionPageRequested += () => RootNavigation.NavigateWithHierarchy(typeof(DeleteColumnsPage));
        vm.SheetPageRequested += () => RootNavigation.NavigateWithHierarchy(typeof(SheetPage));
        vm.VersionsPageRequested += then =>
        {
            RootNavigation.Navigate(typeof(VersionsPage));
            Dispatcher.BeginInvoke(then, DispatcherPriority.ContextIdle); // the page is there, and hears where the keyboard goes
        };
        // The pages scroll in the same area, which would keep the height of the last one.
        RootNavigation.Navigated += (_, _) => (FormatField.Find<NavigationViewContentPresenter>(RootNavigation) is { } pages ? FormatField.Find<DynamicScrollViewer>(pages) : null)?.ScrollToTop();
        MiddleScroll.Attach(this);
        SizeChanged += OnSizeChanged;
        RootNavigation.PaneOpened += (_, _) => ShowMenuTitles();
        RootNavigation.PaneClosed += (_, _) => ShowMenuTitles();
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            vm.PropertyChanged -= OnViewModelPropertyChanged;
            vm.Close();
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ShowsProposals)) ShowMenuTitles();
        if (e.PropertyName != nameof(MainViewModel.IsReady) || !_vm.IsReady || _navigated) return;

        // The navigation view was collapsed until now; navigate once it has been laid out.
        _navigated = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => RootNavigation.Navigate(typeof(OverviewPage)));
    }

    public Wpf.Ui.Controls.ContentDialogHost DialogHost => DialogHostControl;

    /// <summary>Something that began in "Versões" ended while the user was in another program, and maybe in another page here.</summary>
    internal void CallToVersions()
    {
        if (_vm.IsReady && RootNavigation.SelectedItem?.TargetPageType != typeof(VersionsPage)) RootNavigation.Navigate(typeof(VersionsPage));
        WindowAttention.Call(this);
    }

    /// <summary>Narrower than this, Windows apps show only the icons of the menu (as Settings does).</summary>
    private const double WideWindow = 1008;

    /// <summary>Only when the window opens or the limit is crossed: in between, the choice of the user stays.</summary>
    private void OnSizeChanged(object sender, System.Windows.SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= WideWindow;
        if (e.PreviousSize.Width == 0 || wide != e.PreviousSize.Width >= WideWindow) RootNavigation.SetCurrentValue(NavigationView.IsPaneOpenProperty, wide);
        ShowMenuTitles();
    }

    /// <summary>Lower than this, the titles would push the last item out of the menu.</summary>
    private const double TallWindow = 776;

    /// <summary>Even without the titles, the items only fit in the lowest window a little closer together.</summary>
    private const double ClosePacked = 700;
    private const double PackedItem = 35;

    /// <summary>"Propostas do Claude" is one more item, and only some of the time: then the limits come sooner.</summary>
    private const double OneMoreItem = 40;
    private const double PackedWithOneMore = 33;

    /// <summary>The titles of the groups do not fit beside the icons, and give way to the items in a low window.</summary>
    private void ShowMenuTitles()
    {
        var more = _vm.ShowsProposals ? OneMoreItem : 0;
        var visible = RootNavigation.IsPaneOpen && ActualHeight >= TallWindow + more;
        foreach (var title in RootNavigation.MenuItems.OfType<NavigationViewItemHeader>())
            title.Visibility = visible ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        // With only the icon on screen, the name comes with the mouse.
        foreach (var item in RootNavigation.MenuItems.OfType<NavigationViewItem>().Concat(RootNavigation.FooterMenuItems.OfType<NavigationViewItem>()))
        {
            item.ToolTip = RootNavigation.IsPaneOpen ? null : item.Content;
            item.Height = ActualHeight >= ClosePacked + more ? double.NaN : more > 0 ? PackedWithOneMore : PackedItem;
        }
    }

    private void OnWindowNews(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBlock text) LiveText.Announce(text);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_vm.IsWriting)
        {
            // Closing mid-write would leave the user unsure of what was saved; the write takes seconds.
            e.Cancel = true;
            System.Windows.MessageBox.Show(this, "Espere a gravação no Power BI terminar.", "PbiQuality",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        if (WaitsForVersions())
        {
            e.Cancel = true;
            return;
        }

        if (_vm.CloseQuestion is { } question)
            e.Cancel = System.Windows.MessageBox.Show(this, question, "PbiQuality", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes;
    }

    /// <summary>Keeping, sending or bringing a version cannot be cut in the middle: tells the user, and says whether it is so.</summary>
    internal bool WaitsForVersions()
    {
        if (_vm.Versions?.IsWorking != true) return false;
        System.Windows.MessageBox.Show(this, "A página Versões ainda está trabalhando. Espere terminar ou use Cancelar.", "PbiQuality",
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        return true;
    }

    private static Type PageFor(ObservationArea area) => area switch
    {
        ObservationArea.Tables => typeof(TablesPage),
        ObservationArea.Measures => typeof(MeasuresPage),
        ObservationArea.Relationships => typeof(RelationshipsPage),
        ObservationArea.Usage => typeof(UnusedPage),
        ObservationArea.Queries => typeof(QueriesPage),
        ObservationArea.Rules => typeof(RulesPage),
        _ => typeof(OverviewPage),
    };
}
