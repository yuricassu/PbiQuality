using System.Globalization;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

/// <summary>
/// MOD011: a calculated column of a big table that is only summed, so a measure with SUMX could do the same without storing one
/// value per row. It fires only in the safe case; in any doubt it says nothing.
/// </summary>
public sealed class CalculatedColumnAsMeasure : Rule
{
    /// <summary>A reference, not a rule of Power BI: the texts say so.</summary>
    public const long MinRows = 1_000_000;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Functions that look only at the values of the row they are given.</summary>
    private static readonly HashSet<string> RowFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "IF", "SWITCH", "AND", "OR", "NOT", "TRUE", "FALSE", "BLANK", "ISBLANK", "COALESCE", "DIVIDE", "ABS", "INT", "TRUNC", "ROUND", "ROUNDUP",
        "ROUNDDOWN", "MROUND", "CEILING", "FLOOR", "MOD", "QUOTIENT", "SIGN", "SQRT", "POWER", "EXP", "LN", "LOG", "LOG10", "CONVERT", "CURRENCY",
    };

    public override RuleInfo Info { get; } = new(
        "MOD011", Categories.Model, Severity.Info,
        "coluna calculada que poderia ser medida", "colunas calculadas que poderiam ser medidas",
        "Nenhuma coluna calculada de tabela grande é usada só para somar",
        "A coluna guarda um valor por linha e ocupa memória, mas só serve para somar. Uma medida com SUMX faz a conta na hora, sem guardar nada.",
        "Crie a medida, compare o total dela com o da coluna e só então exclua a coluna, no Power BI Desktop. O total pode mudar nas casas decimais se a coluna for de Número decimal fixo, que arredonda cada linha, e a consulta pode ficar mais lenta: confira nos visuais mais usados.",
        "Custo Total =\nSUMX (\n    Vendas,\n    Vendas[Qtd] * Vendas[Custo]\n)",
        Kind: FindingKind.Improvement, Population: RulePopulation.CalculatedColumnsOfBigTables, NeedsReport: true, NeedsAllReports: true, NeedsStorage: true,
        Reference: "1 milhão de linhas é uma referência, não uma regra do Power BI. Se a coluna precisa ficar, ignore com o motivo.");

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        foreach (var (column, rows) in Candidates(ctx))
        {
            if (!UsesOnlyItsRow(ctx, column) || IsHiddenFromSomeRole(ctx, column) || OnlySummedBy(ctx, column) is not { } measures) continue;
            yield return Hit(Column(column), $"Tabela com {rows.ToString("N0", PtBr)} linhas. Somada em {NameList(measures)}.");
        }
    }

    /// <summary>Numeric calculated columns of the tables with enough rows; none while the sizes are not known.</summary>
    internal static IEnumerable<(ColumnSnapshot Column, long Rows)> Candidates(RuleContext ctx) =>
        from t in ctx.Index.Tables
        let rows = ctx.Storage?.Find(t.Name)?.Rows ?? 0
        where rows >= MinRows
        from c in t.Columns
        // A whole number may round each row: over a million rows the total would be another one.
        where c.Kind == ColumnKind.Calculated && Columns.IsNumeric(c) && (c.DataType != "Int64" || OnlyWholeNumbers(ctx, c))
        select (c, rows);

    /// <summary>Only +, - and * over whole numbers: nothing is rounded.</summary>
    private static bool OnlyWholeNumbers(RuleContext ctx, ColumnSnapshot column) => ctx.Dax(column.Expression).Tokens.All(t => t.Kind switch
    {
        DaxTokenKind.BracketName => ctx.Index.FindColumn(column.Table, t.Value) is { DataType: "Int64" },
        DaxTokenKind.Number => t.Text.All(char.IsAsciiDigit),
        DaxTokenKind.Identifier or DaxTokenKind.QuotedName => t.Value.Equals(column.Table, StringComparison.OrdinalIgnoreCase),
        _ => t.Text != "/" && t.Text != "^",
    });

    /// <summary>A role that cannot see a column of the formula would get an error from the measure; one that cannot see this one would see the total.</summary>
    private static bool IsHiddenFromSomeRole(RuleContext ctx, ColumnSnapshot column)
    {
        var names = ctx.Dax(column.Expression).Tokens.Where(t => t.Kind == DaxTokenKind.BracketName).Select(t => t.Value).Append(column.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ctx.Model.Roles.SelectMany(r => r.TablePermissions)
            .Any(p => p.Table.Equals(column.Table, StringComparison.OrdinalIgnoreCase) && (p.MetadataPermission == "None" || p.HiddenColumns.Any(names.Contains)));
    }

    /// <summary>Every name in the formula is a column of the same table or a function of the list: no variable, no other table, no measure.</summary>
    private static bool UsesOnlyItsRow(RuleContext ctx, ColumnSnapshot column)
    {
        var dax = ctx.Dax(column.Expression);
        if (dax.IsEmpty || !dax.IsWellFormed) return false;
        var tokens = dax.Tokens;
        var usesColumn = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var next = i + 1 < tokens.Count ? tokens[i + 1] : null;
            switch (tokens[i].Kind)
            {
                case DaxTokenKind.BracketName:
                    var isQualified = i > 0 && tokens[i - 1].Kind is DaxTokenKind.Identifier or DaxTokenKind.QuotedName;
                    if (isQualified && !IsTable(tokens[i - 1], column.Table)) return false;
                    if (ctx.Index.FindColumn(column.Table, tokens[i].Value) is null) return false;
                    if (!isQualified && ctx.Index.FindMeasure(tokens[i].Value) is not null) return false;
                    usesColumn = true;
                    break;
                case DaxTokenKind.Identifier or DaxTokenKind.QuotedName when next?.Kind == DaxTokenKind.BracketName:
                    break; // the table of the column, seen above
                case DaxTokenKind.Identifier when next?.Text == "(" && RowFunctions.Contains(tokens[i].Value):
                    break;
                case DaxTokenKind.Identifier or DaxTokenKind.QuotedName:
                    return false;
            }
        }
        return usesColumn;
    }

    /// <summary>The measures that sum the column, or null when something else uses it, in any way.</summary>
    private static IReadOnlyList<string>? OnlySummedBy(RuleContext ctx, ColumnSnapshot column)
    {
        if (column.IsKey || ctx.Index.IsRelationshipColumn(column)) return null;
        // On a visual, a filter or a bookmark; used by another column, a table, a sort order…
        if (ctx.Usage?.Find(ObjectTypes.Column, column.Table, column.Name) is not { Locations.Count: 0, ReferencedBy.Count: > 0 } usage) return null;
        if (usage.ReferencedBy.Any(r => r.ObjectType != ObjectTypes.Measure)) return null;
        if (ctx.Index.FindTable(column.Table)!.Hierarchies.Any(h => h.LevelColumns.Contains(column.Name, StringComparer.OrdinalIgnoreCase))) return null;
        if (ModelExpressions(ctx).Any(e => MayRead(ctx.Dax(e), column))) return null;
        if (ctx.AllExpressions().Any(e => MatchesColumnsOf(ctx.Dax(e.Expression), column.Table))) return null;

        var measures = new List<string>();
        foreach (var name in usage.ReferencedBy.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ctx.Index.FindMeasure(name) is not { ErrorMessage: null } m || !OnlySums(ctx.Dax(m.Expression), column)) return null;
            if (new[] { m.FormatStringExpression, m.DetailRowsExpression, m.KpiTargetExpression, m.KpiStatusExpression, m.KpiTrendExpression }
                .Any(e => Mentions(ctx.Dax(e), column))) return null;
            measures.Add($"[{m.Name}]");
        }
        measures.Sort(StringComparer.OrdinalIgnoreCase);
        return measures;
    }

    /// <summary>Row security, calculation groups and calculated tables: a copy of the whole table reads the column without naming it.</summary>
    private static IEnumerable<string?> ModelExpressions(RuleContext ctx) =>
    [
        .. ctx.Model.Roles.SelectMany(r => r.TablePermissions).Select(p => p.FilterExpression),
        .. ctx.Index.Tables.Select(t => t.Expression),
        .. ctx.Index.Tables.SelectMany(t => t.CalculationItems).SelectMany(i => new[] { i.Expression, i.FormatStringExpression }),
        .. ctx.Index.Tables.SelectMany(t => new[] { t.MultipleOrEmptySelectionExpression, t.NoSelectionExpression }),
    ];

    private static bool MayRead(DaxExpression dax, ColumnSnapshot column) => Mentions(dax, column)
        || dax.References.Any(r => r.Kind == DaxReferenceKind.Table && string.Equals(r.Table, column.Table, StringComparison.OrdinalIgnoreCase));

    /// <summary>Functions that need two tables with the same columns: one column less and they fail.</summary>
    private static readonly string[] ByPosition = ["UNION", "EXCEPT", "INTERSECT", "NATURALINNERJOIN", "NATURALLEFTOUTERJOIN", "TREATAS"];

    private static bool MatchesColumnsOf(DaxExpression dax, string table) => ByPosition.Any(f => dax.CallsTo(f).Any())
        && dax.References.Any(r => r.Kind == DaxReferenceKind.Table && string.Equals(r.Table, table, StringComparison.OrdinalIgnoreCase));

    private static bool Mentions(DaxExpression dax, ColumnSnapshot column) =>
        dax.Tokens.Any(t => t.Kind == DaxTokenKind.BracketName && t.Value.Equals(column.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every time the measure names the column, it is as SUM ( table[column] ).</summary>
    private static bool OnlySums(DaxExpression dax, ColumnSnapshot column)
    {
        if (!dax.IsWellFormed) return false;
        var sums = dax.CallsTo("SUM").Where(c => c.Args.Count == 1 && c.Close - c.Open == 3).Select(c => c.Open + 2).ToHashSet();
        for (var i = 0; i < dax.Tokens.Count; i++)
        {
            var t = dax.Tokens[i];
            if (t.Kind != DaxTokenKind.BracketName || !t.Value.Equals(column.Name, StringComparison.OrdinalIgnoreCase)) continue;
            var isQualified = i > 0 && dax.Tokens[i - 1].Kind is DaxTokenKind.Identifier or DaxTokenKind.QuotedName;
            if (isQualified && !IsTable(dax.Tokens[i - 1], column.Table)) continue; // the same name in another table
            if (!isQualified || !sums.Contains(i)) return false;
        }
        return true;
    }

    private static bool IsTable(DaxToken token, string table) => token.Value.Equals(table, StringComparison.OrdinalIgnoreCase);
}
