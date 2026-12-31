using System.Collections.Concurrent;
using System.IO;
using System.Text;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;

namespace PbiQuality.Tests.GitHub;

/// <summary>The installed git with a repository in a folder in the place of GitHub, and made up answers for the accounts and for who has none.</summary>
internal sealed class FolderGitHub(string folder, string remote) : IGitRunner
{
    public static readonly GitResult AsksForAccount = Fails("fatal: could not read Username for 'https://github.com': terminal prompts disabled");

    private readonly GitRunner _git = new(folder, GitLocator.Find, "file");

    public List<string> Accounts { get; } = ["ana-lima"];
    public ConcurrentQueue<GitCommand> Commands { get; } = [];

    /// <summary>An answer instead of the one of git; null to let git answer.</summary>
    public Func<GitCommand, GitResult?> Answer { get; set; } = _ => null;

    /// <summary>Runs before a command goes to git.</summary>
    public Func<GitCommand, Task> Before { get; set; } = _ => Task.CompletedTask;

    public static GitResult Fails(string said, int code = 128) => new(code, [], said);
    public static bool IsAnonymous(GitCommand command) => command.Arguments.Contains("credential.helper=");
    public static bool Is(GitCommand command, string name) => command.Arguments.Contains(name);

    public async Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken)
    {
        Commands.Enqueue(command);
        await Before(command);
        if (Answer(command) is { } answer) return answer;
        if (Is(command, "credential-manager")) return Account(command.Arguments);
        if (IsAnonymous(command)) return AsksForAccount;
        var url = $"file:///{remote.Replace('\\', '/')}";
        return await _git.RunAsync(command with { Arguments = [.. command.Arguments.Select(a => a.StartsWith("https://", StringComparison.Ordinal) ? url : a)] }, cancellationToken);
    }

    private GitResult Account(string[] arguments)
    {
        if (arguments[2] == "logout") Accounts.Remove(arguments[3]);
        return new GitResult(0, [], arguments[2] == "list" ? string.Concat(Accounts.Select(a => a + "\r\n")) : "");
    }
}

/// <summary>Folders that go away at the end, one of them the repository "in GitHub".</summary>
public abstract class GitTestBed : IDisposable
{
    protected string Root { get; } = Directory.CreateTempSubdirectory("pbiq-github-").FullName;
    private protected static readonly RemoteTarget Target = new(RepositoryAddress.TryParse("ana/vendas", out var address) ? address : throw new InvalidOperationException(), "ana-lima");
    protected static readonly CancellationToken None = CancellationToken.None;

    protected string Remote => Path.Combine(Root, "remoto.git");

    protected GitTestBed()
    {
        Git("init", "--quiet", "--initial-branch=main");
        Git("config", "uploadpack.allowFilter", "true"); // like GitHub
    }

    public void Dispose() => Delete(Root);

