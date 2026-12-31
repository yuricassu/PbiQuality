using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace PbiQuality.App.Installing;

public sealed record ElevatedResult(bool Denied, string? Detail);

public sealed record UninstallEntry(string Version, string Exe, string Folder, long Bytes);

/// <summary>What installing asks of Windows besides copying files. Behind an interface so that the tests change nothing on the computer.</summary>
public interface IWindowsSteps
{
    bool IsElevated { get; }
    string? VersionOf(string exe);
    /// <summary>Is there a window of this program, other than the current one?</summary>
    bool IsOpenElsewhere(string exe);
    bool IsPowerBiOpen();
    Task<ElevatedResult> RunAsAdministratorAsync(string script);
    void WriteUninstallEntry(UninstallEntry entry);
    void RemoveUninstallEntry();
    /// <summary>Deletes the folder of the program when this process ends and, only if it went away, the entry in "Aplicativos instalados".</summary>
    void DeleteProgramAfterExit(string folder);
    void Open(string exe);
}

public sealed class WindowsSteps : IWindowsSteps
{
    private const string EntryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PbiQuality";
    private const int CancelledByUser = 1223;

    private static string System32 => Environment.GetFolderPath(Environment.SpecialFolder.System);

    public string? VersionOf(string exe)
    {
        try { return FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Split('+')[0] is { Length: > 0 } version ? version : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public bool IsOpenElsewhere(string exe)
    {
        var found = false;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                // Windows says the path as it was asked for: Claude opens "C:/…", as the extension has it.
                try { found |= process.MainModule?.FileName is { } file && string.Equals(Path.GetFullPath(file), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { /* of another account, or already closed */ }
            }
        return found;
    }

    public bool IsPowerBiOpen()
    {
        var open = Process.GetProcessesByName("PBIDesktop");
        foreach (var process in open) process.Dispose();
        return open.Length > 0;
    }

    /// <summary>
    /// Only the PowerShell of Windows runs as administrator, never this program: it unpacks libraries into a folder that
    /// any program of the user can change.
    /// </summary>
    public async Task<ElevatedResult> RunAsAdministratorAsync(string script)
    {
        var start = new ProcessStartInfo(Path.Combine(System32, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = System32,
            Arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
        };
        try
        {
            using var process = Process.Start(start);
            if (process is null) return new ElevatedResult(false, "O Windows não abriu o PowerShell.");
            await process.WaitForExitAsync().ConfigureAwait(false);
            return new ElevatedResult(false, process.ExitCode == 0 ? null : $"O PowerShell terminou com o código {process.ExitCode}.");
        }
        catch (Win32Exception ex)
        {
            return new ElevatedResult(ex.NativeErrorCode == CancelledByUser, ex.Message);
        }
    }

    public void WriteUninstallEntry(UninstallEntry entry)
    {
        using var key = Registry.CurrentUser.CreateSubKey(EntryKey);
        key.SetValue("DisplayName", "PbiQuality");
        key.SetValue("DisplayVersion", entry.Version);
        key.SetValue("Publisher", "PbiQuality");
        key.SetValue("DisplayIcon", entry.Exe);
        key.SetValue("InstallLocation", entry.Folder);
        key.SetValue("UninstallString", $"\"{entry.Exe}\" {StartupModes.RemoveOption}");
        key.SetValue("EstimatedSize", (int)(entry.Bytes / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public void RemoveUninstallEntry() => Registry.CurrentUser.DeleteSubKeyTree(EntryKey, throwOnMissingSubKey: false);

    /// <summary>
    /// A file that is running cannot be deleted. The command of Windows tries for about 30 seconds, until this process ends. The paths
    /// go in variables, so that no character of the name of the user is read as part of the command.
    /// </summary>
    public void DeleteProgramAfterExit(string folder) => Process.Start(AfterExit(folder, EntryKey))?.Dispose();

    internal static ProcessStartInfo AfterExit(string folder, string entryKey)
    {
        var start = new ProcessStartInfo(Path.Combine(System32, "cmd.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = System32,
            // Each part in its own parentheses: without them, cmd takes the rest of the line as part of the first "if".
            // /v:off: with delayed expansion turned on in the account, a "!" in a name would be read as a variable.
            Arguments = "/d /v:off /s /c \"(for /l %i in (1,1,30) do @if exist \"%PBIQ_APP%\" (rmdir /s /q \"%PBIQ_APP%\" 2>nul & ping -n 2 127.0.0.1 >nul))"
                + " & (if not exist \"%PBIQ_APP%\" reg delete \"HKCU\\%PBIQ_KEY%\" /f >nul 2>nul)"
                + " & rmdir \"%PBIQ_DATA%\" 2>nul\"", // without /s: only when nothing else is there
        };
        start.Environment["PBIQ_APP"] = folder;
        start.Environment["PBIQ_DATA"] = Path.GetDirectoryName(folder);
        start.Environment["PBIQ_KEY"] = entryKey;
        return start;
    }

    public void Open(string exe) => Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();

    /// <summary>In the Explorer, selected: Claude asks for the file.</summary>
    public static void ShowInFolder(string file) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true })?.Dispose();

    /// <summary>
    /// "Executar como administrador". Not true when the computer has no such permission step: there every program is like that.
    /// </summary>
    public bool IsElevated
    {
        get
        {
            const int tokenElevationType = 18, full = 2;
            using var identity = WindowsIdentity.GetCurrent();
            return GetTokenInformation(identity.Token, tokenElevationType, out var type, sizeof(int), out _) && type == full;
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);
}
