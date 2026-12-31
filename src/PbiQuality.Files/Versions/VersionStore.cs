using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Files.Versions;

/// <summary>Something about the versions kept on this computer went wrong; the message (pt-BR, whole sentences) is for the user.</summary>
public sealed class VersionException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>The versions of each Power BI file, in a folder of this computer. Nothing is deleted unless the user asks.</summary>
public interface IVersionStore
{
    string Folder { get; }

    /// <summary>The versions of a file, newest first; also those that cannot be read, to be seen and deleted.</summary>
    Task<IReadOnlyList<VersionEntry>> ListAsync(string file);

    /// <param name="copy">The files to keep with it; null for none.</param>
    /// <exception cref="VersionException"/>
    /// <exception cref="FilesChangedException">Saved in Power BI since <paramref name="copy"/> was made: read it again.</exception>
    Task<VersionEntry> SaveAsync(VersionManifest manifest, VersionContent content, CopySource? copy, IProgress<double>? progress, CancellationToken cancellationToken);

    /// <exception cref="VersionException"/>
    Task<VersionContent> LoadAsync(VersionEntry version);

    /// <exception cref="VersionException"/>
    Task DeleteAsync(VersionEntry version);

    /// <summary>Puts the copied files of a version in an empty folder.</summary>
    /// <param name="project">The open file: the folders of its model and report are refused.</param>
    /// <returns>The file to open in Power BI, or the folder when there is no such file.</returns>
    /// <exception cref="VersionException"/>
    Task<string> ExportAsync(VersionEntry version, string folder, string? project, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// One folder per file and, in it, one per version. A version is written aside and renamed at the end: it is whole or it is not there.
/// </summary>
public sealed class VersionStore(string? folder = null) : IVersionStore, IVersionPackages, IVersionCode
{
    private const string ManifestName = "manifest.json";
    private const string ModelName = "model.json";
    private const string QueriesName = "queries.json";
    private const string ReportName = "report.json";
    private const string CopyName = "files.zip";
    private const string Unfinished = ".tmp-";
    private const string DateFormat = "yyyy-MM-dd_HHmmss";
    private const int MaxNameLength = 60;
    private const string Damaged = "Os arquivos desta versão estão incompletos ou danificados.";
    private const string NoCopy = "Esta versão foi guardada sem a cópia dos arquivos.";
    private const string NoCode = "Um arquivo .pbix não tem código em texto: só um projeto (.pbip) tem.";
    private const int DiskFull = unchecked((int)0x80070070);
    private static readonly TimeSpan Abandoned = TimeSpan.FromHours(24);

    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "versions");

    public Task<IReadOnlyList<VersionEntry>> ListAsync(string file) => Task.Run<IReadOnlyList<VersionEntry>>(() =>
    {
        var folder = FolderOf(file);
        if (!Directory.Exists(folder)) return [];
        CleanUnfinished(folder);
        return new DirectoryInfo(folder).GetDirectories().Where(d => !d.Name.StartsWith(Unfinished, StringComparison.Ordinal))
            .Select(ReadEntry).OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Folder, StringComparer.Ordinal).ToList();
    });

    public Task<VersionEntry> SaveAsync(VersionManifest manifest, VersionContent content, CopySource? copy, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(content);
        return KeepAsync(manifest, content, copy is null ? null : (copy.Size, zip => ProjectArchive.Write(copy, zip, progress, cancellationToken)), cancellationToken);
    }

    public Task<VersionEntry> SavePackageAsync(VersionManifest manifest, VersionContent content, ProjectPackage package, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(package);
        var copy = (manifest.Copy ?? new CopyInfo(CopyKind.Project, 0, 0, HasSecret: false, IsUnchecked: true)) with { Kind = CopyKind.Project, Files = package.Files.Count, Size = package.Size };
        return KeepAsync(manifest with { Copy = copy }, content, (package.Size, zip => ProjectArchive.Write(package, zip, progress, cancellationToken)), cancellationToken, isOnce: true);
    }

