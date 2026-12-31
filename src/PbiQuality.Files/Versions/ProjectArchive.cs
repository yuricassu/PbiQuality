using System.Buffers;
using System.IO.Compression;

namespace PbiQuality.Files.Versions;

/// <param name="Files">Each with its place in the copy, and how it was when it was found.</param>
public sealed record CopySource(CopyKind Kind, IReadOnlyList<CopyFile> Files)
{
    public long Size => Files.Sum(f => f.Length);

    /// <summary>What <see cref="ProjectArchive.Of"/> was asked for, to look at the same place again.</summary>
    internal string? Origin { get; init; }
}

public sealed record CopyFile(string Path, string Entry, long Length, DateTime SavedAt)
{
    internal static CopyFile Of(string path, string entry)
    {
        var info = new FileInfo(path);
        return new CopyFile(path, entry, info.Length, info.LastWriteTimeUtc);
    }

    internal bool IsSame()
    {
        var info = new FileInfo(Path);
        return info.Exists && info.Length == Length && info.LastWriteTimeUtc == SavedAt;
    }
}

/// <summary>The files were saved after they were read: the copy would not be of what was read.</summary>
public sealed class FilesChangedException() : IOException("o relatório foi salvo no Power BI enquanto era guardado. Espere terminar de salvar e guarde de novo.");

/// <summary>Copies the files of a report into one zip and out of it. The contents are never looked at.</summary>
public static class ProjectArchive
{
    private const int BufferSize = 1 << 20;

