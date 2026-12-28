using PbiQuality.Analysis.Overview;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

/// <summary>
/// The objects a rule examines: where its problem could show up. A rule with nothing to examine says nothing good
/// ("Todas as medidas têm formato" in a model without measures), so its "Ok" is not shown.
/// "Measure-like" is a measure or a calculation item (with their format, detail rows and KPI expressions).
/// </summary>
public enum RulePopulation
{
    /// <summary>Not declared: the population is unknown and the "Ok" is never shown. No rule of the catalog uses it.</summary>
    Unspecified = 0,

    /// <summary>Measures of user tables, visible or hidden.</summary>
    Measures,

    /// <summary>Visible measures.</summary>
    VisibleMeasures,

    /// <summary>Measures whose formula can be compared with the others (<see cref="DuplicateMeasures.Comparable"/>).</summary>
    ComparableMeasures,

    /// <summary>Tables that need a description (<see cref="Describable.Tables"/>).</summary>
    DescribableTables,

    /// <summary>Columns that need a description (<see cref="Describable.Columns"/>).</summary>
    DescribableColumns,

    /// <summary>Visible measures that are not text or true/false (those need no format).</summary>
    VisibleNumericMeasures,

    /// <summary>Tables with more than <see cref="MeasuresWithoutFolder.MinMeasures"/> visible measures.</summary>
    TablesWithManyMeasures,

    /// <summary>Measure-like objects that refer to a measure or column of the model.</summary>
    MeasureLikeWithReferences,

    /// <summary>Measures, calculation items, calculated columns and calculated tables with some DAX.</summary>
    DaxObjects,

    /// <summary>Objects of <see cref="DaxObjects"/> that declare a variable (VAR).</summary>
    DaxObjectsWithVariables,

    /// <summary>Measure-like objects that call CALCULATE.</summary>
    MeasureLikeWithCalculate,

    /// <summary>Measure-like objects that call CALCULATE or CALCULATETABLE with a filter (2+ arguments).</summary>
    MeasureLikeWithCalculateFilters,

    /// <summary>Measure-like objects that call DIVIDE or divide with "/" by something that is not a number.</summary>
    MeasureLikeWithDivision,

    /// <summary>Measure-like objects that call SUM, AVERAGE, MIN, MAX, COUNT or their X iterators.</summary>
    MeasureLikeWithAggregation,

    /// <summary>Measure-like objects that call a time intelligence function; none while automatic date/time is what serves them.</summary>
    MeasureLikeWithTimeIntelligence,

    /// <summary>Columns a measure aggregates with SUM, AVERAGE, MIN or MAX, that the rule judges (not a key or date part) and
    /// are hidden or summed by default.</summary>
    AggregatedColumns,

    /// <summary>Columns on the "many" side of a relationship.</summary>
    ForeignKeys,

    /// <summary>Relationships between user tables.</summary>
    Relationships,

    /// <summary>Inactive relationships between user tables.</summary>
    InactiveRelationships,

    /// <summary>Data tables that could relate to each other: their number when there are 2 or more, otherwise 0.</summary>
    DataTablesToRelate,

    /// <summary>Numeric columns that are a key, used by a relationship or named like a date part (ano, mês…), except foreign keys (MOD010).</summary>
    KeyOrDatePartNumericColumns,

    /// <summary>Date/time columns of user tables.</summary>
    DateColumns,

    /// <summary>User tables.</summary>
    Tables,

    /// <summary>User tables with their columns and measures: everything that has a name.</summary>
    NamedObjects,

    /// <summary>Columns of user tables.</summary>
    Columns,

    /// <summary>Distinct fields the report uses (needs the report).</summary>
    ReportFields,

    /// <summary>Pages of the reports the reader sees, with some visual that asks for data (<see cref="CrowdedPage.Pages"/>).</summary>
    PagesWithData,

    /// <summary>Numeric calculated columns of tables with many rows (<see cref="CalculatedColumnAsMeasure.Candidates"/>; needs the sizes).</summary>
    CalculatedColumnsOfBigTables,

    /// <summary>Power Query queries whose text could be read.</summary>
    Queries,

    /// <summary>Queries that open a web address.</summary>
    WebQueries,

    /// <summary>Queries that open a file or folder from a path.</summary>
    FileQueries,

    /// <summary>Parameters of Power Query.</summary>
    QueryParameters,

    /// <summary>Queries that load no table and are not a parameter or function (<see cref="UnusedQuery.Candidates"/>).</summary>
    UnloadedQueries,
}

