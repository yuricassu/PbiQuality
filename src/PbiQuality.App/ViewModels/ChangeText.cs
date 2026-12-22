using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>How a change to the model is told to the user: which object, which property and which value. Only text.</summary>
internal static class ChangeText
{
    /// <summary>"[Total]", "vendas[ano]" or "vendas".</summary>
    public static string Reference(string table, string name, ModelProperty property) => ModelChange.KindOf(property) switch
    {
        ModelObjectKind.Measure => $"[{name}]",
        ModelObjectKind.Column => $"{table}[{name}]",
        _ => table,
    };

    /// <summary>" (tabela)" after the reference of a measure, whose name does not say it, and of a table, which could be taken for something else.</summary>
    public static string Where(string table, ModelProperty property) => ModelChange.KindOf(property) switch
    {
        ModelObjectKind.Measure => $" ({table})",
        ModelObjectKind.Table => " (tabela)",
        _ => "",
    };

    /// <summary>"O formato", "A descrição".</summary>
    public static string WithArticle(ModelProperty property) => $"{(IsMasculine(property) ? "O" : "A")} {NameInside(property)}";

    /// <summary>The name of the property in the middle of a sentence.</summary>
    public static string NameInside(ModelProperty property) => property == ModelProperty.Expression ? "DAX" : Property(property).ToLowerInvariant();

    public static bool IsMasculine(ModelProperty property) =>
        property is ModelProperty.Expression or ModelProperty.ColumnSummarizeBy || IsFormat(property);

    public static bool IsFormat(ModelProperty property) => property is ModelProperty.FormatString or ModelProperty.ColumnFormatString;

    public static bool IsDescription(ModelProperty property) =>
        property is ModelProperty.Description or ModelProperty.ColumnDescription or ModelProperty.TableDescription;

    /// <summary>A description as it is written: no blank ends, the line endings the model uses and no control characters.</summary>
    /// <remarks>Word pastes a line break as \v; a control character could make the Desktop refuse the whole batch.</remarks>
    public static string Clean(string? text) => text is null ? "" : string.Concat(
        text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n').Where(c => c is '\n' or '\t' || !char.IsControl(c))).Trim();

    /// <summary>One line of a text, for a confirmation; the whole of it is on the page.</summary>
    public static string Short(string text) => ValueRow.OneLine(text, 100);

    /// <summary>The first lines and "e mais N".</summary>
    public static IEnumerable<string> Lines(IReadOnlyList<string> all, string hint = "") =>
        all.Count <= 5 ? all : all.Take(5).Append($"e mais {all.Count - 5}{hint}");

    public static string Property(ModelProperty property) => property switch
    {
        ModelProperty.Expression => "DAX",
        ModelProperty.FormatString or ModelProperty.ColumnFormatString => "Formato",
        ModelProperty.ColumnIsHidden => "Visibilidade",
        ModelProperty.ColumnSummarizeBy => "Resumo",
        ModelProperty.MeasureDisplayFolder => "Pasta",
        _ when IsDescription(property) => "Descrição",
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "This property has no name yet."),
    };

    /// <summary>A value as the page shows it; "(sem descrição)" and the like when there is none.</summary>
    public static string Value(ModelProperty property, string value) => property switch
    {
        ModelProperty.FormatString or ModelProperty.ColumnFormatString => value.Length == 0 ? "(sem formato)" : DetailsConfirmation.FormatName(value),
        ModelProperty.Expression => Display.Dax(value),
        ModelProperty.ColumnIsHidden => value == ModelChange.True ? "Oculta" : "Visível",
        ModelProperty.ColumnSummarizeBy => Summary(value),
        ModelProperty.MeasureDisplayFolder => value.Length == 0 ? "(sem pasta)" : value,
        _ => value.Length == 0 ? "(sem descrição)" : value,
    };

    /// <summary>The names Power BI Desktop gives in "Resumo".</summary>
    public static string Summary(string summarizeBy) => summarizeBy switch
    {
        "None" => "Não resumir",
        "Sum" => "Soma",
        "Average" => "Média",
        "Min" => "Mínimo",
        "Max" => "Máximo",
        "Count" => "Contagem",
        "DistinctCount" => "Contagem (Distinta)",
        _ => "Padrão",
    };

    /// <summary>"3 colunas", or "2 itens" when the objects are of more than one kind.</summary>
    public static string Count(int count, IEnumerable<ModelProperty> properties)
    {
        var kinds = properties.Select(ModelChange.KindOf).Distinct().ToList();
        var (one, many) = kinds is [var kind] ? Noun(kind) : ("item", "itens");
        return TableItem.Plural(count, one, many);
    }

    public static (string One, string Many) Noun(ModelObjectKind kind) => kind switch
    {
        ModelObjectKind.Measure => ("medida", "medidas"),
        ModelObjectKind.Column => ("coluna", "colunas"),
        _ => ("tabela", "tabelas"),
    };

    /// <summary>What a backup holds: "Formato de 3 e descrição de 2 medidas; visibilidade de 4 colunas", or "Formato de [Total]".</summary>
    public static string Summarize(IReadOnlyList<ModelChange> changes)
    {
        if (changes is [var only]) return Upper($"{NameInside(only.Property)} de {Reference(only.Table, only.Name, only.Property)}");
        return Upper(string.Join("; ", changes.GroupBy(c => ModelChange.KindOf(c.Property)).OrderBy(g => g.Key).Select(kind =>
        {
            var parts = kind.GroupBy(c => c.Property).OrderBy(g => g.Key).Select(g => (Name: NameInside(g.Key), Count: g.Count())).ToList();
            var (one, many) = Noun(kind.Key);
            var texts = parts.Select((p, i) => $"{p.Name} de {(i == parts.Count - 1 ? TableItem.Plural(p.Count, one, many) : p.Count)}").ToList();
            return Join(texts);
        })));
    }

    /// <summary>"a, b e c".</summary>
    public static string Join(IReadOnlyList<string> texts) => texts.Count < 2 ? string.Concat(texts) : $"{string.Join(", ", texts.SkipLast(1))} e {texts[^1]}";

    public static string Sentences(params string?[] texts) => string.Join(" ", texts.Where(t => !string.IsNullOrEmpty(t)));

    private static string Upper(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
