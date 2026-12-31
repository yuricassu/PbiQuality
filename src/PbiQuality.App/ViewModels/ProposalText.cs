using System.Globalization;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using Wpf.Ui.Controls;

using static PbiQuality.App.ViewModels.ChangeText;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// What the page says of a proposal and what it asks before writing. Only text. The reason that Claude gave is never here: it is not a fact, and must not
/// get into a question of ours.
/// </summary>
internal static class ProposalText
{
    private const int MaxPlaces = 20;

    public const string MoreUses = "Pode haver outros usos, que a ferramenta não viu: em um relatório que não foi lido por inteiro, ou por um item de cálculo que usa a medida.";
    private const string Keep = "Para manter a mudança, salve no Power BI Desktop.";

    public static string Name(ProposedChange change) => ValueRow.OneLine(change switch
    {
        ProposedChange.Text { Change: var text } when ModelChange.KindOf(text.Property) == ModelObjectKind.Column => $"{text.Table}[{text.Name}]",
        ProposedChange.Text { Change: var text } when ModelChange.KindOf(text.Property) == ModelObjectKind.Table => text.Table,
        _ => change.Name,
    }, 200);

    public static string Kind(ProposedChange change) => change switch
    {
        ProposedChange.Dax => "DAX novo",
        ProposedChange.Measure => "Medida nova",
        ProposedChange.Text text => Property(text.Change.Property),
        _ => throw new ArgumentOutOfRangeException(nameof(change)),
    };

    /// <summary>"tabela Vendas"; for a column and for a table, what it is, since the name already says the table.</summary>
    public static string Where(ProposedChange change) => change is ProposedChange.Text { Change.Property: var property } && ModelChange.KindOf(property) != ModelObjectKind.Measure
        ? Noun(ModelChange.KindOf(property)).One
        : $"tabela {ValueRow.OneLine(change.Table, 200)}";

    /// <summary>The text that would be written, in one line; null for what changes a number.</summary>
    public static string? NewValue(ProposedChange change) => change is ProposedChange.Text { Change: var text } ? Quote(text.Property, text.After) : null;

    // ---- What it reaches ----

    /// <summary>What changes, in one sentence of the tool.</summary>
    public static string Effect(Proposal proposal)
    {
        var impact = proposal.Impact;
        var (uses, isOne) = Uses(impact);
        var least = impact is { IsComplete: false } ? "pelo menos " : "";
        switch (proposal.Change)
        {
            case ProposedChange.Dax:
                return impact is null ? "Pode mudar números. Não se sabe onde a medida é usada."
                    : uses is not null ? $"Pode mudar números: {least}{uses} {(isOne ? "usa" : "usam")} esta."
                    : impact.IsComplete ? "Pode mudar números, mas nada nos relatórios lidos usa esta medida."
                    : "Pode mudar números. Nenhum uso foi encontrado, mas pode haver.";
            case ProposedChange.Measure:
                return "Cria uma medida. " + (uses is not null // the table is beside it, and a long name would push away what follows
                    ? $"{Upper(least + uses)} já {(isOne ? "pede" : "pedem")} uma medida com este nome."
                    : impact is { IsComplete: true } ? "Nenhum visual muda agora." : "Nenhum uso deste nome foi encontrado, mas pode haver.");
            case ProposedChange.Text { Change.Property: ModelProperty.FormatString }:
                return "Muda como o número aparece, não o cálculo" + (uses is null ? "." : $": {least}{uses}.");
            default:
                return "Não muda números nem visuais.";
        }
    }

    /// <summary>"4 visuais em 2 páginas e 3 medidas"; null when there is none.</summary>
    private static (string? Text, bool IsOne) Uses(ProposalImpact? impact)
    {
        if (impact is null) return (null, false);
        var parts = new List<string>();
        if (Visuals(impact) is { } visuals) parts.Add(visuals);
        if (impact.Measures.Count > 0) parts.Add(TableItem.Plural(impact.Measures.Count, "medida", "medidas"));
        return parts.Count == 0 ? (null, false) : (string.Join(" e ", parts), parts.Count == 1 && parts[0].StartsWith("1 ", StringComparison.Ordinal));
    }

    /// <summary>A filter of a page has no visual.</summary>
    private static string? Visuals(ProposalImpact impact)
    {
        var pages = TableItem.Plural(impact.Pages.Count, "página", "páginas");
        return impact.Visuals > 0 ? TableItem.Plural(impact.Visuals, "visual", "visuais") + (impact.Pages.Count > 0 ? $" em {pages}" : "") : impact.Pages.Count > 0 ? pages : null;
    }

