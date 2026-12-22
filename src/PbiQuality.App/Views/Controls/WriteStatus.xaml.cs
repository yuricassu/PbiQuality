using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;

namespace PbiQuality.App.Views.Controls;

/// <summary>What every page that writes shows above its list: the last writes with their Desfazer, lost drafts and the error.</summary>
public partial class WriteStatus : UserControl
{
    public WriteStatus()
    {
        InitializeComponent();
        // In a low window the page may be scrolled: what a write gave must not appear out of sight.
        DataContextChanged += (_, e) => { if (e.NewValue is WritePageViewModel { HasLastWrite: true }) ShowTop(); };
        ErrorPanel.IsVisibleChanged += (_, e) => { if (e.NewValue is true) ShowTop(); };
    }

    private void ShowTop() => Dispatcher.BeginInvoke(() =>
    {
        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollViewer viewer) continue;
            viewer.ScrollToTop();
            return;
        }
    }, DispatcherPriority.Loaded);
}
