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
    /// <summary>Stays while the steps go by: what Windows is about to ask, and why.</summary>
    public string? Explanation { get; init; }
    /// <summary>The choice of erasing the data, with what would be lost.</summary>
    public string? DataChoice { get; init; }
    /// <summary>The button that removes, or that takes what is of another account, is never the one Enter presses.</summary>
    public bool IsPrimarySafe { get; init; } = true;
}

/// <summary>The texts of installing and removing, one screen for each situation.</summary>
public static class InstallScreens
{
    private const string OtherAccount =
        "O botão do Power BI neste computador abre o PbiQuality de outra pasta, talvez de outra conta do Windows. Se você continuar, ele passa a abrir o seu, e na outra conta deixa de funcionar.";

    private const string UnknownAccount =
        "Não foi possível ler o botão do Power BI neste computador, e ele pode ser de outra conta do Windows. Se você continuar, ele passa a abrir o PbiQuality desta conta, e na outra deixaria de funcionar.";

    private static readonly ScreenButton CloseButton = new("Fechar", InstallAction.Close);
    private static readonly ScreenButton JustUse = new("Usar sem instalar", InstallAction.UseWithoutInstalling);

    /// <summary>The situations where opening the file does not install at once.</summary>
    public static InstallScreen Offer(InstallFacts facts)
    {
        var other = facts.Button switch { ButtonOwner.Another => OtherAccount, ButtonOwner.Unknown => UnknownAccount, _ => null };
        return InstallSituations.Of(facts) switch
        {
            InstallSituation.Elevated => new(ScreenTone.Warning, "Abra sem ser como administrador",
                "O PbiQuality foi aberto com \"Executar como administrador\" e poderia ser instalado na conta errada. Feche e abra com dois cliques: a permissão é pedida na hora certa.")
                { Primary = CloseButton },
            InstallSituation.SameWithoutButton => new(ScreenTone.Warning, facts.Button == ButtonOwner.Unknown ? "O botão do Power BI não pôde ser lido" : "Falta o botão no Power BI",
                $"O PbiQuality {facts.Running} já está instalado, mas {(facts.Button == ButtonOwner.Unknown ? "não dá para saber se o botão abre este programa. Para registrar de novo, o" : "o botão não está registrado para esta conta. O")} Windows vai pedir a permissão de administrador em nome do Windows PowerShell.")
                { Warning = other, Primary = new(other is null ? "Registrar o botão" : "Registrar mesmo assim", InstallAction.RegisterButton), Secondary = new("Abrir o PbiQuality", InstallAction.OpenInstalled), IsPrimarySafe = other is null },
            InstallSituation.NewerInstalled => new(ScreenTone.Warning, "Já existe uma versão mais nova",
                $"Este arquivo é a versão {facts.Running} e a instalada é a {facts.Installed}. Uma versão antiga não lê o que a nova guardou, por isso ela não é instalada por cima.")
                { Primary = new("Abrir a versão instalada", InstallAction.OpenInstalled), Secondary = CloseButton },
            InstallSituation.Same => new(ScreenTone.Success, $"O PbiQuality {facts.Running} já está instalado",
                "Use o botão na guia Ferramentas externas do Power BI Desktop. Se algo não estiver funcionando, instale de novo: seus dados continuam guardados.")
                { Primary = new("Abrir o PbiQuality", InstallAction.OpenInstalled), Secondary = new("Instalar de novo", InstallAction.Install) },
            var situation => throw new ArgumentOutOfRangeException(nameof(facts), situation, "It installs at once."),
        };
    }

    public static InstallScreen Working(string title, string step) => new(ScreenTone.Neutral, title, step) { IsBusy = true };

    /// <param name="before">What is on the computer.</param>
    /// <param name="isOnlyButton">The user asked for the button, also when it is or may be of another account.</param>
    public static InstallScreen Installing(InstallFacts before, bool isOnlyButton = false)
    {
        var title = isOnlyButton ? "Registrando o botão do PbiQuality…"
            : InstallSituations.Of(before) == InstallSituation.Update && before.Installed is { } old ? $"Atualizando o PbiQuality de {old} para {before.Running}…"
            : $"Instalando o PbiQuality {before.Running}…";
        var asks = before.Button == ButtonOwner.Nobody || (isOnlyButton && before.Button != ButtonOwner.This);
        return Working(title, "Preparando…") with
        {
            Explanation = asks ? "O Windows vai pedir permissão em nome do Windows PowerShell: é o PbiQuality pondo o botão no Power BI." : null,
        };
    }

    public static InstallScreen AlreadyInstalling { get; } = new(ScreenTone.Warning, "O PbiQuality já está sendo instalado",
        "Outra janela dele está instalando ou removendo o programa. Termine nela e tente de novo. Esta janela não mudou nada.")
        { Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton };

