using System.Windows;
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

        ApplicationThemeManager.ApplySystemTheme();

        var confirm = new ConfirmationService();
        var vm = new MainViewModel(new ModelService(), new SnapshotStore(), text => Clipboard.SetText(text), new ReportService(), new UserFiles(),
            new BackupStore(), confirm, new QualityReportStore());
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
