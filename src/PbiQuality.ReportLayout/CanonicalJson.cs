using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PbiQuality.ReportLayout;

/// <summary>
/// The same text for the same JSON, however it was written: properties in order, numbers in one form, JSON inside strings opened.
/// Names of tables and fields stay out: a rename changes them in every visual, and the fields are compared apart.
/// </summary>
internal static class CanonicalJson
{
    /// <summary>Names of the model, and what Power BI derives from them or rewrites by itself.</summary>
    private static readonly HashSet<string> LeftOut = new(StringComparer.Ordinal)
    {
        "$schema", "Entity", "Property", "Hierarchy", "Level", "Source", "queryRef", "nativeQueryRef", "metadata", "howCreated",
    };

    private const int MaxDepth = 200;

    /// <summary>The short name of a table in a query, and the name of a field in it: Power BI makes both from the names of the model.</summary>
    private static bool IsNamedByModel(JsonObject obj) =>
        obj.ContainsKey("Entity") || obj.ContainsKey("Column") || obj.ContainsKey("Measure") || obj.ContainsKey("Aggregation") || obj.ContainsKey("HierarchyLevel");

    public static string Of(JsonNode? node)
    {
        var text = new StringBuilder();
        Write(node, text, 0);
        return text.ToString();
    }

    private static void Write(JsonNode? node, StringBuilder text, int depth)
    {
        if (depth > MaxDepth) { text.Append('…'); return; }
        switch (node)
        {
            case null:
                text.Append("null");
                break;
            case JsonArray array:
                text.Append('[');
                foreach (var item in array) { Write(item, text, depth + 1); text.Append(','); }
                text.Append(']');
                break;
            case JsonObject obj:
                text.Append('{');
                foreach (var (name, value) in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    // "Hierarchy" and "Level" are also objects that hold more than a name.
                    if (LeftOut.Contains(name) && value is null or JsonValue) continue;
                    if (name == "Name" && IsNamedByModel(obj)) continue;
                    text.Append(JsonSerializer.Serialize(name)).Append(':');
                    Write(value, text, depth + 1);
                    text.Append(',');
                }
                text.Append('}');
                break;
            case JsonValue value when value.TryGetValue<string>(out var s):
                if (s.AsSpan().TrimStart() is ['{' or '[', ..] && FieldWalker.TryParse(s) is { } inside) Write(inside, text, depth + 1);
                else text.Append(JsonSerializer.Serialize(s));
                break;
            case JsonValue value when value.TryGetValue<double>(out var number):
                text.Append(number.ToString("R", CultureInfo.InvariantCulture));
                break;
            default:
                text.Append(node.ToJsonString());
                break;
        }
    }
}
