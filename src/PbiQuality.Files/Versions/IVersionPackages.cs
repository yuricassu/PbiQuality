using PbiQuality.ReportLayout;

namespace PbiQuality.Files.Versions;

/// <summary>The versions of this computer, as files that go to another one or came from there. Does not use the network.</summary>
public interface IVersionPackages
{
    /// <summary>
    /// The files of a version that may go, exactly as they were copied. Only a project kept with its files, and whole: what this returns,
    /// <see cref="ProjectPackage.FromRemote"/> accepts.
    /// </summary>
    /// <exception cref="VersionException"/>
    Task<ProjectPackage> PackAsync(VersionEntry version, CancellationToken cancellationToken);

    /// <summary>Keeps what came from another computer as a version like any other, with the copy of the files. Once: when it is here already, gives that one back.</summary>
    /// <param name="manifest">The count and the size of the copy are those of <paramref name="package"/>. Whether it has a password comes from
    /// <see cref="VersionManifest.Copy"/>; without one, it is kept as not checked.</param>
    /// <exception cref="VersionException"/>
    Task<VersionEntry> SavePackageAsync(VersionManifest manifest, VersionContent content, ProjectPackage package, IProgress<double>? progress, CancellationToken cancellationToken);

    /// <summary>Writes in a version that is already kept where it is in GitHub. Nothing else in it changes, even if another window writes at the same time.</summary>
    /// <exception cref="VersionException">Also when it was deleted, is damaged or is of a newer PbiQuality: then it is not touched.</exception>
    Task NoteRemoteAsync(VersionEntry version, RemoteCopy remote);
}
