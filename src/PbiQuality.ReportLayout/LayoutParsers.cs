using System.Text.Json.Nodes;

namespace PbiQuality.ReportLayout;

/// <summary>Result of parsing a report definition, before the file information is added.</summary>
public sealed record ParsedLayout(IReadOnlyList<FieldUse> Uses, int PageCount, int VisualCount, int UnreadableParts = 0)
{
    public IReadOnlyList<PageInfo> Pages { get; init; } = [];
    public IReadOnlyList<ReportMeasure> Measures { get; init; } = [];
    public bool MeasuresUnreadable { get; init; }
}

/// <summary>One visual or group of a page, to tell which visuals are seen.</summary>
internal sealed record PageVisual(string? Id, string? ParentGroup, bool IsHidden, string? Type, bool HasFields)
{
    /// <summary>pt-BR types of the visuals that are seen and ask for data. A hidden group hides what is inside, at any depth.</summary>
    public static IReadOnlyList<string> WithData(IReadOnlyList<PageVisual> visuals)
    {
        var byId = visuals.Where(v => v.Id is not null).ToLookup(v => v.Id!, StringComparer.Ordinal);
        return visuals.Where(v => v.HasFields && !VisualTypes.IsDecoration(v.Type) && IsSeen(v, 0)).Select(v => VisualTypes.NameOf(v.Type)).ToList();

        bool IsSeen(PageVisual v, int depth) =>
            !v.IsHidden && (v.ParentGroup is null || depth > 50 || byId[v.ParentGroup].FirstOrDefault() is not { } group || IsSeen(group, depth + 1));
    }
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
        // The visuals are texts inside this one: a broken one must not take the others.
        var root = FieldWalker.TryParse(layoutJson, includeInside: false) as JsonObject
            ?? throw new FormatException("O layout do relatório não é um JSON válido.");

        var uses = new List<FieldUse>();
        var visualCount = 0;
        var unreadable = 0;

        AddText(root["filters"], new UsageLocation(UsageSource.ReportFilter, null, null));

        var pages = new List<PageInfo>();
        var sections = root["sections"] as JsonArray ?? [];
        foreach (var section in sections.OfType<JsonObject>())
        {
            var page = Text(section["displayName"]) ?? Text(section["name"]) ?? "Página";

            AddText(section["filters"], new UsageLocation(UsageSource.PageFilter, page, null));

            var visuals = new List<PageVisual>();
            foreach (var container in (section["visualContainers"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var configText = Text(container["config"]);
                var config = FieldWalker.TryParse(configText) as JsonObject;
                if (configText is not null && config is null) unreadable++;
                var visual = VisualName(config?["singleVisual"]);
                if (config?["singleVisual"] is not null) visualCount++;
                var before = uses.Count;

                var location = new UsageLocation(UsageSource.Visual, page, visual);
                Add(uses, config, location);
                AddText(container["query"], location);
                AddText(container["dataTransforms"], location);
                var single = config?["singleVisual"];
                visuals.Add(new PageVisual(Text(config?["name"]), Text(config?["parentGroupName"]),
                    IsHiddenLegacy(single) || IsHiddenLegacy(config?["singleVisualGroup"]), Text(single?["visualType"]), single is not null && uses.Count > before));
                AddText(container["filters"], location with { Source = UsageSource.VisualFilter });
            }
            if (IsBroken(section["config"])) unreadable++;
            var pageConfig = FieldWalker.TryParse(Text(section["config"])) as JsonObject;
            pages.Add(new PageInfo(page, Number(pageConfig?["visibility"]) is not (null or 0), Number(pageConfig?["type"]) is not (null or 0), PageVisual.WithData(visuals)));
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

        return new ParsedLayout(uses, sections.Count, visualCount, unreadable) { Pages = pages, Measures = measures, MeasuresUnreadable = measuresUnreadable };

        void AddText(JsonNode? text, UsageLocation location)
        {
            if (IsBroken(text)) unreadable++;
            Add(uses, text, location);
        }
    }

    /// <summary>A text of the layout that should be JSON and is not.</summary>
    private static bool IsBroken(JsonNode? text) => Text(text) is { } json && json.Trim() != "null" && FieldWalker.TryParse(json) is null;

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

    /// <summary>
    /// The keys of a hidden visual and of a hidden or tooltip page were not checked against a file of the old format: any of
    /// the known ones is accepted, and without them the visual or page counts as seen.
    /// </summary>
    internal static bool IsHiddenLegacy(JsonNode? visual) =>
        string.Equals(Text(visual?["display"]?["mode"]), "hidden", StringComparison.OrdinalIgnoreCase) || PbirParser.IsTrue(visual?["isHidden"]);

    internal static double? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out var n) ? n : null;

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
        var pageFlags = new List<(string Id, bool IsHidden, bool IsTooltip)>();
        var pageVisuals = new Dictionary<string, List<PageVisual>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, json) in all.Where(f => IsPageFile(f.Path)))
        {
            var id = path.Split('/')[1];
            var page = FieldWalker.TryParse(json) as JsonObject;
            if (page is null) unreadable++;
            var name = LegacyLayoutParser.Text(page?["displayName"]) ?? id;
            pageNames[id] = name;
            pageFlags.Add((id, LegacyLayoutParser.Text(page?["visibility"]) == "HiddenInViewMode", LegacyLayoutParser.Text(page?["type"]) == "Tooltip"));
            pageVisuals[id] = [];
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
            var item = new PageVisual(LegacyLayoutParser.Text(visual["name"]), LegacyLayoutParser.Text(visual["parentGroupName"]), IsTrue(visual["isHidden"]), type, false);
            var siblings = pageVisuals.GetValueOrDefault(parts[1]);
            if (type is null && visual["visualGroup"] is not null)
            {
                siblings?.Add(item);
                continue; // groups carry no fields
            }
            visualCount++;

            var name = LegacyLayoutParser.VisualName(type, LegacyLayoutParser.TitleLiteral(visual["visual"]?["visualContainerObjects"]?["title"]));
            var location = new UsageLocation(UsageSource.Visual, page, name);

            var filters = visual["filterConfig"];
            visual.Remove("filterConfig");
            var before = uses.Count;
            LegacyLayoutParser.Add(uses, visual, location);
            siblings?.Add(item with { HasFields = uses.Count > before });
            LegacyLayoutParser.Add(uses, filters, location with { Source = UsageSource.VisualFilter });
        }

        var measures = new List<ReportMeasure>();
        var measuresUnreadable = false;
        foreach (var (path, json) in all)
        {
            if (path.Equals("report.json", StringComparison.OrdinalIgnoreCase))
            {
                var report = FieldWalker.TryParse(json) as JsonObject;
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
                var bookmark = FieldWalker.TryParse(json) as JsonObject;
                if (bookmark is null) unreadable++;
                var name = LegacyLayoutParser.Text(bookmark?["displayName"]) ?? Path.GetFileNameWithoutExtension(path);
                LegacyLayoutParser.Add(uses, bookmark?["explorationState"], new UsageLocation(UsageSource.Bookmark, null, name));
            }
        }

        var pages = pageFlags.Select(p => new PageInfo(pageNames[p.Id], p.IsHidden, p.IsTooltip, PageVisual.WithData(pageVisuals[p.Id]))).ToList();
        return new ParsedLayout(uses, pageNames.Count, visualCount, unreadable) { Pages = pages, Measures = measures, MeasuresUnreadable = measuresUnreadable };
    }

    internal static bool IsTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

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
