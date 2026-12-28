using System.Globalization;
using PbiQuality.Files.Versions;

namespace PbiQuality.App.ViewModels;

/// <summary>One kept version, in the list and in its detail.</summary>
public sealed class VersionRow(VersionEntry entry)
{
    public VersionEntry Entry { get; } = entry;
    private VersionManifest? Manifest => Entry.Manifest;

    public string When => Date(Entry.CreatedAt);
    public string Comment => Entry.IsNewer ? "De um PbiQuality mais novo" : Entry.Problem is not null ? "Não pôde ser lida" : Manifest?.Comment ?? "Sem comentário";
    /// <summary>False only for a readable version without one.</summary>
    public bool HasComment => !IsReadable || Manifest?.Comment is not null;
    public bool IsReadable => Entry.Problem is null;
    public bool CanDelete => !Entry.IsNewer;
    public string? Problem => Entry.Problem;
    public string? ScoreText => Manifest?.Score is int score ? $"Nota {score}" : null;
    public string Summary => IsReadable ? $"{ScoreText ?? "Sem nota"} · {(HasCopy ? "com cópia" : "sem cópia")}" : FileSize(Entry.Size);

    public string ContentText => Manifest is null ? "" : string.Join(" · ",
        TableItem.Plural(Manifest.Tables, "tabela", "tabelas"), TableItem.Plural(Manifest.Measures, "medida", "medidas"),
        Manifest.HasPages ? TableItem.Plural(Manifest.Pages, "página", "páginas") : "páginas não lidas");
    public string ScoreLine => ScoreText ?? "Sem nota: o que foi guardado era diferente do que a ferramenta tinha lido. Para ter a nota, salve no Power BI e use Ler de novo antes de guardar.";
    public string SourceText => Manifest is null ? "" : (Manifest.SavedAt is { } saved ? $"Relatório salvo no Power BI em {Date(saved)}. " : "") + $"Guardada pelo PbiQuality {Manifest.ToolVersion}.";

    public bool HasCopy => Manifest?.Copy is not null;
    public string CopyText => Manifest?.Copy is not { } copy ? "Esta versão foi guardada sem a cópia dos arquivos: dá para comparar, mas não para abrir no Power BI."
        : (copy.Kind == CopyKind.Pbix ? "Arquivo .pbix inteiro, com os dados das tabelas" : $"{TableItem.Plural(copy.Files, "arquivo", "arquivos")} do projeto, sem os dados das tabelas")
            + $" · {FileSize(copy.Size)}." + (copy.HasSecret ? " Tem senha ou chave escrita em consulta: cuidado ao enviar para alguém."
                : copy.IsUnchecked ? " Pode ter senha escrita em consulta: cuidado ao enviar para alguém." : "");
    public string SizeText => $"Ocupa {FileSize(Entry.Size)} neste computador.";

    /// <summary>In the list of versions to compare with, and to a screen reader.</summary>
    public string Name => HasComment ? $"{When}, {Comment}" : When;
    public string AccessibleName => $"{Name}, {Summary}";
    public override string ToString() => Name;

    internal static string Date(DateTime date) => date.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    internal static string FileSize(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024)} KB",
        < 1024L * 1024 * 1024 => $"{(bytes / 1024d / 1024).ToString("0.#", CultureInfo.CurrentCulture)} MB",
        _ => $"{(bytes / 1024d / 1024 / 1024).ToString("0.##", CultureInfo.CurrentCulture)} GB",
    };
}
