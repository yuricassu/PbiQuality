using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tom;

/// <summary>A column as text and back. The text has every property the Tabular Object Model knows, and none that the engine makes up.</summary>
internal static class ColumnDefinition
{
    /// <summary>What says how the column is now, not what it is.</summary>
    private static readonly HashSet<string> Generated = new(StringComparer.Ordinal)
        { "state", "errorMessage", "modifiedTime", "structureModifiedTime", "refreshedTime" };

    /// <summary>They point at other objects; a column that has one is never deleted (<see cref="ColumnReferenceScanner"/>), so none comes back.</summary>
    private static readonly string[] NeverRestored = ["variations", "alternateOf", "relatedColumnDetails"];

    /// <param name="column">A <see cref="CalculatedColumn"/> or a <see cref="DataColumn"/>.</param>
    public static RemovedColumn Of(Column column)
    {
        var json = JsonNode.Parse(TomJson.SerializeObject(column, new SerializeOptions { IgnoreTimestamps = true }))!.AsObject();
        Clean(json);
        return new(column.Table.Name, column.Name, (column as CalculatedColumn)?.Expression ?? "", json.ToJsonString()) { SourceColumn = (column as DataColumn)?.SourceColumn };
    }

    private static void Clean(JsonObject node)
    {
        foreach (var (key, value) in node.ToList())
        {
            if (Generated.Contains(key)) node.Remove(key);
            else if (value is JsonObject child)
            {
                Clean(child);
                if (child.Count == 0) node.Remove(key); // attributeHierarchy has nothing but its state
            }
            else if (value is JsonArray items)
                foreach (var item in items.OfType<JsonObject>()) Clean(item);
        }
    }

    /// <summary>The column it is sorted by; null when it has none or cannot be read.</summary>
    public static string? SortOf(RemovedColumn saved)
    {
        try { return (string?)JsonNode.Parse(saved.Definition)?["sortByColumn"]; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <param name="hasColumn">Whether the table has the column that this one is sorted by.</param>
    /// <returns>The column, still outside the model, and the column it can no longer be sorted by, if any.</returns>
    /// <exception cref="FormatException">The text is not of the column that it says to be.</exception>
    public static (Column Column, string? LostSort) Read(RemovedColumn saved, int compatibilityLevel, Func<string, bool> hasColumn)
    {
        try
        {
            var json = JsonNode.Parse(saved.Definition)!.AsObject();
            if ((string?)json["type"] != (saved.IsFromQuery ? null : "calculated") || NeverRestored.Any(json.ContainsKey)) throw new FormatException("not a plain column");
            var sort = (string?)json["sortByColumn"];
            if (sort is null || hasColumn(sort)) sort = null;
            else json.Remove("sortByColumn");
            var column = TomJson.DeserializeObject<Column>(json.ToJsonString(), new DeserializeOptions(), compatibilityLevel, Microsoft.AnalysisServices.CompatibilityMode.PowerBI);
            if (column?.Name != saved.Name || (column switch
                {
                    CalculatedColumn calculated => saved.IsFromQuery || (calculated.Expression ?? "") != saved.Expression,
                    DataColumn data => !saved.IsFromQuery || data.SourceColumn != saved.SourceColumn || data.IsKey,
                    _ => true,
                })) throw new FormatException("another column");
            return (column, sort);
        }
        catch (Exception ex) when (ex is not FormatException)
        {
            throw new FormatException("damaged definition", ex);
        }
    }
}
