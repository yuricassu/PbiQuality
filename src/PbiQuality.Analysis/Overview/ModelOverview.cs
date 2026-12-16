using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Overview;

/// <summary>
/// Counts shown on the overview page. Auto date/time tables (and relationships to them) are counted apart,
/// because Power BI creates them and the user does not see them in the model.
/// </summary>
public sealed record ModelOverview
{
    public int Tables { get; init; }
    public int QueryTables { get; init; }
    public int CalculatedTables { get; init; }
    public int CalculationGroups { get; init; }
    public int FieldParameters { get; init; }
    public int AutoDateTables { get; init; }
    public int Columns { get; init; }
    public int CalculatedColumns { get; init; }
    public int Measures { get; init; }
    public int Hierarchies { get; init; }
    public int Relationships { get; init; }
    public int Roles { get; init; }

    public static ModelOverview From(ModelSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var userTables = snapshot.UserTables().ToList();

        return new ModelOverview
        {
            Tables = userTables.Count,
            QueryTables = userTables.Count(t => t.Kind == TableKind.Query),
            CalculatedTables = userTables.Count(t => t.Kind == TableKind.Calculated),
            CalculationGroups = userTables.Count(t => t.Kind == TableKind.CalculationGroup),
            FieldParameters = userTables.Count(t => t.Kind == TableKind.FieldParameter),
            AutoDateTables = snapshot.Tables.Count(t => t.Kind == TableKind.AutoDate),
            Columns = userTables.Sum(t => t.Columns.Count),
            CalculatedColumns = userTables.Sum(t => t.Columns.Count(c => c.Kind == ColumnKind.Calculated)),
            Measures = userTables.Sum(t => t.Measures.Count),
            Hierarchies = userTables.Sum(t => t.Hierarchies.Count),
            Relationships = snapshot.UserRelationships().Count(),
            Roles = snapshot.Roles.Count,
        };
    }
}

public static class SnapshotExtensions
{
    /// <summary>Tables the user created (everything except auto date/time tables).</summary>
    public static IEnumerable<TableSnapshot> UserTables(this ModelSnapshot snapshot) =>
        snapshot.Tables.Where(t => t.Kind != TableKind.AutoDate);

    /// <summary>Relationships between user tables (excludes the ones Power BI adds for auto date/time).</summary>
    public static IEnumerable<RelationshipSnapshot> UserRelationships(this ModelSnapshot snapshot)
    {
        var auto = snapshot.Tables.Where(t => t.Kind == TableKind.AutoDate)
            .Select(t => t.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return snapshot.Relationships.Where(r => !auto.Contains(r.FromTable) && !auto.Contains(r.ToTable));
    }
}
