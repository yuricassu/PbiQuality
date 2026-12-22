using PbiQuality.Analysis.Suggestions;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Rules;

/// <summary>
/// The tables and columns that need a description: what a report author sees in the field list and could wonder about.
/// Shared by the rules, their populations and the coverage, so every number on screen is the same.
/// </summary>
public static class Describable
{
    /// <summary>
    /// Tables with something visible. Left out: hidden, only measures (a folder of measures explains itself), field parameters
    /// and unrelated tables of options (what-if). Automatic date tables are never user tables.
    /// </summary>
    public static IEnumerable<TableSnapshot> Tables(RuleContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.Index.Tables.Where(t => !t.IsHidden
            && t.Kind != TableKind.FieldParameter
            && t.Columns.Any(c => !c.IsHidden)
            // Options typed in DAX stand alone; a calendar or a dimension built the same way is data.
            && (IsDateTable(t) || t.Columns.Any(ctx.Index.IsRelationshipColumn) || !TableWithoutRelationship.IsOptionsTable(ctx, t)));
    }

    /// <summary>
    /// Visible columns of those tables. Left out: foreign keys (MOD010 asks to hide them), the columns of a calculation group
    /// and, in the date table, the ones whose name says it all ("Ano").
    /// </summary>
    public static IEnumerable<ColumnSnapshot> Columns(RuleContext ctx) =>
        Tables(ctx).Where(t => t.Kind != TableKind.CalculationGroup)
            .SelectMany(t => t.Columns.Where(c => !c.IsHidden && !ctx.Index.IsManySideKey(c) && !(IsDateTable(t) && IsDateName(c))));

    private static bool IsDateTable(TableSnapshot t) => string.Equals(t.DataCategory, "Time", StringComparison.OrdinalIgnoreCase);

    private static bool IsDateName(ColumnSnapshot c) => KeyColumnSummarized.IsDatePart(c) || c.Name.Trim().ToUpperInvariant() is "DATA" or "DATE";
}

/// <summary>DOC005: table without description, or whose description only repeats its name or DAX.</summary>
public sealed class TableWithoutDescription : Rule
{
    public override RuleInfo Info { get; } = new(
        "DOC005", Categories.Documentation, Severity.Warning,
        "tabela sem descrição útil", "tabelas sem descrição útil",
        "Todas as tabelas têm descrição",
        "A descrição aparece como dica no painel de campos e diz a quem usa o modelo o que há na tabela.",
        "No Power BI Desktop, abra a Exibição de modelo, selecione a tabela e escreva em Descrição (painel Propriedades) o que é cada linha dela e de onde vêm os dados. Repetir o nome não ajuda quem lê.",
        Population: RulePopulation.DescribableTables);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        foreach (var t in Describable.Tables(ctx))
            if (DescriptionText.Problem(t) is { } reason) yield return Hit(Table(t), reason);
    }
}

/// <summary>DOC006: column without description, or whose description only repeats its name or DAX.</summary>
public sealed class ColumnWithoutDescription : Rule
{
    public override RuleInfo Info { get; } = new(
        "DOC006", Categories.Documentation, Severity.Info,
        "coluna sem descrição útil", "colunas sem descrição útil",
        "Todas as colunas têm descrição",
        "A descrição aparece como dica no painel de campos e evita dúvida sobre o que a coluna guarda (unidade, origem, significado dos códigos).",
        "No Power BI Desktop, abra a Exibição de modelo, selecione a coluna e escreva em Descrição (painel Propriedades). Comece pelas que mais aparecem nos relatórios.",
        Population: RulePopulation.DescribableColumns,
        Revision: 2); // 1: up to 1.5.1, accepted the name of the table and of the column

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        foreach (var c in Describable.Columns(ctx))
            if (DescriptionText.Problem(c) is { } reason) yield return Hit(Column(c), reason);
    }
}
