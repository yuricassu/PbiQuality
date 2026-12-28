using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

internal static class Columns
{
    public static bool IsNumeric(ColumnSnapshot c) => c.DataType is "Int64" or "Double" or "Decimal";

    /// <summary>Visible numeric column that a visual would sum on its own (implicit measure).</summary>
    public static bool SumsByItself(ColumnSnapshot c) => !c.IsHidden && IsNumeric(c) && c.SummarizeBy != "None";

    /// <summary>A date (or date/time) column: what automatic date/time creates a hidden table for.</summary>
    public static bool IsDate(ColumnSnapshot c) => c.DataType == "DateTime";
}

/// <summary>MOD001: relationship filtering in both directions.</summary>
public sealed class BidirectionalRelationship : Rule
{
    public override RuleInfo Info { get; } = new(
        "MOD001", Categories.Model, Severity.Warning,
        "relacionamento bidirecional", "relacionamentos bidirecionais",
        "Todos os relacionamentos filtram em uma direção",
        "Filtro nos dois sentidos cria caminhos ambíguos, deixa o modelo mais lento e pode dar totais inesperados.",
        "Deixe a direção única e ligue o filtro nos dois sentidos só na medida que precisa, com CROSSFILTER.",
        "CALCULATE ( [Clientes], CROSSFILTER ( Vendas[id cliente], Clientes[id], BOTH ) )",
        Population: RulePopulation.Relationships);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Model.UserRelationships().Where(r => r.IsBidirectional)
            .Select(r => Hit(Relationship(r), r.IsActive ? "Filtra nos dois sentidos." : "Filtra nos dois sentidos (inativo)."));
}

/// <summary>MOD002: many-to-many relationship.</summary>
public sealed class ManyToManyRelationship : Rule
{
    public override RuleInfo Info { get; } = new(
        "MOD002", Categories.Model, Severity.Warning,
        "relacionamento muitos-para-muitos", "relacionamentos muitos-para-muitos",
        "Nenhum relacionamento muitos-para-muitos",
        "Com muitos dos dois lados, totais podem repetir valores e o resultado fica difícil de explicar.",
        "Confirme que a granularidade é intencional ou use uma tabela ponte com valores únicos.",
        Population: RulePopulation.Relationships);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Model.UserRelationships().Where(r => r.IsManyToMany)
            .Select(r => Hit(Relationship(r), "Muitos para muitos."));
}

/// <summary>MOD003: auto date/time creates a hidden date table per date column.</summary>
public sealed class AutoDateTime : Rule
{
    public override RuleInfo Info { get; } = new(
        "MOD003", Categories.Model, Severity.Warning,
        "data/hora automática ligada", "data/hora automática ligada",
        "Data/hora automática desligada",
        "O Power BI cria uma tabela de datas oculta para cada coluna de data, o que aumenta o arquivo e não serve para comparar períodos entre tabelas.",
        "Desligue em Arquivo › Opções › Arquivo atual › Carregamento de dados e use uma tabela de datas própria.",
        Population: RulePopulation.DateColumns, ReadsColumnTypes: true);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        if (!ctx.Model.AutoDateTimeEnabled) yield break;
        // Without a date column the option creates nothing: no cost to report (and nothing to praise).
        var count = ctx.Model.Tables.Count(t => t.Kind == TableKind.AutoDate);
        var hasDate = ctx.Index.Tables.SelectMany(t => t.Columns).Any(Columns.IsDate)
            || (count > 0 && ctx.Untyped.Any()); // a hidden table is proof of a date column, even without its type
        if (!hasDate) yield break;
        yield return Hit(WholeModel, count > 0
            ? $"{Observations.Plural(count, "tabela de data oculta criada", "tabelas de data ocultas criadas")} pelo Power BI."
            : "A opção está ligada neste arquivo.");
    }
}

