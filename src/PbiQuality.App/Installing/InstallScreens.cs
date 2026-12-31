namespace PbiQuality.App.Installing;

public enum InstallAction { Install, RegisterButton, UseWithoutInstalling, OpenInstalled, Remove, Close, CopyForSupport, LookAgain }

public enum ScreenTone { Neutral, Success, Warning, Error }

public sealed record ScreenButton(string Text, InstallAction Action);

/// <summary>Everything the window shows at one moment. The window has no state of its own.</summary>
public sealed record InstallScreen(ScreenTone Tone, string Title, string Message)
{
    public IReadOnlyList<string> Items { get; init; } = [];
    public string? Warning { get; init; }
    /// <summary>What Windows said, for whoever gives support.</summary>
    public string? Detail { get; init; }
    public ScreenButton? Primary { get; init; }
    public ScreenButton? Secondary { get; init; }
    public ScreenButton? Extra { get; init; }
    public bool IsBusy { get; init; }
    /// <summary>The choice of erasing the data, with what would be lost.</summary>
    public string? DataChoice { get; init; }
    /// <summary>The button that removes is never the one Enter presses.</summary>
    public bool IsPrimarySafe { get; init; } = true;
}

/// <summary>The texts of installing and removing, one screen for each situation.</summary>
public static class InstallScreens
{
    private const string OtherAccount =
        "O botão do Power BI neste computador abre o PbiQuality de outra pasta, talvez de outra conta do Windows. Se você continuar, ele passa a abrir o seu, e na outra conta deixa de funcionar.";

    private static readonly ScreenButton CloseButton = new("Fechar", InstallAction.Close);
    private static readonly ScreenButton JustUse = new("Usar sem instalar", InstallAction.UseWithoutInstalling);

    public static InstallScreen Offer(InstallFacts facts)
    {
        var other = facts.Button == ButtonOwner.Another ? OtherAccount : null;
        // Updating keeps the button as it is; anything else has to register it.
        string[] steps =
        [
            "Copia o programa para a sua pasta de usuário.",
            facts.Button == ButtonOwner.This
                ? "Mantém o botão do Power BI como está, sem pedir administrador."
                : "Põe um arquivo pequeno na pasta de ferramentas externas do Power BI, para o botão aparecer. Só esta parte pede administrador: o Windows mostra o aviso em nome do Windows PowerShell.",
            "Funciona sem internet. O GitHub e o Claude, que a usam, vêm desligados.",
        ];
        return InstallSituations.Of(facts) switch
        {
            InstallSituation.Elevated => new(ScreenTone.Warning, "Abra sem ser como administrador",
                "O PbiQuality foi aberto com \"Executar como administrador\" e poderia ser instalado na conta errada. Feche e abra com dois cliques: a permissão é pedida na hora certa.")
                { Primary = CloseButton },
            InstallSituation.FirstTime => new(ScreenTone.Neutral, $"Instalar o PbiQuality {facts.Running}",
                "Depois de instalar, o PbiQuality abre por um botão no Power BI Desktop, já com o seu relatório.")
                { Items = steps, Warning = other, Primary = new(other is null ? "Instalar" : "Instalar mesmo assim", InstallAction.Install), Secondary = JustUse },
            InstallSituation.Update => new(ScreenTone.Neutral,
                facts.Installed is null ? $"Instalar de novo o PbiQuality {facts.Running}" : $"Atualizar o PbiQuality de {facts.Installed} para {facts.Running}",
                "Seus achados ignorados, histórico, versões, backups e relatórios continuam guardados.")
                { Items = steps, Warning = other, Primary = new((facts.Installed is null ? "Instalar" : "Atualizar") + (other is null ? "" : " mesmo assim"), InstallAction.Install),
                    Secondary = facts.Installed is null ? JustUse : new("Usar sem atualizar", InstallAction.UseWithoutInstalling) },
            InstallSituation.SameWithoutButton => new(ScreenTone.Warning, "Falta o botão no Power BI",
                $"O PbiQuality {facts.Running} já está instalado, mas o botão não está registrado para esta conta. O Windows vai pedir a permissão de administrador em nome do Windows PowerShell.")
                { Warning = other, Primary = new(other is null ? "Registrar o botão" : "Registrar mesmo assim", InstallAction.RegisterButton), Secondary = new("Abrir o PbiQuality", InstallAction.OpenInstalled) },
            InstallSituation.NewerInstalled => new(ScreenTone.Warning, "Já existe uma versão mais nova",
                $"Este arquivo é a versão {facts.Running} e a instalada é a {facts.Installed}. Uma versão antiga não lê o que a nova guardou, por isso ela não é instalada por cima.")
                { Primary = new("Abrir a versão instalada", InstallAction.OpenInstalled), Secondary = CloseButton },
            _ => new(ScreenTone.Success, $"O PbiQuality {facts.Running} já está instalado",
                "Use o botão na guia Ferramentas externas do Power BI Desktop. Se algo não estiver funcionando, instale de novo: seus dados continuam guardados.")
                { Primary = new("Abrir o PbiQuality", InstallAction.OpenInstalled), Secondary = new("Instalar de novo", InstallAction.Install) },
        };
    }