    public static string Places(IReadOnlyList<string> places) =>
        string.Join(", ", places.Take(MaxPlaces)) + (places.Count > MaxPlaces ? $" e mais {places.Count - MaxPlaces}" : "") + ".";

    // ---- Before writing ----

    /// <param name="lines">Of the DAX on the screen.</param>
    /// <param name="isCompared">The numbers before and after are on the screen; for a new measure, its value.</param>
    public static WriteConfirmation ForWrite(Proposal shown, DaxLines lines, IReadOnlyList<string> outside, bool isCompared)
    {
        var (name, table) = (Name(shown.Change), ValueRow.OneLine(shown.Change.Table, 200));
        var created = (shown.Change as ProposedChange.Measure)?.Created;
        var facts = new List<string>
        {
            created is null ? $"Tabela {table}. {lines.Summary}"
                : $"Tabela {table}. DAX de {lines.Summary}" + string.Concat(NewValues(created).Select(v => $"\n{Property(v.Property)}: {Quote(v.Property, v.Value)}")),
            created is null ? Reach(shown.Impact) : Effect(shown),
        };
        if (created is null && shown.Impact is { IsComplete: false }) facts.Add(MoreUses);
        // The warning is always in the first lines; all the places are there too, and a long list of them is what scrolls.
        var places = string.Join("\n", outside.Select(o => $"• {o}"));
        var isLong = outside.Count > 3;
        if (outside.Count > 0)
            facts.Add($"{(created is null ? "Também é usada" : "O nome dela já é usado")} fora dos visuais{(isLong ? $", em {outside.Count} lugares, listados no fim" : "")}. Em um filtro de segurança, {(created is null ? "outro DAX" : "ela")} pode mudar quem vê o quê{(isLong ? "." : $":\n{places}")}");
        if (!isCompared) facts.Add(created is null ? "Os números de antes e de depois não foram comparados." : "O valor dela não foi calculado.");
        facts.Add("O DAX foi escrito pelo Claude. O PbiQuality conferiu se ele funciona, não se o cálculo está certo.");
        facts.Add((created is null ? "O DAX atual vai para um backup, e dá para desfazer."
            : "A definição dela vai para um backup. Dá para desfazer enquanto nenhum relatório da lista de Não usados a usar; sem um relatório lido, não dá.") + $" {Keep}");
        if (isLong) facts.Add($"Usos fora dos visuais:\n{places}");
        return created is null
            ? new($"Gravar o DAX novo de {name}?", string.Join("\n\n", facts), "Gravar este DAX")
            : new($"Criar a medida {InQuotes(name)}?", string.Join("\n\n", facts), "Criar esta medida");
    }

    private static string Reach(ProposalImpact? impact)
    {
        if (impact is null) return "Não se sabe onde a medida é usada.";
        var parts = new List<string>();
        var least = impact.IsComplete ? "" : "pelo menos ";
        if (Visuals(impact) is { } visuals) parts.Add($"Os números de {least}{visuals} podem mudar.");
        if (impact.Measures.Count > 0) parts.Add(Upper($"{least}{TableItem.Plural(impact.Measures.Count, "medida usa", "medidas usam")} esta."));
        return parts.Count > 0 ? string.Join(" ", parts) : "Nenhum visual nem medida que use esta foi encontrado.";
    }

    /// <summary>What a new measure has besides the DAX; what it does not have is not said.</summary>
    public static IEnumerable<(ModelProperty Property, string Value)> NewValues(NewMeasure created) =>
        new[] { (ModelProperty.FormatString, created.FormatString), (ModelProperty.MeasureDisplayFolder, created.DisplayFolder), (ModelProperty.Description, created.Description) }
            .Where(v => v.Item2.Length > 0).Select(v => (v.Item1, v.Item2));