    /// <param name="copy">How much it takes, and what writes it.</param>
    /// <param name="isOnce">When it is here already, with the same <see cref="VersionManifest.Remote"/>, that one is given back.</param>
    private Task<VersionEntry> KeepAsync(VersionManifest manifest, VersionContent content, (long Size, Action<string> Write)? copy, CancellationToken cancellationToken, bool isOnce = false) =>
        Task.Run(() =>
        {
            var parent = FolderOf(manifest.File);
            var id = Guid.NewGuid().ToString("N")[..8];
            var temporary = Path.Combine(parent, Unfinished + id);
            try
            {
                Directory.CreateDirectory(temporary);
                if (copy is { } files)
                {
                    CheckSpace(parent, files.Size);
                    files.Write(Path.Combine(temporary, CopyName));
                }
                Write(temporary, ModelName, content.Model);
                if (content.Queries is not null) Write(temporary, QueriesName, content.Queries);
                if (content.Report is not null) Write(temporary, ReportName, content.Report);
                Write(temporary, ManifestName, manifest);
                cancellationToken.ThrowIfCancellationRequested();
                var final = Path.Combine(parent, $"{manifest.CreatedAt.ToString(DateFormat, CultureInfo.InvariantCulture)}_{id}");
                if (!isOnce || manifest.Remote is not { } remote) return Finish();
                // Two windows may be bringing it: the second one finds the first.
                return FileLock.Run("versions.bring", () =>
                {
                    var already = new DirectoryInfo(parent).GetDirectories().Where(d => !d.Name.StartsWith(Unfinished, StringComparison.Ordinal)).Select(ReadEntry).FirstOrDefault(v => remote.IsSame(v.Manifest?.Remote));
                    if (already is null) return Finish();
                    TryDelete(temporary);
                    return already;
                });

                VersionEntry Finish()
                {
                    Move(temporary, final);
                    return ReadEntry(new DirectoryInfo(final));
                }
            }
            catch (Exception ex)
            {
                TryDelete(temporary);
                if (ex is not FilesChangedException && Explain(ex) is { } why) throw new VersionException($"A versão não foi guardada: {why}", ex);
                throw;
            }
        }, CancellationToken.None); // cancelled inside, so that the unfinished folder is always deleted

    public Task<ProjectPackage> PackAsync(VersionEntry version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        return Task.Run(() =>
        {
            const string refusal = "Esta versão não pode ser enviada";
            if (version.Manifest is null) throw new VersionException(version.Problem ?? "Esta versão não pôde ser lida.");
            if (version.Manifest.Copy is not { } copy) throw new VersionException(NoCopy);
            if (copy.Kind != CopyKind.Project) throw new VersionException("Só projetos (.pbip) podem ser enviados: o .pbix leva os dados das tabelas.");
            try { return ProjectArchive.Pack(Path.Combine(FolderOf(version), CopyName), refusal, cancellationToken); }
            catch (Exception ex) when (ex is not VersionException && Explain(ex) is { } why) { throw new VersionException($"{refusal}: {why.TrimEnd('.')}. Guarde outra versão.", ex); }
        }, cancellationToken);
    }

    public Task<ProjectCode> ReadCodeAsync(VersionEntry version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        return Task.Run(() =>
        {
            if (version.Manifest is null) throw new VersionException(version.Problem ?? "Esta versão não pôde ser lida.");
            if (version.Manifest.Copy is not { } copy) throw new VersionException(NoCopy);
            if (copy.Kind != CopyKind.Project) throw new VersionException(NoCode);
            try { return ProjectArchive.ReadCode(Path.Combine(FolderOf(version), CopyName), cancellationToken); }
            catch (Exception ex) when (ex is not VersionException && Explain(ex) is { } why) { throw new VersionException($"O código desta versão não pôde ser lido: {why}", ex); }
        }, cancellationToken);
    }

    public Task<ProjectCode> ReadCodeAsync(string file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Task.Run(() =>
        {
            try
            {
                var source = ProjectArchive.Of(file);
                return source.Kind == CopyKind.Project ? ProjectArchive.ReadCode(source, cancellationToken) : throw new VersionException(NoCode);
            }
            catch (Exception ex) when (ex is not (VersionException or FilesChangedException) && Explain(ex) is { } why) { throw new VersionException($"O código do projeto não pôde ser lido: {why}", ex); }
        }, cancellationToken);
    }