/// <summary>MOD008: time intelligence without a table marked as date table.</summary>
public sealed class TimeIntelligenceWithoutDateTable : Rule
{
    /// <summary>Time intelligence functions: what the rule looks for and what its population counts.</summary>
    internal static readonly string[] Functions =
    [
        "DATESYTD", "DATESQTD", "DATESMTD", "TOTALYTD", "TOTALQTD", "TOTALMTD", "SAMEPERIODLASTYEAR", "DATEADD",
        "PARALLELPERIOD", "DATESINPERIOD", "DATESBETWEEN", "PREVIOUSYEAR", "PREVIOUSQUARTER", "PREVIOUSMONTH", "PREVIOUSDAY",
        "NEXTYEAR", "NEXTQUARTER", "NEXTMONTH", "NEXTDAY", "OPENINGBALANCEYEAR", "OPENINGBALANCEQUARTER",
        "OPENINGBALANCEMONTH", "CLOSINGBALANCEYEAR", "CLOSINGBALANCEQUARTER", "CLOSINGBALANCEMONTH",
    ];

    public override RuleInfo Info { get; } = new(
        "MOD008", Categories.Model, Severity.Warning,
        "inteligência de tempo sem tabela de datas marcada", "inteligência de tempo sem tabela de datas marcada",
        "A inteligência de tempo usa uma tabela de datas válida",
        "Funções como TOTALYTD e SAMEPERIODLASTYEAR precisam de uma tabela de datas contínua e marcada; sem isso podem dar resultados errados quando há filtros de mês ou ano.",
        "Crie ou escolha a tabela de datas e use Ferramentas de tabela › Marcar como tabela de datas.",
        Population: RulePopulation.MeasureLikeWithTimeIntelligence, ReadsColumnTypes: true);

    /// <summary>A table marked as date table, or a relationship on a date/time column, makes time intelligence work.</summary>
    private static bool HasDateTable(RuleContext ctx) =>
        ctx.Model.UserTables().Any(t => string.Equals(t.DataCategory, "Time", StringComparison.OrdinalIgnoreCase))
        || ctx.Model.UserRelationships().Any(r =>
            ctx.Index.FindColumn(r.ToTable, r.ToColumn)?.DataType == "DateTime"
            || ctx.Index.FindColumn(r.FromTable, r.FromColumn)?.DataType == "DateTime");

    /// <summary>
    /// No date table of the model, but automatic date/time gives every date column its own hidden one: the rule does not fire
    /// (MOD003 judges the option) and there is nothing to praise either.
    /// </summary>
    internal static bool CoveredByAutoDate(RuleContext ctx) =>
        ctx.Model.AutoDateTimeEnabled && ctx.Model.Tables.Any(t => t.Kind == TableKind.AutoDate) && !HasDateTable(ctx);

    /// <summary>A relationship on a column of unknown type may be the one on the date: a calendar made with CALENDAR has no types in the project files.</summary>
    private static bool MayHaveDateTable(RuleContext ctx) => ctx.Model.UserRelationships().Any(r =>
        ctx.IsUntyped(ctx.Index.FindColumn(r.ToTable, r.ToColumn)) || ctx.IsUntyped(ctx.Index.FindColumn(r.FromTable, r.FromColumn)));

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        if (HasDateTable(ctx) || CoveredByAutoDate(ctx) || MayHaveDateTable(ctx)) yield break;

        // Measures and calculation items (time intelligence calculation groups are the usual case).
        var users = DaxSources.MeasureLike(ctx)
            .Where(s => ctx.Dax(s.Dax).CallsTo(Functions).Any())
            .Select(s => Observations.Display(s.Target))
            .Distinct()
            .ToList();
        if (users.Count == 0) yield break;
        yield return Hit(WholeModel, $"Usada em {NameList(users)}.") with { Members = users };
    }
}

/// <summary>MOD009: inactive relationship that no DAX activates with USERELATIONSHIP.</summary>
public sealed class InactiveRelationshipNotUsed : Rule
{
    public override RuleInfo Info { get; } = new(
        "MOD009", Categories.Model, Severity.Info,
        "relacionamento inativo sem USERELATIONSHIP", "relacionamentos inativos sem USERELATIONSHIP",
        "Todo relacionamento inativo é usado por alguma medida",
        "Relacionamento inativo só tem efeito quando uma medida o ativa com USERELATIONSHIP; sem isso ele só confunde quem lê o modelo.",
        "Ative-o numa medida com USERELATIONSHIP ou remova o relacionamento.",
        "CALCULATE ( [Vendas], USERELATIONSHIP ( Vendas[data entrega], Datas[data] ) )",
        Population: RulePopulation.InactiveRelationships);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        var inactive = ctx.Model.UserRelationships().Where(r => !r.IsActive).ToList();
        if (inactive.Count == 0) yield break;

