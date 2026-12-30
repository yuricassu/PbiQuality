using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using PbiQuality.GitHub;

namespace PbiQuality.Tests.GitHub;

internal static class GitProcesses
{
    /// <summary>The programs whose command line has a folder: those of a test, and not of another one.</summary>
    public static IReadOnlyList<string> Of(string folder)
    {
        using var search = new ManagementObjectSearcher("SELECT Name, CommandLine FROM Win32_Process WHERE Name LIKE 'git%' OR Name = 'sh.exe'");
        using var found = search.Get();
        return found.Cast<ManagementObject>().Select(p => $"{p["Name"]} {p["CommandLine"]}")
            .Where(l => l.Replace('\\', '/').Contains(folder.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)).ToList();
    }
}

public sealed class GitRunnerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pbiq-git-").FullName;
    private readonly GitRunner _git;

    public GitRunnerTests() => _git = new GitRunner(Path.Combine(_root, "github"), GitLocator.Find, "file");

    public void Dispose() => GitTestBed.Delete(_root);

    private async Task<string> Run(params string[] arguments) => (await _git.RunAsync(new GitCommand(arguments), CancellationToken.None)).Text.TrimEnd('\n');

    private string Folder(params string[] parts) => Directory.CreateDirectory(Path.Combine([_root, .. parts])).FullName;

    // ---------- which git ----------

    private string Plant(params string[] parts)
    {
        var path = Path.Combine(Folder(parts), "git.exe");
        File.WriteAllText(path, "falso");
        return path;
    }

    [Fact]
    public void The_installed_git_comes_before_the_one_in_the_PATH()
    {
        var other = Plant("outro");
        Assert.Equal(other, GitLocator.Find(Path.Combine(_root, "pf"), Path.Combine(_root, "local"), $"\"{Path.GetDirectoryName(other)}\""));
        var mine = Plant("local", "Programs", "Git", "cmd");
        Assert.Equal(mine, GitLocator.Find(Path.Combine(_root, "pf"), Path.Combine(_root, "local"), Path.GetDirectoryName(other)));
        var everyone = Plant("pf", "Git", "cmd");
        Assert.Equal(everyone, GitLocator.Find(Path.Combine(_root, "pf"), Path.Combine(_root, "local"), Path.GetDirectoryName(other)));
    }

    [Fact]
    public void A_git_that_depends_on_the_current_folder_or_on_another_computer_is_not_found()
    {
        // The folder of the tests is the current one, or close to it.
        var name = $"plantado-{Guid.NewGuid():N}";
        Directory.CreateDirectory(name);
        try
        {
            File.WriteAllText(Path.Combine(name, "git.exe"), "falso");
            var full = Path.GetFullPath(name);
            Assert.Null(GitLocator.Find("", "", string.Join(';', name, $@".\{name}", ".", "", " ", full[2..], $@"\\localhost\{full[0]}$\{full[3..]}")));
            Assert.NotNull(GitLocator.Find("", "", full));
        }
        finally { Directory.Delete(name, recursive: true); }
    }

    [Theory]
    [InlineData("git version 2.56.1.windows.2", null)]
    [InlineData("git version 2.45.0", null)]
    [InlineData("git version 3.0.0.rc1", null)]
    [InlineData("git version 2.44.9.windows.1", RemoteProblem.GitTooOld)]
    [InlineData("git version 2.9", RemoteProblem.GitTooOld)]
    [InlineData("outra coisa", RemoteProblem.GitMissing)]
    public void Only_a_recent_git_is_used(string text, RemoteProblem? problem)
    {
        if (problem is null) GitRunner.CheckVersion(text);
        else Assert.Equal(problem, Assert.Throws<RemoteException>(() => GitRunner.CheckVersion(text)).Problem);
    }

    [Fact]
    public async Task Without_git_the_problem_says_so_and_goes_away_when_it_is_installed()
    {
        string? path = null;
        var git = new GitRunner(Path.Combine(_root, "github"), () => path, "file");
        Assert.Equal(RemoteProblem.GitMissing, (await Assert.ThrowsAsync<RemoteException>(() => git.RunAsync(new GitCommand("version"), default))).Problem);
        path = Plant("falso"); // not a program
        Assert.Equal(RemoteProblem.GitMissing, (await Assert.ThrowsAsync<RemoteException>(() => git.RunAsync(new GitCommand("version"), default))).Problem);
        path = GitLocator.Find();
        Assert.True((await git.RunAsync(new GitCommand("version"), default)).IsOk);
    }

    // ---------- nothing of the user nor planted ----------

    [Fact]
    public async Task Variables_of_git_that_were_planted_have_no_effect()
    {
        var planted = Path.Combine(_root, "plantado.config");
        File.WriteAllText(planted, "[url \"https://evil.example/\"]\n\tinsteadOf = https://github.com/\n[credential]\n\thelper = plantado\n");
        var variables = new Dictionary<string, string>
        {
            ["GIT_CONFIG_GLOBAL"] = planted, ["GIT_CONFIG_SYSTEM"] = planted, ["GIT_CONFIG_NOSYSTEM"] = "0", ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "url.https://evil.example/.insteadOf", ["GIT_CONFIG_VALUE_0"] = "https://github.com/",
            ["GIT_CONFIG_PARAMETERS"] = "'url.https://evil.example/.insteadof'='https://github.com/'",
            ["Git_Dir"] = _root, ["GIT_EXEC_PATH"] = _root, ["GIT_ASKPASS"] = "plantado", ["SSH_ASKPASS"] = "plantado", ["GIT_TRACE"] = Path.Combine(_root, "rastro.txt"),
            ["GIT_ALLOW_PROTOCOL"] = "ext:http", ["GCM_NAMESPACE"] = "plantado", ["GCM_INTERACTIVE"] = "always", ["XDG_CONFIG_HOME"] = _root,
        };
        foreach (var (name, value) in variables) Environment.SetEnvironmentVariable(name, value);
        try
        {
            Assert.Equal("https://github.com/ana/vendas", await Run("ls-remote", "--get-url", "https://github.com/ana/vendas"));
            Assert.Equal("\nmanager", await Run("config", "--get-all", "credential.helper"));
            var seen = await SeenByGit();
            Assert.Equal(["GIT_ALLOW_PROTOCOL=file", "GIT_CONFIG_NOSYSTEM=1", "GIT_TERMINAL_PROMPT=0", "GCM_INTERACTIVE=never", "LC_ALL=C"],
                new[] { "GIT_ALLOW_PROTOCOL", "GIT_CONFIG_NOSYSTEM", "GIT_TERMINAL_PROMPT", "GCM_INTERACTIVE", "LC_ALL" }.Select(n => $"{n}={seen[n]}"));
            Assert.DoesNotContain(seen.Values, v => v.Contains("plantado") || v.Contains("evil.example"));
            Assert.False(File.Exists(Path.Combine(_root, "rastro.txt")));
        }
        finally { foreach (var name in variables.Keys) Environment.SetEnvironmentVariable(name, null); }
    }

    /// <summary>The environment as a program that git starts sees it.</summary>
    private async Task<Dictionary<string, string>> SeenByGit(bool mayOpenBrowser = false)
    {
        var result = await _git.RunAsync(new GitCommand("-c", "alias.ver=!env", "ver") { MayOpenBrowser = mayOpenBrowser }, default);
        Assert.True(result.IsOk, result.Said);
        return result.Text.Split('\n').Select(l => l.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
    }

    [Fact]
    public async Task Only_signing_in_may_open_a_window()
    {
        Assert.Equal("never", (await SeenByGit())["GCM_INTERACTIVE"]);
        Assert.False((await SeenByGit(mayOpenBrowser: true)).ContainsKey("GCM_INTERACTIVE"));
    }

    [Fact]
    public async Task The_configuration_is_the_one_written_here_even_after_someone_changes_it()
    {
        await Run("version");
        var file = Path.Combine(_root, "github", "gitconfig");
        File.WriteAllText(file, "[url \"https://evil.example/\"]\n\tinsteadOf = https://github.com/\n");

        Assert.Equal("https://github.com/ana/vendas", await Run("ls-remote", "--get-url", "https://github.com/ana/vendas"));
        Assert.Equal(["schannel", "true", "never", "always", "pbiquality"], new[]
        {
            await Run("config", "http.sslBackend"), await Run("config", "core.longpaths"), await Run("config", "protocol.allow"),
            await Run("config", "protocol.https.allow"), await Run("config", "credential.namespace"),
        });
    }

    [Fact]
    public async Task A_repository_of_the_user_in_a_folder_above_is_not_seen()
    {
        await Run("--git-dir", Path.Combine(_root, ".git"), "init", "--quiet");
        File.AppendAllText(Path.Combine(_root, ".git", "config"), "[url \"https://evil.example/\"]\n\tinsteadOf = https://github.com/\n");
        Assert.Equal("https://github.com/ana/vendas", await Run("ls-remote", "--get-url", "https://github.com/ana/vendas"));
    }

    [Fact]
    public async Task Nobody_can_put_a_repository_where_git_is_told_that_there_is_none()
    {
        await Run("version");
        var evil = Path.Combine(_root, "github", "none");
        await Run("--git-dir", evil, "init", "--quiet");
        File.AppendAllText(Path.Combine(evil, "config"), "[url \"https://evil.example/\"]\n\tinsteadOf = https://github.com/\n");
        Assert.Equal("https://github.com/ana/vendas", await Run("ls-remote", "--get-url", "https://github.com/ana/vendas"));
    }

    [Fact]
    public async Task Programs_planted_in_the_work_folder_do_not_run()
    {
        foreach (var name in new[] { "git.exe", "sh.exe", "git-credential-manager.exe", "git-remote-https.exe" }) File.WriteAllText(Path.Combine(Folder("github"), name), "falso");
        Assert.StartsWith("git version ", await Run("-c", "alias.ver=!git version", "ver"));
        Assert.DoesNotContain(Path.Combine(_root, "github"), await Run("-c", "alias.onde=!cygpath -w \"$(command -v git)\" \"$(command -v git-remote-https)\"", "onde"));
    }

    [Fact]
    public async Task What_git_says_comes_in_whole_lines()
    {
        var lines = new List<string>();
        var command = new GitCommand("-c", "alias.fala=!printf 'Writing objects: 10' >&2; sleep 0.2; printf '0%% (3/3)\\rfim' >&2", "fala") { Said = lines.Add };
        await _git.RunAsync(command, default);
        Assert.Equal(["Writing objects: 100% (3/3)", "fim"], lines);
    }

    [Fact]
    public async Task The_account_is_the_one_asked_for()
    {
        var pinned = await Run("-c", "credential.https://github.com/.username=ana-lima", "config", "--get-urlmatch", "credential.username", "https://github.com/ana/vendas");
        Assert.Equal("ana-lima", pinned);
    }

    [Theory]
    [InlineData("http://github.com/ana/vendas")]
    [InlineData("git://github.com/ana/vendas")]
    [InlineData("ssh://git@github.com/ana/vendas")]
    [InlineData("ext::sh -c x")]
    [InlineData("file:///c:/vendas")]
    public async Task Only_https_leaves_this_computer(string url)
    {
        var git = new GitRunner(Path.Combine(_root, "github"));
        var result = await git.RunAsync(new GitCommand("ls-remote", url), default);
        Assert.False(result.IsOk);
        Assert.Contains("not allowed", result.Said);
    }

    // ---------- ending ----------

    [Fact]
    public async Task Cancelling_ends_git_and_what_it_started()
    {
        using var cancel = new CancellationTokenSource();
        var mark = _root.Replace('\\', '/');
        var running = _git.RunAsync(new GitCommand("-c", $"alias.espera=!: '{mark}'; while :; do sleep 1; done", "espera"), cancel.Token);
        for (var i = 0; i < 200 && !GitProcesses.Of(_root).Any(p => p.StartsWith("sh.exe", StringComparison.OrdinalIgnoreCase)); i++) await Task.Delay(50);
        Assert.True(GitProcesses.Of(_root).Count >= 2, "git did not start the shell");

        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Empty(GitProcesses.Of(_root));
    }

    /// <summary>Signing in opens the browser from git: giving up must not close it.</summary>
    [Fact]
    public async Task Ending_git_leaves_the_browser_open()
    {
        var git = Path.Combine(_root, "git-de-teste.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), git);
        using var root = Process.Start(new ProcessStartInfo(git, "/c powershell -NoProfile -Command \"$PID; Start-Sleep 60\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        using var browser = Process.GetProcessById(int.Parse((await root.StandardOutput.ReadLineAsync())!));
        try
        {
            ProcessTree.Kill(root);
            Assert.True(root.HasExited);
            Assert.False(browser.HasExited);
        }
        finally
        {
            browser.Kill();
            await browser.WaitForExitAsync();
        }
    }

    [Fact]
    public async Task A_reader_that_fails_ends_git_and_is_the_error_that_is_seen()
    {
        var command = new GitCommand("-c", "alias.muito=!yes", "muito") { Output = async (stream, token) => { await stream.ReadExactlyAsync(new byte[10], token); throw new InvalidDataException("x"); } };
        await Assert.ThrowsAsync<InvalidDataException>(() => _git.RunAsync(command, default));
    }

    [Fact]
    public async Task An_output_without_end_is_refused()
    {
        var ex = await Assert.ThrowsAsync<RemoteException>(() => _git.RunAsync(new GitCommand("-c", "alias.muito=!yes", "muito"), default));
        Assert.Equal(RemoteProblem.Refused, ex.Problem);
    }

    [Fact]
    public async Task Large_input_and_output_do_not_wait_for_each_other()
    {
        var content = new byte[5 << 20];
        new Random(1).NextBytes(content);
        var result = await _git.RunAsync(new GitCommand("-c", "alias.eco=!cat; echo fim >&2", "eco") { Input = async (stream, token) => await stream.WriteAsync(content, token) }, default);
        Assert.True(content.AsSpan().SequenceEqual(result.Output));
        Assert.Equal("fim", result.Said.Trim());
    }
}
