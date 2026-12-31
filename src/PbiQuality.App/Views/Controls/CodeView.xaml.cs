using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Controls;

/// <summary>The code of two versions. View-only concerns: what is in sight, and where the keyboard is.</summary>
public partial class CodeView : UserControl
{
    private CodeViewModel? _code;

    public CodeView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(IsLoaded ? DataContext as CodeViewModel : null);
        Loaded += (_, _) => Follow(DataContext as CodeViewModel);
        Unloaded += (_, _) => Follow(null);
        // Read while the summary was on the screen.
        LineList.IsVisibleChanged += (_, e) => { if (e.NewValue is true && _wanted is null && _code?.Row is { } row) OnRowWanted(row, false); };
    }

    private void Follow(CodeViewModel? code)
    {
        if (_code is not null) _code.RowWanted -= OnRowWanted;
        _code = code;
        if (_code is null) return;
        _code.RowWanted += OnRowWanted;
        if (_code.Row is { } row) OnRowWanted(row, false);
    }

    /// <summary>After the lines are on the screen; some lines above it stay in sight.</summary>
    private void OnRowWanted(CodeRow row, bool takesKeyboard)
    {
        // Only the last one counts: a key held down asks faster than the lines are drawn.
        var isWaiting = _wanted is not null;
        _wanted = (row, takesKeyboard);
        if (!isWaiting) Dispatcher.BeginInvoke(ShowWanted, DispatcherPriority.Input);
    }

    private (CodeRow Row, bool TakesKeyboard)? _wanted;

    private void ShowWanted()
    {
        var (row, takesKeyboard) = _wanted!.Value;
        _wanted = null;
        if (!LineList.IsVisible || _code?.Rows is not { } rows) return;
        var at = 0;
        while (at < rows.Count && !ReferenceEquals(rows[at], row)) at++;
        if (at == rows.Count) return; // another file by now
        LineList.ScrollIntoView(rows[^1]);
        LineList.UpdateLayout();
        LineList.ScrollIntoView(rows[Math.Max(0, at - 3)]);
        LineList.UpdateLayout();
        LineList.ScrollIntoView(row);
        LineList.UpdateLayout();
        if (takesKeyboard) (LineList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private void OnFileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FileList.SelectedItem is { } file) Dispatcher.BeginInvoke(() => FileList.ScrollIntoView(file));
    }

    private void OnLineKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space) || e.IsRepeat) return;
        e.Handled = Unfold(sender);
    }

    private void OnLineClick(object sender, MouseButtonEventArgs e) => e.Handled = Unfold(sender);

    private bool Unfold(object line)
    {
        if ((line as FrameworkElement)?.DataContext is not CodeRow { IsFold: true } fold) return false;
        _code?.UnfoldCommand.Execute(fold);
        return true;
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock text) LiveText.Announce(text);
    }
}
