using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: where the keyboard goes when the page changes, and DAX side by side when there is room.</summary>
public partial class VersionsPage : Page
{
    private const double SideBySide = 640;
    private VersionsViewModel? _versions;

    public VersionsPage()
    {
        InitializeComponent();
        DifferenceDetail.Tag = 1;
        // The page is kept, but another file has another view model.
        Loaded += (_, _) => Follow(Root.DataContext as VersionsViewModel);
        Unloaded += (_, _) => Follow(null);
        Root.DataContextChanged += (_, _) => { if (IsLoaded) Follow(Root.DataContext as VersionsViewModel); };
    }

    private void Follow(VersionsViewModel? versions)
    {
        if (_versions is not null)
        {
            _versions.SavingStarted -= FocusComment;
            _versions.ComparisonShown -= FocusComparison;
            _versions.ReturnedToList -= FocusList;
        }
        _versions = versions;
        if (_versions is null) return;
        _versions.SavingStarted += FocusComment;
        _versions.ComparisonShown += FocusComparison;
        _versions.ReturnedToList += FocusList;
        if (!_versions.IsWorking) _ = _versions.LoadAsync(); // never throws: a failure shows on the page
    }

    private void FocusComment() => Later(() => CommentBox.Focus());
    private void FocusComparison() => Later(() => BackButton.Focus());

    private void FocusList() => Later(() =>
    {
        if (VersionList.SelectedItem is not { } version)
        {
            KeepButton.Focus();
            return;
        }
        VersionList.ScrollIntoView(version);
        VersionList.UpdateLayout();
        if (VersionList.ItemContainerGenerator.ContainerFromItem(version) is ListViewItem row) row.Focus();
    });

    /// <summary>What takes the focus was just made visible.</summary>
    private void Later(Action focus) => Dispatcher.BeginInvoke(focus, DispatcherPriority.Input);

    private void OnDifferenceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DifferenceList.SelectedItem is not { } difference) return;
        DifferenceDetail.ScrollToTop();
        Dispatcher.BeginInvoke(() => DifferenceList.ScrollIntoView(difference));
    }

    private void OnDetailSizeChanged(object sender, SizeChangedEventArgs e) => DifferenceDetail.Tag = e.NewSize.Width >= SideBySide ? 2 : 1;

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
