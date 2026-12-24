using System.Text.Json.Nodes;

namespace PbiQuality.ReportLayout;

/// <summary>Result of parsing a report definition, before the file information is added.</summary>
public sealed record ParsedLayout(IReadOnlyList<FieldUse> Uses, int PageCount, int VisualCount, int UnreadableParts = 0)
{
    public IReadOnlyList<ReportMeasure> Measures { get; init; } = [];
    public bool MeasuresUnreadable { get; init; }
}

/// <summary>
/// Measures created in the report: definition/reportExtensions.json (PBIR) or config.modelExtensions (legacy).
/// Both have entities[].measures[] with name and expression.
/// </summary>
internal static class ReportMeasureParser
{
    public static IEnumerable<ReportMeasure> Read(JsonNode? extension)
    {
        foreach (var entity in (extension?["entities"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (LegacyLayoutParser.Text(entity["name"]) is not { } table) continue;
            foreach (var measure in (entity["measures"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (LegacyLayoutParser.Text(measure["name"]) is { } name)
                    yield return new ReportMeasure(table, name, LegacyLayoutParser.Text(measure["expression"]) ?? "");
            }
        }
    }
}

/// <summary>Legacy layout: Report/Layout in a .pbix (UTF-16) or report.json in a PBIP (UTF-8).</summary>
public static class LegacyLayoutParser
{
    public static ParsedLayout Parse(string layoutJson)
    {
        var root = FieldWalker.TryParse(layoutJson) as JsonObject
            ?? throw new FormatException("O layout do relatório não é um JSON válido.");

        var uses = new List<FieldUse>();
        var visualCount = 0;
        var unreadable = 0;

        Add(uses, root["filters"], new UsageLocation(UsageSource.ReportFilter, null, null));

        var sections = root["sections"] as JsonArray ?? [];
        foreach (var section in sections.OfType<JsonObject>())
        {
            var page = Text(section["displayName"]) ?? Text(section["name"]) ?? "Página";

            Add(uses, section["filters"], new UsageLocation(UsageSource.PageFilter, page, null));

            foreach (var container in (section["visualContainers"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var configText = Text(container["config"]);
                var config = FieldWalker.TryParse(configText) as JsonObject;
                if (configText is not null && config is null) unreadable++;
                var visual = VisualName(config?["singleVisual"]);
                if (config?["singleVisual"] is not null) visualCount++;

                var location = new UsageLocation(UsageSource.Visual, page, visual);
                Add(uses, config, location);
                Add(uses, container["query"], location);
                Add(uses, container["dataTransforms"], location);
                Add(uses, container["filters"], location with { Source = UsageSource.VisualFilter });
            }
        }

        // Bookmarks live in the report config; their saved state can filter by fields.
        var measures = new List<ReportMeasure>();
        var measuresUnreadable = false;
        var rootConfigText = Text(root["config"]);
        if (FieldWalker.TryParse(rootConfigText) is JsonObject reportConfig)
        {
            AddBookmarks(uses, reportConfig["bookmarks"] as JsonArray);
            foreach (var extension in (reportConfig["modelExtensions"] as JsonArray ?? []).OfType<JsonObject>())
                measures.AddRange(ReportMeasureParser.Read(extension));
        }
        else if (rootConfigText is not null)
        {
            unreadable++;
            measuresUnreadable = true;
        }

        return new ParsedLayout(uses, sections.Count, visualCount, unreadable) { Measures = measures, MeasuresUnreadable = measuresUnreadable };
    }

    private static void AddBookmarks(List<FieldUse> uses, JsonArray? bookmarks)
    {
        foreach (var bookmark in (bookmarks ?? []).OfType<JsonObject>())
        {
            var name = Text(bookmark["displayName"]) ?? Text(bookmark["name"]) ?? "Indicador";
            Add(uses, bookmark["explorationState"], new UsageLocation(UsageSource.Bookmark, null, name));
            AddBookmarks(uses, bookmark["children"] as JsonArray); // bookmark groups
        }
    }

    internal static void Add(List<FieldUse> uses, JsonNode? node, UsageLocation location)
    {
        foreach (var field in FieldWalker.Collect(node)) uses.Add(new FieldUse(field, location));
    }

    private static string VisualName(JsonNode? singleVisual) =>
        VisualName(Text(singleVisual?["visualType"]), TitleLiteral(singleVisual?["vcObjects"]?["title"]));

    /// <summary>"Vendas por mês (Gráfico de linhas)", or only the type when the visual has no title.</summary>
    internal static string VisualName(string? type, string? title) =>
        title is null ? VisualTypes.NameOf(type) : $"{title} ({VisualTypes.NameOf(type)})";

    internal static string? TitleLiteral(JsonNode? titleArray)
    {
        var literal = Text(titleArray?[0]?["properties"]?["text"]?["expr"]?["Literal"]?["Value"]);
        return literal is { Length: >= 2 } && literal[0] == '\'' && literal[^1] == '\'' ? literal[1..^1].Replace("''", "'") : null;
    }

    internal static string? Text(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}

/// <summary>
/// PBIR: definition/report.json, pages/&lt;id&gt;/page.json, pages/&lt;id&gt;/visuals/&lt;id&gt;/visual.json,
/// bookmarks/*.bookmark.json, reportExtensions.json. Paths are relative to the definition folder, with '/' separators.
/// </summary>
public static class PbirParser
{
    public static ParsedLayout Parse(IEnumerable<(string Path, string Json)> files)
    {
        var all = files.Select(f => (Path: f.Path.Replace('\\', '/').TrimStart('/'), f.Json)).ToList();
        var uses = new List<FieldUse>();
        var unreadable = 0;

        var pageNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, json) in all.Where(f => IsPageFile(f.Path)))
        {
            var id = path.Split('/')[1];
            var page = FieldWalker.TryParse(json);
            if (page is null) unreadable++;
            var name = LegacyLayoutParser.Text(page?["displayName"]) ?? id;
            pageNames[id] = name;
            LegacyLayoutParser.Add(uses, page?["filterConfig"], new UsageLocation(UsageSource.PageFilter, name, null));
        }

        var visualCount = 0;
        foreach (var (path, json) in all.Where(f => IsVisualFile(f.Path)))
        {
            var parts = path.Split('/');
            var page = pageNames.GetValueOrDefault(parts[1], parts[1]);
            if (FieldWalker.TryParse(json) is not JsonObject visual)
            {
                unreadable++;
                continue;
            }

            var type = LegacyLayoutParser.Text(visual["visual"]?["visualType"]);
            if (type is null && visual["visualGroup"] is not null) continue; // groups carry no fields
            visualCount++;

            var name = LegacyLayoutParser.VisualName(type, LegacyLayoutParser.TitleLiteral(visual["visual"]?["visualContainerObjects"]?["title"]));
            var location = new UsageLocation(UsageSource.Visual, page, name);

            var filters = visual["filterConfig"];
            visual.Remove("filterConfig");
            LegacyLayoutParser.Add(uses, visual, location);
            LegacyLayoutParser.Add(uses, filters, location with { Source = UsageSource.VisualFilter });
        }

        var measures = new List<ReportMeasure>();
        var measuresUnreadable = false;
        foreach (var (path, json) in all)
        {
            if (path.Equals("report.json", StringComparison.OrdinalIgnoreCase))
            {
                var report = FieldWalker.TryParse(json);
                if (report is null) unreadable++;
                LegacyLayoutParser.Add(uses, report?["filterConfig"], new UsageLocation(UsageSource.ReportFilter, null, null));
            }
            else if (path.Equals("reportExtensions.json", StringComparison.OrdinalIgnoreCase))
            {
                if (FieldWalker.TryParse(json) is JsonObject extension) measures.AddRange(ReportMeasureParser.Read(extension));
                else
                {
                    unreadable++;
                    measuresUnreadable = true;
                }
            }
            else if (path.StartsWith("bookmarks/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".bookmark.json", StringComparison.OrdinalIgnoreCase))
            {
                var bookmark = FieldWalker.TryParse(json);
                if (bookmark is null) unreadable++;
                var name = LegacyLayoutParser.Text(bookmark?["displayName"]) ?? Path.GetFileNameWithoutExtension(path);
                LegacyLayoutParser.Add(uses, bookmark?["explorationState"], new UsageLocation(UsageSource.Bookmark, null, name));
            }
        }

        return new ParsedLayout(uses, pageNames.Count, visualCount, unreadable) { Measures = measures, MeasuresUnreadable = measuresUnreadable };
    }

    private static bool IsPageFile(string path)
    {
        var parts = path.Split('/');
        return parts.Length == 3 && parts[0].Equals("pages", StringComparison.OrdinalIgnoreCase)
               && parts[2].Equals("page.json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVisualFile(string path)
    {
        var parts = path.Split('/');
        return parts.Length == 5 && parts[0].Equals("pages", StringComparison.OrdinalIgnoreCase)
               && parts[2].Equals("visuals", StringComparison.OrdinalIgnoreCase)
               && parts[4].Equals("visual.json", StringComparison.OrdinalIgnoreCase);
    }
}
