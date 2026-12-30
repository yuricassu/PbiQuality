using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PbiQuality.Files.Versions;

namespace PbiQuality.GitHub;

/// <summary>The branches of a repository of GitHub, when it was asked.</summary>
/// <param name="Tip">The last commit; null when it is empty.</param>
/// <param name="HasMore">It has other branches, or tags: until it is marked as of PbiQuality, a sign that it is of something else.</param>
internal sealed record RemoteState(string? Tip, bool HasMore)
{
    private const string Main = "refs/heads/main";

    /// <summary>"main", or the only branch there is: GitHub lets the user give another name to the one it creates.</summary>
    /// <param name="text">What "ls-remote" wrote.</param>
    public static RemoteState Of(string text)
    {
        var names = new Dictionary<string, string>();
        foreach (var line in text.Split('\n'))
            if (line.TrimEnd('\r').Split('\t') is [var id, var name] && WorkRepository.IsId(id) && name != "HEAD" && !name.StartsWith("refs/pull/", StringComparison.Ordinal))
                names[name] = id;
        var branches = names.Keys.Where(n => n.StartsWith("refs/heads/", StringComparison.Ordinal)).ToList();
        var branch = names.ContainsKey(Main) ? Main : branches.Count == 1 ? branches[0] : null;
        return new RemoteState(branch is null ? null : names[branch], names.Count > (branch is null ? 0 : 1));
    }
}

/// <summary>
/// The repository of this computer for one of GitHub: only what git keeps, no files of the project. It is never one of the user. Two windows may use it at
/// the same time: each one gives a name of its own to what it does, and nothing is ever taken away while it is in use.
/// </summary>
internal sealed partial class WorkRepository
{
    public const string Reports = "relatorios";
    private const string Marker = "pbiquality.json";
    private const string MarkerText = """{ "app": "PbiQuality", "format": 1 }""" + "\n";
    private const int MarkerFormat = 1;

    /// <summary>The last commit that was brought with everything before it.</summary>
    private const string Brought = "refs/pbiquality/main";

    public const int MaxFiles = 20_000;
    /// <summary>GitHub does not accept larger ones.</summary>
    public const long MaxFile = 100L << 20;
    public const long MaxVersion = 256L << 20;
    private const int MaxVersions = 5_000;
    private const int MaxCommit = 32 << 10;
    private static readonly TimeSpan Abandoned = TimeSpan.FromHours(24);

    private readonly IGitRunner _git;
    private readonly string _path;

    private WorkRepository(IGitRunner git, string path) => (_git, _path) = (git, path);

    public static async Task<WorkRepository> OpenAsync(IGitRunner git, string folder, RepositoryAddress address, CancellationToken cancellationToken)
    {
        // "~" is not in the name of an owner: two addresses never give the same folder. GitHub does not tell upper case from lower case.
        var path = Path.Combine(folder, $"{address.Owner}~{address.Name}.git".ToLowerInvariant());
        if (!File.Exists(Path.Combine(path, "HEAD")))
        {
            var unfinished = Path.Combine(folder, $"new-{Guid.NewGuid():N}");
            try
            {
                Check(await git.RunAsync(new GitCommand("init", "--bare", "--quiet", "--template=", unfinished), cancellationToken));
                Directory.Move(unfinished, path);
            }
            catch (IOException ex) when (ex is not RemoteException && File.Exists(Path.Combine(path, "HEAD"))) { /* another window made it first */ }
            finally { TryDelete(unfinished); }
        }
        CleanUnfinished(path);
        return new WorkRepository(git, path);
    }

    /// <summary>A whole identifier, and nothing that git could take for an option.</summary>
    public static bool IsId(string text) => IdPattern().IsMatch(text);

    /// <summary>One folder, with a name that every Windows accepts.</summary>
    public static bool IsReport(string name) =>
        name.Length is > 0 and <= 200 && name.Trim() == name && !name.EndsWith('.') && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0
        && !name.Any(char.IsControl) && !Reserved().IsMatch(name);

    /// <summary>Brings what this computer does not have yet.</summary>
    /// <param name="pin">The account, as an option of git.</param>
    public async Task BringAsync(RemoteTarget target, string pin, string tip, Action<double>? progress, CancellationToken cancellationToken)
    {
        var brought = await RunAsync(new GitCommand("rev-parse", "--quiet", "--verify", Brought), cancellationToken);
        if (brought.Text.Trim() == tip) return;

        var result = await RunAsync(new GitCommand("-c", pin, "fetch", "--progress", "--no-tags", "--no-write-fetch-head", target.Address.Url, tip)
        {
            Said = Percent(Receiving(), progress),
        }, cancellationToken);
        if (!result.IsOk)
        {
            var failure = GitAnswer.Failure(result, target);
            if (failure.Problem == RemoteProblem.Unexpected) Discard();
            throw failure;
        }
        await NoteAsync(tip);
    }

