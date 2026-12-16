using System.Text.Json;
using System.Text.Json.Nodes;

namespace PbiQuality.ReportLayout;

/// <summary>
/// Walks any report JSON (visual, filter, bookmark…) and collects Column, Measure and HierarchyLevel references,
/// whatever the visual type. In the legacy layout some values are JSON inside strings; those are parsed too.
/// Query aliases ("From": [{ "Name": "v", "Entity": "vendas" }]) are resolved within the object that declares them.
/// A field whose table cannot be resolved is still returned, with <see cref="FieldRef.UnknownTable"/>, so it is never lost.
/// </summary>
public static class FieldWalker
{
    public static IReadOnlyList<FieldRef> Collect(JsonNode? node)
    {
        var result = new List<FieldRef>();
        Walk(node, new Stack<Dictionary<string, string>>(), result, depth: 0);
        return result;
    }

    /// <summary>Parses JSON text; returns null for invalid JSON instead of throwing.</summary>
    public static JsonNode? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    private static void Walk(JsonNode? node, Stack<Dictionary<string, string>> aliases, List<FieldRef> result, int depth)
    {
        if (node is null || depth > 200) return;

        switch (node)
        {
            case JsonArray array:
                foreach (var item in array) Walk(item, aliases, result, depth + 1);
                break;

            case JsonValue value when value.TryGetValue<string>(out var s):
                var trimmed = s.TrimStart();
                if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
                    Walk(TryParse(s), aliases, result, depth + 1);
                break;

            case JsonObject obj:
                var pushed = PushAliases(obj, aliases);
                if (!TryReadField(obj, aliases, result))
                {
                    foreach (var (_, child) in obj) Walk(child, aliases, result, depth + 1);
                }
                if (pushed) aliases.Pop();
                break;
        }
    }

    private static bool PushAliases(JsonObject obj, Stack<Dictionary<string, string>> aliases)
    {
        if (obj["From"] is not JsonArray from) return false;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in from.OfType<JsonObject>())
        {
            if (Str(item["Name"]) is { } name && Str(item["Entity"]) is { } entity) map[name] = entity;
        }
        aliases.Push(map);
        return true;
    }

    /// <summary>Reads a field node; returns true when the object was a field (its children need no further walk).</summary>
    private static bool TryReadField(JsonObject obj, Stack<Dictionary<string, string>> aliases, List<FieldRef> result)
    {
        if (obj["Column"] is JsonObject column && Str(column["Property"]) is { } columnName)
        {
            result.Add(new FieldRef(Entity(column["Expression"], aliases) ?? FieldRef.UnknownTable, columnName, FieldKind.Column));
            return true;
        }

        if (obj["Measure"] is JsonObject measure && Str(measure["Property"]) is { } measureName)
        {
            result.Add(new FieldRef(Entity(measure["Expression"], aliases) ?? FieldRef.UnknownTable, measureName, FieldKind.Measure));
            return true;
        }

        if (obj["HierarchyLevel"] is JsonObject level && level["Expression"]?["Hierarchy"] is JsonObject hierarchy)
        {
            var levelName = Str(level["Level"]);
            var hierarchyName = Str(hierarchy["Hierarchy"]);
            var source = hierarchy["Expression"];

            // Auto date/time hierarchy on a date column: the column itself is what is used.
            if (source?["PropertyVariationSource"] is JsonObject variation && Str(variation["Property"]) is { } dateColumn)
            {
                result.Add(new FieldRef(Entity(variation["Expression"], aliases) ?? FieldRef.UnknownTable, dateColumn, FieldKind.Column));
            }
            else if (hierarchyName is not null)
            {
                result.Add(new FieldRef(Entity(source, aliases) ?? FieldRef.UnknownTable, hierarchyName, FieldKind.HierarchyLevel, levelName));
            }
            return true;
        }

        return false;
    }

    /// <summary>Reads {"SourceRef": {"Entity": "T"}} or {"SourceRef": {"Source": "alias"}}.</summary>
    private static string? Entity(JsonNode? expression, Stack<Dictionary<string, string>> aliases)
    {
        if (expression?["SourceRef"] is not JsonObject sourceRef) return null;
        if (Str(sourceRef["Entity"]) is { } entity) return entity;
        if (Str(sourceRef["Source"]) is not { } alias) return null;

        foreach (var map in aliases)
        {
            if (map.TryGetValue(alias, out var table)) return table;
        }
        return null;
    }

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrEmpty(s) ? s : null;
}
