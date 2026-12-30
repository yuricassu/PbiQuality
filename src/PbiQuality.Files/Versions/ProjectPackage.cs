using System.Text;
using PbiQuality.Core;
using PbiQuality.ReportLayout;

namespace PbiQuality.Files.Versions;

/// <param name="Path">Relative to the folder of the project, with "/".</param>
public sealed record PackageFile(string Path, byte[] Content)
{
    /// <summary>As File.ReadAllText reads it.</summary>
    internal string ReadText()
    {
        using var reader = new StreamReader(new MemoryStream(Content, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}

/// <summary>The files of a project that may leave this computer, or that came from another and were checked. In memory: what is checked is what goes.</summary>
public sealed class ProjectPackage
{
    /// <summary>Only for who checked the files.</summary>
    internal ProjectPackage(IReadOnlyList<PackageFile> files) => Files = files;

    public IReadOnlyList<PackageFile> Files { get; }
    public long Size => Files.Sum(f => (long)f.Content.Length);

    /// <summary>The report has visuals of its own, from the organization or from a file, which do not go: without them it opens with those visuals missing.</summary>
    public bool LeavesOutVisuals { get; internal init; }

    /// <summary>
    /// Checks what came from another computer: names, sizes, that it is one whole project, and that what it points to is in it. Nothing is written, and
    /// no path in it is followed.
    /// </summary>
    /// <exception cref="VersionException">Refused.</exception>
    public static ProjectPackage FromRemote(IReadOnlyList<PackageFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return Checked(files, "Os arquivos que vieram do GitHub foram recusados, e nada foi guardado");
    }

    /// <param name="refusal">Before the reason (pt-BR, without the final ":").</param>
    /// <exception cref="VersionException"/>
    internal static ProjectPackage Checked(IReadOnlyList<PackageFile> files, string refusal, bool leavesOutVisuals = false) =>
        PackageRules.Problem(files) is { } problem ? throw new VersionException($"{refusal}: {problem}")
            : new ProjectPackage(files.OrderBy(f => f.Path.Replace('/', '\0'), StringComparer.OrdinalIgnoreCase).ToList()) { LeavesOutVisuals = leavesOutVisuals }; // folder by folder, as Windows lists them

    /// <summary>The same that <see cref="ProjectFiles.ReadModel"/> gives for these files in a folder.</summary>
    /// <exception cref="VersionException"/>
    public (IReadOnlyList<(string Path, string Text)> Tmdl, string? Bim) ReadModel()
    {
        const string definition = "definition/";
        var files = Of(PackagePart.Model).ToList();
        var tmdl = files.Where(f => PackageRules.IsIn(f.Relative, definition) && f.Relative.EndsWith(".tmdl", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Path: f.Relative[definition.Length..].Replace('/', '\\'), f.File)).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Select(f => (f.Path, f.File.ReadText())).ToList();
        if (tmdl.Count > 0) return (tmdl, null);
        return files.FirstOrDefault(f => PackageRules.Same(f.Relative, "model.bim")).File is { } bim ? ([], bim.ReadText()) : throw new VersionException("Faltam os arquivos do modelo.");
    }

    /// <summary>
    /// The same that <see cref="ReportService"/> gives for these files in a folder, except for what only a folder has: <see cref="ReportUsage.Path"/> is the
    /// folder in the package and <see cref="ReportUsage.SavedAt"/> is not known (the default). Null when there is no report.
    /// </summary>
    /// <exception cref="VersionException">The report could not be read.</exception>
    public ReportUsage? ReadReport(Fingerprint print)
    {
        ArgumentNullException.ThrowIfNull(print);
        var files = Of(PackagePart.Report).Where(f => f.Relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0) return null;
        try { return ReportReader.ReadPbipFolder(files.Select(f => (f.Relative, f.File.ReadText())), files[0].Folder, default, print); }
        // Written by anyone: the reader was made for what Power BI writes, and may stumble in many ways.
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw new VersionException("As páginas do relatório não puderam ser lidas.", ex); }
    }

    private IEnumerable<(PackageFile File, string Folder, string Relative)> Of(PackagePart part) =>
        from file in Files
        let place = PackageRules.PlaceOf(file.Path)
        where place?.Part == part
        select (file, place.Value.Folder, place.Value.Relative);
}
