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

/// <summary>The work repository is damaged and was put aside: done again, the same thing may work.</summary>
/// <param name="why">What to say when it does not.</param>
internal sealed class DamagedRepositoryException(RemoteException why) : Exception
{
    public RemoteException Why { get; } = why;
}

/// <summary>
/// The repository of this computer for one of GitHub: only what git keeps, no files of the project. It is never one of the user. Only one window uses it at a
/// time (<see cref="LockAsync"/>): on Windows two gits that write the same object fail, which would look like damage.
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
    private const int MaxVersions = 20_000;
    private const int MaxCommit = 32 << 10;
    /// <summary>Of what is always in a commit besides the message.</summary>
    private const int MaxHeader = 2 << 10;
    private const string Unfinished = "~new-";
    private const int SharingViolation = unchecked((int)0x80070020);
    private static readonly TimeSpan Abandoned = TimeSpan.FromHours(24);

    private readonly IGitRunner _git;
    private readonly string _path;

    private WorkRepository(IGitRunner git, string path) => (_git, _path) = (git, path);

    /// <summary>Waits until no other window uses it. Windows lets it go when the program ends, whatever the reason.</summary>
    /// <returns>Dispose it when everything is done.</returns>
    public static async Task<IDisposable> LockAsync(string folder, RepositoryAddress address, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(PathOf(folder, address) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when (ex.HResult is SharingViolation) { await Task.Delay(100, cancellationToken); }
        }
    }

    /// <summary>"~" is not in the name of an owner: two addresses never give the same folder. GitHub does not tell upper case from lower case.</summary>
    private static string PathOf(string folder, RepositoryAddress address) => Path.Combine(folder, $"{address.Owner}~{address.Name}.git".ToLowerInvariant());

    /// <summary>Only with the lock.</summary>
    public static async Task<WorkRepository> OpenAsync(IGitRunner git, string folder, RepositoryAddress address, CancellationToken cancellationToken)
    {
        CleanUnfinished(folder, Unfinished + "*");
        var path = PathOf(folder, address);
        if (!File.Exists(Path.Combine(path, "HEAD")))
        {
            var made = await MakeAsync(git, folder, cancellationToken);
            try
            {
                TryDelete(path); // what is left of one that was damaged
                Directory.Move(made._path, path);
            }
            finally { TryDelete(made._path); }
        }
        CleanUnfinished(Path.Combine(path, "objects", "pack"), "tmp_*");
        return new WorkRepository(git, path);
    }

    /// <summary>
    /// Looks at the names of what is in a repository of GitHub, in a place that goes away, without bringing any file. Whoever wrote the address of another
    /// repository does not wait for all of it, nor keeps a copy.
    /// </summary>
    /// <exception cref="RemoteException"><see cref="RemoteProblem.NotOurs"/></exception>
    public static async Task PeekAsync(IGitRunner git, string folder, RemoteTarget target, string pin, RemoteState state, CancellationToken cancellationToken)
    {
        var peek = await MakeAsync(git, folder, cancellationToken);
        try
        {
            var result = await peek.RunAsync(new GitCommand(
                "-c", pin, "fetch", "--progress", "--depth=1", "--filter=blob:none", "--no-tags", "--no-write-fetch-head", target.Address.Url, state.Tip!)
            {
                Said = Limit(null),
            }, cancellationToken);
            if (!result.IsOk) throw GitAnswer.Failure(result, target);
            MarkerOf(await peek.RootAsync(state.Tip!, cancellationToken), state);
        }
        finally { TryDelete(peek._path); }
    }

    private static async Task<WorkRepository> MakeAsync(IGitRunner git, string folder, CancellationToken cancellationToken)
    {
        var path = Path.Combine(folder, $"{Unfinished}{Guid.NewGuid():N}");
        try
        {
            var result = await git.RunAsync(new GitCommand("init", "--bare", "--quiet", "--template=", "--ref-format=files", "--object-format=sha1", path), cancellationToken);
            return result.IsOk ? new WorkRepository(git, path) : throw GitAnswer.Unexpected();
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    /// <summary>Whether something of this repository was already brought: then it was seen to be of PbiQuality, or empty.</summary>
    public async Task<bool> IsKnownAsync(CancellationToken cancellationToken) => await BroughtAsync(cancellationToken) is not null;

    private async Task<string?> BroughtAsync(CancellationToken cancellationToken) =>
        (await RunAsync(new GitCommand("rev-parse", "--quiet", "--verify", Brought), cancellationToken)).Text.Trim() is { Length: > 0 } id ? id : null;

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
        if (await BroughtAsync(cancellationToken) == tip) return;
        try
        {
            var result = await RunAsync(new GitCommand("-c", pin, "fetch", "--progress", "--no-tags", "--no-write-fetch-head", target.Address.Url, tip)
            {
                Said = Limit(Percent(Receiving(), progress)),
            }, cancellationToken);
            if (!result.IsOk) throw GitAnswer.Failure(result, target) is { Problem: not RemoteProblem.Unexpected } failure ? failure : Damaged(GitAnswer.Unexpected());
        }
        catch (RemoteException ex) when (ex.Problem == RemoteProblem.Refused)
        {
            Discard(); // what had come until the limit
            throw;
        }
        await NoteAsync(tip);
    }

    /// <summary>So that the next time only what is new comes.</summary>
    public Task NoteAsync(string tip) => RunQuietlyAsync(new GitCommand("update-ref", Brought, tip));

    /// <summary>Whether a commit already has the marker of PbiQuality.</summary>
    /// <exception cref="RemoteException"><see cref="RemoteProblem.NotOurs"/></exception>
    public async Task<bool> IsMarkedAsync(RemoteState state, CancellationToken cancellationToken)
    {
        if (state.Tip is null) return state.HasMore ? throw NotOurs() : false;
        if (MarkerOf(await RootAsync(state.Tip, cancellationToken), state) is not { } marker) return false;
        return (await ReadAsync([marker.Id], "blob", MaxCommit, null, cancellationToken) is [{ } content] ? FormatOf(content) : null) switch
        {
            null => throw NotOurs(),
            > MarkerFormat => throw new RemoteException(RemoteProblem.NotOurs, "Este repositório foi usado por uma versão mais nova do PbiQuality. Atualize o PbiQuality neste computador."),
            _ => true,
        };
    }

    /// <returns>Null when there is only what GitHub offers to put in a new repository.</returns>
    private static Entry? MarkerOf(List<Entry> root, RemoteState state)
    {
        if (root.Find(e => e.Path == Marker) is { } marker) return marker.IsFile ? marker : throw NotOurs();
        return state.HasMore || !root.TrueForAll(e => e.IsFile && StartingFile().IsMatch(e.Path)) ? throw NotOurs() : null;
    }

    public async Task<IReadOnlyList<string>> ReportsAsync(string tip, CancellationToken cancellationToken) =>
        (await ReportFoldersAsync(tip, cancellationToken)).Where(e => IsReport(e.Path)).Select(e => e.Path).ToList();

    private async Task<List<Entry>> ReportFoldersAsync(string commit, CancellationToken cancellationToken) =>
        (await RootAsync(commit, cancellationToken)).Find(e => e.Path == Reports && e.IsFolder) is { } folder
            ? (await RootAsync(folder.Id, cancellationToken)).FindAll(e => e.IsFolder)
            : [];

    /// <summary>All the versions up to a commit, in the order of git: never only some, because one that is missing would look like one that did not arrive.
    /// What is not exactly a version is left out.</summary>
    public async Task<IReadOnlyList<RemoteVersion>> VersionsAsync(string tip, string report, CancellationToken cancellationToken)
    {
        var ids = LinesOf(await LocalAsync(new GitCommand("rev-list", $"--max-count={MaxVersions + 1}", tip), cancellationToken));
        if (ids.Length > MaxVersions) throw GitAnswer.TooLarge();
        var versions = new List<RemoteVersion>();
        foreach (var part in ids.Chunk(1_000)) // not all of them in memory at once
        {
            var commits = await ReadAsync(part, "commit", MaxCommit, null, cancellationToken);
            versions.AddRange(part.Zip(commits, (id, content) => content is null ? null : VersionMessage.Read(id, content)).OfType<RemoteVersion>()
                .Where(v => v.Report.Equals(report, StringComparison.OrdinalIgnoreCase)));
        }
        return versions;
    }

    /// <summary>Whether a commit is the other one, or comes before it.</summary>
    public async Task<bool> HasAsync(string tip, string commit, CancellationToken cancellationToken)
    {
        // A commit that never came makes "merge-base" fail as if it were damaged.
        if (!(await RunAsync(new GitCommand("cat-file", "-e", commit), cancellationToken)).IsOk) return false;
        return (await RunAsync(new GitCommand("merge-base", "--is-ancestor", commit, tip), cancellationToken)).ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw Damaged(GitAnswer.Unexpected()),
        };
    }

    /// <summary>Whether the comment fits in what is read back: a version that goes and is never seen again would be lost.</summary>
    public static bool Fits(string report, RemoteVersionInfo info) => Encoding.UTF8.GetByteCount(VersionMessage.Write(report, info)) <= MaxCommit - MaxHeader;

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
            throw Damaged(new RemoteException(RemoteProblem.Unexpected, "O Git não conseguiu preparar os arquivos desta versão. Nada foi enviado."));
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
        if ((await ReportFoldersAsync(version.Id, cancellationToken)).Find(e => e.Path == version.Report) is not { } folder) throw GitAnswer.Damaged();
        var entries = EntriesOf((await LocalAsync(new GitCommand("ls-tree", "-r", "-z", "-l", folder.Id), cancellationToken)).Output, isStrict: true);
        if (entries.Count == 0 || !entries.TrueForAll(e => e.IsFile)) throw GitAnswer.Damaged();
        var total = entries.Sum(e => e.Size);
        if (entries.Count > MaxFiles || total > MaxVersion || entries.Exists(e => e.Size > MaxFile)) throw GitAnswer.TooLarge();

        var contents = await ReadAsync([.. entries.Select(e => e.Id)], "blob", MaxFile, read => progress?.Invoke((double)read / Math.Max(1, total)), cancellationToken);
        return entries.Zip(contents, (entry, content) => content?.Length == entry.Size ? new PackageFile(entry.Path, content) : throw Damaged(GitAnswer.Damaged())).ToList();
    }

    private sealed record Entry(string Mode, string Type, string Id, long Size, string Path)
    {
        /// <summary>Not a link (120000) nor another repository (160000).</summary>
        public bool IsFile => Type == "blob" && Mode is "100644" or "100755";
        public bool IsFolder => Type == "tree";
    }

    /// <summary>What is directly in a folder, without the sizes.</summary>
    private async Task<List<Entry>> RootAsync(string id, CancellationToken cancellationToken) =>
        EntriesOf((await LocalAsync(new GitCommand("ls-tree", "-z", id), cancellationToken)).Output, isStrict: false);

    /// <param name="output">"MODE TYPE ID", the size when asked for, a tab, the path and a zero, for each one.</param>
    /// <param name="isStrict">Refuses a name that cannot be read; else it comes with marks in the place of the letters.</param>
    private List<Entry> EntriesOf(byte[] output, bool isStrict)
    {
        var entries = new List<Entry>();
        try
        {
            foreach (var line in new UTF8Encoding(false, throwOnInvalidBytes: isStrict).GetString(output).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = line.IndexOf('\t');
                if (tab < 0 || line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var mode, var type, var id, .. var rest]) throw Damaged(GitAnswer.Damaged());
                // "BAD" is of a file that is damaged here; "-", of what has no size.
                var size = 0L;
                if (rest is [not "-"] && !long.TryParse(rest[0], NumberStyles.None, CultureInfo.InvariantCulture, out size)) throw Damaged(GitAnswer.Damaged());
                entries.Add(new Entry(mode, type, id, size, line[(tab + 1)..]));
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
        try
        {
            await LocalAsync(new GitCommand("cat-file", "--batch", "--buffer")
            {
                Input = async (stream, token) => await stream.WriteAsync(Encoding.ASCII.GetBytes(string.Join('\n', ids) + "\n"), token),
                Output = ReadAllAsync,
            }, cancellationToken);
        }
        catch (InvalidDataException) { throw Damaged(GitAnswer.Damaged()); }
        return contents.Count == ids.Count ? contents : throw Damaged(GitAnswer.Damaged());

        async Task ReadAllAsync(Stream git, CancellationToken token)
        {
            await using var stream = new BufferedStream(git, 1 << 16);
            var read = 0L;
            while (await HeaderAsync(stream, token) is { } header)
            {
                if (header.Split(' ') is not [_, var found, var length] || found != type || !long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var size))
                    throw new InvalidDataException();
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
            if (header.Append((char)one[0]).Length > 200) throw new InvalidDataException();
        }
        return null;
    }

    private static async Task<byte[]> BytesAsync(Stream stream, long size, CancellationToken cancellationToken)
    {
        var content = new byte[size];
        try { await stream.ReadExactlyAsync(content, cancellationToken); }
        catch (EndOfStreamException) { throw new InvalidDataException(); }
        return content;
    }

    private static async Task<byte[]?> SkipAsync(Stream stream, long size, CancellationToken cancellationToken)
    {
        var buffer = new byte[(int)Math.Min(size, 1 << 16)];
        for (int read; size > 0; size -= read)
            if ((read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(size, buffer.Length)), cancellationToken)) == 0) throw new InvalidDataException();
        return null;
    }

    private Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken) => _git.RunAsync(command with { Repository = _path }, cancellationToken);

    /// <summary>For what only fails when the work repository is damaged.</summary>
    private async Task<GitResult> LocalAsync(GitCommand command, CancellationToken cancellationToken) =>
        await RunAsync(command, cancellationToken) is { IsOk: true } result ? result : throw Damaged(GitAnswer.Unexpected());

    /// <summary>Puts the work repository aside: the next time everything comes again from GitHub.</summary>
    private DamagedRepositoryException Damaged(RemoteException why)
    {
        Discard();
        return new DamagedRepositoryException(why);
    }

    /// <summary>For cleaning up: also when cancelled, and nobody needs to know that it failed.</summary>
    private async Task RunQuietlyAsync(GitCommand command)
    {
        try { await RunAsync(command, CancellationToken.None); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    private void Discard()
    {
        var aside = Path.Combine(Path.GetDirectoryName(_path)!, $"{Unfinished}{Guid.NewGuid():N}");
        try { Directory.Move(_path, aside); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; /* something still has it open: the next time */ }
        TryDelete(aside);
    }

    /// <summary>They have the names of the files.</summary>
    private void DeleteCrashReports()
    {
        try { foreach (var file in Directory.EnumerateFiles(_path, "fast_import_crash_*")) TryDeleteFile(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    /// <summary>What an interrupted git left: only the old ones, because another window may be writing now, for another repository.</summary>
    private static void CleanUnfinished(string folder, string names)
    {
        var limit = DateTime.UtcNow - Abandoned;
        try
        {
            foreach (var old in new DirectoryInfo(folder).EnumerateFileSystemInfos(names).Where(f => f.LastWriteTimeUtc < limit).ToList())
            {
                if (old is DirectoryInfo) TryDelete(old.FullName);
                else TryDeleteFile(old.FullName);
            }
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

    /// <summary>GitHub does not say before how much will come: stops when it is 1 GiB, which no reports without data get to.</summary>
    private static Action<string> Limit(Action<string>? then) => text =>
    {
        if (text.Contains(" GiB | ", StringComparison.Ordinal)) throw GitAnswer.TooLarge();
        then?.Invoke(text);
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