    public Task NoteRemoteAsync(VersionEntry version, RemoteCopy remote)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(remote);
        return Task.Run(() =>
        {
            var folder = FolderOf(version);
            try
            {
                WithManifest(folder, () =>
                {
                    if (!Directory.Exists(folder)) throw new VersionException("Esta versão não está mais neste computador.");
                    // As it is on disk now, not in the list.
                    var current = ReadEntry(new DirectoryInfo(folder));
                    if (current.Problem is { } problem) throw new VersionException(problem);
                    if (current.Manifest!.Remote == remote) return false;
                    // Only this part changes: a later PbiQuality may have written, in the same format, something that this one does not know.
                    var path = Path.Combine(folder, ManifestName);
                    string text;
                    try
                    {
                        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                        manifest[nameof(VersionManifest.Remote)] = JsonSerializer.SerializeToNode(remote, JsonFiles.Options);
                        text = manifest.ToJsonString(JsonFiles.Options);
                    }
                    catch (ArgumentException ex) { throw new VersionException(Damaged, ex); } // a repeated key, changed by hand
                    JsonFiles.ReplaceTextDurably(path, text);
                    return true;
                });
            }
            catch (Exception ex) when (ex is not VersionException && Explain(ex) is { } why) { throw new VersionException($"Não foi possível anotar na versão onde ela está no GitHub: {why}", ex); }
        });
    }

    public Task<VersionContent> LoadAsync(VersionEntry version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return Task.Run(() =>
        {
            try
            {
                if (version.Manifest is not { } manifest || version.Problem is not null) throw new VersionException(version.Problem ?? "Esta versão não pôde ser lida.");
                return new VersionContent(manifest.KeyId, Read<ModelSnapshot>(version.Folder, ModelName) ?? throw new JsonException(),
                    Read<List<QuerySnapshot>>(version.Folder, QueriesName), Read<ReportSnapshot>(version.Folder, ReportName));
            }
            catch (JsonException ex) { throw new VersionException("Os arquivos desta versão estão danificados.", ex); }
            catch (Exception ex) when (ex is not VersionException && Explain(ex) is { } why) { throw new VersionException($"A versão não pôde ser lida: {why}", ex); }
        });
    }

    public Task DeleteAsync(VersionEntry version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return Task.Run(() =>
        {
            var folder = FolderOf(version);
            if (version.IsNewer) throw new VersionException("Esta versão foi guardada por um PbiQuality mais novo. Atualize-o para excluí-la.");
            try
            {
                if (!Directory.Exists(folder)) return; // another window did it
                // Renamed first: if a file is in use, the version stays whole instead of losing half of its files.
                var temporary = Path.Combine(Path.GetDirectoryName(folder)!, Unfinished + Guid.NewGuid().ToString("N")[..8]);
                Move(folder, temporary);
                TryDelete(temporary);
            }
            catch (Exception ex) when (Explain(ex) is { } why) { throw new VersionException($"A versão não foi excluída: {why}", ex); }
        });
    }

    public Task<string> ExportAsync(VersionEntry version, string folder, string? project, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return Task.Run(() =>
        {
            if (version.Manifest?.Copy is null) throw new VersionException(NoCopy);
            var target = Path.GetFullPath(folder);
            if (ProjectArchive.IsInside(target, Folder)) throw new VersionException("Escolha outra pasta: esta é a das versões guardadas.");
            if (project is not null && ProjectFolders(project).Any(f => ProjectArchive.IsInside(target, f))) throw new VersionException("Escolha outra pasta: esta é do projeto aberto.");
            try
            {
                if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) throw new VersionException("Escolha uma pasta vazia: nada do que já está lá pode ser substituído.");
                CheckSpace(target, version.Manifest.Copy.Size);
                ProjectArchive.Extract(Path.Combine(version.Folder, CopyName), target, progress, cancellationToken);
                // Never one that is among the files of the report: it is not this project.
                bool IsToOpen(string path) => version.Manifest.Copy.Kind == CopyKind.Pbix ? path.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase)
                    : PackageRules.PlaceOf(Path.GetRelativePath(target, path).Replace('\\', '/'))?.Part == PackagePart.Project;
                return Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Where(IsToOpen).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? target;
            }
            catch (Exception ex)
            {
                if (ex is not VersionException && Explain(ex) is { } why) throw new VersionException($"A cópia não foi salva: {why}", ex);
                throw;
            }
        }, CancellationToken.None);
    }

    /// <summary>What Power BI reads as the project. A .pbix is one file: an empty folder beside it is not part of it.</summary>
    private static IEnumerable<string> ProjectFolders(string file)
    {
        if (file.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase)) yield break;
        ProjectLocation? location = null;
        try { location = ProjectFiles.Locate(file); }
        catch (ProjectFileException) { /* nothing to protect: an empty folder is all that is accepted anyway */ }
        if (location is null) yield break;
        yield return location.ModelFolder;
        if (location.ReportFolder is { } report) yield return report;
    }

    private static VersionEntry ReadEntry(DirectoryInfo folder)
    {
        var date = DateTime.TryParseExact(folder.Name.Length >= DateFormat.Length ? folder.Name[..17] : "", DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var named) ? named : folder.CreationTime;
        var size = 0L;
        try
        {
            size = folder.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            var text = ReadManifest(folder.FullName);
            using (var document = JsonDocument.Parse(text))
                if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(nameof(VersionManifest.Format), out var format)
                    && format.ValueKind == JsonValueKind.Number && format.GetDouble() > VersionManifest.CurrentFormat)
                    return new VersionEntry(folder.FullName, null, "Esta versão foi guardada por um PbiQuality mais novo. Atualize-o para abri-la.", size) { CreatedAt = date, IsNewer = true };
            var manifest = JsonSerializer.Deserialize<VersionManifest>(text, JsonFiles.Options);
            if (manifest is { File: not null, KeyId: not null, ToolVersion: not null } && File.Exists(Path.Combine(folder.FullName, ModelName)))
                return new VersionEntry(folder.FullName, manifest.Copy is null || File.Exists(Path.Combine(folder.FullName, CopyName)) ? manifest : manifest with { Copy = null }, null, size) { CreatedAt = manifest.CreatedAt };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { /* said below */ }
        return new VersionEntry(folder.FullName, null, Damaged, size) { CreatedAt = date };
    }

    /// <summary>A manifest may be replaced (<see cref="NoteRemoteAsync"/>): in that instant, it could not be opened and would look damaged.</summary>
    private static string ReadManifest(string folder)
    {
        string Read() => File.ReadAllText(Path.Combine(folder, ManifestName));
        try { return WithManifest(folder, Read); }
        catch (BusyModelFileException) { return Read(); }
    }

    private static T WithManifest<T>(string folder, Func<T> action) => FileLock.Run("versions." + HashOf(folder), action);

    /// <summary>Only what this class made: two levels under its own folder.</summary>
    private string FolderOf(VersionEntry version)
    {
        var folder = Path.GetFullPath(version.Folder);
        return Path.GetFullPath(Folder).Equals(Path.GetDirectoryName(Path.GetDirectoryName(folder)), StringComparison.OrdinalIgnoreCase) ? folder
            : throw new ArgumentException("Not a version of this store.", nameof(version));
    }

    private static string HashOf(string path) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ModelIdentity.Normalize(path))))[..16];

    private string FolderOf(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        var hash = HashOf(file);
        var name = Path.GetFileNameWithoutExtension(file);
        return Path.Combine(Folder, $"{JsonFiles.SafeFileName(name.Length > MaxNameLength ? name[..MaxNameLength] : name)}_{hash}");
    }

    private static void Write<T>(string folder, string name, T value) =>
        JsonFiles.WriteAllTextDurably(Path.Combine(folder, name), JsonSerializer.Serialize(value, JsonFiles.Options));

    private static T? Read<T>(string folder, string name) where T : class
    {
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonFiles.Options) ?? throw new JsonException() : null;
    }

    private static void CheckSpace(string folder, long size)
    {
        long free;
        try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return; } // a network folder: writing will tell
        if (free < size + size / 10) throw new IOException("disk full", DiskFull);
    }

    /// <summary>An antivirus may be looking at the files just written.</summary>
    private static void Move(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException && Directory.Exists(from) && !Directory.Exists(to)) { Thread.Sleep(50); }
        }
    }

    /// <summary>Left behind by a window that was closed in the middle.</summary>
    private static void CleanUnfinished(string folder)
    {
        foreach (var old in new DirectoryInfo(folder).GetDirectories(Unfinished + "*").Where(d => DateTime.UtcNow - d.LastWriteTimeUtc > Abandoned)) TryDelete(old.FullName);
    }

    private static void TryDelete(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* not in the list; tried again later */ }
    }

    private static string? Explain(Exception ex) => ex switch
    {
        VersionException or FilesChangedException => ex.Message,
        BusyModelFileException => ex.Message + ".",
        IOException { HResult: DiskFull or unchecked((int)0x80070027) } => "não há espaço livre suficiente neste disco.",
        _ => ReportService.Explain(ex),
    };
}
