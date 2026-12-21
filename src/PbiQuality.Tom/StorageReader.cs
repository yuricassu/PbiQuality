using System.Data;
using System.Globalization;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Tom;

/// <summary>Asks the local Power BI Desktop how much memory each table and column takes. Read-only.</summary>
public static class StorageReader
{
    internal const string ColumnsQuery =
        "SELECT DIMENSION_NAME, TABLE_ID, COLUMN_ID, ATTRIBUTE_NAME, COLUMN_TYPE, DICTIONARY_SIZE FROM $SYSTEM.DISCOVER_STORAGE_TABLE_COLUMNS";
    internal const string SegmentsQuery =
        "SELECT DIMENSION_NAME, TABLE_ID, COLUMN_ID, RECORDS_COUNT, USED_SIZE FROM $SYSTEM.DISCOVER_STORAGE_TABLE_COLUMN_SEGMENTS";

    /// <param name="databaseId">The database the model was read from: the sizes of another one are of no use.</param>
    /// <param name="queryTimeout">For each of the two queries; the engine stops it.</param>
    /// <exception cref="ModelConnectionException">Power BI Desktop is gone or refused the query (pt-BR message).</exception>
    public static StorageSnapshot Read(string serverAddress, string databaseId, TimeSpan queryTimeout)
    {
        ArgumentNullException.ThrowIfNull(serverAddress);

        // Defense in depth for the "no network" rule: only the local Power BI Desktop instance.
        if (!serverAddress.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only localhost servers are allowed.", nameof(serverAddress));

        using var server = new Server();
        try
        {
            server.Connect($"Data Source={serverAddress};Connect Timeout=5;Timeout={(int)Math.Ceiling(queryTimeout.TotalSeconds)}");
            var db = server.Databases.Find(databaseId)
                ?? throw new ModelConnectionException("O modelo lido não está mais aberto no Power BI Desktop.");

            var columns = Query(server, db.ID, ColumnsQuery, r => new StorageColumnRow(
                Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Number(r, 5)));
            var segments = Query(server, db.ID, SegmentsQuery, r => new StorageSegmentRow(
                Text(r, 0), Text(r, 1), Text(r, 2), Number(r, 3), Number(r, 4)));
            return StorageMapper.Map(columns, segments);
        }
        catch (Exception ex) when (ex is not ModelConnectionException)
        {
            throw new ModelConnectionException("O Power BI Desktop não informou os tamanhos.", ex);
        }
    }

    private static List<T> Query<T>(Server server, string databaseId, string query, Func<IDataRecord, T> read)
    {
        var statement = $"<Statement xmlns=\"urn:schemas-microsoft-com:xml-analysis\">{query}</Statement>";
        var properties = new Dictionary<string, string> { ["Catalog"] = databaseId };
        var reader = server.ExecuteReader(statement, out var errors, properties, true);
        if (reader is null)
        {
            var messages = errors?.Cast<Microsoft.AnalysisServices.XmlaResult>()
                .SelectMany(r => r.Messages.Cast<Microsoft.AnalysisServices.XmlaMessage>()).Select(m => m.Description);
            throw new InvalidOperationException(string.Join(" ", messages ?? []));
        }
        using (reader)
        {
            var rows = new List<T>();
            while (reader.Read()) rows.Add(read(reader));
            return rows;
        }
    }

    private static string Text(IDataRecord row, int column) => row.IsDBNull(column) ? "" : row.GetValue(column).ToString() ?? "";

    private static long Number(IDataRecord row, int column) =>
        row.IsDBNull(column) ? 0 : Convert.ToInt64(row.GetValue(column), CultureInfo.InvariantCulture);
}

/// <param name="Table">DIMENSION_NAME: the name the table has now.</param>
/// <param name="TableId">"vendas (15)" for the data; "H$…", "U$…" and "R$…" for the structures around it.</param>
/// <param name="Column">ATTRIBUTE_NAME: the name the column has now; empty for relationships.</param>
/// <param name="Type">COLUMN_TYPE: BASIC_DATA for the column itself.</param>
internal sealed record StorageColumnRow(string Table, string TableId, string ColumnId, string Column, string Type, long DictionarySize);

internal sealed record StorageSegmentRow(string Table, string TableId, string ColumnId, long Records, long UsedSize);

/// <summary>The pure part: from the rows of the engine to sizes by table and by column.</summary>
internal static class StorageMapper
{
    internal const string BasicData = "BASIC_DATA";

    public static StorageSnapshot Map(IReadOnlyList<StorageColumnRow> columns, IReadOnlyList<StorageSegmentRow> segments)
    {
        var totals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var rows = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var sizes = new Dictionary<(string Table, string Column), ColumnSize>();
        // The segments only have the internal id of the column: its name comes from the other query.
        var names = columns.GroupBy(c => (c.TableId, c.ColumnId)).ToDictionary(g => g.Key, g => g.First().Column);

        foreach (var c in columns)
        {
            totals[c.Table] = totals.GetValueOrDefault(c.Table) + c.DictionarySize;
            if (c.Type == BasicData) Add(c.Table, c.Column, s => s with { Dictionary = s.Dictionary + c.DictionarySize });
        }

        foreach (var column in segments.GroupBy(s => (s.Table, s.TableId, s.ColumnId)))
        {
            var (table, tableId, columnId) = column.Key;
            var used = column.Sum(s => s.UsedSize);
            totals[table] = totals.GetValueOrDefault(table) + used;
            var name = names.GetValueOrDefault((tableId, columnId), "");
            switch (KindOf(tableId))
            {
                case Part.Data:
                    // Every column has all the rows of the table, spread over its segments.
                    rows[table] = Math.Max(rows.GetValueOrDefault(table), column.Sum(s => s.Records));
                    Add(table, name, s => s with { Data = s.Data + used });
                    break;
                case Part.ColumnHierarchy:
                    Add(table, name, s => s with { Hierarchy = s.Hierarchy + used });
                    break;
            }
        }

        return new StorageSnapshot(
            totals.Select(t => new TableSize(t.Key, rows.GetValueOrDefault(t.Key), t.Value)).ToList(),
            sizes.Values.ToList());

        void Add(string table, string column, Func<ColumnSize, ColumnSize> change)
        {
            if (column.Length == 0 || IsRowNumber(column)) return; // only in the total of the table
            var key = (table.ToUpperInvariant(), column.ToUpperInvariant());
            sizes[key] = change(sizes.GetValueOrDefault(key) ?? new ColumnSize(table, column, 0, 0, 0));
        }
    }

    private enum Part { Data, ColumnHierarchy, Other }

    /// <summary>A table called "H$x" by the user is "H$x (12)": the structures have two "$" and the ids of both sides.</summary>
    private static Part KindOf(string tableId) =>
        tableId.Length < 2 || tableId[1] != '$' || tableId.IndexOf(")$", StringComparison.Ordinal) < 0 ? Part.Data
        : tableId[0] == 'H' ? Part.ColumnHierarchy
        : Part.Other;

    /// <summary>The internal column every table has: "RowNumber-2662979B-1795-4F74-8F37-6A1BA8059B61".</summary>
    private static bool IsRowNumber(string column) => column.StartsWith("RowNumber-2662979B-", StringComparison.OrdinalIgnoreCase);
}
