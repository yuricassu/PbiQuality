using PbiQuality.Files.Versions;

namespace PbiQuality.GitHub;

/// <param name="Account">The GitHub account that git uses; its key is never seen here.</param>
public sealed record RemoteTarget(RepositoryAddress Address, string Account);

/// <summary>A repository that was just checked: the account can open it, and whoever has no account cannot.</summary>
/// <param name="Reports">The folders of the reports already there.</param>
public sealed record RemoteRepository(RemoteTarget Target, IReadOnlyList<string> Reports);

/// <summary>A version in the repository: one commit, of one report.</summary>
/// <param name="Id">Of the commit.</param>
/// <param name="Report">The folder of the report.</param>
public sealed record RemoteVersion(string Id, string Report, RemoteVersionInfo Info)
{
    /// <summary>The account that sent it, as written in the repository: anyone who can write there can write any name.</summary>
    public required string Author { get; init; }
}

/// <summary>What goes with a version, besides its files. Never a path of this computer nor a fingerprint.</summary>
/// <param name="CreatedAt">When it was kept, not when it was sent.</param>
public sealed record RemoteVersionInfo(DateTimeOffset CreatedAt, string? Comment, string ToolVersion)
{
    public int? Score { get; init; }
    public int ScoreVersion { get; init; }
}

public enum RemoteProblem
{
    GitMissing,
    GitTooOld,
    SignInFailed,
    Offline,
    /// <summary>Anyone can see it: nothing is sent.</summary>
    Public,
    /// <summary>It could not be told whether anyone can see it: nothing is sent.</summary>
    VisibilityUnknown,
    /// <summary>It does not exist, or the account cannot open it or write in it: GitHub gives the same answer.</summary>
    NoAccess,
    /// <summary>It has something that is not of PbiQuality.</summary>
    NotOurs,
    /// <summary>Another computer sent first; nothing was sent.</summary>
    Behind,
    /// <summary>It was interrupted and GitHub could not be asked whether the version arrived.</summary>
    OutcomeUnknown,
    /// <summary>What came is damaged, too large, or has a path that is not accepted.</summary>
    Refused,
    Unexpected,
}

/// <summary>GitHub, or git, did not do what was asked; the message (pt-BR, whole sentences) is for the user, without output of git.</summary>
public sealed class RemoteException(RemoteProblem problem, string message, Exception? inner = null) : IOException(message, inner)
{
    public RemoteProblem Problem { get; } = problem;
}

/// <summary>
/// Versions in a repository of GitHub, through the installed git. Every method uses the network, except when said, and is only to be called after a
/// click of the user. Cancelling leaves no process behind.
/// </summary>
public interface IRemoteVersions
{
    /// <summary>Opens the browser for the user to sign in, when there is no account yet.</summary>
    /// <param name="account">The one to use; null for the one that is signed in, or a new one.</param>
    /// <exception cref="RemoteException"/>
    Task<RemoteRepository> ConnectAsync(RepositoryAddress address, string? account, CancellationToken cancellationToken);

    /// <summary>Takes the account of PbiQuality out of Windows; the one that the git of the user has stays. Does not use the network.</summary>
    /// <exception cref="RemoteException"/>
    Task SignOutAsync(string account, CancellationToken cancellationToken);

    /// <summary>The versions of a report, newest first.</summary>
    /// <exception cref="RemoteException"/>
    Task<IReadOnlyList<RemoteVersion>> ListAsync(RemoteTarget target, string report, CancellationToken cancellationToken);

    /// <summary>
    /// Sends one version, after checking again that not everyone can see the repository. Never overwrites: when another computer sent first, puts
    /// this one after it. When it was interrupted, asks GitHub whether it arrived before answering.
    /// </summary>
    /// <param name="package">What was shown to the user, to the byte.</param>
    /// <exception cref="RemoteException"/>
    Task<RemoteVersion> SendAsync(
        RemoteTarget target, string report, RemoteVersionInfo info, ProjectPackage package, IProgress<double>? progress, CancellationToken cancellationToken);

    /// <summary>The files of a version, as they came: only <see cref="ProjectPackage"/> tells whether they can be trusted.</summary>
    /// <exception cref="RemoteException"/>
    Task<IReadOnlyList<PackageFile>> FetchAsync(RemoteTarget target, RemoteVersion version, IProgress<double>? progress, CancellationToken cancellationToken);
}