    /// <summary>Descriptions, formats and folders: one or the ones that are marked.</summary>
    public static WriteConfirmation ForTexts(IReadOnlyList<Proposal> marked)
    {
        var changes = marked.Select(p => ((ProposedChange.Text)p.Change).Change).ToList();
        var parts = new List<string>
        {
            string.Join("\n", Lines(changes.OrderByDescending(c => c.Before.Length > 0) // what is replaced can be regretted
                .Select(c => $"{Property(c.Property)} de {Short(Reference(c.Table, c.Name, c.Property))}: {Quote(c.Property, c.Before)} → {Quote(c.Property, c.After)}").ToList(), " (os marcados na lista)")),
        };
        if (changes.Count(c => c.Before.Length > 0) is > 0 and var replaced)
            parts.Add(TableItem.Plural(replaced, "valor já existe e será substituído.", "valores já existem e serão substituídos."));
        parts.Add("O cálculo não muda." + (changes.Any(c => c.Property == ModelProperty.FormatString) ? " O formato muda como o número aparece nos visuais." : ""));
        parts.Add($"{(changes.Count == 1 ? "O texto foi escrito" : "Os textos foram escritos")} pelo Claude. O PbiQuality não confere se {(changes.Count == 1 ? "ele está certo" : "eles estão certos")}.");
        parts.Add($"Os valores atuais vão para um backup, e dá para desfazer. {Keep}");
        var n = TableItem.Plural(changes.Count, "texto", "textos");
        return changes is [var only]
            ? new($"Gravar {WithArticle(only.Property).ToLowerInvariant()} de {Name(marked[0].Change)}?", string.Join("\n\n", parts), "Gravar este texto")
            : new($"Gravar {n}?", string.Join("\n\n", parts), $"Gravar {n}");
    }

    /// <summary>What Claude wrote never looks like a sentence of the tool; that there is nothing is said by the tool.</summary>
    private static string Quote(ModelProperty property, string value) => value.Length == 0 ? Value(property, value) : InQuotes(Short(Value(property, value)));

    /// <summary>With no quote inside that could end it. The text as it is written is on the page.</summary>
    private static string InQuotes(string text) => $"\"{string.Concat(text.Select(c => LooksLikeAQuote(c) ? '\'' : c))}\"";

    /// <summary>The quotes of any language, and the signs that look like one: seconds, ditto, ornaments.</summary>
    private static bool LooksLikeAQuote(char c) =>
        char.GetUnicodeCategory(c) is UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
        || "\"\u201E\uFF02\u02BA\u02DD\u02EE\u05F4\u2033\u2034\u2036\u2037\u2057\u275D\u275E\u2760\u2E42\u3003\u301D\u301E\u301F".Contains(c);

    // ---- Before undoing ----

    public static WriteConfirmation ForUndo(IReadOnlyList<Proposal> written)
    {
        const string asWritten = "O que alguém mudou no Power BI depois da gravação fica como está.";
        switch (written[0].Change)
        {
            case ProposedChange.Measure created:
                return new($"Excluir a medida {InQuotes(Name(created))}?",
                    "Ela foi criada por uma proposta do Claude, nesta sessão. Só é excluída se ninguém a mudou e nada a usa.\n\n"
                    + "Antes, salve o relatório no Power BI Desktop: a ferramenta não vê um visual que ainda não foi salvo.\n\nA definição dela vai para um backup.", "Excluir a medida");
            case ProposedChange.Dax dax:
                return new($"Voltar ao DAX de antes em {Name(dax)}?",
                    $"Tabela {ValueRow.OneLine(dax.Table, 200)}. A medida volta ao DAX que tinha antes da gravação, e os números voltam junto.\n\n{asWritten}\n\nO DAX atual vai para um backup.",
                    "Voltar ao DAX de antes");
            default:
                var changes = written.Select(p => p.Change).OfType<ProposedChange.Text>().Select(t => t.Change).ToList();
                var n = TableItem.Plural(changes.Count, "texto", "textos");
                return new($"Desfazer {n}?", string.Join("\n", Lines(changes.Select(c => $"{Property(c.Property)} de {Short(Reference(c.Table, c.Name, c.Property))}: volta a {Quote(c.Property, c.Before)}").ToList()))
                    + $"\n\n{asWritten}\n\nOs valores atuais vão para um backup.", $"Desfazer {n}");
        }
    }

    // ---- Before restoring a backup ----