    public static InstallScreen Working(string title, string step) => new(ScreenTone.Neutral, title, step) { IsBusy = true };

    /// <param name="hadProgram">Was there a version before? It is what still works after a failure.</param>
    public static InstallScreen After(InstallResult result, InstallFacts now, bool hadProgram) => result.Outcome switch
    {
        InstallOutcome.Installed => new(ScreenTone.Success, $"PbiQuality {now.Installed ?? now.Running} instalado",
            result.PowerBiOpen
                ? "O Power BI Desktop está aberto. Se o botão ainda não aparece na guia Ferramentas externas, salve o seu trabalho, feche e abra o Power BI."
                : "Abra um relatório no Power BI Desktop e procure o PbiQuality na guia Ferramentas externas.")
            { Warning = OfClaude(result), Detail = result.Detail, Primary = CloseButton, Secondary = new("Abrir o PbiQuality", InstallAction.OpenInstalled) },
        InstallOutcome.InstalledWithoutButton => new(ScreenTone.Warning, "Instalado, mas sem o botão no Power BI",
            result.Denied
                ? "A permissão de administrador não foi dada. O programa já está instalado e abre normalmente; só falta o botão. Se a sua empresa controla essa permissão, copie as instruções e envie ao suporte."
                : "O Windows não registrou o botão. O programa já está instalado e abre normalmente. Tente de novo ou envie as instruções ao suporte.")
            {
                Warning = OfClaude(result),
                Detail = result.Denied ? null : result.Detail, // "cancelled" is what the message already says
                Primary = new("Tentar de novo", InstallAction.RegisterButton),
                Secondary = new("Abrir o PbiQuality", InstallAction.OpenInstalled),
                Extra = new("Copiar instruções para o suporte", InstallAction.CopyForSupport),
            },
        InstallOutcome.AppOpen => new(ScreenTone.Warning, "Feche o PbiQuality para continuar",
            "O PbiQuality instalado está aberto. Termine o que estiver fazendo, feche a janela dele e tente de novo. Nada mudou até aqui.")
            { Primary = new("Tentar de novo", InstallAction.Install), Secondary = CloseButton },
        _ => new(ScreenTone.Error, "Não foi possível instalar",
            hadProgram && now.HasInstalled ? "A versão que você já tinha continua instalada e funcionando. Tente de novo."
                : hadProgram ? "A cópia parou no meio e a versão anterior não voltou ao lugar. Tente de novo para terminar a instalação. Seus dados continuam guardados."
                : "Nada foi instalado. Tente de novo ou use sem instalar.")
            { Detail = result.Detail, Primary = new("Tentar de novo", InstallAction.Install), Secondary = JustUse },
    };

    private static string? OfClaude(InstallResult result) =>
        result.ClaudeFailed is { } why ? $"A parte do Claude não foi instalada; o resto funciona. Para usar o Claude, feche o aplicativo dele e instale de novo. Motivo: {why}"
        : result.ClaudeOpen ? "O Claude está aberto e ainda usa a parte da versão anterior. Feche-o por completo e abra de novo." : null;

    /// <param name="button">Of another account, it stays, and no permission is asked.</param>
    public static InstallScreen OfferRemoval(StoredData data, ButtonOwner button) => new(ScreenTone.Neutral, "Remover o PbiQuality",
        button switch
        {
            ButtonOwner.This => "Tira o programa desta conta do Windows e o botão do Power BI. Seus relatórios do Power BI não mudam. Para tirar o botão, o Windows pede a permissão de administrador em nome do Windows PowerShell.",
            ButtonOwner.Another => "Tira o programa desta conta do Windows. Seus relatórios do Power BI não mudam. O botão do Power BI fica, porque abre o PbiQuality de outra pasta, talvez de outra conta.",
            _ => "Tira o programa desta conta do Windows. Seus relatórios do Power BI não mudam.",
        })
    {
        DataChoice = data.IsEmpty ? null : $"Apagar também os meus dados: {Describe(data)}",
        Primary = new("Remover", InstallAction.Remove),
        Secondary = new("Cancelar", InstallAction.Close),
        IsPrimarySafe = false,
    };

