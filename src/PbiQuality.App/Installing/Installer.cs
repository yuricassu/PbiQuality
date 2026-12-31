using System.IO;
using System.Security.Cryptography;
using PbiQuality.GitHub;

namespace PbiQuality.App.Installing;

/// <summary>
/// ButtonOfAnother: installed, and the button, which opens the program of another account, was left as it was.
/// ButtonUnknown: the same, when the button could not be read.
/// AlreadyInstalling and NewerInstalled: nothing changed. ProgramGone: there is no program for the button to open any more.
/// </summary>
public enum InstallOutcome { Installed, InstalledWithoutButton, ButtonOfAnother, ButtonUnknown, AppOpen, AlreadyInstalling, NewerInstalled, ProgramGone, Failed }

/// <param name="Denied">The user (or the company) refused the administrator permission.</param>
/// <param name="Detail">What Windows said, for whoever gives support.</param>
/// <param name="ClaudeOpen">Claude goes on with the pbiq-mcp.exe of before until it is closed.</param>
/// <param name="ClaudeFailed">Why the part of Claude was not installed. The rest works without it.</param>
public sealed record InstallResult(InstallOutcome Outcome, bool Denied = false, bool PowerBiOpen = false, string? Detail = null, bool ClaudeOpen = false, string? ClaudeFailed = null);

public enum RemoveOutcome { Removed, AppOpen, AlreadyInstalling, ClaudeOpen, Denied, Failed }

/// <param name="DataLeft">Folders of the user's data that could not be deleted, when asked to.</param>
/// <param name="AccountLeft">An account of GitHub may still be in Windows, although it was to leave.</param>
/// <param name="GitHubKept">The data stay, and with them the account of GitHub, if there is one.</param>
/// <param name="ClaudeForgotten">The authorization of Claude was there and was deleted, whatever happened to the data.</param>
/// <param name="ClaudeLeft">The authorization of Claude could not be deleted: installing again would find it.</param>
/// <param name="ButtonUnread">The button could not be read, and stayed.</param>
public sealed record RemoveResult(RemoveOutcome Outcome, IReadOnlyList<string> DataLeft, string? Detail = null, bool AccountLeft = false, bool GitHubKept = false, bool ClaudeForgotten = false,
    bool ClaudeLeft = false, bool ButtonUnread = false);

/// <summary>What the user would lose by erasing the data.</summary>
/// <param name="HasClaudeBlocked">There are reports where Claude never connects.</param>
/// <param name="HasClaudeAuthorization">Not a choice: it always leaves with the program.</param>
public sealed record StoredData(int Backups, int Reports, int Histories, int IgnoredLists, int Snapshots, int Versions = 0, bool HasGitHub = false,
    bool HasClaudeBlocked = false, bool HasClaudeAuthorization = false)
{
    public bool IsEmpty => Backups + Reports + Histories + IgnoredLists + Snapshots + Versions == 0 && !HasGitHub && !HasClaudeBlocked;
}

public interface IInstaller
{
    InstallFacts ReadFacts();
    StoredData CountData();
    /// <summary>Is another window installing, removing or waiting for the permission right now?</summary>
    Task<bool> IsBusyElsewhereAsync();
    /// <summary>Puts the program in place, and the button when no other account has it.</summary>
    Task<InstallResult> InstallAsync(IProgress<string> step);
    /// <summary>Only the button, also when it is of another account: call it after the user chooses so.</summary>
    Task<InstallResult> RegisterButtonAsync(IProgress<string> step);
    Task<RemoveResult> RemoveAsync(bool eraseData, IProgress<string> step);
    void OpenInstalled();
    /// <summary>What a support team needs to register the button by hand.</summary>
    string SupportText { get; }
}

/// <summary>
/// Puts this program in the folder of the user and the button in Power BI, and takes them out. The previous version stays
/// in place until the new one is copied and checked. Never closes a window of the user. The data folders are only touched by
/// <see cref="RemoveAsync"/>, when asked to; only the authorization of Claude leaves every time, so that installing again never turns it on by itself.
/// </summary>
/// <param name="source">The program that is running: the one to install.</param>
/// <param name="remote">Only to sign out of the accounts, when the data are erased.</param>
/// <param name="bridge">What Claude opens.</param>
public sealed class Installer(InstallPaths paths, string source, string version, byte[] icon, IWindowsSteps windows, IRemoteVersions remote, ClaudeBridge bridge) : IInstaller
{
    /// <summary>The authorization of Claude in this account of Windows.</summary>
    internal const string ClaudeFolder = "claude";
    /// <summary>The reports where Claude never connects.</summary>
    internal const string ClaudeBlockedFolder = "claude-blocked";

