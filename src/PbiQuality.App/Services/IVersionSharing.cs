using System.IO;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;

namespace PbiQuality.App.Services;

/// <summary>Where the versions of a Power BI file go.</summary>
/// <param name="Report">The folder of this report in the repository.</param>
public sealed record SharingLink(RemoteTarget Target, string Report);

/// <summary>What the user sees before sending, and exactly what goes.</summary>
public sealed record SendPreview(SharingLink Link, VersionEntry Version, ProjectPackage Package)
{
    /// <summary>Tables typed in "Inserir dados": their rows are in the files.</summary>
    public int TypedTables { get; init; }

    /// <summary>Security roles: their DAX often has e-mails.</summary>
    public int Roles { get; init; }

    /// <summary>Queries that show a server or a folder.</summary>
    public int QueriesWithPlaces { get; init; }

    /// <summary>Filters with something chosen, in the report or in its bookmarks; true also when that could not be told.</summary>
    public bool HasFilterValues { get; init; }
}

public enum SendBlock
{
    /// <summary>The version was kept without its files.</summary>
    NoCopy,
    /// <summary>It has the data of the tables.</summary>
    Pbix,
    /// <summary>The project is already in a git repository of the user.</summary>
    InsideGit,
    /// <summary>A password or key is written in a query, even if the user ignored that finding.</summary>
    Secret,
    /// <summary>A data source of the older format, where a password is not looked for.</summary>
    OldDataSource,
    /// <summary>A query could not be read: it may have a password.</summary>
    UnreadQuery,
}

/// <summary>This version cannot be sent, and nothing was; the message (pt-BR, whole sentences) is for the user, without the text of any query.</summary>
/// <param name="queries">The names of the queries that are the reason.</param>
public sealed class SendBlockedException(SendBlock block, string message, IReadOnlyList<string>? queries = null) : IOException(message)
{
    public SendBlock Block { get; } = block;
    public IReadOnlyList<string> Queries { get; } = queries ?? [];
}

/// <summary>
/// Sends versions to GitHub and brings them, for the page "Versões". Off until the user connects. Besides what each method says, they throw
/// <see cref="RemoteException"/> and <see cref="VersionException"/>.
/// </summary>
public interface IVersionSharing
{
    /// <summary>Null when this file is not connected. Only reads a file of this computer: neither git nor the network.</summary>
    Task<SharingLink?> LinkOfAsync(string file);

    /// <summary>Why the versions of this file cannot be sent, whatever the version; null when they can. Does not use the network.</summary>
    Task<SendBlockedException?> BlockOfAsync(string file);

    /// <summary>The accounts that signed in for PbiQuality. Does not use the network.</summary>
    Task<IReadOnlyList<string>> AccountsAsync(CancellationToken cancellationToken);

    /// <summary>Opens the browser, which may finish by itself with the account it already had: then it returns one that was already signed in.</summary>
    Task<string> SignInAsync(CancellationToken cancellationToken);

    /// <summary>Signs out the accounts that no file uses: for when the user signed in and gave up before <see cref="LinkAsync"/>.</summary>
    Task SignOutUnusedAsync(CancellationToken cancellationToken);

    /// <summary>Checks the repository. Uses the network.</summary>
    Task<RemoteRepository> ConnectAsync(RemoteTarget target, CancellationToken cancellationToken);

    /// <summary>Replaces the link of this file, if it had one, and signs out the accounts that no file uses any more.</summary>
    /// <param name="report">A new folder, or one of <see cref="RemoteRepository.Reports"/> that the user said to be of this same report.</param>
    Task<SharingLink> LinkAsync(string file, RemoteRepository repository, string report);

    /// <summary>Forgets the repository of this file, and the account when no other file uses it. What was sent stays in GitHub.</summary>
    Task UnlinkAsync(string file, CancellationToken cancellationToken);

    /// <summary>
    /// The versions of this file in GitHub. Uses the network. Notes in the versions of this computer the ones that are there: a sending whose end was
    /// not known does not show the same version twice.
    /// </summary>
    Task<IReadOnlyList<RemoteVersion>> ListAsync(string file, CancellationToken cancellationToken);

    /// <summary>Checks the files of the version and the repository. Uses the network, but sends nothing.</summary>
    /// <exception cref="SendBlockedException"/>
    Task<SendPreview> PrepareAsync(string file, VersionEntry version, CancellationToken cancellationToken);

    /// <summary>Only after the user confirmed this preview. Notes in the version where it went (<see cref="VersionManifest.Remote"/>).</summary>
    Task<RemoteVersion> SendAsync(SendPreview preview, IProgress<double>? progress, CancellationToken cancellationToken);

    /// <summary>Keeps a version of GitHub on this computer, like any other.</summary>
    Task<VersionEntry> BringAsync(string file, RemoteVersion version, IProgress<double>? progress, CancellationToken cancellationToken);
}
