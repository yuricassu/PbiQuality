using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Versions;

/// <summary>What a model has for a visual or a formula to ask for.</summary>
internal sealed class ModelFields(ModelSnapshot model)
{
    private readonly HashSet<(string, string)> _columns = model.AllColumns.Select(c => (c.Table, c.Name)).ToHashSet(Renames.Names);
    private readonly Dictionary<(string, string), HierarchySnapshot> _hierarchies = model.Tables.SelectMany(t => t.Hierarchies).GroupBy(h => (h.Table, h.Name), Renames.Names).ToDictionary(g => g.Key, g => g.First(), Renames.Names);
    private readonly HashSet<string> _tables = model.Tables.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _measures = model.AllMeasures.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _columnNames = model.AllColumns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool HasTable(string name) => _tables.Contains(name);

    /// <summary>False when it was not kept: a hierarchy without one level cannot be told from one that never had it.</summary>
    public bool KnowsLevels { get; } = model.Tables.SelectMany(t => t.Hierarchies).All(h => h.LevelNames is not null);

    /// <summary>The object itself: a hierarchy without the level asked for is still there.</summary>
    public bool Has(FieldRef field) => field.IsUnresolved ? _measures.Contains(field.Name) || _columnNames.Contains(field.Name) : field.Kind switch
    {
        FieldKind.Measure => _measures.Contains(field.Name),
        FieldKind.HierarchyLevel => _hierarchies.ContainsKey((field.Table, field.Name)),
        _ => _columns.Contains((field.Table, field.Name)),
    };

    /// <summary>A report may keep a measure as a column, or the other way round, and still show it (as in <see cref="Usage.UsageAnalyzer"/>).</summary>
    public bool Finds(FieldRef field) => Has(field)
        || field.Kind == FieldKind.Measure && _columns.Contains((field.Table, field.Name)) || field.Kind == FieldKind.Column && _measures.Contains(field.Name);

    /// <summary>All that a visual needs of it, the level too.</summary>
    public bool CanShow(FieldRef field) => Finds(field)
        && (field.Kind != FieldKind.HierarchyLevel || field.IsUnresolved || field.Level is null
            || _hierarchies[(field.Table, field.Name)].LevelNames is not { } levels || levels.Contains(field.Level, StringComparer.OrdinalIgnoreCase));
}
