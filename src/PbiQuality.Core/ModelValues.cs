using PbiQuality.Core.Model;

namespace PbiQuality.Core;

/// <param name="Table">As the model writes it, which may differ in case from what was looked for.</param>
/// <param name="Name">The same; "" when the object is the table.</param>
/// <param name="Value">The value now, in the form <see cref="ModelChange"/> uses.</param>
public sealed record FoundValue(string Table, string Name, string Value)
{
    /// <summary>The measure has a dynamic format, which a fixed one would replace.</summary>
    public bool HasDynamicFormat { get; init; }

    /// <summary>Power BI keeps this table itself: its columns and description are never written.</summary>
    public bool IsProtected { get; init; }
}

/// <summary>Finds in a snapshot the current value of what a change is about. Names ignore case, as in Power BI; the exact name goes first.</summary>
public sealed class ModelValues(ModelSnapshot model)
{
    private readonly ILookup<(string, string), MeasureSnapshot> _measures = model.Tables.SelectMany(t => t.Measures).ToLookup(m => Key(m.Table, m.Name));
    private readonly ILookup<(string, string), ColumnSnapshot> _columns = model.Tables.SelectMany(t => t.Columns).ToLookup(c => Key(c.Table, c.Name));
    private readonly ILookup<(string, string), TableSnapshot> _tables = model.Tables.ToLookup(t => Key(t.Name, ""));

    /// <returns>Null when the model has no such object.</returns>
    public FoundValue? Find(string table, string name, ModelProperty property)
    {
        switch (ModelChange.KindOf(property))
        {
            case ModelObjectKind.Measure:
                return Exact(_measures[Key(table, name)], m => m.Table == table && m.Name == name) is { } measure
                    ? new(measure.Table, measure.Name, ModelChange.ValueOf(measure, property)) { HasDynamicFormat = measure.FormatStringExpression is not null }
                    : null;
            case ModelObjectKind.Column:
                return Exact(_columns[Key(table, name)], c => c.Table == table && c.Name == name) is { } column
                    ? new(column.Table, column.Name, ModelChange.ValueOf(column, property)) { IsProtected = Table(column.Table) is { } of && IsProtected(of) }
                    : null;
            default:
                return Table(table) is { } found
                    ? new(found.Name, "", ModelChange.ValueOf(found, property)) { IsProtected = IsProtected(found) }
                    : null;
        }
    }

    /// <summary>Calculation groups, field parameters and automatic date tables: Power BI depends on how it left them.</summary>
    public static bool IsProtected(TableSnapshot table) =>
        table.Kind is TableKind.CalculationGroup or TableKind.FieldParameter or TableKind.AutoDate;

    private TableSnapshot? Table(string name) => Exact(_tables[Key(name, "")], t => t.Name == name);

    private static T? Exact<T>(IEnumerable<T> same, Func<T, bool> isExact) where T : class => same.FirstOrDefault(isExact) ?? same.FirstOrDefault();

    private static (string, string) Key(string table, string name) => (table.ToUpperInvariant(), name.ToUpperInvariant());
}
