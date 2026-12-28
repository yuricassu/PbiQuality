using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;
using Wpf.Ui.Controls;

namespace PbiQuality.App.Views;

/// <summary>Installs, updates or removes the tool. What it shows comes whole from <see cref="InstallViewModel.Screen"/>.</summary>
public partial class InstallWindow : FluentWindow
{
    private readonly InstallViewModel _vm;

    public InstallWindow(InstallViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        vm.CloseRequested += Close;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += async (_, _) => await vm.StartAsync();
    }

    /// <summary>In the middle of a copy the answer is not known yet; it takes seconds.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.Screen.IsBusy) e.Cancel = true;
        base.OnClosing(e);
    }

    /// <summary>A new screen takes the focus to the button that changes nothing by surprise.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(InstallViewModel.Screen) || _vm.Screen.IsBusy) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (_vm.Screen.IsPrimarySafe ? PrimaryButton : SecondaryButton).Focus());
    }

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBlock text) LiveText.Announce(text);
    }
}