    private static readonly string[] DataFolders = ["backups", ClaudeBlockedFolder, GitVersions.FolderName, "history", "ignored", "keys", RemoteLinkStore.FolderName, "report-lists", "reports", "snapshots", "versions"];

    /// <summary>Signing out is quick; a git that does not answer cannot hold the removal.</summary>
    internal TimeSpan SignOutLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The window says why Windows will ask for the permission; the question of Windows covers it.</summary>
    internal static readonly TimeSpan ReadingTime = TimeSpan.FromSeconds(4);

    internal Func<TimeSpan, Task> Wait { get; init; } = Task.Delay;

    private string New => paths.Exe + ".novo";
    private string Old => paths.Exe + ".anterior";

    /// <summary>The program cannot delete itself while it is open: the owner of the process does it on the way out.</summary>
    public bool FolderWaitsForExit { get; private set; }

    public InstallFacts ReadFacts() => new(version, File.Exists(paths.Exe), windows.VersionOf(paths.Exe),
        ButtonFile.OwnerOf(paths.ButtonFile, paths.Exe), windows.IsElevated);

    public StoredData CountData() => new(Count("backups", "*.json"), Count("reports", "*.html"), Count("history", "*.json"), Count("ignored", "*.json"), Count("snapshots", "*.json"), CountVersions(), HasGitHub(),
        HasFiles(ClaudeBlockedFolder), HasFiles(ClaudeFolder));

    /// <summary>Git makes the first folder before any account is signed in. Without them, git is not even started.</summary>
    private bool HasGitHub() => new[] { GitVersions.FolderName, RemoteLinkStore.FolderName }.Any(f => Directory.Exists(Path.Combine(paths.DataFolder, f)));