/// <summary>Counts the population of a rule over the same context (and DAX cache) the rule reads.</summary>
public static class PopulationCounter
{
    /// <summary>How many objects the rule examines; null when the population is not declared.</summary>
    public static int? Count(RulePopulation population, RuleContext ctx) => population switch
    {
        RulePopulation.Unspecified => null,
        RulePopulation.Measures => ctx.Measures.Count(),
        RulePopulation.VisibleMeasures => ctx.Measures.Count(m => !m.IsHidden),
        RulePopulation.ComparableMeasures => DuplicateMeasures.Comparable(ctx).Count(),
        RulePopulation.DescribableTables => Describable.Tables(ctx).Count(),
        RulePopulation.DescribableColumns => Describable.Columns(ctx).Count(),
        RulePopulation.VisibleNumericMeasures => ctx.Measures.Count(m => !m.IsHidden && !MeasureWithoutFormat.IsTextOrBoolean(m)),
        RulePopulation.TablesWithManyMeasures => ctx.Index.Tables.Count(t => t.Measures.Count(m => !m.IsHidden) > MeasuresWithoutFolder.MinMeasures),
        RulePopulation.MeasureLikeWithReferences => Objects(DaxSources.MeasureLike(ctx), ctx, d => AmbiguousReference.HasReferences(ctx, d)),
        RulePopulation.DaxObjects => Objects(DaxSources.All(ctx), ctx, _ => true),
        RulePopulation.DaxObjectsWithVariables => Objects(DaxSources.All(ctx), ctx, DeclaresVariable),
        RulePopulation.MeasureLikeWithCalculate => Objects(DaxSources.MeasureLike(ctx), ctx, d => d.CallsTo("CALCULATE").Any()),
        RulePopulation.MeasureLikeWithCalculateFilters => Objects(DaxSources.MeasureLike(ctx), ctx,
            d => d.CallsTo(FilterWholeTable.CalculateFunctions).Any(c => c.Args.Count >= 2)),
        RulePopulation.MeasureLikeWithDivision => Objects(DaxSources.MeasureLike(ctx), ctx,
            d => d.CallsTo("DIVIDE").Any() || DivisionOperator.Divisors(d).Count > 0),
        RulePopulation.MeasureLikeWithAggregation => Objects(DaxSources.MeasureLike(ctx), ctx,
            d => d.CallsTo(IteratorOverSingleColumn.Aggregations).Any()),
        // Covered by automatic date/time, the rule passes without a date table of the model: nothing to praise (MOD003 judges it).
        RulePopulation.MeasureLikeWithTimeIntelligence => TimeIntelligenceWithoutDateTable.CoveredByAutoDate(ctx) ? 0
            : Objects(DaxSources.MeasureLike(ctx), ctx, d => d.CallsTo(TimeIntelligenceWithoutDateTable.Functions).Any()),
        // A visible column left unsummarized is neither a problem nor "hidden": it does not count.
        // Power BI sums no column by itself with implicit measures discouraged: MOD004 and MOD007 have nothing to look at.
        RulePopulation.AggregatedColumns or RulePopulation.KeyOrDatePartNumericColumns when ctx.Model.DiscourageImplicitMeasures => 0,
        RulePopulation.AggregatedColumns => ColumnWithMeasureVisible.AggregatedColumns(ctx)
            .Where(x => ColumnWithMeasureVisible.IsCandidate(ctx, x.Column) && (x.Column.IsHidden || Columns.SumsByItself(x.Column)))
            .Select(x => x.Column).Distinct().Count(),
        RulePopulation.ForeignKeys => ctx.Index.Tables.SelectMany(t => t.Columns).Count(ctx.Index.IsManySideKey),
        RulePopulation.Relationships => ctx.Model.UserRelationships().Count(),
        RulePopulation.InactiveRelationships => ctx.Model.UserRelationships().Count(r => !r.IsActive),
        RulePopulation.DataTablesToRelate => TableWithoutRelationship.DataTables(ctx) is { Count: >= 2 } data ? data.Count : 0,
        RulePopulation.KeyOrDatePartNumericColumns => ctx.Index.Tables.SelectMany(t => t.Columns).Count(c => KeyColumnSummarized.IsCandidate(ctx, c)),
        RulePopulation.DateColumns => ctx.Index.Tables.SelectMany(t => t.Columns).Count(Columns.IsDate),
        RulePopulation.Tables => ctx.Index.Tables.Count(),
        RulePopulation.NamedObjects => ctx.Index.Tables.Sum(t => 1 + t.Columns.Count + t.Measures.Count),
        RulePopulation.Columns => ctx.Index.Tables.Sum(t => t.Columns.Count),
        RulePopulation.ReportFields => ctx.Usage is null ? 0 : ctx.Usage.Reports.SelectMany(r => r.Uses).Select(u => u.Field).Distinct().Count(),
        RulePopulation.CalculatedColumnsOfBigTables => CalculatedColumnAsMeasure.Candidates(ctx).Count(),
        RulePopulation.PagesWithData => CrowdedPage.Pages(ctx).Count(),
        RulePopulation.Queries => ctx.Queries.Count(q => q.IsReadable),
        RulePopulation.WebQueries => ctx.Queries.Count(q => q.Sources.Contains(QuerySourceKind.Web)),
        RulePopulation.FileQueries => ctx.Queries.Count(q => q.ReadsFiles),
        RulePopulation.QueryParameters => ctx.Queries.Count(q => q.Kind == QueryKind.Parameter || q.Hits.Any(h => h.Kind == QueryHitKind.LocalPathParameter)),
        RulePopulation.UnloadedQueries => UnusedQuery.Candidates(ctx).Count(),
        _ => null,
    };

    /// <summary>Distinct objects with at least one expression that matches.</summary>
    private static int Objects(IEnumerable<(ObjectRef Target, string Table, string? Dax)> sources, RuleContext ctx, Func<DaxExpression, bool> match) =>
        sources.Where(s => !string.IsNullOrWhiteSpace(s.Dax) && match(ctx.Dax(s.Dax))).Select(s => s.Target).Distinct().Count();

    private static bool DeclaresVariable(DaxExpression dax) =>
        dax.Tokens.Any(t => t.Kind == DaxTokenKind.Identifier && t.Value.Equals("VAR", StringComparison.OrdinalIgnoreCase));
}
