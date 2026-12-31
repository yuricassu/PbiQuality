using PbiQuality.Core.Proposals;

namespace PbiQuality.Mcp;

/// <summary>How a request ended. The name goes to the error output: it says nothing of a report.</summary>
internal enum WindowStatus
{
    Answered,
    /// <summary>The window answered with an error, in its own words.</summary>
    Refused,
    WindowIsOlder,
    WindowIsNewer,
    Closed,
    /// <summary>This window is closed, but there is another one.</summary>
    ThisOneClosed,
    OtherUser,
    /// <summary>No free place in the pipe until the limit: the request was not sent.</summary>
    Busy,
    TimedOut,
    /// <summary>The pipe closed in the middle.</summary>
    Dropped,
    NotUnderstood,
    TooBig,
    BadReport,
    Unexpected,
}

/// <param name="Text">For Claude: of the window as it came, or one of ours (pt-BR). Never the message of an exception.</param>
internal sealed record WindowAnswer(WindowStatus Status, string Text)
{
    public bool IsError => Status != WindowStatus.Answered;

    /// <summary>A window was there and said no, even if only by its version.</summary>
    public bool CameFromAWindow => Status is WindowStatus.Refused or WindowStatus.WindowIsOlder or WindowStatus.WindowIsNewer;

    public static WindowAnswer Failed(WindowStatus status, string tool)
    {
        var text = status switch
        {
            WindowStatus.WindowIsOlder => "A janela do PbiQuality é de uma versão mais antiga que esta ligação com o Claude. "
                + "Feche o PbiQuality e abra de novo pelo Power BI. Se continuar, atualize o PbiQuality.",
            WindowStatus.WindowIsNewer => "Esta ligação com o Claude é de uma versão mais antiga que a janela do PbiQuality. "
                + "Feche o Claude por completo e abra de novo. Se continuar, atualize a extensão do PbiQuality no Claude.",
            WindowStatus.Closed => "O PbiQuality está fechado, ou o Claude não está ligado a nenhum relatório. Abra-o pelo Power BI e veja a página Claude dele.",
            WindowStatus.ThisOneClosed => "Este relatório não está mais aberto no PbiQuality, ou o Claude foi desligado nele. "
                + $"Veja os que estão ligados com {AssistTools.ListReports}.",
            WindowStatus.OtherUser => "O Claude não pode falar com esta janela do PbiQuality: ela é de outro usuário do Windows, "
                + "ou só um dos dois programas foi aberto como administrador. Abra os dois do jeito normal.",
            WindowStatus.Busy => "O PbiQuality está respondendo a outros pedidos, e este não chegou a ele. Espere um pouco e mande de novo.",
            WindowStatus.TimedOut => "O PbiQuality não respondeu a tempo. Ele pode estar ocupado: espere um pouco e tente de novo.",
            WindowStatus.Dropped => "A ligação com o PbiQuality caiu no meio do pedido. Confira se a janela dele continua aberta e tente de novo.",
            WindowStatus.NotUnderstood => "O PbiQuality deu uma resposta que não dá para entender. Feche-o e abra de novo pelo Power BI.",
            WindowStatus.TooBig => "O pedido é grande demais ou não tem o formato da ferramenta: mande menos mudanças por vez.",
            WindowStatus.BadReport => $"O id do relatório não é válido. Use o que {AssistTools.ListReports} mostra.",
            _ => "A ligação do Claude com o PbiQuality teve um erro inesperado. Tente de novo.",
        };
        // The window may have kept them before the answer was lost.
        if (tool == AssistTools.ProposeChanges && status is WindowStatus.TimedOut or WindowStatus.Dropped or WindowStatus.NotUnderstood)
            text += $" As propostas podem ter chegado: veja com {AssistTools.ReadProposals} antes de mandar outra vez.";
        return new(status, text);
    }
}
