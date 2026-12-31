using System.IO;
using System.Text;
using System.Text.Json;
using PbiQuality.App.Installing;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;

namespace PbiQuality.Tests.App;

public class StartupModeTests
{
    [Theory]
    [InlineData("", true, false, StartupMode.Install)] // double click on the downloaded file
    [InlineData("", true, true, StartupMode.Analyze)]
    [InlineData("", false, false, StartupMode.Analyze)] // a build of the project
    [InlineData("localhost:51000", true, false, StartupMode.Analyze)]
    [InlineData("localhost:51000", true, true, StartupMode.Analyze)]
    [InlineData("--instalar", true, false, StartupMode.Install)]
    [InlineData("--instalar", false, false, StartupMode.Analyze)]
    [InlineData("--remover", true, true, StartupMode.Remove)]
    [InlineData("--remover", false, false, StartupMode.Analyze)]
    public void Only_the_downloaded_program_opens_the_installer(string arg, bool singleFile, bool installed, StartupMode expected) =>
        Assert.Equal(expected, StartupModes.Of(arg.Length == 0 ? [] : [arg], singleFile, installed));

    [Fact]
    public void The_server_of_power_bi_always_opens_the_analysis() =>
        Assert.Equal(StartupMode.Analyze, StartupModes.Of(["localhost:51000", "0f0e"], true, false));

    [Theory]
    [InlineData(false, null, ButtonOwner.Nobody, InstallSituation.FirstTime)]
    [InlineData(true, "1.7.0", ButtonOwner.This, InstallSituation.Update)]
    [InlineData(true, "1.10.0", ButtonOwner.This, InstallSituation.NewerInstalled)]
    [InlineData(true, "1.8.0", ButtonOwner.This, InstallSituation.Same)]
    [InlineData(true, "1.8.0", ButtonOwner.Nobody, InstallSituation.SameWithoutButton)]
    [InlineData(true, "1.8.0", ButtonOwner.Another, InstallSituation.SameWithoutButton)]
    [InlineData(true, "2.0.0-beta", ButtonOwner.This, InstallSituation.NewerInstalled)]
    [InlineData(true, null, ButtonOwner.This, InstallSituation.Update)] // damaged file
    public void Each_computer_gets_its_situation(bool has, string? installed, ButtonOwner button, InstallSituation expected)
    {
        Assert.Equal(expected, InstallSituations.Of(new InstallFacts("1.8.0", has, installed, button)));
        Assert.Equal(InstallSituation.Elevated, InstallSituations.Of(new InstallFacts("1.8.0", has, installed, button, IsElevated: true)));
    }
}

