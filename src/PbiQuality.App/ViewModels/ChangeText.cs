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

    public static string Property(ModelProperty property) => property switch
    {
        ModelProperty.Expression => "DAX",
        ModelProperty.FormatString => "Formato",
        ModelProperty.ColumnIsHidden => "Visibilidade",
        ModelProperty.ColumnSummarizeBy => "Resumo",
        _ => "Descrição",
    };

    /// <summary>A value as the page shows it; "(sem descrição)" and the like when there is none.</summary>
    public static string Value(ModelProperty property, string value) => property switch
    {
        ModelProperty.FormatString => value.Length == 0 ? "(sem formato)" : DetailsConfirmation.FormatName(value),
        ModelProperty.Expression => Display.Dax(value),
        ModelProperty.ColumnIsHidden => value == ModelChange.True ? "Oculta" : "Visível",
        ModelProperty.ColumnSummarizeBy => Summary(value),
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
        static string Lower(ModelProperty p) => p == ModelProperty.Expression ? "DAX" : Property(p).ToLowerInvariant();
        if (changes is [var only]) return Upper($"{Lower(only.Property)} de {Reference(only.Table, only.Name, only.Property)}");
        return Upper(string.Join("; ", changes.GroupBy(c => ModelChange.KindOf(c.Property)).OrderBy(g => g.Key).Select(kind =>
        {
            var parts = kind.GroupBy(c => c.Property).OrderBy(g => g.Key).Select(g => (Name: Lower(g.Key), Count: g.Count())).ToList();
            var (one, many) = Noun(kind.Key);
            return string.Join(" e ", parts.Select((p, i) => $"{p.Name} de {(i == parts.Count - 1 ? TableItem.Plural(p.Count, one, many) : p.Count)}"));
        })));
    }

    private static string Upper(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
