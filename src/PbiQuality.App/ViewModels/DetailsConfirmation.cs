using PbiQuality.Analysis.Suggestions;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>The questions "Formato e descrição" asks before writing and before undoing. Only text: nothing here writes.</summary>
internal static class DetailsConfirmation
{
    private const string MoreHint = " (veja todas no filtro A gravar)";

    /// <param name="all">Every measure of the page; the ones to write are found here.</param>
    /// <param name="what">"6 formatos e 2 descrições".</param>
    public static WriteConfirmation ForWrite(IReadOnlyList<DetailsItem> all, ModelSnapshot snapshot, string what)
    {
        // Replacements first: the list shows only the first lines, and they are what can be regretted.
        var formats = all.Where(i => i.WillWriteFormat).OrderByDescending(i => i.ReplacesFormat).ToList();
        var descriptions = all.Where(i => i.WillWriteDescription).OrderByDescending(i => i.ReplacesDescription).ToList();
        var (newFormats, newDescriptions) = (formats.Count(i => i.ReplacesFormat), descriptions.Count(i => i.ReplacesDescription));
        var parts = new List<string>();
        if (newFormats > 0)
            parts.Add(newFormats == formats.Count ? (newFormats == 1 ? "O formato que ela tem hoje será substituído." : "O formato que elas têm hoje será substituído.")
                : $"{TableItem.Plural(newFormats, "medida já tem formato, que será substituído", "medidas já têm formato, que será substituído")}; {(formats.Count - newFormats == 1 ? "a outra está" : $"as outras {formats.Count - newFormats} estão")} sem formato.");
        if (formats.Count > 0)
        {
            parts.Add(string.Join("\n", Lines(formats.Select(i => $"{i.Reference} ({i.Table}): {(i.HasFormat ? i.BeforeText : "sem formato")} → {i.Choice!.Name}. Exemplo: {i.Choice.Example}").ToList(), MoreHint)));
            parts.Add("Os valores não mudam; muda como aparecem nos visuais."
                + (formats.Any(i => !i.IsDate) ? " Um cartão que hoje mostra \"1,57 Mil\" pode passar a mostrar \"1.574\"." : "")
                + (newFormats > 0 ? " Um visual com formato definido nele mesmo continua como está." : ""));
        }
        if (formats.Count(i => i.MultipliesTwice) is > 0 and var twice)
            parts.Add($"Atenção: {TableItem.Plural(twice, "medida com porcentagem já multiplica por 100 no DAX e vai aparecer 100 vezes maior", "medidas com porcentagem já multiplicam por 100 no DAX e vão aparecer 100 vezes maiores")}.");
        if (formats.Count > 0 && snapshot.Tables.SelectMany(t => t.CalculationItems)
            .Any(c => c.FormatStringExpression?.Contains("SELECTEDMEASUREFORMATSTRING", StringComparison.OrdinalIgnoreCase) == true))
            parts.Add("Os grupos de cálculo deste modelo que usam o formato da medida também podem mudar de aparência.");
        if (newDescriptions > 0)
            parts.Add(TableItem.Plural(newDescriptions, "descrição já existe e será substituída.", "descrições já existem e serão substituídas."));
        if (descriptions.Count > 0)
            parts.Add(string.Join("\n", Lines(descriptions.Select(i =>
                $"{i.Reference} ({i.Table}): {(i.CurrentDescription is { } now ? $"\"{Short(now)}\"" : "sem descrição")} → \"{Short(i.DescriptionToWrite)}\"").ToList(), MoreHint)));
        if (all.Count(i => i.DescriptionProblem is not null) is > 0 and var refused)
            parts.Add(TableItem.Plural(refused, "descrição recusada não será gravada. O motivo está na medida.", "descrições recusadas não serão gravadas. O motivo está em cada medida."));
        parts.Add("Antes de gravar, os valores originais vão para um backup. O Ctrl+Z do Power BI não desfaz esta gravação: use Desfazer aqui. Depois, salve o arquivo no Power BI Desktop.");

        var (title, primary) =
            descriptions.Count == 0 && newFormats == formats.Count ? ($"Trocar o formato de {Measures(formats.Count)}?", $"Trocar em {Measures(formats.Count)}")
            : formats.Count == 0 && newDescriptions == descriptions.Count ? ($"Trocar a descrição de {Measures(descriptions.Count)}?", $"Trocar em {Measures(descriptions.Count)}")
            : descriptions.Count == 0 ? ($"Gravar o formato de {Measures(formats.Count)}?", $"Gravar {Measures(formats.Count)}")
            : formats.Count == 0 ? ($"Gravar a descrição de {Measures(descriptions.Count)}?", $"Gravar {Measures(descriptions.Count)}")
            : ($"Gravar {what}?", "Gravar tudo");
        return new(title, string.Join("\n\n", parts), primary);
    }

    /// <param name="changes">What can still be undone, from <see cref="MeasureWriteFlow.UndoChanges"/>.</param>
    /// <param name="kept">Measures left alone because they changed after the write.</param>
    public static WriteConfirmation ForUndo(IReadOnlyList<MeasureChange> changes, MeasureProperty property, int kept, string backupFolder)
    {
        var isFormat = property == MeasureProperty.FormatString;
        var one = changes.Count == 1;
        var removes = isFormat && changes.All(c => c.After.Length == 0);
        var n = Measures(changes.Count);
        var parts = new List<string>
        {
            string.Join("\n", Lines(changes.Select(c => $"[{c.Name}] ({c.Table})" + (removes ? "" : c.After.Length == 0 ? $": volta a ficar sem {(isFormat ? "formato" : "descrição")}" : $": volta a {(isFormat ? FormatName(c.After) : $"\"{Short(c.After)}\"")}")).ToList(), "")),
            isFormat && !removes ? "Os visuais voltam a mostrar os valores como antes. O DAX e as descrições não mudam."
                : isFormat ? (one ? "Ela volta" : "Elas voltam") + " a ficar sem formato, e os visuais voltam a mostrar os valores como antes. O DAX e as descrições não mudam."
                : "O DAX e os formatos não mudam.",
        };
        if (kept > 0)
            parts.Add(TableItem.Plural(kept, "medida fica como está porque mudou", "medidas ficam como estão porque mudaram") + " no Power BI depois da gravação.");
        parts.Add($"Antes, {(isFormat ? "o formato atual é salvo" : "a descrição atual é salva")} em:\n{backupFolder}");

        return removes
            ? new($"Remover o formato gravado em {n}?", string.Join("\n\n", parts), $"Remover de {n}")
            : new($"Desfazer {(isFormat ? "o formato gravado" : "a descrição gravada")} em {n}?", string.Join("\n\n", parts), $"Desfazer em {n}");
    }

    /// <summary>The name in the list of formats, or the text itself. Not in quotes: the text may have its own.</summary>
    public static string FormatName(string formatString) => MeasureFormats.Find(formatString)?.Name ?? formatString;

    private static string Measures(int count) => TableItem.Plural(count, "medida", "medidas");

    /// <summary>The first lines and "e mais N".</summary>
    private static IEnumerable<string> Lines(IReadOnlyList<string> all, string hint) =>
        all.Count <= 5 ? all : all.Take(5).Append($"e mais {all.Count - 5}{hint}");

    /// <summary>One line of a description, for the confirmation; the whole text is on the page.</summary>
    private static string Short(string text)
    {
        var line = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 100 ? line : line[..(char.IsHighSurrogate(line[98]) ? 98 : 99)] + "…";
    }
}