    /// <param name="isUnknown">The backup does not say of which file it is, and the user said that it is of this one.</param>
    public static WriteConfirmation ForRestore(RestoreMeasure plan, string when, bool isUnknown)
    {
        var (name, table) = (ValueRow.OneLine(plan.Current?.Name ?? plan.Saved.Name, 200), ValueRow.OneLine(plan.Current?.Table ?? plan.Saved.Table, 200));
        var parts = new List<string> { $"Backup de {when}. Tabela {table}." };
        if (plan.Saved.Created is not null)
        {
            parts.Add("Ela foi criada por uma proposta do Claude. Só é excluída se ninguém a mudou e nada a usa.");
            parts.Add("Antes, salve o relatório no Power BI Desktop: a ferramenta não vê um visual que ainda não foi salvo.");
        }
        else
        {
            parts.Add("A medida volta ao DAX que está no backup, e os números dos visuais que a usam podem mudar.");
            if (plan.State == RestoreState.Changed) parts.Add("Atenção: o DAX mudou depois deste backup, e essa mudança será substituída.");
        }
        if (isUnknown) parts.Add("Não deu para saber de que arquivo é o backup. Você confirmou que é deste modelo.");
        parts.Add(plan.Saved.Created is not null ? $"A definição dela vai para um backup, mas a ferramenta não cria a medida de novo. O Ctrl+Z do Power BI não desfaz. {Keep}"
            : $"O DAX atual vai para um backup novo, e dá para voltar a ele por esta mesma página. O Ctrl+Z do Power BI não desfaz. {Keep}");
        return plan.Saved.Created is not null
            ? new($"Excluir a medida {InQuotes(name)}?", string.Join("\n\n", parts), "Excluir a medida")
            : new($"Restaurar o DAX de {name}?", string.Join("\n\n", parts), "Restaurar este DAX");
    }

    /// <summary>After it, and after the model was read again.</summary>
    public static ProposalNotice Restored(ProposalBatch batch)
    {
        var (name, isDeleted) = (ValueRow.OneLine(batch.Measure!.Name, 200), batch.Measure.Deleted is not null);
        return new(batch.NewErrors.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success, isDeleted ? $"Medida {InQuotes(name)} excluída" : $"DAX de {name} restaurado",
            NewErrors(batch.NewErrors) + (isDeleted ? "A definição dela está no backup mais novo da lista. " : "O DAX que estava no lugar foi para o backup mais novo da lista. ") + Keep);
    }

    // ---- After ----

    public static string Written(IReadOnlyList<Proposal> written, int left) => written switch
    {
        [{ Change: ProposedChange.Dax dax }] => $"DAX novo de {Name(dax)} gravado",
        [{ Change: ProposedChange.Measure created }] => $"Medida {InQuotes(Name(created))} criada",
        _ when left > 0 => $"{written.Count} de {TableItem.Plural(written.Count + left, "texto gravado", "textos gravados")}",
        [{ Change: ProposedChange.Text only }] => $"{Property(only.Change.Property)} de {Name(only)} {(IsMasculine(only.Change.Property) ? "gravado" : "gravada")}",
        _ => $"{written.Count} textos gravados",
    };

    public static string Left(int left) => left == 0 ? "" : left == 1 ? "1 ficou na lista, com o motivo. " : $"{left} ficaram na lista, com o motivo. ";

    /// <summary>Another DAX may break what uses the measure.</summary>
    public static string NewErrors(IReadOnlyList<ModelError> errors) => errors.Count == 0 ? ""
        : $"{(errors.Count == 1 ? "Passou a dar erro" : "Passaram a dar erro")} no modelo: {string.Join(", ", errors.Take(3).Select(e => ValueRow.OneLine(e.Where, 200)))}{(errors.Count > 3 ? $" e mais {errors.Count - 3}" : "")}. ";

    public static string WrittenMessage(int left) => $"{Left(left)}{Keep}";

    /// <summary>Not said that all of a group came back: what changed since the write stays.</summary>
    public static (string Title, string Message) Undone(IReadOnlyList<Proposal> written, IReadOnlyList<Proposal> kept) => written switch
    {
        [{ Change: ProposedChange.Dax dax }] => ("Gravação desfeita", $"{Name(dax)} voltou ao DAX de antes. {Keep}"),
        [{ Change: ProposedChange.Measure created }] => ("Gravação desfeita", $"A medida {InQuotes(Name(created))} foi excluída. {Keep}"),
        [_] => ("Gravação desfeita", $"O texto voltou ao que era. {Keep}"),
        _ when kept.Count == 0 => ("Gravação desfeita", $"Os textos voltaram ao que eram. {Keep}"),
        _ => ("Gravação desfeita em parte", $"Os textos voltaram ao que eram, menos os que alguém mudou depois: {string.Join(", ", kept.Take(3).Select(p => Name(p.Change)))}{(kept.Count > 3 ? $" e mais {kept.Count - 3}" : "")}. {Keep}"),
    };

    private static string Upper(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