    /// <summary>So that the next time only what is new comes. Another window may be doing the same: not important.</summary>
    public Task NoteAsync(string tip) => RunQuietlyAsync(new GitCommand("update-ref", Brought, tip));

    /// <summary>Whether a commit already has the marker of PbiQuality.</summary>
    /// <exception cref="RemoteException"><see cref="RemoteProblem.NotOurs"/></exception>
    public async Task<bool> IsMarkedAsync(RemoteState state, CancellationToken cancellationToken)
    {
        if (state.Tip is null) return state.HasMore ? throw NotOurs() : false;
        var entries = await TreeAsync(state.Tip, cancellationToken);
        if (entries.Find(e => e.Path == Marker) is { } marker)
        {
            var format = marker.IsFile && await ReadAsync([marker.Id], "blob", MaxCommit, null, cancellationToken) is [{ } content] ? FormatOf(content) : null;
            return format switch
            {
                null => throw NotOurs(),
                > MarkerFormat => throw new RemoteException(RemoteProblem.NotOurs, "Este repositório foi usado por uma versão mais nova do PbiQuality. Atualize o PbiQuality neste computador."),
                _ => true,
            };
        }
        return state.HasMore || !entries.All(e => e.IsFile && StartingFile().IsMatch(e.Path)) ? throw NotOurs() : false;
    }

    public async Task<IReadOnlyList<string>> ReportsAsync(string tip, CancellationToken cancellationToken)
    {
        if ((await TreeAsync(tip, cancellationToken)).Find(e => e.Path == Reports && e.IsFolder) is not { } folder) return [];
        return (await TreeAsync(folder.Id, cancellationToken)).Where(e => e.IsFolder && IsReport(e.Path)).Select(e => e.Path).ToList();
    }

    /// <summary>The versions up to a commit, in the order of git. What is not exactly a version is left out.</summary>
    public async Task<IReadOnlyList<RemoteVersion>> VersionsAsync(string tip, string report, CancellationToken cancellationToken)
    {
        var ids = LinesOf(await LocalAsync(new GitCommand("rev-list", $"--max-count={MaxVersions}", tip), cancellationToken));
        var commits = await ReadAsync(ids, "commit", MaxCommit, null, cancellationToken);
        return ids.Zip(commits, (id, content) => content is null ? null : VersionMessage.Read(id, content)).OfType<RemoteVersion>().Where(v => v.Report == report).ToList();
    }

    /// <summary>Whether a commit is the other one, or comes before it.</summary>
    public async Task<bool> HasAsync(string tip, string commit, CancellationToken cancellationToken) =>
        (await RunAsync(new GitCommand("merge-base", "--is-ancestor", commit, tip), cancellationToken)).IsOk;

