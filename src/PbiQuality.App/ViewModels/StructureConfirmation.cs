using PbiQuality.App.Services;
using static PbiQuality.App.ViewModels.ChangeText;

namespace PbiQuality.App.ViewModels;

/// <summary>What is known about where the columns are used.</summary>
public enum ReportsKnown
{
    /// <summary>No report was read.</summary>
    None,
    /// <summary>One of the list could not be read.</summary>
    Some,
    All,
}

/// <summary>The question "Colunas e tabelas" asks before writing. Only text: nothing here writes.</summary>
internal static class StructureConfirmation
{
    private const string MoreHint = " (veja todas no filtro Com alteração)";

    public static WriteConfirmation ForWrite(IReadOnlyList<StructureItem> all, ReportsKnown reports)
    {
        var hide = all.Where(i => i.WillHide).OrderByDescending(i => i.IsInReports).ToList(); // what can be regretted first
        var stop = all.Where(i => i.WillStopSummarizing).ToList();
        var describe = all.Where(i => i.WillDescribe).OrderByDescending(i => i.ReplacesDescription).ToList();
        var parts = new List<string>();
        void Section(string title, IEnumerable<string> lines) => parts.Add($"{title}\n{string.Join("\n", Lines(lines.ToList(), MoreHint))}");

        if (hide.Count > 0)
        {
            Section("Ocultar (Visível → Oculta):", hide.Select(i => i.Reference + (i.IsInReports ? $": aparece em {TableItem.Plural(i.Places.Count, "lugar", "lugares")} dos relatórios" : "")));
            parts.Add("Ocultar não apaga a coluna nem quebra os visuais que já a usam, mas ela some do painel de campos de quem monta relatórios."
                + reports switch
                {
                    ReportsKnown.None => " Nenhum relatório foi lido: não dá para dizer onde ela é usada.",
                    ReportsKnown.Some => " Um relatório da lista não pôde ser lido: ela pode ser usada nele.",
                    _ => "",
                });
        }
        if (stop.Count > 0)
        {
            Section("Não resumir:", stop.Select(i => $"{i.Reference}: {i.SummaryName} → Não resumir"));
            parts.Add("Vale para quando alguém arrastar a coluna para um visual. Os visuais que já existem continuam iguais.");
        }
        var format = all.Where(i => i.WillWriteFormat).ToList();
        if (format.Count > 0)
        {
            Section("Formato:", format.Select(i => $"{i.Reference}: {i.FormatName} → {i.Choice!.Name}. Exemplo: {i.Choice.Example}"));
            parts.Add("Os valores não mudam; muda como a coluna aparece nos visuais, também quando ela é somada. Um visual com formato definido nele mesmo continua como está.");
        }
        if (describe.Count > 0)
            Section("Descrição:", describe.Select(i => $"{i.Reference}{Where(i.Table, i.DescriptionProperty)}: {(i.CurrentDescription is { } now ? $"\"{Short(now)}\"" : "sem descrição")} → \"{Short(i.DescriptionToWrite)}\""));
        if (all.Count(i => i.IsRefused) is > 0 and var refused)
            parts.Add(TableItem.Plural(refused, "descrição recusada não será gravada. O motivo está no item.", "descrições recusadas não serão gravadas. O motivo está em cada item."));
        parts.Add("Antes de gravar, os valores originais vão para um backup. O Ctrl+Z do Power BI não desfaz esta gravação: use Desfazer aqui. Depois, salve o arquivo no Power BI Desktop.");

        var (title, primary) = (hide.Count, stop.Count, format.Count, describe.Count) switch
        {
            (var n, 0, 0, 0) => ($"Ocultar {Columns(n)}?", $"Ocultar {Columns(n)}"),
            (0, var n, 0, 0) => ($"Mudar o resumo de {Columns(n)} para Não resumir?", $"Gravar em {Columns(n)}"),
            (0, 0, var n, 0) => ($"Mudar o formato de {Columns(n)}?", $"Gravar em {Columns(n)}"),
            (0, 0, 0, var n) => ($"Gravar {TableItem.Plural(n, "descrição", "descrições")}?", $"Gravar {TableItem.Plural(n, "descrição", "descrições")}"),
            var (a, b, c, d) => ($"Gravar {a + b + c + d} alterações?", $"Gravar {a + b + c + d} alterações"),
        };
        return new(title, string.Join("\n\n", parts), primary);
    }

    private static string Columns(int count) => TableItem.Plural(count, "coluna", "colunas");
}
