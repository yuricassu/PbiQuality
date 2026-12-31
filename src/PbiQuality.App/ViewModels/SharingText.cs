using PbiQuality.App.Services;
using PbiQuality.GitHub;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// The titles of what GitHub or the checks answered. The sentence under each one comes with the exception; a title says only what is known, so none
/// says that a version was or was not sent when that could not be told.
/// </summary>
internal static class SharingText
{
    public const string OutcomeUnknown = "Não sabemos se o envio terminou. Atualize a lista para conferir.";
    private const int MaxQueries = 8;
    private const int MaxName = 60;

    /// <summary>Null for a problem without a name of its own.</summary>
    public static string? TitleOf(RemoteProblem problem) => problem switch
    {
        RemoteProblem.GitMissing => "Git não encontrado",
        RemoteProblem.GitTooOld => "Git desatualizado",
        RemoteProblem.SignInFailed => "Entrada não concluída",
        RemoteProblem.UnknownAccount => "Confira a conta",
        RemoteProblem.Offline => "Sem conexão com o GitHub",
        RemoteProblem.Public => "Repositório público",
        RemoteProblem.VisibilityUnknown => "Repositório não conferido",
        RemoteProblem.NoAccess => "Sem acesso ao repositório",
        RemoteProblem.NotOurs => "Repositório em uso para outra coisa",
        RemoteProblem.Behind => "Lista desatualizada",
        RemoteProblem.OutcomeUnknown => "Envio não confirmado",
        RemoteProblem.Refused => "Versão do GitHub recusada",
        _ => null,
    };

    public static string TitleOf(SendBlock block) => block switch
    {
        SendBlock.NoCopy => "Versão sem cópia",
        SendBlock.Pbix => "Arquivo .pbix",
        SendBlock.InsideGit => "Projeto já no git",
        SendBlock.Secret => "Senha nas consultas",
        SendBlock.OldDataSource => "Fonte de dados antiga",
        _ => "Consulta não lida",
    };

    /// <summary>With the names of the queries, never their text.</summary>
    public static string MessageOf(SendBlockedException blocked)
    {
        if (blocked.Queries.Count == 0) return blocked.Message;
        var names = string.Join(", ", blocked.Queries.Take(MaxQueries).Select(q => VersionRow.OneLine(q, MaxName)));
        var (more, isOne) = (blocked.Queries.Count - MaxQueries, blocked.Queries.Count == 1);
        return $"{blocked.Message} {(isOne ? "Consulta" : "Consultas")}: {names}{(more > 0 ? $" e mais {more}" : "")}."
            + (blocked.Block == SendBlock.UnreadQuery ? $" Confira {(isOne ? "essa consulta" : "essas consultas")} no Power Query, salve e guarde outra versão." : "");
    }
}
