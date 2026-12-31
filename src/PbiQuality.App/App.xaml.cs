using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PbiQuality.App.Installing;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.App.Views;
using PbiQuality.Core;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;
using Wpf.Ui.Appearance;

namespace PbiQuality.App;

/// <summary>
/// Power BI Desktop launches the exe with "%server%" "%database%" (External Tools);
/// without arguments (double click) the installed app looks for an open Power BI Desktop, and a downloaded one offers to install.
/// </summary>
public partial class App : Application
{
    private readonly InstallPaths _paths = InstallPaths.Default;
    private Installer? _installer;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        ApplicationThemeManager.Changed += (theme, _) => ApplyReadableText(theme);
        ApplicationThemeManager.ApplySystemTheme();
        ApplyReadableText(ApplicationThemeManager.GetAppTheme());

        // A build of the project has its dll beside it; what is installed is always one file.
        var isSingleFile = !File.Exists(Path.Combine(AppContext.BaseDirectory, "PbiQuality.dll"));
        var isInstalled = _paths.IsInstalledExe(Environment.ProcessPath);
        var mode = StartupModes.Of(e.Args, isSingleFile, isInstalled);
        if (mode == StartupMode.Analyze) OpenAnalysis(e.Args, isInstalled);
        else OpenInstaller(mode == StartupMode.Remove);
    }

    private void OpenInstaller(bool isRemoving)
    {
        var vm = new InstallViewModel(TheInstaller(), isRemoving, text => Clipboard.SetText(text));
        var window = new InstallWindow(vm);
        vm.UseRequested += () =>
        {
            OpenAnalysis([], isInstalled: false); // the new window becomes the main one: closing this does not end the program
            window.Close();
        };
        SystemThemeWatcher.Watch(window); // not when it opens over the main one, where the user may have chosen another theme
        MainWindow = window;
        window.Show();
    }

    /// <summary>From Configurações: over the main window, which ends with the program that was removed.</summary>
    private void OpenRemoval(Window owner)
    {
        var vm = new InstallViewModel(TheInstaller(), isRemoving: true, text => Clipboard.SetText(text));
        new InstallWindow(vm) { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
        if (vm.WasRemoved) Shutdown();
    }

    private Installer TheInstaller()
    {
        if (_installer is not null) return _installer;
        using var icon = GetResourceStream(new Uri("/Assets/icon-32.png", UriKind.Relative)).Stream;
        using var bytes = new MemoryStream();
        icon.CopyTo(bytes);
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
        return _installer = new Installer(_paths, Environment.ProcessPath!, version, bytes.ToArray(), new WindowsSteps(), new GitVersions(),
            new ClaudeBridge(_paths, version, () => Assembly.GetExecutingAssembly().GetManifestResourceStream(ClaudeBridge.ResourceName)));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _installer?.FinishOnExit();
        base.OnExit(e);
    }

    private void OpenAnalysis(string[] arguments, bool isInstalled)
    {
        var confirm = new ConfirmationService();
        var reports = new ReportService();
        var (store, keys) = (new VersionStore(), new VersionKeyStore());
        var versions = new VersionServices(new VersionReader(reports, keys), store, confirm, UserFiles.PickEmptyFolder)
        {
            Sharing = new VersionSharing(new GitVersions(), store, store, new RemoteLinkStore(), keys), // git only starts when the user clicks
            Code = new CodeReader(store),
            CallAttention = () => (MainWindow as MainWindow)?.CallToVersions(),
        };
        var claude = ClaudeServices.Create() with { ShowExtension = File.Exists(_paths.ClaudeExtension) && File.Exists(_paths.Bridge) ? () => WindowsSteps.ShowInFolder(_paths.ClaudeExtension) : null };
        var vm = new MainViewModel(new ModelService(), new SnapshotStore(), text => Clipboard.SetText(text), reports, new UserFiles(),
            new BackupStore(), confirm, new QualityReportStore(), new IgnoreStore(), new Narrator(), new HistoryStore(), new ReportListStore(), new StorageService(), versions, new ColumnService(), claude) { IsInstalled = isInstalled };
        var window = new MainWindow(vm);
        vm.RemoveRequested += () => { if (!window.WaitsForVersions()) OpenRemoval(window); };
        confirm.SetHost(window.DialogHost);
        MainWindow = window;
        window.Show();

        ToolArguments? args = null;
        string? argsError = null;
        if (arguments.Length > 0 && !ToolArguments.TryParse(arguments, out args, out argsError))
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
