using System.Globalization;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>One version, in the list and in its detail: kept on this computer, or only on GitHub.</summary>
public sealed class VersionRow
{
    private const int MaxAuthor = 60;
    private readonly bool _isGone;

    /// <param name="isUncertain">It was being sent and nobody knows whether it arrived.</param>
    /// <param name="isGone">It was sent, but it is not there any more.</param>
    public VersionRow(VersionEntry entry, bool isUncertain = false, bool isGone = false) => (Entry, IsUncertain, _isGone) = (entry, isUncertain, isGone);

    public VersionRow(RemoteVersion remote) => Remote = remote;

    /// <summary>Null when it is only on GitHub.</summary>
    public VersionEntry? Entry { get; }

    /// <summary>Null when it is on this computer.</summary>
    public RemoteVersion? Remote { get; }
    private VersionManifest? Manifest => Entry?.Manifest;

    public DateTime CreatedAt => Entry?.CreatedAt ?? Remote!.Info.CreatedAt.LocalDateTime;
    public string When => Date(CreatedAt);
    public string Comment => Entry?.IsNewer == true ? "De um PbiQuality mais novo" : Entry?.Problem is not null ? "Não pôde ser lida" : WrittenComment ?? "Sem comentário";
    /// <summary>False only for a version without one.</summary>
    public bool HasComment => Entry?.Problem is not null || WrittenComment is not null;
    /// <summary>Also one that is here may have come from GitHub, written by anyone.</summary>
    private string? WrittenComment => OneLine(Remote is null ? Manifest?.Comment : Remote.Info.Comment, VersionsViewModel.MaxComment);

    /// <summary>It is on this computer and can be compared.</summary>
    public bool IsReadable => Entry is { Problem: null };
    public bool CanDelete => Entry is { IsNewer: false };
    public string? Problem => Entry?.Problem;
    public string? ScoreText => (Remote is null ? Manifest?.Score : Remote.Info.Score) is int score ? $"Nota {score}" : null;

    // ---- GitHub ----

    public bool IsOnlyRemote => Remote is not null;
    /// <summary>To the repository of now or to one of before.</summary>
    public bool IsSent => Manifest?.Remote is not null && !_isGone;
    public bool IsUncertain { get; }

    /// <summary>Whoever can write in the repository can write any name.</summary>
    private string Author => OneLine(Remote!.Author, MaxAuthor) ?? "autor desconhecido";
    public string RemoteText => IsOnlyRemote ? $"No repositório, consta que foi enviada por {Author}, pelo PbiQuality {OneLine(Remote!.Info.ToolVersion, MaxAuthor) ?? "de versão desconhecida"}." : "";
    public bool HasIcon => IsOnlyRemote || IsSent || IsUncertain;
    public SymbolRegular Icon => IsOnlyRemote ? SymbolRegular.CloudArrowDown16 : IsUncertain ? SymbolRegular.CloudError16 : SymbolRegular.CloudCheckmark16;

    public string Summary => string.Join(" · ", SummaryParts(isSpoken: false));

    /// <summary>In words that make sense without seeing the rest of the page.</summary>
    private IEnumerable<string> SummaryParts(bool isSpoken)
    {
        if (IsOnlyRemote) return isSpoken ? [ScoreText ?? "Sem nota", "só no GitHub", $"enviada por {Author}"] : ["Só no GitHub", Author];
        if (!IsReadable) return [FileSize(Entry!.Size)];
        return [ScoreText ?? "Sem nota", IsUncertain ? isSpoken ? "envio ao GitHub não confirmado" : "envio não confirmado" : IsSent ? isSpoken ? "enviada ao GitHub" : "enviada" : HasCopy ? "com cópia" : "sem cópia"];
    }

    public string ContentText => Manifest is null ? "" : string.Join(" · ",
        TableItem.Plural(Manifest.Tables, "tabela", "tabelas"), TableItem.Plural(Manifest.Measures, "medida", "medidas"),
        Manifest.HasPages ? TableItem.Plural(Manifest.Pages, "página", "páginas") : "páginas não lidas");
    public string ScoreLine => ScoreText ?? "Sem nota: o que foi guardado era diferente do que a ferramenta tinha lido. Para ter a nota, salve no Power BI e use Ler de novo antes de guardar.";
    public string SourceText => Manifest is null ? "" : (Manifest.SavedAt is { } saved ? $"Relatório salvo no Power BI em {Date(saved)}. " : "") + $"Guardada pelo PbiQuality {OneLine(Manifest.ToolVersion, MaxAuthor)}.";

    public bool HasCopy => Manifest?.Copy is not null;
    public string CopyText => Manifest?.Copy is not { } copy ? "Esta versão foi guardada sem a cópia dos arquivos: dá para comparar, mas não para abrir no Power BI."
        : (copy.Kind == CopyKind.Pbix ? "Arquivo .pbix inteiro, com os dados das tabelas" : $"{TableItem.Plural(copy.Files, "arquivo", "arquivos")} do projeto, sem os dados das tabelas")
            + $" · {FileSize(copy.Size)}." + (copy.HasSecret ? " Tem senha ou chave escrita em consulta: cuidado ao enviar para alguém."
                : copy.IsUnchecked ? " Pode ter senha escrita: cuidado ao enviar para alguém." : "");
    public string SizeText => Entry is null ? "" : $"Ocupa {FileSize(Entry.Size)} neste computador.";

    /// <summary>In the list of versions to compare with, and to a screen reader.</summary>
    public string Name => HasComment ? $"{When}, {Comment}" : When;
    public string NameWithSeconds => CreatedAt.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture) + (HasComment ? $", {Comment}" : "");
    public string AccessibleName => $"{Name}, {string.Join(", ", SummaryParts(isSpoken: true))}";
    public override string ToString() => Name;

    /// <summary>The same version in another reading of the list, also when it came to this computer or was deleted from it.</summary>
    public bool IsSameAs(VersionRow? other) => other is not null
        && (Entry is not null && Entry.Folder == other.Entry?.Folder || RemoteId is { } id && id == other.RemoteId);
    private string? RemoteId => Remote?.Id ?? Manifest?.Remote?.Id;

    /// <summary>A text that came from GitHub: without line breaks nor characters that change how the rest is read.</summary>
    internal static string? OneLine(string? text, int max)
    {
        var visible = string.Concat((text ?? "").Where(c => char.GetUnicodeCategory(c) is not UnicodeCategory.Format).Select(c => char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c));
        var clean = string.Join(' ', visible.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length <= max) return clean.Length == 0 ? null : clean;
        return clean[..(char.IsHighSurrogate(clean[max - 1]) ? max - 1 : max)] + "…";
    }

    internal static string Date(DateTime date) => date.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    internal static string FileSize(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024)} KB",
        < 1024L * 1024 * 1024 => $"{(bytes / 1024d / 1024).ToString("0.#", CultureInfo.CurrentCulture)} MB",
        _ => $"{(bytes / 1024d / 1024 / 1024).ToString("0.##", CultureInfo.CurrentCulture)} GB",
    };
}
