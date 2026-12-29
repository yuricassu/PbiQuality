namespace PbiQuality.Files.Versions;

/// <param name="Path">Relative to the folder of the project, with "/".</param>
public sealed record PackageFile(string Path, byte[] Content);

/// <summary>The files of a project that may leave this computer, or that came from another and were checked. In memory: what is checked is what goes.</summary>
public sealed class ProjectPackage
{
    /// <summary>Only for who checked the files.</summary>
    internal ProjectPackage(IReadOnlyList<PackageFile> files) => Files = files;

    public IReadOnlyList<PackageFile> Files { get; }
    public long Size => Files.Sum(f => (long)f.Content.Length);
}