    /// <summary>Shown only while the box is marked.</summary>
    public static string ErasingWarning(StoredData data) => "Não dá para desfazer."
        + (data.Backups > 0 ? " Sem os backups, você não consegue mais voltar aos valores que o seu modelo tinha antes das gravações." : "")
        + (data.Versions > 0 ? " As versões guardadas, com as cópias dos arquivos, também somem." : "")
        + (data.HasGitHub ? " Se você entrou no GitHub pelo PbiQuality, ele também sai da conta neste computador. O que já foi enviado continua lá." : "");

    public static InstallScreen AfterRemoval(RemoveResult result, bool erased, ButtonOwner button) => result.Outcome switch
    {
        RemoveOutcome.Removed => new(result.DataLeft.Count == 0 && !result.AccountLeft ? ScreenTone.Success : ScreenTone.Warning, "PbiQuality removido",
            (erased ? "" : "Seus dados continuam guardados, caso você instale de novo. ")
            + "Se você instalou a extensão no Claude, tire-a também lá. "
            + (result.GitHubKept ? "Se você entrou no GitHub pelo PbiQuality, a conta também continua neste computador. " : "")
            + (button == ButtonOwner.This
                ? "O programa termina de sair quando você fechar esta janela, e o botão some quando você abrir de novo o Power BI Desktop."
                : "O programa termina de sair quando você fechar esta janela."))
            {
                Warning = WhatIsLeft(result),
                Detail = result.Detail,
                Primary = CloseButton,
            },
        RemoveOutcome.AppOpen => new(ScreenTone.Warning, "Feche o PbiQuality para continuar",
            "Há outra janela do PbiQuality aberta. Termine o que estiver fazendo, feche essa janela e tente de novo. Nada foi removido.")
            { Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
        RemoveOutcome.ClaudeOpen => new(ScreenTone.Warning, "Feche o Claude para continuar",
            "O Claude está aberto e usa uma parte do PbiQuality. Feche-o por completo, também no ícone perto do relógio, e tente de novo. Se você usa o Claude Code, feche-o também. Nada foi removido.")
            { Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
        RemoveOutcome.Denied => new(ScreenTone.Warning, "Nada foi removido",
            "A permissão de administrador não foi dada, e sem ela o botão ficaria no Power BI sem funcionar.")
            { Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
        _ => new(ScreenTone.Error, "Nada foi removido", "O Windows não tirou o botão do Power BI. Tente de novo.")
            { Detail = result.Detail, Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
    };

    private static string? WhatIsLeft(RemoveResult result)
    {
        var parts = new List<string>();
        if (result.DataLeft.Count > 0) parts.Add("Estas pastas não puderam ser apagadas por inteiro, talvez por haver um arquivo aberto:\n" + string.Join("\n", result.DataLeft));
        if (result.AccountLeft) parts.Add("Se você entrou no GitHub pelo PbiQuality, a conta pode ter ficado no Windows. Para tirá-la, abra o Gerenciador de Credenciais, escolha Credenciais do Windows e remova o que começa por \"pbiquality:\".");
        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    /// <summary>An error nobody foresaw. It says only what is certain.</summary>
    public static InstallScreen CannotLook(string detail, bool isRemoving) => new(ScreenTone.Error, "Não foi possível ver o que está instalado",
        isRemoving ? "Feche esta janela e tente de novo." : "Feche esta janela e abra o arquivo de novo, ou use sem instalar.")
        { Detail = detail, Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = isRemoving ? CloseButton : JustUse };

    public static InstallScreen RemovalStopped(string detail) => new(ScreenTone.Error, "A remoção parou no meio",
        "Uma parte pode já ter sido removida. Tente de novo para terminar.")
        { Detail = detail, Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton };

    private static string Describe(StoredData data)
    {
        var parts = new List<string>();
        if (data.Backups > 0) parts.Add(Count(data.Backups, "backup", "backups"));
        if (data.Versions > 0) parts.Add(Count(data.Versions, "versão guardada", "versões guardadas"));
        if (data.Reports > 0) parts.Add(Count(data.Reports, "relatório HTML", "relatórios HTML"));
        if (data.Histories > 0) parts.Add("histórico de " + Count(data.Histories, "modelo", "modelos"));
        if (data.IgnoredLists > 0) parts.Add("achados ignorados de " + Count(data.IgnoredLists, "modelo", "modelos"));
        if (data.Snapshots > 0) parts.Add(Count(data.Snapshots, "retrato de modelo", "retratos de modelo"));
        if (data.HasGitHub) parts.Add("conta e ligações do GitHub");
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " e " + parts[^1];
    }

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