    /// <summary>What a copy of this file would have; null when there is nothing to copy.</summary>
    /// <param name="path">The .pbix, or what <see cref="ProjectFiles.Locate"/> accepts.</param>
    /// <exception cref="ProjectFileException"/>
    /// <exception cref="IOException">Also UnauthorizedAccessException: a file or folder cannot be seen.</exception>
    public static CopySource Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(path)) throw new ProjectFileException($"{Path.GetFileName(path)} não está mais neste lugar.");
            return new CopySource(CopyKind.Pbix, [CopyFile.Of(path, Path.GetFileName(path))]);
        }

        var project = ProjectFiles.Locate(path);
        var folders = new[] { project.ModelFolder, project.ReportFolder }.OfType<string>().Select(Path.GetFullPath).ToList();
        var root = CommonFolder([.. folders.Select(f => Path.GetDirectoryName(f)!), .. File.Exists(project.File) ? new[] { Path.GetDirectoryName(Path.GetFullPath(project.File))! } : []])
            ?? throw new ProjectFileException("As pastas do projeto estão em discos diferentes: não dá para guardar uma cópia delas.");
        var files = new List<string>();
        if (File.Exists(project.File)) files.Add(Path.GetFullPath(project.File));
        // Links are not followed: they may lead out of the project, or back to it.
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (var folder in folders) files.AddRange(Directory.EnumerateFiles(folder, "*", options).Where(f => !IsLeftOut(Path.GetRelativePath(folder, f))));
        return new CopySource(CopyKind.Project, files.Select(f => CopyFile.Of(f, Path.GetRelativePath(root, f).Replace('\\', '/'))).ToList()) { Origin = path };
    }

    /// <summary>The data of the tables, what is only of this computer, and queries not applied yet: nobody looked for a password in those.</summary>
    private static bool IsLeftOut(string relative) =>
        relative.EndsWith(".abf", StringComparison.OrdinalIgnoreCase)
        || (ReportService.IsLocalState(relative) && Path.GetFileName(relative).ToUpperInvariant() is "LOCALSETTINGS.JSON" or "UNAPPLIEDCHANGES.JSON")
        || relative.Split('\\', '/')[0].Equals(".git", StringComparison.OrdinalIgnoreCase);

    private static string? CommonFolder(IReadOnlyList<string> folders)
    {
        var common = folders[0];
        while (folders.Any(f => !IsInside(f, common)))
            if (Path.GetDirectoryName(common) is { } parent) common = parent;
            else return null;
        return common;
    }

    /// <summary>The folder itself counts.</summary>
    internal static bool IsInside(string path, string folder)
    {
        var (p, f) = (Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        return p.Equals(f, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(Path.EndsInDirectorySeparator(f) ? f : f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="progress">From 0 to 1.</param>
    internal static void Write(CopySource source, string zipPath, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var (total, done) = (Math.Max(1, source.Size), 0L);
        using (var stream = new FileStream(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (path, name, _, _) in source.Files)
                {
                    if (!File.Exists(path)) throw new FilesChangedException();
                    // A .pbix is a zip already.
                    using var target = zip.CreateEntry(name, source.Kind == CopyKind.Pbix ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
                    // Power BI Desktop keeps the file open: share read and write.
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    Copy(file, target, bytes => progress?.Report(Math.Min(1, (double)(done += bytes.Length) / total)), cancellationToken);
                }
            }
            stream.Flush(flushToDisk: true);
        }
        // Half of each moment is not a copy of any; and what is kept was read just before.
        if (!source.Files.All(f => f.IsSame())) throw new FilesChangedException();
    }

    /// <param name="progress">From 0 to 1.</param>
    internal static void Write(ProjectPackage package, string zipPath, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var (total, done) = (Math.Max(1, package.Size), 0L);
        using var stream = new FileStream(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in package.Files)
            {
                using var target = zip.CreateEntry(file.Path, CompressionLevel.Optimal).Open();
                using var source = new MemoryStream(file.Content, writable: false);
                Copy(source, target, bytes => progress?.Report(Math.Min(1, (double)(done += bytes.Length) / total)), cancellationToken);
            }
        }
        stream.Flush(flushToDisk: true);
    }

    /// <summary>The files of a copy that may leave this computer, in memory. Nothing larger than what may go is read.</summary>
    /// <param name="refusal">See <see cref="ProjectPackage.Checked"/>.</param>
    /// <exception cref="VersionException">They are not a project that may go.</exception>
    /// <exception cref="InvalidDataException">The copy is damaged.</exception>
    internal static ProjectPackage Pack(string zipPath, string refusal, CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Where(e => PackageRules.IsAllowed(e.FullName)).ToList();
        if (PackageRules.SizeProblem(entries.Select(e => e.Length)) is { } problem) throw new VersionException($"{refusal}: {problem}");
        var files = entries.Select(entry =>
        {
            var content = new byte[entry.Length];
            var crc = uint.MaxValue;
            using var source = entry.Open();
            using var target = new MemoryStream(content);
            try { Copy(source, target, bytes => crc = Crc(crc, bytes), cancellationToken); }
            catch (NotSupportedException ex) { throw new InvalidDataException("longer than it says", ex); } // the array does not grow
            if (target.Position != content.Length || ~crc != entry.Crc32) throw new InvalidDataException("wrong length or checksum");
            return new PackageFile(entry.FullName, content);
        }).ToList();
        try { return ProjectPackage.Checked(files, refusal, zip.Entries.Any(e => PackageRules.IsOwnVisual(e.FullName))); }
        catch (VersionException ex) { throw new VersionException($"{ex.Message} Confira se o projeto abre no Power BI Desktop, salve e guarde outra versão.", ex); }
    }

    /// <exception cref="VersionException"/>
    /// <exception cref="InvalidDataException">The copy is damaged.</exception>
    internal static ProjectCode ReadCode(string zipPath, CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return ProjectCode.Read(zip.Entries, e => (e.FullName, e.Length), e => e.Open(), (entry, crc) =>
        {
            if (crc != entry.Crc32) throw new InvalidDataException("wrong checksum");
        }, cancellationToken);
    }

    /// <exception cref="FilesChangedException"/>
    internal static ProjectCode ReadCode(CopySource source, CancellationToken cancellationToken)
    {
        ProjectCode code;
        try
        {
            code = ProjectCode.Read(source.Files, f => (f.Entry, f.Length),
                f => new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), null, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException or DirectoryNotFoundException) { throw new FilesChangedException(); }
        // Also a file that is new, or gone, since the list was made.
        static IEnumerable<CopyFile> Shown(CopySource files) => files.Files.Where(f => PackageRules.IsAllowed(f.Entry));
        var isSame = source.Origin is { } origin ? Shown(Of(origin)).SequenceEqual(Shown(source)) : Shown(source).All(f => f.IsSame());
        return isSame ? code : throw new FilesChangedException();
    }

    /// <summary>All or nothing: what was made here goes away when it fails, and only that.</summary>
    internal static void Extract(string zipPath, string folder, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var made = new Stack<string>();
        try { Extract(zipPath, folder, made, progress, cancellationToken); }
        catch
        {
            foreach (var path in made)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    else Directory.Delete(path); // only when empty: it may have got something of the user meanwhile
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort: keep the original error */ }
            }
            throw;
        }
    }

    private static void MakeFolder(string folder, Stack<string> made)
    {
        if (Directory.Exists(folder)) return;
        if (Path.GetDirectoryName(folder) is { } parent) MakeFolder(parent, made);
        Directory.CreateDirectory(folder);
        made.Push(folder);
    }

    private static void Extract(string zipPath, string folder, Stack<string> made, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        MakeFolder(folder, made);
        using var zip = ZipFile.OpenRead(zipPath);
        var (total, done) = (zip.Entries.Sum(e => e.Length), 0L);
        foreach (var entry in zip.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(folder, entry.FullName));
            // The zip was made here, but anyone can change a file: nothing goes out of the chosen folder.
            if (!IsInside(target, folder) || target.Equals(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("entry outside the folder");
            MakeFolder(Path.GetDirectoryName(target)!, made);
            using var source = entry.Open();
            using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            made.Push(target);
            var crc = uint.MaxValue;
            Copy(source, file, bytes =>
            {
                crc = Crc(crc, bytes);
                progress?.Report(Math.Min(1, (double)(done += bytes.Length) / Math.Max(1, total)));
            }, cancellationToken);
            // ZipArchive does not check it, and a damaged .pbix would go out as if it were good.
            if (~crc != entry.Crc32) throw new InvalidDataException("wrong checksum");
        }
    }

    internal static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
        return crc;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var value = (uint)n;
        for (var bit = 0; bit < 8; bit++) value = (value & 1) == 0 ? value >> 1 : 0xEDB88320 ^ (value >> 1);
        return value;
    }).ToArray();

    internal delegate void Copied(ReadOnlySpan<byte> bytes);

    internal static void Copy(Stream from, Stream to, Copied copied, CancellationToken cancellationToken)
    {
        // A project has thousands of small files: one buffer for all.
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = from.Read(buffer);
                if (read == 0) return;
                to.Write(buffer, 0, read);
                copied(buffer.AsSpan(0, read));
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }
}