    /// <summary>Makes the commit of a version after another one, changing only the folder of its report.</summary>
    /// <param name="parent">Null for the first of the repository.</param>
    /// <returns>The commit, still only on this computer.</returns>
    public async Task<string> CommitAsync(string? parent, bool isMarked, string report, RemoteVersionInfo info, ProjectPackage package, string account, CancellationToken cancellationToken)
    {
        // It has to have a name while it is made, and the name is not used again.
        var name = $"refs/pbiquality/send-{Guid.NewGuid():N}";
        try
        {
            var result = await RunAsync(new GitCommand("fast-import", "--quiet", "--done", "--date-format=raw") { Input = WriteAsync }, cancellationToken);
            var id = result.Text.Trim();
            if (result.IsOk && IsId(id)) return id;
            throw new RemoteException(RemoteProblem.Unexpected, "O Git não conseguiu preparar os arquivos desta versão. Nada foi enviado.");
        }
        finally
        {
            // The commit stays without a name, which is enough: nothing here deletes what has none.
            await RunQuietlyAsync(new GitCommand("update-ref", "-d", name));
            DeleteCrashReports();
        }

        async Task WriteAsync(Stream git, CancellationToken token)
        {
            await using var stream = new BufferedStream(git, 1 << 16);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            await Text($"commit {name}\nmark :1\n");
            await Text($"author {account} <{account}@users.noreply.github.com> {now} +0000\n");
            await Text($"committer {account} <{account}@users.noreply.github.com> {now} +0000\n");
            await Data(Encoding.UTF8.GetBytes(VersionMessage.Write(report, info)));
            if (parent is not null) await Text($"from {parent}\n");
            if (!isMarked) await File(Marker, Encoding.UTF8.GetBytes(MarkerText));
            await Text($"D {Quote($"{Reports}/{report}")}\n");
            foreach (var file in package.Files) await File($"{Reports}/{report}/{file.Path}", file.Content);
            await Text("get-mark :1\ndone\n");

            async Task Text(string text) => await stream.WriteAsync(Encoding.UTF8.GetBytes(text), token);

            async Task Data(byte[] content)
            {
                await Text($"data {content.Length.ToString(CultureInfo.InvariantCulture)}\n");
                await stream.WriteAsync(content, token);
                await Text("\n");
            }

            async Task File(string path, byte[] content)
            {
                await Text($"M 100644 inline {Quote(path)}\n");
                await Data(content);
            }
        }

        static string Quote(string path) => $"\"{path.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n")}\"";
    }

    /// <summary>Sends a commit to GitHub, only if it comes after what is there: git refuses anything else.</summary>
    public Task<GitResult> PushAsync(RemoteTarget target, string pin, string commit, Action<double>? progress, CancellationToken cancellationToken) =>
        RunAsync(new GitCommand("-c", pin, "push", "--porcelain", "--progress", target.Address.Url, $"{commit}:refs/heads/main")
        {
            Said = Percent(Sending(), progress),
        }, cancellationToken);

    /// <summary>The files of a version. Nothing is read before knowing that all of them are plain files, how many and how large.</summary>
    public async Task<IReadOnlyList<PackageFile>> FilesAsync(RemoteVersion version, Action<double>? progress, CancellationToken cancellationToken)
    {
        var tree = await RunAsync(new GitCommand("ls-tree", "-r", "-z", "-l", $"{version.Id}:{Reports}/{version.Report}"), cancellationToken);
        if (!tree.IsOk) throw GitAnswer.Damaged();
        var entries = EntriesOf(tree.Output);
        if (entries.Count == 0 || !entries.TrueForAll(e => e.IsFile)) throw GitAnswer.Damaged();
        var total = entries.Sum(e => e.Size);
        if (entries.Count > MaxFiles || total > MaxVersion || entries.Exists(e => e.Size > MaxFile)) throw GitAnswer.TooLarge();

        var contents = await ReadAsync([.. entries.Select(e => e.Id)], "blob", MaxFile, read => progress?.Invoke((double)read / Math.Max(1, total)), cancellationToken);
        return entries.Zip(contents, (entry, content) => content?.Length == entry.Size ? new PackageFile(entry.Path, content) : throw GitAnswer.Damaged()).ToList();
    }

    private sealed record Entry(string Mode, string Type, string Id, long Size, string Path)
    {
        /// <summary>Not a link (120000) nor another repository (160000).</summary>
        public bool IsFile => Type == "blob" && Mode is "100644" or "100755";
        public bool IsFolder => Type == "tree";
    }

    private async Task<List<Entry>> TreeAsync(string id, CancellationToken cancellationToken) =>
        EntriesOf((await LocalAsync(new GitCommand("ls-tree", "-z", "-l", id), cancellationToken)).Output);

    /// <param name="output">"MODE TYPE ID SIZE", a tab, the path and a zero, for each one.</param>
    private static List<Entry> EntriesOf(byte[] output)
    {
        var entries = new List<Entry>();
        try
        {
            foreach (var line in new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(output).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = line.IndexOf('\t');
                if (tab < 0 || line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var mode, var type, var id, var size]) throw GitAnswer.Damaged();
                entries.Add(new Entry(mode, type, id, long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes : 0, line[(tab + 1)..]));
            }
        }
        catch (DecoderFallbackException) { throw GitAnswer.Damaged(); }
        return entries;
    }

    /// <summary>Reads many objects with one git.</summary>
    /// <param name="max">The larger ones come as null.</param>
    private async Task<List<byte[]?>> ReadAsync(IReadOnlyList<string> ids, string type, long max, Action<long>? progress, CancellationToken cancellationToken)
    {
        var contents = new List<byte[]?>(ids.Count);
        if (ids.Count == 0) return contents;
        await LocalAsync(new GitCommand("cat-file", "--batch", "--buffer")
        {
            Input = async (stream, token) => await stream.WriteAsync(Encoding.ASCII.GetBytes(string.Join('\n', ids) + "\n"), token),
            Output = ReadAllAsync,
        }, cancellationToken);
        return contents.Count == ids.Count ? contents : throw GitAnswer.Damaged();

        async Task ReadAllAsync(Stream git, CancellationToken token)
        {
            await using var stream = new BufferedStream(git, 1 << 16);
            var read = 0L;
            while (await HeaderAsync(stream, token) is { } header)
            {
                if (header.Split(' ') is not [_, var found, var length] || found != type || !long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var size))
                    throw GitAnswer.Damaged();
                contents.Add(size <= max ? await BytesAsync(stream, size, token) : await SkipAsync(stream, size, token));
                await SkipAsync(stream, 1, token);
                progress?.Invoke(read += size);
            }
        }
    }

    private static async Task<string?> HeaderAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new StringBuilder();
        var one = new byte[1];
        while (await stream.ReadAsync(one, cancellationToken) == 1)
        {
            if (one[0] == '\n') return header.ToString();
            if (header.Append((char)one[0]).Length > 200) throw GitAnswer.Damaged();
        }
        return null;
    }

    private static async Task<byte[]> BytesAsync(Stream stream, long size, CancellationToken cancellationToken)
    {
        var content = new byte[size];
        try { await stream.ReadExactlyAsync(content, cancellationToken); }
        catch (EndOfStreamException) { throw GitAnswer.Damaged(); }
        return content;
    }

    private static async Task<byte[]?> SkipAsync(Stream stream, long size, CancellationToken cancellationToken)
    {
        var buffer = new byte[(int)Math.Min(size, 1 << 16)];
        for (int read; size > 0; size -= read)
            if ((read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(size, buffer.Length)), cancellationToken)) == 0) throw GitAnswer.Damaged();
        return null;
    }

    private Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken) => _git.RunAsync(command with { Repository = _path }, cancellationToken);

    /// <summary>For what only fails when the work repository is damaged: it is put aside, and the next time everything comes again from GitHub.</summary>
    private async Task<GitResult> LocalAsync(GitCommand command, CancellationToken cancellationToken)
    {
        var result = await RunAsync(command, cancellationToken);
        if (!result.IsOk) Discard();
        return Check(result);
    }

    private static GitResult Check(GitResult result) => result.IsOk ? result : throw GitAnswer.Unexpected();

    /// <summary>For cleaning up: also when cancelled, and nobody needs to know that it failed.</summary>
    private async Task RunQuietlyAsync(GitCommand command)
    {
        try { await RunAsync(command, CancellationToken.None); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    private void Discard()
    {
        var aside = Path.Combine(Path.GetDirectoryName(_path)!, $"new-{Guid.NewGuid():N}");
        try { Directory.Move(_path, aside); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; /* in use by another window */ }
        TryDelete(aside);
    }

    /// <summary>They have the names of the files.</summary>
    private void DeleteCrashReports()
    {
        try { foreach (var file in Directory.EnumerateFiles(_path, "fast_import_crash_*")) TryDeleteFile(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    /// <summary>What an interrupted git left: only the old ones, because another window may be writing now.</summary>
    private static void CleanUnfinished(string path)
    {
        var limit = DateTime.UtcNow - Abandoned;
        try
        {
            foreach (var file in new DirectoryInfo(Path.Combine(path, "objects", "pack")).EnumerateFiles("tmp_*").Where(f => f.LastWriteTimeUtc < limit)) TryDeleteFile(file.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) TryDeleteFile(file);
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    /// <summary>Git keeps its files as read-only, and Windows does not delete those.</summary>
    private static void TryDeleteFile(string path)
    {
        try
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    private static string[] LinesOf(GitResult result) => result.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int? FormatOf(byte[] marker)
    {
        try
        {
            using var json = JsonDocument.Parse(marker);
            return json.RootElement.GetProperty("app").GetString() == "PbiQuality" && json.RootElement.GetProperty("format").TryGetInt32(out var format) && format > 0 ? format : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    private static RemoteException NotOurs() => new(RemoteProblem.NotOurs,
        "Este repositório tem outras coisas. Use um vazio, ou um que só o PbiQuality usa. Nada foi mudado nele.");

    /// <summary>From the lines of progress of git: "Writing objects:  45% (9/20)".</summary>
    private static Action<string>? Percent(Regex pattern, Action<double>? progress) => progress is null ? null : text =>
    {
        if (pattern.Matches(text) is { Count: > 0 } found) progress(int.Parse(found[^1].Groups[1].Value, CultureInfo.InvariantCulture) / 100.0);
    };

    [GeneratedRegex(@"\A[0-9a-f]{40}\z")]
    private static partial Regex IdPattern();

    /// <summary>What GitHub offers to put in a new repository.</summary>
    [GeneratedRegex(@"\A(README|LICEN[SC]E)(\.(md|txt))?\z|\A\.gitignore\z", RegexOptions.IgnoreCase)]
    private static partial Regex StartingFile();

    [GeneratedRegex(@"\A((CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|\z)|\.git\z|git~\d)", RegexOptions.IgnoreCase)]
    private static partial Regex Reserved();

    [GeneratedRegex(@"Receiving objects:\s+(\d{1,3})%")]
    private static partial Regex Receiving();

    [GeneratedRegex(@"Writing objects:\s+(\d{1,3})%")]
    private static partial Regex Sending();
}