        // Columns named inside any USERELATIONSHIP of the model.
        var activated = new HashSet<(string, string)>();
        foreach (var (_, expression) in ctx.AllExpressions())
        {
            var dax = ctx.Dax(expression);
            foreach (var call in dax.CallsTo("USERELATIONSHIP"))
            {
                var refs = DaxReferences.Extract(dax.Tokens.Skip(call.Open).Take(call.Close - call.Open + 1).ToList());
                foreach (var r in refs.Where(r => r.Kind == DaxReferenceKind.Qualified))
                    activated.Add((r.Table!.ToUpperInvariant(), r.Name!.ToUpperInvariant()));
            }
        }

        foreach (var r in inactive)
        {
            var from = (r.FromTable.ToUpperInvariant(), r.FromColumn.ToUpperInvariant());
            var to = (r.ToTable.ToUpperInvariant(), r.ToColumn.ToUpperInvariant());
            if (!activated.Contains(from) && !activated.Contains(to))
                yield return Hit(Relationship(r), "Inativo e nenhuma medida usa USERELATIONSHIP com ele.");
        }
    }
}

/// <summary>MOD010: foreign key visible in the field list (formerly USO004).</summary>
public sealed class VisibleForeignKey : Rule
{
    public override RuleInfo Info { get; } = new(
        "MOD010", Categories.Model, Severity.Info,
        "chave de relacionamento visível", "chaves de relacionamento visíveis",
        "Chaves de relacionamento ocultas",
        "A coluna do lado \"muitos\" só serve para ligar tabelas. Visível, ela convida a filtrar pela tabela de fatos em vez da dimensão, o que dá resultados diferentes.",
        "Oculte a coluna e use os campos da tabela de dimensão nos visuais.",
        Population: RulePopulation.ForeignKeys);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Index.Tables.SelectMany(t => t.Columns)
            .Where(c => !c.IsHidden && ctx.Index.IsManySideKey(c))
            .Select(c => Hit(Column(c), "Lado \"muitos\" de um relacionamento e visível."));
}

/// <summary>MOD004: key or date part column that a visual would sum.</summary>
public sealed class KeyColumnSummarized : Rule
{
    internal static readonly HashSet<string> DateParts = new(StringComparer.OrdinalIgnoreCase)
    {
        "ano", "mês", "mes", "dia", "trimestre", "semana", "year", "month", "day", "quarter", "week",
    };

    public override RuleInfo Info { get; } = new(
        "MOD004", Categories.Model, Severity.Info,
        "coluna de código somada por padrão", "colunas de código somadas por padrão",
        "Nenhuma coluna de código é somada por padrão",
        "Ao arrastar a coluna para um visual o Power BI soma os valores, e somar códigos ou anos não faz sentido.",
        "Em Ferramentas de coluna, mude Resumo para Não resumir.",
        Population: RulePopulation.KeyOrDatePartNumericColumns, ReadsColumnTypes: true,
        Revision: 2); // 1: also in models that discourage implicit measures

    internal static bool IsDatePart(ColumnSnapshot c) => DateParts.Contains(c.Name.Trim());

    /// <summary>A numeric column this rule judges: a key or a date part, except foreign keys (MOD010).</summary>
    internal static bool IsCandidate(RuleContext ctx, ColumnSnapshot c) =>
        Columns.IsNumeric(c) && !ctx.Index.IsManySideKey(c) && (c.IsKey || ctx.Index.IsRelationshipColumn(c) || IsDatePart(c));

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        ctx.Model.DiscourageImplicitMeasures ? []
        : ctx.Index.Tables.SelectMany(t => t.Columns)
            .Where(Columns.SumsByItself)
            .Where(c => IsCandidate(ctx, c))
            .Select(c => Hit(Column(c), c.IsKey || ctx.Index.IsRelationshipColumn(c) ? "Chave somada por padrão." : "Parte de data somada por padrão."));
}

