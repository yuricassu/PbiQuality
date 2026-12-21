namespace PbiQuality.Core.Model;

/// <summary>
/// How much memory the model takes in Power BI Desktop, in bytes, as last refreshed there. Kept apart from
/// <see cref="ModelSnapshot"/>: it changes with the data, says nothing about quality and may not be available.
/// </summary>
public sealed class StorageSnapshot(IReadOnlyList<TableSize> tables, IReadOnlyList<ColumnSize> columns)
{
    private readonly Dictionary<string, TableSize> _tables = tables.ToDictionary(t => t.Table, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, string), ColumnSize> _columns = columns.ToDictionary(c => Key(c.Table, c.Column));

    public IReadOnlyList<TableSize> Tables { get; } = tables;
    public IReadOnlyList<ColumnSize> Columns { get; } = columns;

    /// <summary>Everything in the model, including the hidden date tables that Power BI creates.</summary>
    public long Total { get; } = tables.Sum(t => t.Total);

    public TableSize? Find(string table) => _tables.GetValueOrDefault(table);
    public ColumnSize? Find(string table, string column) => _columns.GetValueOrDefault(Key(table, column));

    private static (string, string) Key(string table, string column) => (table.ToUpperInvariant(), column.ToUpperInvariant());
}

/// <param name="Rows">Rows loaded; 0 when the table was never refreshed here (or is not stored in memory).</param>
/// <param name="Total">Its columns, plus relationships, user hierarchies and the internal row number.</param>
public sealed record TableSize(string Table, long Rows, long Total);

/// <param name="Data">Compressed values.</param>
/// <param name="Dictionary">List of distinct values.</param>
/// <param name="Hierarchy">Index the engine builds to sort and filter the column.</param>
public sealed record ColumnSize(string Table, string Column, long Data, long Dictionary, long Hierarchy)
{
    public long Total => Data + Dictionary + Hierarchy;
}
