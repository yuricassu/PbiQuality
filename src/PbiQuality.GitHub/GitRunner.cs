using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using PbiQuality.Files;

namespace PbiQuality.GitHub;

/// <summary>One run of git. The arguments are always whole texts, never put together from pieces: the architecture test reads them.</summary>
internal sealed record GitCommand(params string[] Arguments)
{
    /// <summary>The work repository; null for what does not need one.</summary>
    public string? Repository { get; init; }

    /// <summary>Writes what git reads; the stream is closed after it.</summary>
    public Func<Stream, CancellationToken, Task>? Input { get; init; }

    /// <summary>Reads what git writes, up to the end; null to have it in <see cref="GitResult.Output"/>.</summary>
    public Func<Stream, CancellationToken, Task>? Output { get; init; }

    /// <summary>Gets each line of what git says while it works; one of progress takes the place of the one before.</summary>
    public Action<string>? Said { get; init; }

    /// <summary>Only to sign in: everything else fails instead of opening a window.</summary>
    public bool MayOpenBrowser { get; init; }
}

/// <param name="Said">The error output, only to tell one answer from another: never shown nor kept, it may have addresses and folders.</param>
internal sealed record GitResult(int ExitCode, byte[] Output, string Said)
{
    public bool IsOk => ExitCode == 0;
    public string Text => Encoding.UTF8.GetString(Output);
}

internal interface IGitRunner
{
    /// <summary>Cancelled, or when reading its output fails, leaves no program of git running.</summary>
    /// <exception cref="RemoteException">There is no git that can be used, or it wrote too much.</exception>
    Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken);
}

/// <summary>
/// The only place that starts a program: the installed git, with an environment and a configuration of its own. Nothing of the git of the user is used,
/// nor any "GIT_…" variable, which could send the versions somewhere else.
/// </summary>
internal sealed partial class GitRunner : IGitRunner
{
    /// <summary>Older ones do not have all that is used here, or bring a credential manager that cannot list accounts.</summary>
    private static readonly Version Oldest = new(2, 45);

    private const int MaxOutput = 64 << 20;
    private const int MaxSaid = 64 << 10;
    private static readonly TimeSpan PipesClose = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The empty "helper" forgets the ones before it. "auto" is off: it would leave a program working after git ends. The last lines give up on a
    /// connection that stopped, instead of waiting for ever.
    /// </summary>
    private const string Configuration = """
        [credential]
        	helper =
        	helper = manager
        	namespace = pbiquality
        [http]
        	sslBackend = schannel
        	lowSpeedLimit = 1
        	lowSpeedTime = 60
        [core]
        	longpaths = true
        	protectNTFS = true
        [protocol]
        	allow = never
        [protocol "https"]
        	allow = always
        [init]
        	defaultBranch = main
        [gc]
        	auto = 0
        [maintenance]
        	auto = false

        """;

    /// <summary>
    /// Of a work repository. It obeys no hook: the folder of them is inside a file, where nobody can put one. The names of the files go as they are, even
    /// two that Windows would take for the same.
    /// </summary>
    private const string RepositoryConfiguration = """
        [core]
        	repositoryformatversion = 0
        	bare = true
        	filemode = false
        	symlinks = false
        	ignorecase = false
        	hooksPath = "{0}"

        """;

    private readonly string _folder;
    private readonly Func<string?> _find;
    private readonly string _protocol;
    private string? _git;

    /// <param name="folder">Of PbiQuality: git runs in it, and its configuration is there.</param>
    public GitRunner(string folder) : this(folder, GitLocator.Find, "https") { }

    /// <param name="protocol">For the tests, which send to a folder.</param>
    internal GitRunner(string folder, Func<string?> find, string protocol) => (_folder, _find, _protocol) = (Path.GetFullPath(folder), find, protocol);

    private string ConfigurationFile => Path.Combine(_folder, "gitconfig");

    /// <summary>Inside a file: there is nothing there, and nobody can put anything there.</summary>
    private string Nowhere => Path.Combine(ConfigurationFile, "none");

