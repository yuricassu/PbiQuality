using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PbiQuality.Core;

namespace PbiQuality.ReportLayout;

/// <summary>Reads what is compared between two moments of a report, from the same files as <see cref="LegacyLayoutParser"/> and <see cref="PbirParser"/>.</summary>
internal sealed partial class SnapshotParser(Fingerprint print)
{
    private const string Group = "Grupo";

    private static readonly Dictionary<string, string> Roles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Category"] = "Eixo", ["Rows"] = "Linhas", ["Columns"] = "Colunas", ["Values"] = "Valores", ["Y"] = "Valores", ["Y2"] = "Valores da linha",
        ["X"] = "Eixo X", ["Series"] = "Legenda", ["Legend"] = "Legenda", ["Tooltips"] = "Dicas de ferramenta", ["Size"] = "Tamanho", ["Data"] = "Valores",
        ["Details"] = "Detalhes", ["Field"] = "Campo", ["Fields"] = "Campos", ["Goal"] = "Destino", ["Indicator"] = "Indicador", ["TrendLine"] = "Eixo de tendência",
    };

    private static readonly string[] Aggregations = ["Soma", "Média", "Contagem distinta", "Mínimo", "Máximo", "Contagem", "Mediana", "Desvio padrão", "Variância"];

    /// <summary>What a format is applied to: "Vendas.Valor" or "Sum(Vendas.Valor)".</summary>
    [GeneratedRegex(@"^(\w+\()?(?<table>.+)\.(?<name>[^.]+?)\)?$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Target();

    private int _unreadable;

    public ReportSnapshot FromPbir(IEnumerable<(string Path, string Json)> files, ReportFormat format)
    {
        var all = files.Select(f => (Parts: f.Path.Replace('\\', '/').Trim('/').Split('/'), f.Json)).ToList();
        JsonObject? Single(string name) => all.FirstOrDefault(f => f.Parts.Length == 1 && Is(f.Parts[0], name)) is { Json: { } json } ? Parse(json) : null;

        var visuals = new Dictionary<string, List<VisualSnapshot>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (parts, json) in all.Where(f => f.Parts is [var a, _, var b, _, var c] && Is(a, "pages") && Is(b, "visuals") && Is(c, "visual.json")))
        {
            if (Parse(json) is not { } visual) continue;
            if (!visuals.TryGetValue(parts[1], out var siblings)) visuals[parts[1]] = siblings = [];
            siblings.Add(PbirVisual(visual, parts[3]));
        }

        var pages = new List<PageSnapshot>();
        foreach (var (parts, json) in all.Where(f => f.Parts is [var a, _, var b] && Is(a, "pages") && Is(b, "page.json")))
        {
            var page = Parse(json);
            pages.Add(new PageSnapshot(Text(page?["name"]) ?? parts[1], Text(page?["displayName"]) ?? parts[1])
            {
                IsHidden = Text(page?["visibility"]) == "HiddenInViewMode",
                IsTooltip = Text(page?["type"]) == "Tooltip",
                Filters = Filters(page?["filterConfig"]?["filters"]),
                Visuals = visuals.GetValueOrDefault(parts[1]) ?? [],
                Look = Look(page, "name", "displayName", "visibility", "type", "filterConfig"),
            });
        }
        // The visuals of a page whose own file is gone: a broken project, not a page that was removed.
        _unreadable += visuals.Keys.Count(folder => !all.Any(f => f.Parts is [var a, var b, var c] && Is(a, "pages") && Is(b, folder) && Is(c, "page.json")));
        var order = (all.FirstOrDefault(f => f.Parts is [var a, var b] && Is(a, "pages") && Is(b, "pages.json")).Json is { } metadata ? Parse(metadata)?["pageOrder"] as JsonArray : null)?
            .Select(Text).ToList() ?? [];

        var bookmarks = new List<BookmarkSnapshot>();
        foreach (var (parts, json) in all.Where(f => f.Parts is [var a, var b] && Is(a, "bookmarks") && b.EndsWith(".bookmark.json", StringComparison.OrdinalIgnoreCase)))
            if (Parse(json) is { } bookmark) bookmarks.Add(Bookmark(bookmark, parts[1][..^".bookmark.json".Length]));

        var report = Single("report.json");
        return new ReportSnapshot
        {
            Format = format,
            Pages = pages.OrderBy(p => order.IndexOf(p.Id) is var i and >= 0 ? i : int.MaxValue).ToList(),
            Filters = Filters(report?["filterConfig"]?["filters"]),
            Bookmarks = bookmarks,
            Measures = ReportMeasureParser.Read(Single("reportExtensions.json")).ToList(),
            Look = Look(report, "filterConfig"),
            UnreadableParts = _unreadable,
        };
    }

    public ReportSnapshot FromLegacy(string layoutJson, ReportFormat format)
    {
        var root = FieldWalker.TryParse(layoutJson, includeInside: false) as JsonObject ?? throw new FormatException("O layout do relatório não é um JSON válido.");
        var pages = new List<(double Order, PageSnapshot Page)>();
        foreach (var section in Objects(root["sections"]))
        {
            var config = Inside(section["config"]);
            var id = Text(section["name"]) ?? $"#{pages.Count}";
            pages.Add((Number(section["ordinal"]) ?? pages.Count, new PageSnapshot(id, Text(section["displayName"]) ?? id)
            {
                IsHidden = Number(config?["visibility"]) is not (null or 0),
                IsTooltip = Number(config?["type"]) is not (null or 0),
                Filters = Filters(section["filters"]),
                Visuals = Objects(section["visualContainers"]).Select((v, i) => LegacyVisual(v, i)).ToList(),
                Look = print.Of(CanonicalJson.Of(new JsonArray(Without(section, "id", "objectId", "ordinal", "name", "displayName", "filters", "config", "visualContainers"), Without(config, "visibility", "type")))),
            }));
        }

        var settings = Inside(root["config"]);
        return new ReportSnapshot
        {
            Format = format,
            Pages = pages.OrderBy(p => p.Order).Select(p => p.Page).ToList(),
            Filters = Filters(root["filters"]),
            Bookmarks = LegacyBookmarks(settings?["bookmarks"]).ToList(),
            Measures = Objects(settings?["modelExtensions"]).SelectMany(ReportMeasureParser.Read).ToList(),
            Look = settings is null ? null : Look(settings, "bookmarks", "modelExtensions", "activeSectionIndex"),
            UnreadableParts = _unreadable,
        };
    }

    private VisualSnapshot PbirVisual(JsonObject container, string folder)
    {
        var visual = container["visual"] as JsonObject;
        var (look, selection) = WithoutSelection(Without(visual, "visualType", "query"), "objects");
        var fields = new List<VisualField>();
        var calculations = new List<string>();
        foreach (var (role, state) in visual?["query"]?["queryState"] as JsonObject ?? [])
            foreach (var projection in Objects(state?["projections"]))
            {
                AddField(fields, role, projection["field"], Text(projection["displayName"]));
                AddCalculation(calculations, projection["field"]);
            }
        var type = Text(visual?["visualType"]);
        return new VisualSnapshot(Text(container["name"]) ?? folder, visual is null ? Group : VisualTypes.NameOf(type),
            visual is null ? Text(container["visualGroup"]?["displayName"]) : LegacyLayoutParser.TitleLiteral(visual["visualContainerObjects"]?["title"]))
        {
            Group = Text(container["parentGroupName"]),
            IsHidden = PbirParser.IsTrue(container["isHidden"]),
            Fields = fields,
            Filters = [.. Filters(container["filterConfig"]?["filters"]), .. selection],
            Position = Position(container["position"]),
            Sort = visual?["query"]?["sortDefinition"] is { } sort ? print.Of(CanonicalJson.Of(sort)) : null,
            SortFields = Fields(visual?["query"]?["sortDefinition"]),
            LookFields = LookFields(look),
            RuleFields = RuleFields(look),
            Calculations = calculations,
            Look = print.Of(CanonicalJson.Of(new JsonArray(look, Without(container, "$schema", "name", "position", "visual", "parentGroupName", "isHidden", "filterConfig")))),
        };
    }

    private VisualSnapshot LegacyVisual(JsonObject container, int index)
    {
        var config = Inside(container["config"]);
        var single = config?["singleVisual"] as JsonObject;
        var group = config?["singleVisualGroup"] as JsonObject;
        var query = single?["prototypeQuery"] as JsonObject;
        var (look, selection) = WithoutSelection(Without(single, "visualType", "projections", "prototypeQuery", "display", "columnProperties"), "objects");

        // The projections name items of the query, and the query has the fields.
        var selected = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        var calculations = new List<string>();
        foreach (var item in Objects(query?["Select"])) AddCalculation(calculations, item);
        foreach (var item in Objects(query?["Select"]))
            if (Text(item["Name"]) is { } name) selected.TryAdd(name, new JsonObject { ["From"] = query!["From"]?.DeepClone(), ["Item"] = item.DeepClone() });
        var fields = new List<VisualField>();
        foreach (var (role, items) in single?["projections"] as JsonObject ?? [])
            foreach (var item in Objects(items))
                if (Text(item["queryRef"]) is { } name && selected.TryGetValue(name, out var field))
                    AddField(fields, role, field, Text(single?["columnProperties"]?[name]?["displayName"]));

        return new VisualSnapshot(Text(config?["name"]) ?? $"#{index}", single is null && group is not null ? Group : VisualTypes.NameOf(Text(single?["visualType"])),
            single is null ? Text(group?["displayName"]) : LegacyLayoutParser.TitleLiteral(single["vcObjects"]?["title"]))
        {
            Group = Text(config?["parentGroupName"]),
            IsHidden = LegacyLayoutParser.IsHiddenLegacy(single) || LegacyLayoutParser.IsHiddenLegacy(group),
            Fields = fields,
            Filters = [.. Filters(container["filters"]), .. selection],
            Position = Position(container),
            Sort = query?["OrderBy"] is { } sort ? print.Of(CanonicalJson.Of(sort)) : null,
            SortFields = query is null ? [] : Fields(new JsonObject { ["From"] = query["From"]?.DeepClone(), ["OrderBy"] = query["OrderBy"]?.DeepClone() }),
            LookFields = LookFields(look),
            RuleFields = RuleFields(look),
            Calculations = calculations,
            Look = print.Of(CanonicalJson.Of(new JsonArray(look, Without(group, "display")))),
        };
    }

    /// <summary>What a slicer has selected is saved among its formatting, and it filters the page.</summary>
    private (JsonObject? Look, IReadOnlyList<FilterSnapshot> Selection) WithoutSelection(JsonObject? visual, string objects)
    {
        var selection = new List<FilterSnapshot>();
        foreach (var item in Objects(visual?[objects]?["general"]))
            if (item["properties"] is JsonObject properties && properties["filter"]?["filter"] is { } filter)
            {
                selection.Add(new FilterSnapshot("seleção salva", Fields(filter), print.Of(CanonicalJson.Of(filter))));
                properties.Remove("filter");
            }
        return (visual, selection);
    }

    /// <summary>Power BI lists every field of a visual as a filter: only those with something chosen filter.</summary>
    private List<FilterSnapshot> Filters(JsonNode? filters) =>
        Objects(filters is JsonValue ? InsideArray(filters) : filters).Where(f => f["filter"] is JsonObject)
            .Select(f => new FilterSnapshot(FilterType(Text(f["type"])), Fields(f["field"] ?? f["expression"]) is { Count: > 0 } own ? own : Fields(f["filter"]), print.Of(CanonicalJson.Of(f["filter"]))))
            .ToList();

    private static List<FieldRef> Fields(JsonNode? node) => FieldWalker.Collect(node).Distinct().ToList();

    private static List<FieldRef> LookFields(JsonNode? look)
    {
        var fields = Fields(look);
        AddTargets(look, 0);
        return fields.Distinct().ToList();

        void AddTargets(JsonNode? node, int depth)
        {
            if (depth > 50) return;
            if (node is JsonArray array) foreach (var item in array) AddTargets(item, depth + 1);
            if (node is not JsonObject obj) return;
            if (Text(obj["metadata"]) is { } target && Target().Match(target) is { Success: true } match)
                fields.Add(new FieldRef(match.Groups["table"].Value, match.Groups["name"].Value, FieldKind.Column));
            foreach (var (_, value) in obj) AddTargets(value, depth + 1);
        }
    }

    /// <summary>Without what a format is applied to: that may be of a field that left the visual long ago, and nothing breaks.</summary>
    private static List<FieldRef> RuleFields(JsonObject? look)
    {
        // The rest of a visual keeps fields that no format asks for, such as the lines left open in a matrix.
        var copy = new JsonArray(new[] { "objects", "visualContainerObjects", "vcObjects" }.Select(name => look?[name]?.DeepClone()).ToArray());
        Remove(copy, 0);
        return Fields(copy);

        static void Remove(JsonNode? node, int depth)
        {
            if (depth > 50) return;
            if (node is JsonArray array) foreach (var item in array) Remove(item, depth + 1);
            if (node is not JsonObject obj) return;
            obj.Remove("selector");
            foreach (var (_, value) in obj) Remove(value, depth + 1);
        }
    }

    /// <summary>A field, or the sum of one, is compared by its name. Anything else is a calculation: its names stay out, for a rename to change nothing.</summary>
    private void AddCalculation(List<string> calculations, JsonNode? field)
    {
        if (field is not JsonObject obj || IsPlain(obj) || obj["Aggregation"]?["Expression"] is JsonObject inner && IsPlain(inner)) return;
        var copy = obj.DeepClone();
        Blank(copy, 0);
        calculations.Add(print.Of(CanonicalJson.Of(copy)));

        static bool IsPlain(JsonObject node) => node.ContainsKey("Column") || node.ContainsKey("Measure") || node.ContainsKey("HierarchyLevel");

        static void Blank(JsonNode? node, int depth)
        {
            if (depth > 50) return;
            if (node is JsonArray array) foreach (var item in array) Blank(item, depth + 1);
            if (node is not JsonObject copy) return;
            foreach (var name in new[] { "Name", "NativeReferenceName", "Entity", "Source", "Property", "Hierarchy", "Level" })
                if (copy[name] is JsonValue) copy.Remove(name);
            foreach (var (_, value) in copy) Blank(value, depth + 1);
        }
    }

    private static string FilterType(string? type) => type switch
    {
        "Categorical" or "Include" or "Tuple" => "seleção",
        "Exclude" => "exclusão",
        "Advanced" => "condição",
        "TopN" or "VisualTopN" => "N primeiros",
        "RelativeDate" or "RelativeTime" => "período relativo",
        _ => "filtro",
    };

    private static void AddField(List<VisualField> fields, string role, JsonNode? field, string? label)
    {
        var name = Roles.GetValueOrDefault(role, role);
        var function = FindAggregation(field, 0);
        foreach (var reference in FieldWalker.Collect(field)) fields.Add(new VisualField(name, reference, function, label));
    }

    private static string? FindAggregation(JsonNode? field, int depth)
    {
        if (depth > 3 || field is not JsonObject obj) return null;
        if (obj["Aggregation"] is JsonObject aggregation)
            return Number(aggregation["Function"]) is { } f && f >= 0 && f < Aggregations.Length ? Aggregations[(int)f] : "Outro cálculo";
        return obj.Where(p => p.Key != "From").Select(p => FindAggregation(p.Value, depth + 1)).FirstOrDefault(a => a is not null);
    }

    private BookmarkSnapshot Bookmark(JsonObject bookmark, string id) =>
        new(Text(bookmark["name"]) ?? id, Text(bookmark["displayName"]) ?? id, print.Of(CanonicalJson.Of(Without(bookmark, "$schema", "name", "displayName", "children"))));

    private IEnumerable<BookmarkSnapshot> LegacyBookmarks(JsonNode? bookmarks, int depth = 0)
    {
        if (depth > 10) yield break;
        foreach (var bookmark in Objects(bookmarks))
        {
            if (bookmark["explorationState"] is not null) yield return Bookmark(bookmark, "?");
            foreach (var child in LegacyBookmarks(bookmark["children"], depth + 1)) yield return child;
        }
    }

    private static string? Position(JsonNode? node) => node is not JsonObject ? null
        : string.Join(',', new[] { "x", "y", "z", "width", "height" }.Select(p => Math.Round(Number(node[p]) ?? 0, 1).ToString(CultureInfo.InvariantCulture)));

    private string? Look(JsonObject? node, params string[] except) => node is null ? null : print.Of(CanonicalJson.Of(Without(node, except)));

    private static JsonObject? Without(JsonObject? node, params string[] except)
    {
        if (node is null) return null;
        var copy = new JsonObject();
        foreach (var (name, value) in node) if (!except.Contains(name)) copy[name] = value?.DeepClone();
        return copy;
    }

    private JsonObject? Inside(JsonNode? text) => text is JsonObject open ? open : Text(text) is { } json ? Parse(json) : null;

    private JsonNode? InsideArray(JsonNode? text)
    {
        if (Text(text) is not { } json) return null;
        var node = FieldWalker.TryParse(json);
        if (node is null) _unreadable++;
        return node;
    }

    private JsonObject? Parse(string json)
    {
        var node = FieldWalker.TryParse(json) as JsonObject;
        if (node is null) _unreadable++;
        return node;
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? array) => (array as JsonArray ?? []).OfType<JsonObject>();
    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private static string? Text(JsonNode? node) => LegacyLayoutParser.Text(node);
    private static double? Number(JsonNode? node) => LegacyLayoutParser.Number(node);
}