/// <summary>MOD007: numeric column visible and summed by default while a measure already aggregates it.</summary>
public sealed class ColumnWithMeasureVisible : Rule
{
    private static readonly string[] Aggregations = ["SUM", "AVERAGE", "MIN", "MAX"];

    public override RuleInfo Info { get; } = new(
        "MOD007", Categories.Model, Severity.Info,
        "coluna numérica visível que já tem medida", "colunas numéricas visíveis que já têm medida",
        "Colunas com medida estão ocultas",
        "Com a coluna visível, quem monta o relatório pode arrastá-la e o Power BI soma por conta própria, ignorando a regra de negócio da medida.",
        "Oculte a coluna e use a medida nos visuais.",
        Population: RulePopulation.AggregatedColumns, ReadsColumnTypes: true,
        Revision: 2); // 1: also in models that discourage implicit measures

    /// <summary>
    /// Each measure with each column of the model it aggregates on its own. Only a column that is the whole argument
    /// of an aggregation counts: a column used as a filter (CALCULATE ( [V], T[Ano] = 2024 ), SELECTEDVALUE,
    /// DISTINCTCOUNT) is a legitimate visible field.
    /// </summary>
    internal static IEnumerable<(MeasureSnapshot Measure, ColumnSnapshot Column)> AggregatedColumns(RuleContext ctx)
    {
        foreach (var m in ctx.Measures)
        {
            var dax = ctx.Dax(m.Expression);
            if (!dax.IsWellFormed) continue;
            foreach (var call in dax.CallsTo(Aggregations))
            {
                if (call.Args.Count != 1) continue;
                var arg = dax.Arg(call, 0);
                if (arg.Count != 2 || arg[0].Kind is not (DaxTokenKind.Identifier or DaxTokenKind.QuotedName) || arg[1].Kind != DaxTokenKind.BracketName) continue;
                if (ctx.Index.FindColumn(arg[0].Value, arg[1].Value) is { } c) yield return (m, c);
            }
        }
    }

    /// <summary>A column this rule judges: keys, relationship columns and date parts belong to MOD004 / MOD010.</summary>
    internal static bool IsCandidate(RuleContext ctx, ColumnSnapshot c) =>
        !ctx.Index.IsRelationshipColumn(c) && !c.IsKey && !KeyColumnSummarized.IsDatePart(c);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        if (ctx.Model.DiscourageImplicitMeasures) return [];

        var usedBy = new Dictionary<ColumnSnapshot, List<string>>();
        foreach (var (m, c) in AggregatedColumns(ctx))
        {
            if (!usedBy.TryGetValue(c, out var list)) usedBy[c] = list = [];
            if (!list.Contains($"[{m.Name}]")) list.Add($"[{m.Name}]");
        }

        return usedBy
            .Where(kv => Columns.SumsByItself(kv.Key) && IsCandidate(ctx, kv.Key))
            .Select(kv => Hit(Column(kv.Key), $"Usada em {NameList(kv.Value)}."));
    }
}

/// <summary>MOD006: table with no relationship, apart from the tables that legitimately stand alone.</summary>
public sealed class TableWithoutRelationship : Rule
{
    /// <summary>Calculated tables built from these are parameter tables (what-if, slicer options).</summary>
    private static readonly string[] ParameterBuilders = ["GENERATESERIES", "DATATABLE"];

    /// <summary>Reading a column with these marks a disconnected slicer table (unless the table is also aggregated).</summary>
    private static readonly string[] SlicerReaders = ["SELECTEDVALUE", "HASONEVALUE", "ISFILTERED", "ISCROSSFILTERED"];

    /// <summary>A column as first argument of these means the table holds data that measures aggregate.</summary>
    private static readonly string[] ColumnAggregators = ["SUM", "AVERAGE", "MIN", "MAX", "COUNT", "COUNTA", "COUNTBLANK", "DISTINCTCOUNT"];

    /// <summary>A table as first argument of these means the same.</summary>
    private static readonly string[] TableAggregators = ["SUMX", "AVERAGEX", "MINX", "MAXX", "COUNTX", "COUNTROWS", "FILTER"];