    public async Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Before every run: whoever changed them does not change what git does.
        Write(ConfigurationFile, Configuration);
        if (command.Repository is { } repository) Write(Path.Combine(repository, "config"), RepositoryConfiguration.Replace("{0}", Nowhere.Replace('\\', '/')));
        if (_git is null)
        {
            var git = _find() ?? throw GitAnswer.Missing();
            CheckVersion((await StartAsync(git, new GitCommand("version"), cancellationToken)).Text);
            _git = git;
        }
        return await StartAsync(_git, command, cancellationToken);
    }

    /// <exception cref="RemoteException"/>
    internal static void CheckVersion(string text)
    {
        if (VersionPattern().Match(text) is not { Success: true } found) throw GitAnswer.Missing();
        if (Version.Parse(found.Value) < Oldest) throw GitAnswer.TooOld(found.Value);
    }

    private async Task<GitResult> StartAsync(string git, GitCommand command, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = StartOf(git, command) };
        try { process.Start(); }
        catch (Win32Exception)
        {
            _git = null; // removed meanwhile: looks for it again the next time
            throw GitAnswer.Missing();
        }

        var output = new MemoryStream();
        var said = new StringBuilder();
        var failed = new TaskCompletionSource();
        // All together: git stops when one of the pipes is full.
        var pipes = Task.WhenAll(
            Pump(async () => await (command.Output ?? Collect)(process.StandardOutput.BaseStream, cancellationToken)),
            Pump(ListenAsync),
            Pump(WriteAsync));
        try
        {
            // The first that fails ends it all: the others would wait for a git that waits for them.
            await await Task.WhenAny(pipes, failed.Task).WaitAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return new GitResult(process.ExitCode, output.ToArray(), said.ToString());
        }
        catch
        {
            ProcessTree.Kill(process);
            process.StandardOutput.Dispose(); // what is not of git ends when nobody reads it
            // The pipes end when git does. Not waited for ever: something else may still have them.
            await Task.WhenAny(pipes, Task.Delay(PipesClose, CancellationToken.None));
            throw;
        }
        finally
        {
            // Process does not close them.
            process.StandardOutput.Dispose();
            process.StandardError.Dispose();
            // Seen here, so that nobody is told again of what was already thrown.
            foreach (var task in new[] { pipes, failed.Task }) _ = task.ContinueWith(t => t.Exception, TaskScheduler.Default);
        }

        async Task Pump(Func<Task> work)
        {
            try { await work(); }
            catch (Exception ex)
            {
                failed.TrySetException(ex);
                throw;
            }
        }

        async Task Collect(Stream stream, CancellationToken token)
        {
            var buffer = new byte[1 << 16];
            for (int read; (read = await stream.ReadAsync(buffer, token)) > 0;)
            {
                output.Write(buffer, 0, read);
                if (output.Length > MaxOutput) throw GitAnswer.TooLarge();
            }
        }

        async Task ListenAsync()
        {
            // Up to the end also when cancelled: what git says last tells how far a sending got.
            var buffer = new char[4096];
            var line = new StringBuilder();
            for (int read; (read = await process.StandardError.ReadAsync(buffer, CancellationToken.None)) > 0;)
            {
                said.Append(buffer, 0, read);
                if (said.Length > MaxSaid) said.Remove(0, said.Length - MaxSaid);
                if (command.Said is null) continue;
                for (var i = 0; i < read; i++)
                {
                    var c = buffer[i];
                    if (c is not ('\r' or '\n')) line.Append(c);
                    if (line.Length > 0 && (c is '\r' or '\n' || line.Length > MaxSaid))
                    {
                        command.Said(line.ToString());
                        line.Clear();
                    }
                }
            }
            if (line.Length > 0) command.Said?.Invoke(line.ToString());
        }

        async Task WriteAsync()
        {
            try
            {
                await using var stream = process.StandardInput.BaseStream;
                if (command.Input is not null) await command.Input(stream, cancellationToken);
            }
            catch (IOException) { /* git ended before reading everything: its exit code says why */ }
        }
    }

    private ProcessStartInfo StartOf(string git, GitCommand command)
    {
        var start = new ProcessStartInfo(git)
        {
            WorkingDirectory = _folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in command.Arguments) start.ArgumentList.Add(argument);

        var environment = start.Environment;
        foreach (var name in environment.Keys.Where(IsForeign).ToList()) environment.Remove(name);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.System);
        environment["PATH"] = string.Join(Path.PathSeparator, Path.GetDirectoryName(git), windows);
        // There may be a ".netrc" with a password in the folder of the user: with it, a private repository would answer as if it were public.
        environment["HOME"] = _folder;
        environment["LC_ALL"] = "C";
        environment["GIT_CONFIG_NOSYSTEM"] = "1";
        environment["GIT_CONFIG_GLOBAL"] = ConfigurationFile;
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_ALLOW_PROTOCOL"] = _protocol;
        // Even when none is needed: git would look for one in the folders above, and obey the configuration of a repository of the user.
        environment["GIT_DIR"] = command.Repository ?? Nowhere;
        // Or a file "commondir" planted in it would make git read the configuration of another place.
        if (command.Repository is not null) environment["GIT_COMMON_DIR"] = command.Repository;
        if (!command.MayOpenBrowser) environment["GCM_INTERACTIVE"] = "never";
        return start;
    }

    /// <summary>SSH_ASKPASS is what git runs to ask for a password when there is no console.</summary>
    private static bool IsForeign(string name) =>
        name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("GCM_", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SSH_ASKPASS", StringComparison.OrdinalIgnoreCase) || name.Equals("XDG_CONFIG_HOME", StringComparison.OrdinalIgnoreCase);

    private static void Write(string file, string text)
    {
        if (IsWritten()) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try { JsonFiles.ReplaceTextDurably(file, text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && IsWritten()) { /* another window wrote the same */ }

        bool IsWritten()
        {
            try { return File.ReadAllText(file) == text; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    [GeneratedRegex(@"\d+\.\d+(\.\d+)?")]
    private static partial Regex VersionPattern();
}
