using PbiQuality.Analysis.Overview;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

/// <summary>
/// Name lookups over the user tables of a snapshot (auto date tables excluded), built once.
/// DAX names are case-insensitive, so every lookup is too.
/// </summary>
public sealed class ModelIndex
{
    private readonly Dictionary<string, TableSnapshot> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MeasureSnapshot> _measures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, string), ColumnSnapshot> _columns = new();
    private readonly HashSet<(string, string)> _manySide = new();
    private readonly HashSet<(string, string)> _oneSide = new();

    public ModelIndex(ModelSnapshot model)
    {
        foreach (var t in model.UserTables())
        {
            _tables.TryAdd(t.Name, t);
            foreach (var m in t.Measures) _measures.TryAdd(m.Name, m);
            foreach (var c in t.Columns) _columns.TryAdd(Key(t.Name, c.Name), c);
        }

        foreach (var r in model.UserRelationships())
        {
            // From is the many side of a 1:N relationship; for 1:1 or N:N both sides count for both.
            if (r.FromCardinality == "Many") _manySide.Add(Key(r.FromTable, r.FromColumn)); else _oneSide.Add(Key(r.FromTable, r.FromColumn));
            if (r.ToCardinality == "Many") _manySide.Add(Key(r.ToTable, r.ToColumn)); else _oneSide.Add(Key(r.ToTable, r.ToColumn));
        }
    }

    public IEnumerable<TableSnapshot> Tables => _tables.Values;

    public TableSnapshot? FindTable(string? name) => name is not null && _tables.TryGetValue(name, out var t) ? t : null;

    public MeasureSnapshot? FindMeasure(string? name) => name is not null && _measures.TryGetValue(name, out var m) ? m : null;

    public ColumnSnapshot? FindColumn(string? table, string? name) =>
        table is not null && name is not null && _columns.TryGetValue(Key(table, name), out var c) ? c : null;

    /// <summary>Column on the many side of some relationship (a foreign key).</summary>
    public bool IsManySideKey(ColumnSnapshot c) => _manySide.Contains(Key(c.Table, c.Name));

    /// <summary>Column used by any relationship, on either side.</summary>
    public bool IsRelationshipColumn(ColumnSnapshot c) => _manySide.Contains(Key(c.Table, c.Name)) || _oneSide.Contains(Key(c.Table, c.Name));

    /// <summary>Unquoted identifier that names a table of the model (DaxReferences returns candidates).</summary>
    public bool IsTable(DaxReference r) => r.Kind == DaxReferenceKind.Table && _tables.ContainsKey(r.Table!);

    private static (string, string) Key(string table, string name) => (table.ToUpperInvariant(), name.ToUpperInvariant());
}
