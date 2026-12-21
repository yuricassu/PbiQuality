using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PbiQuality.App.ViewModels;
using Wpf.Ui.Appearance;

namespace PbiQuality.App.Views.Pages;

public partial class SettingsPage : Page
{
    private bool _initializing = true;

    public SettingsPage()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";
        VersionText.Text = $"PbiQuality {version}";

        ThemeSystem.IsChecked = true;
        _initializing = false;

        // Narrator can also be turned on or off outside the app; only checked while the page is open.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => RefreshNarrator();
        Loaded += (_, _) => { RefreshNarrator(); timer.Start(); };
        Unloaded += (_, _) => timer.Stop();
    }

    private void RefreshNarrator() => (DataContext as MainViewModel)?.Narrator?.Refresh();

    private void OnLiveTextUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBlock text) LiveText.Announce(text);
    }

    private void OnThemeChecked(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        var window = Window.GetWindow(this);
        if (sender == ThemeSystem)
        {
            ApplicationThemeManager.ApplySystemTheme();
            if (window is not null) SystemThemeWatcher.Watch(window);
            return;
        }

        // A manual choice must not be undone when Windows switches its theme.
        if (window is not null) SystemThemeWatcher.UnWatch(window);
        ApplicationThemeManager.Apply(sender == ThemeLight ? ApplicationTheme.Light : ApplicationTheme.Dark);
    }
}
