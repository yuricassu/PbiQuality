using System.Text.RegularExpressions;

namespace PbiQuality.GitHub;

/// <summary>Tells one answer of git from another, and says it to the user without a word of what git wrote.</summary>
internal static partial class GitAnswer
{
    /// <summary>Git was asked for an account and had none. For a query made without one, the only answer that says "not everyone can see it".</summary>
    public static bool AsksForAccount(GitResult result) => !result.IsOk && result.Said.Contains("could not read Username", StringComparison.Ordinal);

    public static bool IsOffline(GitResult result) => !result.IsOk && Offline().IsMatch(Words(result));

    /// <summary>Of a command that asked GitHub something with the account and failed.</summary>
    public static RemoteException Failure(GitResult result, RemoteTarget target) =>
        SignedOut().IsMatch(Words(result)) ? NotSignedIn(target.Account)
        : Denied().IsMatch(Words(result)) ? NoAccess(target)
        : IsOffline(result) ? Unreachable()
        : Unexpected();

    public static RemoteException Missing() => new(RemoteProblem.GitMissing,
        "Falta o Git for Windows. Instale-o e clique em Verificar de novo. O resto da página funciona sem ele.");

    public static RemoteException NoCredentialManager() => new(RemoteProblem.GitMissing,
        "Falta o Git Credential Manager, que vem com o Git for Windows. Instale o Git de novo, com essa opção marcada, e clique em Verificar de novo.");

    public static RemoteException TooOld(string version) => new(RemoteProblem.GitTooOld,
        $"O Git deste computador é antigo ({version}). Instale a versão atual do Git for Windows e clique em Verificar de novo.");

    public static RemoteException NotSignedIn(string account) => new(RemoteProblem.SignInFailed,
        $"A conta {account} não está conectada. Entre de novo no GitHub.");

    public static RemoteException NoAccess(RemoteTarget target) => new(RemoteProblem.NoAccess,
        $"A conta {target.Account} não pode abrir {target.Address} nem enviar para ele, ou ele não existe. Peça acesso ou troque a conta.");

    public static RemoteException Unreachable() => new(RemoteProblem.Offline,
        "Não foi possível falar com o GitHub. O que está neste computador continua como estava.");

    public static RemoteException TooLarge() => new(RemoteProblem.Refused, "O que está no GitHub é grande demais e não foi lido.");

    public static RemoteException Damaged() => new(RemoteProblem.Refused, "O que está no GitHub não é uma versão do PbiQuality, ou foi mudado. Nada foi trazido.");

    public static RemoteException Unexpected() => new(RemoteProblem.Unexpected, "O Git respondeu algo que o PbiQuality não esperava. Tente de novo.");

    /// <summary>Without the names of repositories and folders, which come in quotes and may have any of the words looked for.</summary>
    private static string Words(GitResult result) => Quoted().Replace(result.Said, "''");

    [GeneratedRegex(@"'[^'\n]*'")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"could not read (Username|Password)|Authentication failed|user interactivity has been disabled", RegexOptions.IgnoreCase)]
    private static partial Regex SignedOut();

    [GeneratedRegex(@"Repository not found|repository '' not found|returned error: 403|Permission to \S+ denied|Write access to repository not granted", RegexOptions.IgnoreCase)]
    private static partial Regex Denied();

    [GeneratedRegex(@"Could not resolve|Failed to connect|Couldn't connect|Could not connect|timed out|too slow|Connection was|connection reset|Recv failure|Send failure|Empty reply|hung up unexpectedly|early EOF|RPC failed|schannel:|SSL certificate|SSL_ERROR|SSL connect|SSL peer|returned error: (407|429|5\d\d)", RegexOptions.IgnoreCase)]
    private static partial Regex Offline();
}
