using PbiQuality.App.Services;

namespace PbiQuality.App.ViewModels;

/// <param name="Path">In the project, with "/".</param>
public sealed record SentFile(string Path, string Size)
{
    public string AccessibleName => $"{Path}, {Size}";
}

/// <summary>What the user reads before a version leaves this computer. Made of the preview that is sent, and of nothing else.</summary>
public sealed class SendConfirmation(SendPreview preview)
{
    internal SendPreview Preview { get; } = preview;
    private VersionRow Row { get; } = new(preview.Version);

    public string Version => Row.Name;
    public string Address { get; } = preview.Link.Target.Address.ToString();
    public string Repository => $"{Address} (não é público, conferido agora)";
    public string Account => Preview.Link.Target.Account;

    /// <summary>In the repository: the reports of others may be beside it.</summary>
    public string Folder => VersionRow.OneLine(Preview.Link.Report, ConnectViewModel.MaxFolder) ?? "";
    public string FilesText => $"{TableItem.Plural(Preview.Package.Files.Count, "arquivo", "arquivos")} · {VersionRow.FileSize(Preview.Package.Size)}";
    public IReadOnlyList<SentFile> Files { get; } = [.. preview.Package.Files.Select(f => new SentFile(f.Path, VersionRow.FileSize(f.Content.LongLength)))];
    public string SendText => $"Enviar para {Address}";

    /// <summary>To a screen reader, which starts on the button that does not send.</summary>
    public string Summary => $"Enviar a versão {Version}, {FilesText}, para {Repository}, com a conta {Account}?";

    public string GoesText => $"Vão {ChangeText.Join(new[]
        {
            "o modelo", "o texto das consultas", "as páginas", Preview.Version.Manifest?.Score is null ? null : "a nota", Preview.Version.Manifest?.Comment is null ? null : "o seu comentário",
        }.OfType<string>().ToList())}. Os dados carregados não vão" + (Extras.Count == 0 ? "." : ", mas estes vão:");

    public IReadOnlyList<string> Extras { get; } = [.. new[]
    {
        preview.TypedTables > 0 ? $"{TableItem.Plural(preview.TypedTables, "tabela digitada", "tabelas digitadas")} em \"Inserir dados\"" : null,
        preview.HasFilterValues ? "os valores escolhidos em filtros" : null,
        preview.Roles > 0 ? $"{TableItem.Plural(preview.Roles, "regra de segurança (pode ter e-mails)", "regras de segurança (podem ter e-mails)")}" : null,
    }.OfType<string>()];

    public string? PlacesText => Preview.QueriesWithPlaces > 0 ? $"{TableItem.Plural(Preview.QueriesWithPlaces, "consulta mostra", "consultas mostram")} servidor ou pasta." : null;
    public string? VisualsText => Preview.Package.LeavesOutVisuals ? "Os visuais particulares deste relatório não vão. Em outro computador, ele pode abrir sem eles." : null;
    public string PasswordText => "Procuramos nas consultas as formas mais comuns de senha. Não achar não garante que não haja.";
    public string WhoText => "Quem tem acesso ao repositório vê tudo isto.";
    public string ForeverText => "O PbiQuality não apaga o que já foi enviado. Confira se a sua empresa permite.";
}
