using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;
using PbiQuality.App.Views.Controls;

namespace PbiQuality.App.Views.Pages;

/// <summary>View-only concerns: where the keyboard goes when something ends, what a screen reader says and that what comes does not move the list.</summary>
public partial class ProposalsPage : Page
{
    private ProposalsViewModel? _proposals;
    private ProposalFocus? _focusWanted;
    private readonly List<string> _news = [];
    private ProposalRow? _anchor;
    private double _anchorTop;

    public ProposalsPage()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        LostKeyboardFocus += OnLostKeyboardFocus;
        Loaded += (_, _) => Follow(Root.DataContext as ProposalsViewModel);
        Unloaded += (_, _) => Follow(null);
        Root.DataContextChanged += (_, _) => { if (IsLoaded) Follow(Root.DataContext as ProposalsViewModel); };
        // While the window reads the model again, after a write, the page is there and not visible.
        IsVisibleChanged += (_, _) =>
        {
            Later(WhatWaited);
            Dispatcher.BeginInvoke(TellNews, DispatcherPriority.Background);
        };
    }

    private void Follow(ProposalsViewModel? proposals)
    {
        if (_proposals is not null)
        {
            _proposals.FocusRequested -= OnFocusRequested;
            _proposals.Rows.CollectionChanged -= OnRowsChanging;
            _proposals.PropertyChanged -= OnChanged;
            (DataContext as MainViewModel)?.OnClaudePageShown(false);
        }
        (_proposals, _focusWanted) = (proposals, null);
        _news.Clear(); // of what was on the screen before
        if (_proposals is null) return;
        _proposals.FocusRequested += OnFocusRequested;
        _proposals.Rows.CollectionChanged += OnRowsChanging;
        _proposals.PropertyChanged += OnChanged;
        (DataContext as MainViewModel)?.OnClaudePageShown(true);
    }

    /// <summary>Only the last one asked for counts, and only when it can be seen.</summary>
    private void OnFocusRequested(ProposalFocus target)
    {
        _focusWanted = target;
        Later(WhatWaited);
    }

    private void WhatWaited()
    {
        if (!IsVisible || _proposals?.IsOpen != true) return;
        if (_focusWanted is { } target)
        {
            _focusWanted = null;
            FocusNow(target);
        }
    }

    /// <summary>After the focus, which would cut it, and together: the second one would cut the first.</summary>
    private void TellNews()
    {
        if (!IsVisible || _news.Count == 0) return;
        NewsText.Text = string.Join(" ", _news);
        _news.Clear();
        LiveText.Skip(NewsText);
        LiveText.Announce(NewsText);
    }

    private void FocusNow(ProposalFocus target)
    {
        UIElement? element = target switch
        {
            ProposalFocus.Detail => DetailBody,
            ProposalFocus.Write => WriteButton,
            ProposalFocus.WriteMarked => WriteMarkedButton,
            ProposalFocus.Undo => UndoButton,
            _ => null,
        };
        if (target == ProposalFocus.Detail) DetailBody.ScrollToTop();
        if (element is { IsVisible: true, IsEnabled: true } && element.Focus()) return;
        if (_proposals?.HasRows != true)
        {
            if (!UndoButton.IsVisible || !UndoButton.Focus()) EmptyState.Focus();
            return;
        }
        if (ProposalList.SelectedItem is { } open)
        {
            ProposalList.UpdateLayout();
            if (ProposalList.ItemContainerGenerator.ContainerFromItem(open) is ListViewItem row && row.Focus()) return;
        }
        ProposalList.Focus();
    }

    /// <summary>
    /// What had the focus went away or was turned off because of something that came from Claude, and not of what the user did: WPF would leave the keyboard
    /// outside of the page. It goes to what there is to read, where Enter does nothing.
    /// </summary>
    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.OldFocus is not UIElement old || old is { IsEnabled: true, IsVisible: true } || !IsVisible || _proposals is not { IsBusy: false, IsOpen: true }) return;
        Later(() =>
        {
            if (!IsVisible || IsKeyboardFocusWithin || _focusWanted is not null || _proposals is not { IsBusy: false, IsOpen: true }) return;
            if (!DetailBody.IsVisible || !DetailBody.Focus()) FocusNow(ProposalFocus.Row);
        });
    }

    /// <summary>Enter goes to what there is to read, and never writes.</summary>
    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !DetailBody.IsVisible) return;
        DetailBody.Focus();
        e.Handled = true;
    }

    /// <summary>Enter held down is one Enter: it must not go through the button that opens a question and the ones that answer it.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e) => e.Handled = e is { Key: Key.Enter or Key.Space, IsRepeat: true };

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProposalList.SelectedItem is not { } open) return;
        DetailBody.ScrollToTop();
        Dispatcher.BeginInvoke(() => ProposalList.ScrollIntoView(open));
    }

    /// <summary>
    /// A proposal that changes a number goes above the texts. The open row stays where it is, or the first one in sight, so that what the user is looking at
    /// does not go away.
    /// </summary>
    private void OnRowsChanging(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_anchor is not null || FormatField.Find<ScrollViewer>(ProposalList) is not { } viewer) return;
        // The layout was not made again yet: this is where they were.
        foreach (var row in _proposals!.Rows.Prepend(_proposals.Selected))
        {
            if (row is null || e.NewItems?.Contains(row) == true || TopOf(row, viewer) is not { } top || top < 0 || top >= viewer.ViewportHeight) continue;
            (_anchor, _anchorTop) = (row, top);
            break;
        }
        if (_anchor is null) return;
        Dispatcher.BeginInvoke(() =>
        {
            ProposalList.UpdateLayout();
            if (_anchor is { } row && TopOf(row, viewer) is { } top) viewer.ScrollToVerticalOffset(viewer.VerticalOffset + top - _anchorTop);
            _anchor = null;
        }, DispatcherPriority.Render);
    }

    private double? TopOf(ProposalRow row, ScrollViewer viewer) =>
        ProposalList.ItemContainerGenerator.ContainerFromItem(row) is ListViewItem { IsArrangeValid: true } container && container.IsDescendantOf(viewer)
            ? container.TranslatePoint(default, viewer).Y : null;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProposalsViewModel.Notice)) TechnicalDetail.IsChecked = false;
        if (e.PropertyName != nameof(ProposalsViewModel.News) || _proposals is not { News: { Length: > 0 } text }) return;
        _news.Add(text);
        Dispatcher.BeginInvoke(TellNews, DispatcherPriority.Background);
    }

    private void OnSplitKeyDown(object sender, KeyEventArgs e) => FormatField.OpenWithArrows(sender, e);
    private void OnSplitWheel(object sender, MouseWheelEventArgs e) => FormatField.LetScroll(sender, e);

    /// <summary>What takes the focus was just made visible.</summary>
    private void Later(Action action) => Dispatcher.BeginInvoke(action, DispatcherPriority.Input);
}
