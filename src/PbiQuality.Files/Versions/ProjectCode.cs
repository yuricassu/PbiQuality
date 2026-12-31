using System.Security.Cryptography;
using System.Text;

namespace PbiQuality.Files.Versions;

public enum CodeFileKind
{
    Text,
    /// <summary>An image, or a visual from a file: only whether it changed can be told.</summary>
    NotText,
    /// <summary>Text with more than <see cref="ProjectCode.MaxFileSize"/>.</summary>
    TooLarge,
    /// <summary>It should be text, and is not in UTF-8, as Power BI writes.</summary>
    Unreadable,
}

/// <param name="Path">With "/", once in each side whatever the case. See <see cref="ProjectCode.NamedLike"/>.</param>
/// <param name="Text">Exactly as in the file, also the byte order mark and the ends of the lines; only for <see cref="CodeFileKind.Text"/>.
/// It has the queries, maybe with passwords: it only goes to the part that hides them.</param>
/// <param name="Print">Of the content when there is no text, to tell whether it changed. Only for memory.</param>
public sealed record CodeFile(string Path, CodeFileKind Kind, string? Text, string? Print)
{
    /// <summary>Never the text: it could end in a message.</summary>
    public override string ToString() => $"{Path} ({Kind})";
}

/// <summary>
/// The files of a project that may be sent to GitHub, as text, to be compared line by line. In all the others nobody looks for passwords: they are only
/// counted. Nothing is written, and nothing in the files is followed.
/// </summary>
/// <param name="Files">Folder by folder.</param>
/// <param name="LeftOut">How many were in the copy, or in the folders, and are not here.</param>
public sealed record ProjectCode(IReadOnlyList<CodeFile> Files, int LeftOut)
{
    public const long MaxFileSize = 10L << 20;
    /// <summary>Of all the text together: in memory it takes twice as much, on each side.</summary>
    public const long MaxTextSize = 100L << 20;

    private static readonly HashSet<string> TextExtensions = new([".tmdl", ".bim", ".json", ".pbip", ".pbir", ".pbism", ".platform"], StringComparer.OrdinalIgnoreCase);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The same files, in folders with the names of the other side. A project that was saved with another name has other folders, and every file in it
    /// would seem to go away and come back.
    /// </summary>
    public ProjectCode NamedLike(ProjectCode other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var folders = new Dictionary<PackagePart, string>();
        string? project = null;
        foreach (var file in other.Files)
        {
            if (PackageRules.PlaceOf(file.Path) is not { } place) continue;
            folders.TryAdd(place.Part, place.Folder);
            if (place.Part == PackagePart.Project) project ??= file.Path;
        }
        return this with { Files = Sorted(Files.Select(f => f with { Path = Renamed(f.Path) })) };

        string Renamed(string path)
        {
            if (PackageRules.PlaceOf(path) is not { } place) return path;
            if (place.Part == PackagePart.Project) return project ?? path;
            return folders.TryGetValue(place.Part, out var folder) ? $"{folder}/{place.Relative}" : path;
        }
    }

    /// <param name="files">With its size, and how to open it.</param>
    /// <param name="check">After each one is read, with its content's checksum.</param>
    /// <exception cref="VersionException">More than what can be compared.</exception>
    internal static ProjectCode Read<T>(IReadOnlyList<T> files, Func<T, (string Path, long Length)> about, Func<T, Stream> open, Action<T, uint>? check, CancellationToken cancellationToken)
    {
        var allowed = files.Where(f => PackageRules.IsAllowed(about(f).Path)).ToList();
        if (allowed.Count > PackageRules.MaxFiles) throw new VersionException($"São mais de {PackageRules.MaxFiles / 1000} mil arquivos: o código não pode ser comparado.");
        // Each path once, whatever the case: the two sides are put together by it. A copy may have been changed by anyone.
        var places = allowed.Select(f => PackageRules.PlaceOf(about(f).Path)!.Value).ToLookup(p => p.Part, p => p.Folder);
        if (PackageRules.PathProblem(allowed.Select(f => about(f).Path)) is { } problem) throw new VersionException($"O código não pode ser comparado: {problem}");
        if (places[PackagePart.Project].Count() > 1 || places.Any(p => p.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)) throw new VersionException("O código não pode ser comparado: há mais de um projeto nos arquivos.");
        if (!places.Contains(PackagePart.Model)) throw new VersionException("O código não pode ser comparado: o modelo não está numa pasta terminada em .SemanticModel.");
        if (allowed.Select(about).Where(IsShown).Sum(f => f.Length) > MaxTextSize) throw new VersionException($"Os arquivos de texto passam de {MaxTextSize >> 20} MB: o código não pode ser comparado.");
        var read = new List<CodeFile>(allowed.Count);
        foreach (var file in allowed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (path, length) = about(file);
            using var source = open(file);
            read.Add(Read(path, length, source, out var crc, cancellationToken));
            check?.Invoke(file, crc);
        }
        return new ProjectCode(Sorted(read), files.Count - allowed.Count);
    }

    private static bool IsText(string path) => TextExtensions.Contains(Path.GetExtension(path));
    private static bool IsShown((string Path, long Length) file) => IsText(file.Path) && file.Length <= MaxFileSize;

    private static CodeFile Read(string path, long length, Stream source, out uint crc, CancellationToken cancellationToken)
    {
        var isShown = IsShown((path, length));
        using var text = new MemoryStream(isShown ? (int)length : 0);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var (sum, done) = (uint.MaxValue, 0L);
        ProjectArchive.Copy(source, isShown ? text : Stream.Null, bytes =>
        {
            // The size was checked before, and is what the file says of itself.
            if ((done += bytes.Length) > length) throw new InvalidDataException("longer than it says");
            sum = ProjectArchive.Crc(sum, bytes);
            hash.AppendData(bytes);
        }, cancellationToken);
        if (done != length) throw new InvalidDataException("shorter than it says");
        crc = ~sum;
        var kind = isShown ? CodeFileKind.Text : IsText(path) ? CodeFileKind.TooLarge : CodeFileKind.NotText;
        if (isShown)
            try
            {
                // With a zero in it, it is text of another kind.
                if (Utf8.GetString(text.GetBuffer(), 0, (int)text.Length) is var read && !read.Contains('\0')) return new CodeFile(path, kind, read, null);
                kind = CodeFileKind.Unreadable;
            }
            catch (DecoderFallbackException) { kind = CodeFileKind.Unreadable; }
        return new CodeFile(path, kind, null, Convert.ToHexString(hash.GetHashAndReset()));
    }

    private static List<CodeFile> Sorted(IEnumerable<CodeFile> files) => files.OrderBy(f => f.Path.Replace('/', '\0'), StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>The files of the two sides of a comparison. Does not use the network, and writes nothing.</summary>
public interface IVersionCode
{
    /// <summary>Of a version kept with its files.</summary>
    /// <exception cref="VersionException"/>
    Task<ProjectCode> ReadCodeAsync(VersionEntry version, CancellationToken cancellationToken);

    /// <summary>Of a project.</summary>
    /// <param name="copy">Taken before the project was read, for anything else that is shown with it.</param>
    /// <exception cref="VersionException"/>
    /// <exception cref="FilesChangedException">Saved in Power BI since then.</exception>
    Task<ProjectCode> ReadCodeAsync(CopySource copy, CancellationToken cancellationToken);
}