    /// <summary>A folder per version, inside the one of its file.</summary>
    private int CountVersions()
    {
        try { return new DirectoryInfo(Path.Combine(paths.DataFolder, "versions")).EnumerateDirectories().Sum(f => f.EnumerateDirectories().Count(v => !v.Name.StartsWith('.'))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private bool HasFiles(string folder)
    {
        try { return Directory.EnumerateFiles(Path.Combine(paths.DataFolder, folder), "*", SearchOption.AllDirectories).Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private int Count(string folder, string pattern)
    {
        try { return Directory.EnumerateFiles(Path.Combine(paths.DataFolder, folder), pattern).Count(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    public string SupportText =>
        $"Botão do PbiQuality no Power BI Desktop\r\n\r\nCrie, como administrador, este arquivo:\r\n{paths.ButtonFile}\r\n\r\n" +
        $"Com este conteúdo:\r\n{ButtonFile.Json(paths.Exe, icon)}\r\n\r\nDepois, feche e abra o Power BI Desktop.\r\n";

    public Task<bool> IsBusyElsewhereAsync() => InstallLock.IsTakenAsync(paths.Lock);

    public void OpenInstalled() => windows.Open(paths.Exe);

    /// <summary>Two windows never change the installation at the same time. The question of Windows is inside: the other waits for it too.</summary>
    private async Task<T> AloneAsync<T>(Func<Task<T>> work, T taken, Func<string, T> failed)
    {
        FileStream? alone;
        try { alone = await InstallLock.TryTakeAsync(paths.Lock); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return failed(ex.Message); }
        if (alone is null) return taken;
        using (alone) return await work();
    }

    public Task<InstallResult> InstallAsync(IProgress<string> step) => Task.Run(() =>
    {
        var reading = Wait(ReadingTime); // it counts while the program is copied
        return AloneAsync(() => InstallAloneAsync(step, reading), new InstallResult(InstallOutcome.AlreadyInstalling), why => new InstallResult(InstallOutcome.Failed, Detail: why));
    });

    private async Task<InstallResult> InstallAloneAsync(IProgress<string> step, Task reading)
    {
        try { PutBack(); } // before looking at the version: the one that waits to go back may be newer
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new InstallResult(InstallOutcome.Failed, Detail: ex.Message); }
        // Another window may have installed it since this one looked.
        if (InstallSituations.Of(ReadFacts()) == InstallSituation.NewerInstalled) return new InstallResult(InstallOutcome.NewerInstalled);
        if (windows.IsOpenElsewhere(paths.Exe)) return new InstallResult(InstallOutcome.AppOpen);

        step.Report("Copiando o programa…");
        try
        {
            Directory.CreateDirectory(paths.AppFolder);
            CopyChecked();
            Swap();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(New);
            return new InstallResult(InstallOutcome.Failed, Detail: ex.Message);
        }

        // From here on the new version is in place and works; the rest can be tried again.
        TryDelete(Old);
        InstallBridge();
        var entry = WriteEntry();
        var owner = ButtonFile.OwnerOf(paths.ButtonFile, paths.Exe);
        if (owner is ButtonOwner.Another or ButtonOwner.Unknown)
            return new InstallResult(owner == ButtonOwner.Another ? InstallOutcome.ButtonOfAnother : InstallOutcome.ButtonUnknown, Detail: entry, ClaudeOpen: _claude.Open, ClaudeFailed: _claude.Failed);
        var button = await RegisterAsync(step, owner, reading);
        return button with { Detail = button.Detail ?? entry };
    }

    /// <summary>How the part of Claude ended: it is told again when only the button is tried once more.</summary>
    private (bool Open, string? Failed) _claude;

    /// <summary>What goes wrong only costs Claude: the program and the button work.</summary>
    private void InstallBridge()
    {
        try { _claude = (bridge.Install(), null); }
        catch (Exception ex) { _claude = (false, ex.Message); }
    }

    public Task<InstallResult> RegisterButtonAsync(IProgress<string> step) => Task.Run(() =>
        AloneAsync(() => File.Exists(paths.Exe) // another window may have removed it since this one looked
            ? RegisterAsync(step, ButtonFile.OwnerOf(paths.ButtonFile, paths.Exe), Task.CompletedTask)
            : Task.FromResult(new InstallResult(InstallOutcome.ProgramGone)), new InstallResult(InstallOutcome.AlreadyInstalling), why => new InstallResult(InstallOutcome.InstalledWithoutButton, Detail: why)));

    /// <param name="reading">Ends when there was time to read why Windows asks.</param>
    private async Task<InstallResult> RegisterAsync(IProgress<string> step, ButtonOwner owner, Task reading)
    {
        if (owner != ButtonOwner.This)
        {
            step.Report("Registrando o botão. O Windows vai pedir a sua permissão…");
            await reading;
            var elevated = await windows.RunAsAdministratorAsync(ButtonFile.WriteScript(paths.ButtonFile, ButtonFile.Json(paths.Exe, icon)));
            if (ButtonFile.OwnerOf(paths.ButtonFile, paths.Exe) != ButtonOwner.This)
                return new InstallResult(InstallOutcome.InstalledWithoutButton, elevated.Denied, Detail: elevated.Detail, ClaudeOpen: _claude.Open, ClaudeFailed: _claude.Failed);
        }
        return new InstallResult(InstallOutcome.Installed, PowerBiOpen: windows.IsPowerBiOpen(), ClaudeOpen: _claude.Open, ClaudeFailed: _claude.Failed);
    }

    /// <summary>An earlier try stopped in the middle of the swap: the old version goes back to its place before anything else.</summary>
    private void PutBack()
    {
        if (!File.Exists(paths.Exe) && File.Exists(Old)) File.Move(Old, paths.Exe);
        TryDelete(Old);
        TryDelete(New);
    }

    /// <summary>
    /// Copies the content only: the mark of a downloaded file stays in the original. The user has already told Windows to run
    /// this very content, and with the mark Windows could ask again at each click on the button.
    /// </summary>
    private void CopyChecked()
    {
        byte[] expected, written;
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            using (var output = new FileStream(New, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            input.Position = 0;
            expected = SHA256.HashData(input);
        }
        using (var copy = new FileStream(New, FileMode.Open, FileAccess.Read, FileShare.Read)) written = SHA256.HashData(copy);
        if (!expected.AsSpan().SequenceEqual(written)) throw new IOException("A cópia do programa ficou diferente do original.");
    }

    private void Swap()
    {
        if (!File.Exists(paths.Exe))
        {
            File.Move(New, paths.Exe);
            return;
        }
        Unlock(paths.Exe); // it becomes the old one, which has to be deleted afterwards
        File.Move(paths.Exe, Old, overwrite: true);
        try
        {
            File.Move(New, paths.Exe);
        }
        catch
        {
            File.Move(Old, paths.Exe);
            throw;
        }
    }

    /// <returns>What went wrong. It only costs the line in "Aplicativos instalados": the program and the button work.</returns>
    private string? WriteEntry()
    {
        try
        {
            windows.WriteUninstallEntry(new UninstallEntry(version, paths.Exe, paths.AppFolder, new DirectoryInfo(paths.AppFolder).EnumerateFiles().Sum(f => f.Length)));
            return null;
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            return ex.Message;
        }
    }

    public Task<RemoveResult> RemoveAsync(bool eraseData, IProgress<string> step) => Task.Run(() =>
        AloneAsync(() => RemoveAloneAsync(eraseData, step), new RemoveResult(RemoveOutcome.AlreadyInstalling, []), why => new RemoveResult(RemoveOutcome.Failed, [], why)));

    private async Task<RemoveResult> RemoveAloneAsync(bool eraseData, IProgress<string> step)
    {
        if (windows.IsOpenElsewhere(paths.Exe)) return new RemoveResult(RemoveOutcome.AppOpen, []);
        // Open, it would keep the folder, and the program that removes would be gone.
        if (!bridge.TryTakeAway()) return new RemoveResult(RemoveOutcome.ClaudeOpen, []);

        // First what needs permission: refused, nothing has changed yet. The button of another account is not ours to remove.
        var owner = ButtonFile.OwnerOf(paths.ButtonFile, paths.Exe);
        if (owner == ButtonOwner.This)
        {
            step.Report("Tirando o botão do Power BI. O Windows vai pedir a sua permissão…");
            ElevatedResult? elevated = null;
            try { elevated = await windows.RunAsAdministratorAsync(ButtonFile.DeleteScript(paths.ButtonFile)); }
            finally { if (File.Exists(paths.ButtonFile)) bridge.PutBack(); }
            if (File.Exists(paths.ButtonFile))
                return new RemoveResult(elevated.Denied ? RemoveOutcome.Denied : RemoveOutcome.Failed, [], elevated.Detail);
        }

        // With the folder of git still there, which it works in.
        var accountLeft = eraseData && HasGitHub() && !await LeaveAccountsAsync(step);

        step.Report("Removendo o programa…");
        bridge.Delete();
        var left = new List<string>();
        var hadClaude = HasFiles(ClaudeFolder);
        var claude = Path.Combine(paths.DataFolder, ClaudeFolder);
        var claudeLeft = Directory.Exists(claude) && !TryDeleteFolder(claude);
        if (claudeLeft) left.Add(claude);
        if (eraseData)
            foreach (var folder in DataFolders.Select(f => Path.Combine(paths.DataFolder, f)).Where(Directory.Exists))
                if (!TryDeleteFolder(folder)) left.Add(folder);

        // The entry of Windows is the way back when the program could not be deleted: it only leaves after it.
        string? detail = null;
        if (paths.IsInstalledExe(source)) FolderWaitsForExit = true;
        else if (Directory.Exists(paths.AppFolder) && !TryDeleteFolder(paths.AppFolder)) left.Add(paths.AppFolder);
        else
        {
            try { windows.RemoveUninstallEntry(); }
            catch (Exception ex) when (IsRegistryError(ex)) { detail = ex.Message; }
        }
        return new RemoveResult(RemoveOutcome.Removed, left, detail, accountLeft, !eraseData && HasGitHub(), hadClaude && !claudeLeft, claudeLeft, owner == ButtonOwner.Unknown);
    }

    /// <summary>Only those of PbiQuality: the ones of the git of the user are kept apart.</summary>
    /// <returns>False when one may have stayed. It does not stop the removal.</returns>
    private async Task<bool> LeaveAccountsAsync(IProgress<string> step)
    {
        step.Report("Saindo da conta do GitHub…");
        using var limit = new CancellationTokenSource(SignOutLimit);
        try
        {
            var all = true;
            foreach (var account in await remote.AccountsAsync(limit.Token))
            {
                try { await remote.SignOutAsync(account, limit.Token); }
                catch (Exception) { all = false; } // the others can still leave
            }
            return all;
        }
        catch (Exception) { return false; } // whatever it was, the button is already gone: go on, and tell
    }

    /// <summary>Call it when the process is about to end.</summary>
    public void FinishOnExit()
    {
        if (FolderWaitsForExit) windows.DeleteProgramAfterExit(paths.AppFolder);
    }

    private static bool IsRegistryError(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    /// <summary>Windows neither deletes nor replaces a read-only file.</summary>
    internal static void Unlock(string file)
    {
        if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, FileAttributes.Normal);
    }

    internal static void TryDelete(string file)
    {
        try
        {
            Unlock(file);
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a leftover: the next installation tries again */ }
    }

    private static bool TryDeleteFolder(string folder)
    {
        try
        {
            // Links to other folders are deleted by Directory.Delete, never followed.
            var own = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(folder, "*", own)) Unlock(file);
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
