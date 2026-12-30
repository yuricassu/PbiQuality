namespace PbiQuality.Files;

/// <summary>Where the versions of one Power BI file go. Names only: the key of the account stays with git.</summary>
/// <param name="Repository">"dono/nome".</param>
/// <param name="Account">Of GitHub.</param>
/// <param name="Report">The folder of the report in the repository.</param>
public sealed record RemoteLink(string Repository, string Account, string Report);

/// <param name="File">Full path of the Power BI file.</param>
public sealed record RemoteLinkFile(string File, RemoteLink Link, int Version = RemoteLinkFile.CurrentVersion) : IModelFile
{
    public const int CurrentVersion = 1;
}

/// <summary>Keeps on this computer the repository of each Power BI file. Does not use the network.</summary>
public interface IRemoteLinkStore
{
    /// <summary>Null when the file has none.</summary>
    /// <exception cref="UnreadableModelFileException">It is damaged or from a newer version.</exception>
    Task<RemoteLink?> LoadAsync(string modelPath);

    /// <summary>Takes the place of the one the file had. A damaged one is kept aside; one from a newer version is refused.</summary>
    /// <exception cref="NewerModelFileException"/>
    Task SaveAsync(string modelPath, RemoteLink link);

    /// <summary>Same care with a damaged one and with one from a newer version. Nothing happens when there is none.</summary>
    /// <exception cref="NewerModelFileException"/>
    Task RemoveAsync(string modelPath);

    /// <summary>Whether any file goes with this account; GitHub does not tell upper from lower case in it. True when in doubt, because
    /// the account would be signed out: with a link of a newer version, or that cannot be opened now. A damaged one does not count.</summary>
    Task<bool> IsAccountUsedAsync(string account);
}

public sealed class RemoteLinkStore(string? folder = null) : IRemoteLinkStore
{
    /// <summary>In %LOCALAPPDATA%\PbiQuality.</summary>
    public const string FolderName = "remote-links";

    private readonly ModelFileStore<RemoteLinkFile> _files = new(
        folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", FolderName),
        FolderName, RemoteLinkFile.CurrentVersion, f => IsValid(f.Link),
        "o repositório guardado para este arquivo está danificado. Clique em Usar com o GitHub e conecte de novo", "o repositório deste arquivo foi gravado por uma versão mais nova do PbiQuality");

    public Task<RemoteLink?> LoadAsync(string modelPath) => Task.Run(() => _files.Load(modelPath)?.Link);

    public Task SaveAsync(string modelPath, RemoteLink link)
    {
        if (!IsValid(link)) throw new ArgumentException("Incomplete link.", nameof(link));
        return Task.Run(() => _files.Change(modelPath, _ => new RemoteLinkFile(modelPath, link)));
    }

    public Task RemoveAsync(string modelPath) => Task.Run(() => _files.Remove(modelPath));

    public Task<bool> IsAccountUsedAsync(string account) => Task.Run(() => _files.MayHave(f => f.Link.Account.Equals(account, StringComparison.OrdinalIgnoreCase)));

    private static bool IsValid(RemoteLink? link) =>
        link is not null && !string.IsNullOrWhiteSpace(link.Repository) && !string.IsNullOrWhiteSpace(link.Account) && !string.IsNullOrWhiteSpace(link.Report);
}