public sealed class InstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pbiq-install-" + Guid.NewGuid().ToString("N"));
    private readonly InstallPaths _paths;
    private readonly string _source;
    private readonly FakeWindows _windows;
    private readonly List<string> _steps = [];
    private readonly FakeAccounts _remote = new();

    public InstallerTests()
    {
        _paths = new InstallPaths(Path.Combine(_root, "José d'Ávila", "PbiQuality"), Path.Combine(_root, "Common Files", "External Tools", "PbiQuality.pbitool.json"));
        _source = Path.Combine(_root, "Downloads", "PbiQuality.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(_source)!);
        File.WriteAllText(_source, "1.8.0");
        _windows = new FakeWindows(_paths);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Installer Installer(string? source = null) => new(_paths, source ?? _source, "1.8.0", [1, 2, 3], _windows, _remote, Bridge()) { Wait = time => { _windows.Did.Enqueue("reading " + time.TotalSeconds); return _reading; } };
    private Task _reading = Task.CompletedTask;
    private string? _bridge = "ponte 1.8.0";
    private bool _brokenBridge;
    private ClaudeBridge Bridge() => new(_paths, "1.8.0", () => _brokenBridge ? new BrokenStream() : _bridge is null ? null : new MemoryStream(Encoding.UTF8.GetBytes(_bridge)));
    private Task<InstallResult> Install() => Installer().InstallAsync(new Steps(_steps));
    private Task<RemoveResult> Remove(bool erase, string? source = null) => Installer(source).RemoveAsync(erase, new Steps(_steps));

    private void PutOldVersion(bool withButton = true)
    {
        Directory.CreateDirectory(_paths.AppFolder);
        File.WriteAllText(_paths.Exe, "1.7.0");
        if (withButton) PutButton(_paths.Exe);
    }

    private void PutButton(string exe)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.ButtonFile)!);
        File.WriteAllText(_paths.ButtonFile, ButtonFile.Json(exe, [9]));
    }

    private string PutData(string folder, string file)
    {
        var path = Path.Combine(_paths.DataFolder, folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}");
        return path;
    }

    private void AssertNothingLeftOver() => Assert.Empty(Directory.GetFiles(_paths.AppFolder).Except([_paths.Exe, _paths.Bridge, _paths.ClaudeExtension]));

    [Fact]
    public async Task The_first_installation_copies_registers_the_button_and_the_entry()
    {
        var result = await Install();

        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
        Assert.Equal(ButtonOwner.This, ButtonFile.OwnerOf(_paths.ButtonFile, _paths.Exe));
        Assert.Equal(new UninstallEntry("1.8.0", _paths.Exe, _paths.AppFolder, Directory.GetFiles(_paths.AppFolder).Sum(f => new FileInfo(f).Length)), _windows.Entry);
        Assert.Single(_windows.Scripts);
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task Updating_does_not_ask_for_the_administrator_nor_touch_the_data()
    {
        PutOldVersion();
        var data = PutData("backups", "a.json");

        Assert.Equal(InstallOutcome.Installed, (await Install()).Outcome);

        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
        Assert.Empty(_windows.Scripts);
        Assert.True(File.Exists(data));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(data)!));
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task The_button_of_another_account_is_only_taken_when_asked()
    {
        PutOldVersion(withButton: false);
        PutButton(@"C:\Users\outra\AppData\Local\PbiQuality\app\PbiQuality.exe");
        Assert.Equal(ButtonOwner.Another, Installer().ReadFacts().Button);

        Assert.Equal(InstallOutcome.ButtonOfAnother, (await Install()).Outcome);
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
        Assert.Equal(ButtonOwner.Another, Installer().ReadFacts().Button);
        Assert.Empty(_windows.Scripts);

        Assert.Equal(InstallOutcome.Installed, (await Installer().RegisterButtonAsync(new Steps(_steps))).Outcome);
        Assert.Equal(ButtonOwner.This, Installer().ReadFacts().Button);
    }

    [Fact]
    public async Task Windows_only_asks_after_the_time_to_read_why()
    {
        var read = new TaskCompletionSource();
        _reading = read.Task;
        var installing = Install();
        await UiThread.Until(() => _steps.Count == 2); // copied, and about to ask
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
        await Task.Delay(100);
        Assert.Equal(["reading 4"], _windows.Did);

        read.SetResult();
        Assert.Equal(InstallOutcome.Installed, (await installing).Outcome);
        Assert.Equal(["reading 4", "permission"], _windows.Did);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_permission_to_ask_nobody_waits(bool isMine)
    {
        PutOldVersion(withButton: isMine);
        if (!isMine) PutButton(@"D:\outra\PbiQuality.exe");
        _reading = new TaskCompletionSource().Task; // it never ends
        await Install().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
        Assert.DoesNotContain("permission", _windows.Did);
    }

    [Fact]
    public async Task A_damaged_program_is_replaced()
    {
        PutOldVersion();
        _windows.Unreadable = true;
        Assert.Equal(InstallOutcome.Installed, (await Install()).Outcome);
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
    }

    [Fact]
    public async Task A_newer_version_is_never_replaced_even_when_it_arrived_after_the_window_looked()
    {
        PutOldVersion();
        File.WriteAllText(_paths.Exe, "1.9.0");
        Assert.Equal(InstallOutcome.NewerInstalled, (await Install()).Outcome);
        Assert.Equal("1.9.0", File.ReadAllText(_paths.Exe));
        AssertNothingLeftOver();
    }

    [Theory]
    [InlineData("1.9.0", InstallOutcome.NewerInstalled, "1.9.0")]
    [InlineData("1.7.0", InstallOutcome.Installed, "1.8.0")]
    public async Task A_version_left_aside_by_a_power_cut_counts_too(string aside, InstallOutcome outcome, string inPlace)
    {
        PutOldVersion();
        File.Delete(_paths.Exe);
        File.WriteAllText(_paths.Exe + ".anterior", aside);
        Assert.Equal(outcome, (await Install()).Outcome);
        Assert.Equal(inPlace, File.ReadAllText(_paths.Exe));
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task A_window_that_opens_while_Windows_asks_sees_the_other_one()
    {
        Assert.False(await Installer().IsBusyElsewhereAsync());
        Assert.False(Directory.Exists(_paths.DataFolder)); // looking creates nothing
        PutData("", "install.lock"); // of a power cut
        Assert.False(await Installer().IsBusyElsewhereAsync());

        var read = new TaskCompletionSource();
        _reading = read.Task;
        var installing = Install();
        await UiThread.Until(() => _steps.Count == 2); // about to ask
        Assert.True(await Installer().IsBusyElsewhereAsync());
        read.SetResult();
        await installing;
        Assert.False(await Installer().IsBusyElsewhereAsync());
    }

    [Fact]
    public async Task A_button_that_cannot_be_read_is_only_replaced_when_asked()
    {
        PutOldVersion(withButton: false);
        PutButton(@"D:\outra\PbiQuality.exe");
        using (new FileStream(_paths.ButtonFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(ButtonOwner.Unknown, Installer().ReadFacts().Button);
            Assert.Equal(InstallOutcome.ButtonUnknown, (await Install()).Outcome);
            Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
            var removed = await Remove(erase: false);
            Assert.Equal((RemoveOutcome.Removed, true), (removed.Outcome, removed.ButtonUnread));
        }
        Assert.Empty(_windows.Scripts);
        Assert.Equal(ButtonOwner.Another, Installer().ReadFacts().Button);
    }

    [Fact]
    public async Task A_button_that_is_busy_for_a_moment_is_read_again()
    {
        PutButton(_paths.Exe);
        var busy = new FileStream(_paths.ButtonFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var reading = Task.Run(() => ButtonFile.OwnerOf(_paths.ButtonFile, _paths.Exe));
        await Task.Delay(50);
        busy.Dispose();
        Assert.Equal(ButtonOwner.This, await reading);
    }

    [Fact]
    public async Task Without_the_program_the_button_is_not_registered_nor_the_permission_asked()
    {
        PutOldVersion(withButton: false);
        File.Delete(_paths.Exe); // another window removed it
        Assert.Equal(InstallOutcome.ProgramGone, (await Installer().RegisterButtonAsync(new Steps(_steps))).Outcome);
        Assert.Empty(_windows.Did);
        Assert.False(File.Exists(_paths.ButtonFile));
    }

    [Fact]
    public async Task Two_windows_never_install_nor_remove_at_the_same_time()
    {
        PutOldVersion(withButton: false);
        var claude = PutData("claude", "a.json");
        var read = new TaskCompletionSource();
        _reading = read.Task;
        var first = Install();
        await UiThread.Until(() => _steps.Count == 2);
        File.WriteAllText(_paths.Exe + ".anterior", "do primeiro"); // the second would delete it

        var second = Installer();
        Assert.Equal(InstallOutcome.AlreadyInstalling, (await second.InstallAsync(new Steps([]))).Outcome);
        Assert.Equal(InstallOutcome.AlreadyInstalling, (await second.RegisterButtonAsync(new Steps([]))).Outcome);
        Assert.Equal(RemoveOutcome.AlreadyInstalling, (await second.RemoveAsync(true, new Steps([]))).Outcome);
        Assert.True(File.Exists(_paths.Exe + ".anterior") && File.Exists(_paths.Bridge) && File.Exists(claude));
        Assert.Empty(_windows.Scripts);

        read.SetResult();
        Assert.Equal(InstallOutcome.Installed, (await first).Outcome);
        Assert.False(File.Exists(_paths.Lock)); // it leaves with the window that had it
        Assert.Equal(InstallOutcome.Installed, (await second.InstallAsync(new Steps([]))).Outcome);
    }

    [Fact]
    public async Task What_a_power_cut_left_does_not_lock_the_next_installation()
    {
        PutData("", "install.lock");
        Assert.Equal(InstallOutcome.Installed, (await Install()).Outcome);
        Assert.False(File.Exists(_paths.Lock));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_is_a_failure_and_not_another_installation()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.DataFolder)!);
        File.WriteAllText(_paths.DataFolder, "um arquivo no lugar da pasta");
        var result = await Install();
        Assert.Equal(InstallOutcome.Failed, result.Outcome);
        Assert.NotNull(result.Detail);
        Assert.Equal(InstallOutcome.InstalledWithoutButton, (await Installer().RegisterButtonAsync(new Steps(_steps))).Outcome);
        Assert.Equal(RemoveOutcome.Failed, (await Remove(erase: false)).Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removing_always_forgets_the_authorization_of_Claude_and_only_with_the_data_the_blocked_reports(bool erase)
    {
        await Install();
        var (authorization, blocked) = (PutData("claude", "a.json"), PutData("claude-blocked", "b.json"));
        Assert.Equal(new StoredData(0, 0, 0, 0, 0, HasClaudeBlocked: true, HasClaudeAuthorization: true), Installer().CountData());

        _windows.Deny = true;
        Assert.Equal((RemoveOutcome.Denied, false), await Outcome());
        Assert.True(File.Exists(authorization) && File.Exists(blocked)); // nothing was removed

        _windows.Deny = false;
        Assert.Equal((RemoveOutcome.Removed, true), await Outcome());
        Assert.False(Directory.Exists(Path.GetDirectoryName(authorization)));
        Assert.Equal(!erase, File.Exists(blocked));

        async Task<(RemoveOutcome, bool)> Outcome() { var result = await Remove(erase); return (result.Outcome, result.ClaudeForgotten); }
    }

    [Fact]
    public async Task An_authorization_of_Claude_that_stayed_is_told()
    {
        await Install();
        var authorization = PutData("claude", "a.json");
        using (new FileStream(authorization, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = await Remove(erase: false);
            Assert.Equal([Path.GetDirectoryName(authorization)!], result.DataLeft);
            Assert.Equal((false, true), (result.ClaudeForgotten, result.ClaudeLeft));
        }
        Assert.False((await Remove(erase: false)).ClaudeLeft);
    }

    [Fact]
    public async Task Refusing_the_permission_leaves_the_program_installed_and_trying_again_ends_it()
    {
        _windows.Deny = true;
        var result = await Install();

        Assert.Equal(InstallOutcome.InstalledWithoutButton, result.Outcome);
        Assert.True(result.Denied);
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));

        _windows.Deny = false;
        Assert.Equal(InstallOutcome.Installed, (await Installer().RegisterButtonAsync(new Steps(_steps))).Outcome);
    }

    [Fact]
    public async Task A_step_that_says_it_worked_but_wrote_nothing_is_not_believed()
    {
        _windows.IgnoreScripts = true;
        var result = await Install();
        Assert.Equal(InstallOutcome.InstalledWithoutButton, result.Outcome);
        Assert.False(result.Denied);
    }

    [Fact]
    public async Task With_the_installed_program_open_nothing_changes()
    {
        PutOldVersion();
        _windows.Open = true;

        Assert.Equal(InstallOutcome.AppOpen, (await Install()).Outcome);
        Assert.Equal("1.7.0", File.ReadAllText(_paths.Exe));
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task A_failure_in_the_copy_keeps_the_old_version()
    {
        PutOldVersion();
        using (new FileStream(_source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(InstallOutcome.Failed, (await Install()).Outcome);

        Assert.Equal("1.7.0", File.ReadAllText(_paths.Exe));
        AssertNothingLeftOver();
        Assert.Equal(InstallOutcome.Installed, (await Install()).Outcome);
    }

    [Fact]
    public async Task A_failure_in_the_swap_keeps_the_old_version()
    {
        PutOldVersion();
        using (new FileStream(_paths.Exe, FileMode.Open, FileAccess.Read, FileShare.Read)) // cannot be renamed
            Assert.Equal(InstallOutcome.Failed, (await Install()).Outcome);

        Assert.Equal("1.7.0", File.ReadAllText(_paths.Exe));
        AssertNothingLeftOver();
        Assert.Null(_windows.Entry);
    }

    [Fact]
    public async Task An_installation_cut_in_the_middle_starts_from_the_old_version()
    {
        PutOldVersion();
        File.Move(_paths.Exe, _paths.Exe + ".anterior");
        File.WriteAllText(_paths.Exe + ".novo", "met");
        using (new FileStream(_source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await Install();
        Assert.Equal("1.7.0", File.ReadAllText(_paths.Exe)); // back in place even when this try also failed

        await Install();
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task Without_the_entry_of_windows_the_rest_is_still_installed()
    {
        _windows.RegistryError = true;
        var result = await Install();
        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        Assert.Equal("registro bloqueado", result.Detail);
    }

    [Fact]
    public async Task The_copy_does_not_carry_the_mark_of_a_downloaded_file()
    {
        File.WriteAllText(_source + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
        await Install();
        Assert.False(File.Exists(_paths.Exe + ":Zone.Identifier"));
        Assert.True(File.Exists(_source + ":Zone.Identifier"));
    }

    [Fact]
    public async Task A_read_only_program_is_updated_every_time_and_removed()
    {
        PutOldVersion();
        File.SetAttributes(_paths.Exe, FileAttributes.ReadOnly);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(InstallOutcome.Installed, (await Install()).Outcome);
            AssertNothingLeftOver();
            File.SetAttributes(_paths.Exe, FileAttributes.ReadOnly);
        }
        File.SetAttributes(PutData("history", "h.json"), FileAttributes.ReadOnly);
        Assert.Empty((await Remove(erase: true)).DataLeft);
        Assert.False(Directory.Exists(_paths.AppFolder));
    }

    [Fact]
    public async Task Removing_keeps_the_data()
    {
        await Install();
        var data = PutData("backups", "a.json");

        var result = await Remove(erase: false);

        Assert.Equal(RemoveOutcome.Removed, result.Outcome);
        Assert.False(File.Exists(_paths.ButtonFile));
        Assert.False(Directory.Exists(_paths.AppFolder));
        Assert.Null(_windows.Entry);
        Assert.True(File.Exists(data));
    }

    [Fact]
    public async Task Removing_with_the_data_only_erases_the_folders_of_the_tool()
    {
        await Install();
        string[] data = [.. new[] { "backups", "history", "ignored", "report-lists", "reports", "snapshots", "keys", Path.Combine("versions", "vendas_1", "2026-12-28_1") }.Select(f => PutData(f, "a.json"))];
        var other = PutData("minhas notas", "a.txt");
        Assert.Equal(new StoredData(1, 0, 1, 1, 1, 1), Installer().CountData());

        Assert.Empty((await Remove(erase: true)).DataLeft);
        Assert.All(data, d => Assert.False(File.Exists(d)));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task Erasing_the_data_signs_out_of_GitHub_before_the_folder_goes()
    {
        await Install();
        var pack = PutData(Path.Combine("github", "repositorio"), "a.pack");
        File.SetAttributes(pack, FileAttributes.ReadOnly); // as git leaves them
        var link = PutData("remote-links", "vendas.json");
        _remote.Accounts.AddRange(["ana-lima", "bia"]);
        _remote.OnSignOut = () => Assert.True(File.Exists(pack));
        Assert.Equal(new StoredData(0, 0, 0, 0, 0, HasGitHub: true), Installer().CountData());

        var result = await Remove(erase: true);

        Assert.Equal((RemoveOutcome.Removed, false, 0), (result.Outcome, result.AccountLeft, result.DataLeft.Count));
        Assert.Empty(_remote.Accounts);
        Assert.False(File.Exists(pack) || File.Exists(link) || Directory.Exists(Path.Combine(_paths.DataFolder, "github")));
    }

    [Theory]
    [InlineData(true, false)] // never connected
    [InlineData(false, true)] // the data stay, and the connection with them
    public async Task Git_is_not_started_without_a_reason(bool erase, bool wasConnected)
    {
        await Install();
        PutData("backups", "a.json");
        if (wasConnected) PutData("github", "gitconfig");
        _remote.Accounts.Add("ana-lima");
        var result = await Remove(erase);
        Assert.Equal((false, wasConnected), (result.AccountLeft, result.GitHubKept));
        Assert.Equal(0, _remote.Calls);
    }

    [Fact]
    public async Task Refusing_the_permission_does_not_sign_out()
    {
        await Install();
        PutData("github", "gitconfig");
        _windows.Deny = true;
        await Remove(erase: true);
        Assert.Equal(0, _remote.Calls);
    }

    [Fact]
    public async Task An_account_that_may_have_stayed_is_told_and_does_not_stop_the_removal()
    {
        await Install();
        var data = PutData("github", "gitconfig");
        _remote.Accounts.Add("ana-lima");
        _remote.OnSignOut = () => throw new InvalidOperationException("nobody foresaw this");
        var result = await Remove(erase: true);
        Assert.Equal((RemoveOutcome.Removed, true), (result.Outcome, result.AccountLeft));
        Assert.False(File.Exists(data) || Directory.Exists(_paths.AppFolder));
    }

    [Fact]
    public async Task One_account_that_stays_does_not_keep_the_others()
    {
        await Install();
        PutData("github", "gitconfig");
        _remote.Accounts.AddRange(["ana-lima", "bia"]);
        _remote.Stuck = "ana-lima";
        Assert.True((await Remove(erase: true)).AccountLeft);
        Assert.Equal(["ana-lima"], _remote.Accounts);
    }

    [Fact]
    public async Task A_git_that_does_not_answer_does_not_hold_the_removal()
    {
        await Install();
        var data = PutData("github", "gitconfig");
        _remote.Hangs = true;
        var quick = new Installer(_paths, Path.Combine(_paths.DataFolder, "outro.exe"), "9.9.9", [1, 2, 3], _windows, _remote, Bridge()) { SignOutLimit = TimeSpan.FromMilliseconds(50) };
        var result = await quick.RemoveAsync(true, new Steps(_steps)).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal((RemoveOutcome.Removed, true, false), (result.Outcome, result.AccountLeft, File.Exists(data)));
    }

    [Fact]
    public async Task What_could_not_be_erased_is_told()
    {
        await Install();
        var data = PutData("backups", "a.json");
        using (new FileStream(data, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal([Path.GetDirectoryName(data)!], (await Remove(erase: true)).DataLeft);
    }

    [Fact]
    public async Task Refusing_the_permission_removes_nothing()
    {
        await Install();
        var data = PutData("backups", "a.json");
        _windows.Deny = true;

        Assert.Equal(RemoveOutcome.Denied, (await Remove(erase: true)).Outcome);
        Assert.True(File.Exists(_paths.Exe));
        Assert.True(File.Exists(_paths.ButtonFile));
        Assert.True(File.Exists(data));
        Assert.NotNull(_windows.Entry);
    }

    [Fact]
    public async Task The_button_of_another_account_stays()
    {
        PutOldVersion(withButton: false);
        PutButton(@"D:\outra\PbiQuality.exe");
        Assert.Equal(RemoveOutcome.Removed, (await Remove(erase: false)).Outcome);
        Assert.True(File.Exists(_paths.ButtonFile));
        Assert.Empty(_windows.Scripts);
    }

    [Fact]
    public async Task The_installed_program_leaves_its_own_folder_for_the_exit()
    {
        await Install();
        var installed = Installer(_paths.Exe);
        Assert.Equal(RemoveOutcome.Removed, (await installed.RemoveAsync(false, new Steps(_steps))).Outcome);
        Assert.True(File.Exists(_paths.Exe));
        Assert.NotNull(_windows.Entry); // the command that deletes the folder takes it out
        Assert.Null(_windows.FolderOnExit);

        installed.FinishOnExit();
        Assert.Equal(_paths.AppFolder, _windows.FolderOnExit);
    }

    [Fact]
    public async Task While_the_program_is_there_its_entry_stays()
    {
        await Install();
        using (new FileStream(_paths.Exe, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal([_paths.AppFolder], (await Remove(erase: false)).DataLeft);
        Assert.NotNull(_windows.Entry);
        Assert.Empty((await Remove(erase: false)).DataLeft);
        Assert.Null(_windows.Entry);
    }

    [Theory] // the real command of Windows, in a folder of the test
    [InlineData("a & b (c) ^d")]
    [InlineData("!PATH! %PATH%")]
    [InlineData("José d'Ávila")]
    public async Task The_command_of_the_exit_deletes_that_folder_only(string user)
    {
        var app = Path.Combine(_root, user, "PbiQuality", "app");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "PbiQuality.exe"), "");
        var backup = Path.Combine(_root, user, "PbiQuality", "backups", "a.json");
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.WriteAllText(backup, "");

        var key = @"Software\PbiQuality-teste-" + Guid.NewGuid().ToString("N");
        using (Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key)) { }
        try
        {
            using var process = System.Diagnostics.Process.Start(WindowsSteps.AfterExit(app, key))!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));

            Assert.False(Directory.Exists(app));
            Assert.True(File.Exists(backup));
            using var entry = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key);
            Assert.Null(entry);
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }

        // With nothing else in it, the folder of the data goes too.
        Directory.Delete(Path.GetDirectoryName(backup)!, recursive: true);
        using var again = System.Diagnostics.Process.Start(WindowsSteps.AfterExit(app, key))!;
        await again.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.False(Directory.Exists(Path.GetDirectoryName(app)));
    }

    [Fact]
    public void Leaving_without_removing_deletes_nothing()
    {
        Installer(_paths.Exe).FinishOnExit();
        Assert.Null(_windows.FolderOnExit);
    }

    [Fact]
    public void The_administrator_command_carries_the_content_and_reads_no_file()
    {
        var script = ButtonFile.WriteScript(_paths.ButtonFile, ButtonFile.Json(_paths.Exe, [1, 2, 3]));
        Assert.DoesNotContain("temp", script.Replace(_paths.ButtonFile, "").Replace(Path.GetDirectoryName(_paths.ButtonFile)!, ""), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Read", script);
        Assert.DoesNotContain("Copy", script);
        var content = script[(script.LastIndexOf("('", StringComparison.Ordinal) + 2)..script.LastIndexOf("')", StringComparison.Ordinal)];
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(content)));
        Assert.Equal(_paths.Exe, json.RootElement.GetProperty("path").GetString());
        Assert.Equal("\"%server%\" \"%database%\"", json.RootElement.GetProperty("arguments").GetString());
        Assert.StartsWith("image/png;base64,", json.RootElement.GetProperty("iconData").GetString());
    }

    [Theory] // the real PowerShell of Windows, without administrator, in a folder of the test
    [InlineData("d'Ávila")]
    [InlineData("a’b‘c")]
    [InlineData("$(1) `x & y")]
    public async Task Power_shell_writes_and_deletes_the_file_whatever_the_name_of_the_folder(string name)
    {
        var file = Path.Combine(_root, name, "PbiQuality.pbitool.json");
        Assert.Equal(0, await FakeWindows.RunAsync(ButtonFile.WriteScript(file, ButtonFile.Json(_paths.Exe, [1]))));
        Assert.Equal(ButtonOwner.This, ButtonFile.OwnerOf(file, _paths.Exe));
        Assert.Equal(0, await FakeWindows.RunAsync(ButtonFile.DeleteScript(file)));
        Assert.False(File.Exists(file));
    }

    [Theory]
    [InlineData("")]
    [InlineData("não é json")]
    [InlineData("[]")]
    [InlineData("""{"path": 3}""")]
    public void A_damaged_button_file_counts_as_none(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.ButtonFile)!);
        File.WriteAllText(_paths.ButtonFile, content);
        Assert.Equal(ButtonOwner.Nobody, ButtonFile.OwnerOf(_paths.ButtonFile, _paths.Exe));
    }

    [Fact]
    public void The_button_written_by_the_old_script_is_recognized()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.ButtonFile)!);
        File.WriteAllText(_paths.ButtonFile, $$"""
            { "version": "1.0", "name": "PbiQuality", "description": "texto antigo", "path": {{JsonSerializer.Serialize(_paths.Exe)}},
              "arguments": "\"%server%\" \"%database%\"", "iconData": "" }
            """);
        Assert.Equal(ButtonOwner.This, ButtonFile.OwnerOf(_paths.ButtonFile, _paths.Exe));
    }

    private sealed class Steps(List<string> said) : IProgress<string>
    {
        public void Report(string value) => said.Add(value);
    }

    private sealed class FakeAccounts : IRemoteVersions
    {
        public List<string> Accounts { get; } = [];
        public int Calls { get; private set; }
        public Action OnSignOut { get; set; } = () => { };
        public string? Stuck { get; set; }
        public bool Hangs { get; set; }

        public async Task<IReadOnlyList<string>> AccountsAsync(CancellationToken cancellationToken)
        {
            Calls++;
            if (Hangs) await Task.Delay(Timeout.Infinite, cancellationToken);
            return [.. Accounts];
        }

        public Task SignOutAsync(string account, CancellationToken cancellationToken)
        {
            Calls++;
            OnSignOut();
            if (account == Stuck) throw new RemoteException(RemoteProblem.Unexpected, "Não saiu.");
            Accounts.Remove(account);
            return Task.CompletedTask;
        }

        public Task<string> SignInAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<RemoteRepository> ConnectAsync(RemoteTarget target, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<RemoteVersion>> ListAsync(RemoteTarget target, string report, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<RemoteVersion> SendAsync(RemoteTarget target, string report, RemoteVersionInfo info, ProjectPackage package, IProgress<double>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<PackageFile>> FetchAsync(RemoteTarget target, RemoteVersion version, IProgress<double>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public async Task What_Claude_opens_is_installed_with_an_extension_that_points_to_it()
    {
        await Install();

        Assert.Equal("ponte 1.8.0", File.ReadAllText(_paths.Bridge));
        using var zip = System.IO.Compression.ZipFile.OpenRead(_paths.ClaudeExtension);
        Assert.Equal(["manifest.json", "server/leia-me.txt"], zip.Entries.Select(e => e.FullName));
        using var manifest = JsonDocument.Parse(zip.Entries[0].Open());
        var server = manifest.RootElement.GetProperty("server");
        Assert.Equal("1.8.0", manifest.RootElement.GetProperty("version").GetString());
        Assert.Equal(_paths.Bridge, Path.GetFullPath(server.GetProperty("mcp_config").GetProperty("command").GetString()!)); // "José d'Ávila" whole
        Assert.Contains(zip.Entries, e => e.FullName == server.GetProperty("entry_point").GetString());
    }

    /// <summary>With the real pbiq-mcp.exe open, as Claude has it (CA16).</summary>
    [Fact]
    public async Task Updating_works_with_Claude_open_and_the_next_one_takes_the_leftover()
    {
        PutOldVersion();
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory).Where(f => Path.GetExtension(f) is ".dll" or ".json" || Path.GetFileName(f) == "pbiq-mcp.exe"))
            File.Copy(file, Path.Combine(_paths.AppFolder, Path.GetFileName(file)));
        using (var open = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_paths.Bridge.Replace('\\', '/')) // as in the extension
            { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!)
        {
            for (var i = 0; i < 100 && !new WindowsSteps().IsOpenElsewhere(_paths.Bridge); i++) await Task.Delay(50); // just started, Windows does not say its path yet
            Assert.True(new WindowsSteps().IsOpenElsewhere(_paths.Bridge));
            // Still opening, it looks for its own files by its name, and a new name would end it: once it answers, it has them.
            await open.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"teste","version":"1"}}}""");
            await open.StandardInput.FlushAsync();
            var answer = await open.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(answer?.Contains("result"), answer ?? await open.StandardError.ReadToEndAsync());
            Assert.Equal(RemoveOutcome.ClaudeOpen, (await Remove(erase: true)).Outcome); // and everything stays
            Assert.True(File.Exists(_paths.Bridge));
            Assert.Empty(Directory.GetFiles(_paths.AppFolder, "*.anterior"));

            var result = await Install();
            Assert.Equal((InstallOutcome.Installed, true, null), (result.Outcome, result.ClaudeOpen, result.ClaudeFailed));
            Assert.Equal("ponte 1.8.0", File.ReadAllText(_paths.Bridge));
            Assert.Single(Directory.GetFiles(_paths.AppFolder, "*.anterior"));
            Assert.False(open.HasExited);
            Assert.True((await Install()).ClaudeOpen); // the same version again: Claude still has the old one
            Assert.Equal(RemoveOutcome.ClaudeOpen, (await Remove(erase: false)).Outcome);
            Assert.Equal("ponte 1.8.0", File.ReadAllText(_paths.Bridge));
            open.StandardInput.Close();
            await open.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        }
        for (var i = 0; i < 20 && Directory.GetFiles(_paths.AppFolder, "*.anterior").Length > 0; i++) // Windows may hold it for a moment more
        {
            await Install();
            await Task.Delay(100);
        }
        Assert.Empty(Directory.GetFiles(_paths.AppFolder, "*.anterior"));
    }

    [Fact]
    public async Task Without_the_part_of_Claude_the_rest_is_still_installed()
    {
        PutOldVersion();
        Directory.CreateDirectory(_paths.Bridge); // a folder where the file goes
        var result = await Install();
        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        Assert.NotNull(result.ClaudeFailed);
        Assert.Equal("1.8.0", File.ReadAllText(_paths.Exe));
        Assert.Contains("parte do Claude não foi instalada", InstallScreens.After(result, Installer().ReadFacts(), true).Warning);
        Directory.Delete(_paths.Bridge);

        _bridge = null; // a build of the project does not carry it
        Assert.Null((await Install()).ClaudeFailed);
        Assert.False(File.Exists(_paths.ClaudeExtension));
    }

    [Fact]
    public async Task A_copy_that_fails_keeps_the_bridge_that_worked()
    {
        await Install();
        _bridge = null;
        _brokenBridge = true;
        var result = await Install();
        Assert.Equal((InstallOutcome.Installed, "disco cheio"), (result.Outcome, result.ClaudeFailed));
        Assert.Equal("ponte 1.8.0", File.ReadAllText(_paths.Bridge));
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task Read_only_files_of_Claude_are_updated_too()
    {
        await Install();
        File.WriteAllText(_paths.Bridge + ".novo", "metade");
        foreach (var file in new[] { _paths.Bridge, _paths.ClaudeExtension, _paths.Bridge + ".novo" }) File.SetAttributes(file, FileAttributes.ReadOnly);
        _bridge = "ponte 1.9.0";
        Assert.Null((await Install()).ClaudeFailed);
        Assert.Equal("ponte 1.9.0", File.ReadAllText(_paths.Bridge));
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task An_update_of_the_bridge_cut_in_the_middle_starts_from_the_old_one()
    {
        await Install();
        File.Move(_paths.Bridge, _paths.Bridge + ".0a.anterior");
        File.WriteAllText(_paths.Bridge + ".novo", "metade");
        (_bridge, _brokenBridge) = (null, true);
        await Install();
        Assert.Equal("ponte 1.8.0", File.ReadAllText(_paths.Bridge));
        AssertNothingLeftOver();
    }

    [Fact]
    public async Task Trying_the_button_again_still_says_what_happened_to_Claude()
    {
        (_bridge, _brokenBridge, _windows.Deny) = (null, true, true);
        var installer = Installer();
        Assert.Equal("disco cheio", (await installer.InstallAsync(new Steps(_steps))).ClaudeFailed);
        _windows.Deny = false;
        var again = await installer.RegisterButtonAsync(new Steps(_steps));
        Assert.Equal((InstallOutcome.Installed, "disco cheio"), (again.Outcome, again.ClaudeFailed));
    }

    [Fact]
    public async Task While_Windows_waits_for_the_permission_Claude_cannot_open_it_and_refused_it_goes_back()
    {
        await Install();
        var wasThere = true;
        _windows.OnPermission = () => wasThere = File.Exists(_paths.Bridge);
        _windows.Deny = true;
        Assert.Equal(RemoveOutcome.Denied, (await Remove(erase: true)).Outcome);
        Assert.False(wasThere);
        Assert.Equal("ponte 1.8.0", File.ReadAllText(_paths.Bridge));
        AssertNothingLeftOver();

        _windows.OnPermission = () => throw new InvalidOperationException("inesperado");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Remove(erase: true));
        AssertNothingLeftOver();
        Assert.True(File.Exists(_paths.Bridge));
    }

    [Fact]
    public async Task With_Claude_open_nothing_is_removed_and_it_says_what_to_close()
    {
        await Install();
        var held = new FileStream(_paths.Bridge, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); // as Windows holds a program that is open
        var result = await Remove(erase: true, _paths.Exe);
        Assert.Equal(RemoveOutcome.ClaudeOpen, result.Outcome);
        Assert.Equal("Feche o Claude para continuar", InstallScreens.AfterRemoval(result, true, ButtonOwner.This).Title);
        Assert.Equal(ButtonOwner.This, ButtonFile.OwnerOf(_paths.ButtonFile, _paths.Exe));
        Assert.True(File.Exists(_paths.Bridge));

        held.Dispose();
        await Remove(erase: false, _paths.Exe); // the installed one leaves its own file for the exit, but Claude can open nothing more
        Assert.Equal([_paths.Exe], Directory.GetFiles(_paths.AppFolder));
    }

    /// <summary>Stops in the middle of the copy.</summary>
    private sealed class BrokenStream() : MemoryStream(new byte[300_000])
    {
        public override void CopyTo(Stream destination, int bufferSize)
        {
            destination.Write(new byte[1000]);
            throw new IOException("disco cheio");
        }
    }

    private sealed class FakeWindows(InstallPaths paths) : IWindowsSteps
    {
        public Action? OnPermission;
        public bool Deny, Open, IgnoreScripts, RegistryError, Unreadable;
        /// <summary>In the order it happened.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Did { get; } = [];
        public UninstallEntry? Entry;
        public string? FolderOnExit;
        public List<string> Scripts { get; } = [];

        public bool IsElevated => false;
        public string? VersionOf(string exe) => File.Exists(exe) && !Unreadable ? File.ReadAllText(exe) : null;
        public bool IsOpenElsewhere(string exe) => Open;
        public bool IsPowerBiOpen() => false;
        void IWindowsSteps.Open(string exe) { }

        public Task<ElevatedResult> RunAsAdministratorAsync(string script)
        {
            Did.Enqueue("permission");
            OnPermission?.Invoke();
            if (Deny) return Task.FromResult(new ElevatedResult(true, "cancelada"));
            Scripts.Add(script);
            if (!IgnoreScripts)
            {
                if (script == ButtonFile.DeleteScript(paths.ButtonFile)) File.Delete(paths.ButtonFile);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(paths.ButtonFile)!);
                    File.WriteAllText(paths.ButtonFile, ButtonFile.Json(paths.Exe, [1, 2, 3]));
                }
            }
            return Task.FromResult(new ElevatedResult(false, null));
        }

        public void WriteUninstallEntry(UninstallEntry entry) => Entry = RegistryError ? throw new UnauthorizedAccessException("registro bloqueado") : entry;
        public void RemoveUninstallEntry() => Entry = null;
        public void DeleteProgramAfterExit(string folder) => FolderOnExit = folder;

        public static async Task<int> RunAsync(string script)
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { CreateNoWindow = true })!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
            return process.ExitCode;
        }
    }
}
