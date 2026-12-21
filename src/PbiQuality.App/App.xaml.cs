using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.App.Views;
using PbiQuality.Core;
using Wpf.Ui.Appearance;

namespace PbiQuality.App;

/// <summary>
/// Power BI Desktop launches the exe with "%server%" "%database%" (External Tools);
/// without arguments (double click) the app looks for an open Power BI Desktop.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        ApplicationThemeManager.Changed += (theme, _) => ApplyReadableText(theme);
        ApplicationThemeManager.ApplySystemTheme();
        ApplyReadableText(ApplicationThemeManager.GetAppTheme());

        var confirm = new ConfirmationService();
        var vm = new MainViewModel(new ModelService(), new SnapshotStore(), text => Clipboard.SetText(text), new ReportService(), new UserFiles(),
            new BackupStore(), confirm, new QualityReportStore(), new IgnoreStore(), new Narrator(), new HistoryStore(), new ReportListStore(), new StorageService());
        var window = new MainWindow(vm);
        confirm.SetHost(window.DialogHost);
        MainWindow = window;
        window.Show();

        ToolArguments? args = null;
        string? argsError = null;
        if (e.Args.Length > 0 && !ToolArguments.TryParse(e.Args, out args, out argsError))
            args = null;

        _ = argsError is null ? vm.StartAsync(args) : vm.ShowStartupErrorAsync(argsError);
    }

    /// <summary>The secondary text of the light theme has a contrast of 3.2:1; #5D5D5D, as in the HTML report, is above the 4.5:1 of WCAG AA.</summary>
    private void ApplyReadableText(ApplicationTheme theme)
    {
        const string key = "TextFillColorSecondaryBrush";
        if (theme != ApplicationTheme.Light)
        {
            Resources.Remove(key); // back to the one of the theme
            return;
        }
        var brush = new SolidColorBrush(Color.FromRgb(0x5D, 0x5D, 0x5D));
        brush.Freeze();
        Resources[key] = brush;
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"Ocorreu um erro inesperado. Nada foi alterado no Power BI.\n\n{e.Exception.GetType().Name}: {e.Exception.Message}",
            "PbiQuality",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