    /// <param name="now">What is on the computer after it: a failure only tells what is there, and not what should be.</param>
    /// <param name="hadProgram">Was there a version before?</param>
    public static InstallScreen After(InstallResult result, InstallFacts now, bool hadProgram) => result.Outcome switch
    {
        InstallOutcome.Installed => new(ScreenTone.Success, $"PbiQuality {now.Installed ?? now.Running} instalado",
            result.PowerBiOpen
                ? "O Power BI Desktop está aberto. Se o botão ainda não aparece na guia Ferramentas externas, salve o seu trabalho, feche e abra o Power BI."
                : "Abra um relatório no Power BI Desktop e procure o PbiQuality na guia Ferramentas externas.")
            {
                Items = [hadProgram ? "Seus achados ignorados, histórico, versões, backups e relatórios continuam guardados."
                    : "Funciona sem internet. Só o GitHub e o Claude a usam, e só depois que você os liga."],
                Warning = OfClaude(result), Detail = result.Detail, Primary = CloseButton, Secondary = new("Abrir o PbiQuality", InstallAction.OpenInstalled),
            },
        InstallOutcome.ButtonOfAnother or InstallOutcome.ButtonUnknown => new(ScreenTone.Warning, $"PbiQuality {now.Installed ?? now.Running} instalado, com o botão como estava",
            "Quer usar o botão do Power BI nesta conta? O Windows vai pedir permissão em nome do Windows PowerShell. Se deixar como está, abra este arquivo de novo quando quiser usar o PbiQuality.")
            {
                Warning = string.Join("\n\n", new[] { result.Outcome == InstallOutcome.ButtonOfAnother ? OtherAccount : UnknownAccount, OfClaude(result) }.OfType<string>()),
                Detail = result.Detail,
                Primary = new("Usar o botão nesta conta", InstallAction.RegisterButton),
                Secondary = new("Deixar como está", InstallAction.Close),
                IsPrimarySafe = false, // it stops the one of the other account
            },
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
        InstallOutcome.AlreadyInstalling => AlreadyInstalling,
        InstallOutcome.NewerInstalled => Offer(now),
        InstallOutcome.ProgramGone => new(ScreenTone.Error, "O PbiQuality não está mais instalado",
            "O programa saiu da pasta dele depois que esta janela abriu, talvez removido por outra. O botão não foi registrado e nenhuma permissão foi pedida. Instale de novo.")
            { Primary = new("Instalar", InstallAction.Install), Secondary = CloseButton },
        _ => new(ScreenTone.Error, "Não foi possível instalar",
            now.HasInstalled ? now.Installed is { } there ? $"O PbiQuality {there} está instalado neste computador, e os seus dados continuam guardados. Tente de novo."
                    : "O programa que está instalado parece estragado e não foi trocado. Seus dados continuam guardados. Tente de novo ou use sem instalar."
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
            ButtonOwner.Unknown => "Tira o programa desta conta do Windows. Seus relatórios do Power BI não mudam. O botão do Power BI não pôde ser lido, e pode ficar lá.",
            _ => "Tira o programa desta conta do Windows. Seus relatórios do Power BI não mudam.",
        }
        + (data.HasClaudeAuthorization ? " A autorização do Claude também sai, mesmo se você guardar os seus dados." : ""))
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
        + (data.HasGitHub ? " Se você entrou no GitHub pelo PbiQuality, ele também sai da conta neste computador. O que já foi enviado continua lá." : "")
        + (data.HasClaudeBlocked ? " A lista dos relatórios em que o Claude não liga também some: se você instalar e autorizar de novo, ele poderá ler esses também." : "");

    public static InstallScreen AfterRemoval(RemoveResult result, bool erased, ButtonOwner button) => result.Outcome switch
    {
        RemoveOutcome.Removed => new(result.DataLeft.Count == 0 && !result.AccountLeft ? ScreenTone.Success : ScreenTone.Warning, "PbiQuality removido",
            (erased ? "" : "Seus dados continuam guardados, caso você instale de novo. ")
            + (result.ClaudeForgotten ? "A autorização do Claude foi apagada: ele só volta a ler se você autorizar de novo. " : "")
            + "Se você instalou a extensão no Claude, tire-a também lá. "
            + (result.GitHubKept ? "Se você entrou no GitHub pelo PbiQuality, a conta também continua neste computador. " : "")
            + (result.ButtonUnread ? "O botão do Power BI não pôde ser lido e ficou como estava: se ele abria este programa, deixa de funcionar. " : "")
            + (button == ButtonOwner.This && !result.ButtonUnread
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
        RemoveOutcome.AlreadyInstalling => new(ScreenTone.Warning, "O PbiQuality já está sendo instalado ou removido",
            "Outra janela dele está fazendo isso. Termine nela e tente de novo. Esta janela não removeu nada.")
            { Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
        RemoveOutcome.ClaudeOpen => new(ScreenTone.Warning, "Feche o Claude para continuar",
            "O Claude está aberto e usa uma parte do PbiQuality. Feche-o por completo, também no ícone perto do relógio, e tente de novo. Se você usa o Claude Code, feche-o também. Nada foi removido.")
            { Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
        RemoveOutcome.Denied => new(ScreenTone.Warning, "Nada foi removido",
            "A permissão de administrador não foi dada, e sem ela o botão ficaria no Power BI sem funcionar.")
            { Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
        _ => new(ScreenTone.Error, "Nada foi removido", "O Windows não deixou tirar o PbiQuality. Tente de novo.")
            { Detail = result.Detail, Primary = new("Tentar de novo", InstallAction.LookAgain), Secondary = CloseButton },
    };

    private static string? WhatIsLeft(RemoveResult result)
    {
        var parts = new List<string>();
        if (result.ClaudeLeft) parts.Add("A autorização do Claude ficou neste computador. Apague a pasta \"claude\" da lista abaixo antes de instalar de novo: senão, o Claude pode voltar a ler os seus relatórios sem perguntar.");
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
        if (data.HasClaudeBlocked) parts.Add("lista dos relatórios em que o Claude não liga");
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " e " + parts[^1];
    }

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
