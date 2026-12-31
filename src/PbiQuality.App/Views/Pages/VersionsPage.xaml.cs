using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;
using PbiQuality.App.Views.Controls;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: where the keyboard goes when the page changes.</summary>
public partial class VersionsPage : Page
{
    private VersionsViewModel? _versions;
    private SharingFocus? _focusWanted;

    public VersionsPage()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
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
            _versions.ReturnedToPicker -= FocusPicker;
            if (_versions.Sharing is { } old) old.FocusRequested -= FocusSharing;
        }
        (_versions, _focusWanted) = (versions, null);
        if (_versions is null) return;
        _versions.SavingStarted += FocusComment;
        _versions.ComparisonShown += FocusComparison;
        _versions.ReturnedToList += FocusList;
        _versions.ReturnedToPicker += FocusPicker;
        if (_versions.Sharing is { } sharing) sharing.FocusRequested += FocusSharing;
        if (!_versions.IsWorking) _ = _versions.OpenAsync(); // never throws: a failure shows on the page
    }

    private void FocusComment() => Later(() => CommentBox.Focus());
    private void FocusComparison() => Later(() => BackButton.Focus());

    private void FocusPicker() => Later(() => { if (!CompareButton.Focus()) FocusList(); });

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

    /// <summary>Only the last one asked for counts: some work ends as soon as it starts.</summary>
    private void FocusSharing(SharingFocus target)
    {
        _focusWanted = target;
        Later(() =>
        {
            if (_focusWanted != target) return;
            _focusWanted = null;
            FocusNow(target);
        });
    }

    private void FocusNow(SharingFocus target)
    {
        var element = target switch
        {
            SharingFocus.CancelWork => CancelButton,
            SharingFocus.Remedy => StatusButton,
            SharingFocus.Send => SendButton,
            SharingFocus.Bring => BringButton,
            SharingFocus.WhatIsOpen => CommentBox.IsVisible ? CommentBox : BackButton.IsVisible ? BackButton
                : new[] { SharingFocus.Address, SharingFocus.Folder, SharingFocus.CloseBlock }.Select(ConnectCard.For).FirstOrDefault(e => e is { IsVisible: true }),
            _ => SharingBar.For(target) ?? ConnectCard.For(target) ?? SendCard.For(target),
        };
        // Gone with what was done, such as the button of a version that is not there any more.
        if (element is not { IsVisible: true, IsEnabled: true } || !element.Focus()) FocusList();
    }

    /// <summary>Enter held down is one Enter: it must not go through the button that opened a question and the ones that answer it.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e) => e.Handled = e is { Key: Key.Enter, IsRepeat: true } || (e.Key == Key.F8 && GoToChange(Keyboard.Modifiers));

    /// <summary>From anywhere on the page: the keyboard starts on Voltar.</summary>
    private bool GoToChange(ModifierKeys keys)
    {
        if (_versions?.Comparison is not { ShowsCode: true, Code: { } code } || keys is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        var command = keys == ModifierKeys.Shift ? code.PreviousChangeCommand : code.NextChangeCommand;
        if (command.CanExecute(null)) command.Execute(null);
        return true;
    }

    /// <summary>What takes the focus was just made visible.</summary>
    private void Later(Action focus) => Dispatcher.BeginInvoke(focus, DispatcherPriority.Input);

    private void OnDifferenceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DifferenceList.SelectedItem is not { } difference) return;
        DifferenceDetail.ScrollToTop();
        Dispatcher.BeginInvoke(() => DifferenceList.ScrollIntoView(difference));
    }

    private void OnFieldKeyDown(object sender, KeyEventArgs e) => FormatField.OpenWithArrows(sender, e);
    private void OnFieldWheel(object sender, MouseWheelEventArgs e) => FormatField.LetScroll(sender, e);

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