    internal static void Delete(string folder)
    {
        // What git started, or an antivirus, may still be there for a moment.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception ex) when (attempt < 50 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    /// <summary>Git runs in the folder of the computer, and Windows does not rename the folder where a program is running.</summary>
    protected async Task NothingRuns(string name = "este")
    {
        Assert.Empty(GitProcesses.Of(Root));
        var folder = Path.Combine(Root, name);
        for (var attempt = 1; ; attempt++)
        {
            try { Directory.Move(folder, folder + "-parado"); break; }
            catch (IOException) when (attempt < 10) { await Task.Delay(100); } // an antivirus; a git would stay
        }
        Directory.Move(folder + "-parado", folder);
    }

    /// <summary>What a computer keeps, in bytes.</summary>
    protected long SizeOf(string name) => new DirectoryInfo(Path.Combine(Root, name)).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    /// <summary>One computer, or one window: the folder says which.</summary>
    private protected (GitVersions Versions, FolderGitHub Git) Computer(string name = "este")
    {
        var git = new FolderGitHub(Path.Combine(Root, name), Remote);
        return (new GitVersions(Path.Combine(Root, name), git, [TimeSpan.Zero, TimeSpan.FromMilliseconds(100)]), git);
    }

    /// <summary>Runs git in the repository "in GitHub".</summary>
    protected string Git(params string[] arguments) => GitWith(null, arguments);

    protected string GitWith(byte[]? input, params string[] arguments)
    {
        var git = new GitRunner(Path.Combine(Root, "apoio"), GitLocator.Find, "file");
        // By the option, and not as a work repository, which gets a configuration of its own.
        // Outside of the threads of xUnit: it has as many as the cores, and git could only go on in one of them. With all of them waiting here, none is left.
        var result = Task.Run(() => git.RunAsync(new GitCommand(["--git-dir", Remote, .. arguments])
        {
            Input = input is null ? null : async (stream, token) => await stream.WriteAsync(input, token),
        }, None)).GetAwaiter().GetResult();
        Assert.True(result.IsOk, result.Said);
        return result.Text.TrimEnd('\n');
    }

    /// <summary>Puts files in the repository "in GitHub" without PbiQuality.</summary>
    /// <param name="files">Each one: mode, path and content.</param>
    protected string Commit(string branch, string message, params (string Mode, string Path, string Content)[] files)
    {
        var text = new StringBuilder($"commit refs/heads/{branch}\nmark :1\ncommitter outra <outra@exemplo.com> 1700000000 +0000\ndata {Encoding.UTF8.GetByteCount(message)}\n{message}\n");
        if (Git("for-each-ref", $"refs/heads/{branch}").Length > 0) text.Append($"from refs/heads/{branch}^0\n");
        foreach (var (mode, path, content) in files)
            text.Append(mode == "160000" ? $"M 160000 {content} {path}\n" : $"M {mode} inline {path}\ndata {Encoding.UTF8.GetByteCount(content)}\n{content}\n");
        return GitWith(Encoding.UTF8.GetBytes(text + "get-mark :1\ndone\n"), "fast-import", "--quiet", "--done");
    }

    protected static ProjectPackage Package(params (string Path, string Content)[] files) =>
        new(files.Select(f => new PackageFile(f.Path, Encoding.UTF8.GetBytes(f.Content))).ToList());

    protected static ProjectPackage Small(string content = "model Model") => Package(("Vendas.SemanticModel/definition/model.tmdl", content));

    protected static RemoteVersionInfo Info(int minute = 15, string? comment = "Antes de refazer margem") =>
        new(new DateTimeOffset(2026, 12, 29, 10, minute, 0, 123, TimeSpan.FromHours(-3)).AddTicks(4567), comment, "2.3.0") { Score = 88, ScoreVersion = 5 };

    private protected static async Task<RemoteException> Fails(RemoteProblem problem, Func<Task> work)
    {
        var ex = await Assert.ThrowsAsync<RemoteException>(work);
        Assert.Equal(problem, ex.Problem);
        Assert.EndsWith(".", ex.Message);
        Assert.Null(ex.InnerException);
        return ex;
    }

    /// <summary>A program of the repository "in GitHub" that tells that it started and does not end.</summary>
    protected Task Hang(string hook)
    {
        var started = Path.Combine(Root, "comecou");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Remote, "hooks")).FullName, hook),
            $"#!/bin/sh\n: > '{started.Replace('\\', '/')}'\nwhile :; do sleep 1; done\n");
        return Task.Run(async () =>
        {
            for (var i = 0; i < 600 && !File.Exists(started); i++) await Task.Delay(50);
            Assert.True(File.Exists(started), "the sending did not start");
        });
    }

    /// <summary>What was sent, in the order it arrived.</summary>
    protected IReadOnlyList<string> Commits() =>
        Git("for-each-ref", "refs/heads/main").Length == 0 ? [] : Git("rev-list", "--reverse", "main").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    protected sealed class Progress(Action<double> report) : IProgress<double> { public void Report(double value) => report(value); }
}
