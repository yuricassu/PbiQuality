using System.Reflection;
using System.Windows;
using System.Windows.Controls;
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