    public override RuleInfo Info { get; } = new(
        "MOD006", Categories.Model, Severity.Info,
        "tabela sem relacionamento", "tabelas sem relacionamento",
        "Todas as tabelas de dados têm relacionamento",
        "Sem relacionamento, os filtros de outras tabelas não chegam a ela: um visual que mistura os dados mostra o mesmo valor em todas as linhas.",
        "Relacione a tabela às dimensões que a filtram. Se ela é ligada de propósito só por TREATAS ou é auxiliar (parâmetro, opções de segmentação), pode ficar como está.",
        Population: RulePopulation.DataTablesToRelate);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        var related = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in ctx.Model.UserRelationships())
        {
            related.Add(r.FromTable);
            related.Add(r.ToTable);
        }

        // A single data table has nothing to relate to.
        var data = DataTables(ctx);
        if (data.Count <= 1) yield break;

        foreach (var t in data.Where(t => !related.Contains(t.Name)))
            yield return Hit(Table(t), "Nenhum relacionamento com outras tabelas.");
    }

    /// <summary>Tables that hold data, after the exceptions (parameter, measure, slicer and TREATAS tables).</summary>
    internal static List<TableSnapshot> DataTables(RuleContext ctx)
    {
        var dax = Read(ctx);
        return ctx.Index.Tables
            .Where(t => t.Kind is TableKind.Query or TableKind.Calculated)
            // A table that some DAX aggregates is data; otherwise no visible column means a measure table
            // and a column read with SELECTEDVALUE & co. means a disconnected slicer.
            .Where(t => dax.Aggregated.Contains(t.Name) || (!t.Columns.All(c => c.IsHidden) && !dax.Slicers.Contains(t.Name)))
            .Where(t => !IsOptionsTable(ctx, t))
            .Where(t => !dax.TreatAsTargets.Contains(t.Name))
            .ToList();
    }

    /// <summary>A calculated table that holds options typed in DAX (what-if, slicer), not data.</summary>
    internal static bool IsOptionsTable(RuleContext ctx, TableSnapshot t) => t.Kind == TableKind.Calculated && IsParameterTable(ctx.Dax(t.Expression));

    private static bool IsParameterTable(DaxExpression dax) =>
        dax.CallsTo(ParameterBuilders).Any() || dax.Tokens is [{ Kind: DaxTokenKind.Symbol, Value: "{" }, ..];

    private sealed record DaxUse(HashSet<string> Aggregated, HashSet<string> Slicers, HashSet<string> TreatAsTargets);

    /// <summary>One pass over all DAX: which tables are aggregated, read as slicers or targeted by TREATAS.</summary>
    private static DaxUse Read(RuleContext ctx)
    {
        var use = new DaxUse(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        foreach (var s in DaxSources.All(ctx))
        {
            var dax = ctx.Dax(s.Dax);
            foreach (var call in dax.CallsTo(ColumnAggregators))
                if (ColumnTable(ctx, dax, call, 0) is { } t) use.Aggregated.Add(t);
            foreach (var call in dax.CallsTo(TableAggregators))
            {
                var arg = call.Args.Count > 0 ? dax.Arg(call, 0) : [];
                if (arg.Count == 1 && ctx.Index.FindTable(arg[0].Value) is { } t) use.Aggregated.Add(t.Name);
            }
            foreach (var call in dax.CallsTo(SlicerReaders))
                if (ColumnTable(ctx, dax, call, 0) is { } t) use.Slicers.Add(t);
            foreach (var call in dax.CallsTo("TREATAS"))
                for (var i = 1; i < call.Args.Count; i++)
                    if (ColumnTable(ctx, dax, call, i) is { } t) use.TreatAsTargets.Add(t);
        }
        return use;
    }

    /// <summary>The table of argument i when it is exactly Table[Column] of the model.</summary>
    private static string? ColumnTable(RuleContext ctx, DaxExpression dax, DaxCall call, int i)
    {
        if (i >= call.Args.Count) return null;
        var arg = dax.Arg(call, i);
        return arg.Count == 2 && arg[1].Kind == DaxTokenKind.BracketName ? ctx.Index.FindColumn(arg[0].Value, arg[1].Value)?.Table : null;
    }
}
