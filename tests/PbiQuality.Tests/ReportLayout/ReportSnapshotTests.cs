using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Core;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.ReportLayout;

public class ReportSnapshotTests
{
    private static readonly Fingerprint Print = Fingerprint.Temporary();

    private const string Column = """{ "Column": { "Expression": { "SourceRef": { "Entity": "Vendas" } }, "Property": "Região" } }""";
    private const string Filter = """
        { "Version": 2, "From": [{ "Name": "v", "Entity": "Vendas", "Type": 0 }],
          "Where": [{ "Condition": { "In": { "Expressions": [{ "Column": { "Expression": { "SourceRef": { "Source": "v" } }, "Property": "Região" } }],
          "Values": [[{ "Literal": { "Value": "'CLIENTE7'" } }]] } } }] }
        """;

    private static ReportSnapshot Pbir(params (string Path, string Json)[] files) =>
        ReportReader.ReadPbipFolder(files.Select(f => ("definition/" + f.Path, f.Json)), "x.Report", default, Print).Snapshot!;

    private static string Page(string name = "Resumo", string extra = "") => $$"""{ "name": "p1", "displayName": "{{name}}", "width": 1280{{extra}} }""";

    private static string Visual(string field = Column, string position = """{ "x": 10, "y": 20.0, "z": 1, "height": 100, "width": 200, "tabOrder": 1 }""", string color = "#FF0000", string filters = "") => $$"""
        { "$schema": "a", "name": "v1", "position": {{position}},
          "visual": { "visualType": "columnChart",
            "query": { "queryState": {
              "Category": { "projections": [{ "field": {{field}}, "queryRef": "Vendas.Região" }] },
              "Y": { "projections": [{ "field": { "Aggregation": { "Expression": { "Column": { "Expression": { "SourceRef": { "Entity": "Vendas" } }, "Property": "Valor" } }, "Function": 0 } }, "queryRef": "Sum(Vendas.Valor)" }] } } },
            "objects": { "dataPoint": [{ "properties": { "fill": "{{color}}" }, "selector": { "metadata": "Sum(Vendas.Valor)" } }] },
            "visualContainerObjects": { "title": [{ "properties": { "text": { "expr": { "Literal": { "Value": "'Receita'" } } } } }] } }{{filters}} }
        """;

    private static VisualSnapshot One(ReportSnapshot report) => Assert.Single(Assert.Single(report.Pages).Visuals);

    [Fact]
    public void A_visual_has_its_type_title_fields_and_place()
    {
        var visual = One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Visual())));
        Assert.Equal(("v1", "Gráfico de colunas empilhadas", "Receita", "10,20,1,200,100"), (visual.Id, visual.Type, visual.Title, visual.Position));
        Assert.Equal(
            [new VisualField("Eixo", new FieldRef("Vendas", "Região", FieldKind.Column)), new VisualField("Valores", new FieldRef("Vendas", "Valor", FieldKind.Column), "Soma")],
            visual.Fields);
    }

    [Fact]
    public void Pages_come_in_the_order_they_are_shown()
    {
        var report = Pbir(("pages/a/page.json", """{ "name": "a", "displayName": "Segunda" }"""), ("pages/b/page.json", """{ "name": "b", "displayName": "Primeira", "visibility": "HiddenInViewMode" }"""),
            ("pages/pages.json", """{ "pageOrder": ["b", "a"], "activePageName": "a" }"""));
        Assert.Equal(["Primeira", "Segunda"], report.Pages.Select(p => p.Name));
        Assert.Equal([true, false], report.Pages.Select(p => p.IsHidden));
    }

    /// <summary>Same visual, with the properties in another order, other spaces and numbers written another way.</summary>
    [Fact]
    public void The_same_visual_written_another_way_is_the_same()
    {
        static JsonNode? Turned(JsonNode? node) => node switch
        {
            JsonObject o => new JsonObject(o.Reverse().Select(p => KeyValuePair.Create(p.Key, Turned(p.Value)))),
            JsonArray a => new JsonArray(a.Select(Turned).ToArray()),
            _ => node?.DeepClone(),
        };
        var other = Turned(JsonNode.Parse(Visual()))!.ToJsonString().Replace("\"y\":20.0", "\"y\":20");
        var (a, b) = (One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Visual()))), One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", other))));
        Assert.Equal((a.Look, a.Position, a.Sort), (b.Look, b.Position, b.Sort));
    }

    [Fact]
    public void Color_place_and_filter_change_only_their_own_part()
    {
        VisualSnapshot Read(string json) => One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", json)));
        var start = Read(Visual());

        var painted = Read(Visual(color: "#00FF00"));
        Assert.NotEqual(start.Look, painted.Look);
        Assert.Equal(start.Position, painted.Position);

        var moved = Read(Visual(position: """{ "x": 11, "y": 20, "z": 1, "height": 100, "width": 200, "tabOrder": 1 }"""));
        Assert.NotEqual(start.Position, moved.Position);
        Assert.Equal(start.Look, moved.Look);

        var filtered = Read(Visual(filters: $$""", "filterConfig": { "filters": [{ "name": "f", "field": {{Column}}, "type": "Categorical", "filter": {{Filter}} }, { "name": "g", "field": {{Column}}, "type": "Categorical" }] }"""));
        Assert.Equal(start.Look, filtered.Look);
        var filter = Assert.Single(filtered.Filters); // the one with nothing chosen does not filter
        Assert.Equal("seleção", filter.Type);
        Assert.Equal([new FieldRef("Vendas", "Região", FieldKind.Column)], filter.Fields);
    }

    /// <summary>Renaming a table rewrites every visual: their fields tell, and nothing else may.</summary>
    [Fact]
    public void A_renamed_table_changes_only_the_fields()
    {
        var filters = $$""", "filterConfig": { "filters": [{ "name": "f", "field": {{Column}}, "type": "Categorical", "filter": {{Filter}} }] }""";
        var before = One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Visual(filters: filters))));
        var after = One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Visual(filters: filters).Replace("Vendas", "Fato"))));
        Assert.Equal((before.Look, before.Filters[0].Values), (after.Look, after.Filters[0].Values));
        Assert.Equal("Fato", after.Fields[0].Field.Table);
    }

    /// <summary>Power BI makes the short name of the table and the name of each field again.</summary>
    [Fact]
    public void Renaming_changes_no_filter_and_no_formatting_in_the_old_format()
    {
        static ReportSnapshot At(string table, string alias)
        {
            var config = $$"""
                { "name": "v1", "singleVisual": { "visualType": "card", "projections": { "Values": [{ "queryRef": "Sum({{table}}.Valor)" }] },
                  "prototypeQuery": { "From": [{ "Name": "{{alias}}", "Entity": "{{table}}" }], "Select": [
                    { "Aggregation": { "Expression": { "Column": { "Expression": { "SourceRef": { "Source": "{{alias}}" } }, "Property": "Valor" } }, "Function": 0 }, "Name": "Sum({{table}}.Valor)" }],
                    "OrderBy": [{ "Direction": 2, "Expression": { "Column": { "Expression": { "SourceRef": { "Source": "{{alias}}" } }, "Property": "Valor" } } }] },
                  "columnProperties": { "Sum({{table}}.Valor)": { "displayName": "Receita" } },
                  "objects": { "labels": [{ "properties": { "color": "red" }, "selector": { "metadata": "Sum({{table}}.Valor)" } }] } } }
                """;
            var filter = $$"""[{ "type": "Categorical", "filter": { "Version": 2, "From": [{ "Name": "{{alias}}", "Entity": "{{table}}" }], "Where": [{ "Condition": { "In": { "Expressions": [{ "Column": { "Expression": { "SourceRef": { "Source": "{{alias}}" } }, "Property": "Região" } }], "Values": [[{ "Literal": { "Value": "'A'" } }]] } } }] } }]""";
            var layout = new JsonObject { ["sections"] = new JsonArray(new JsonObject { ["name"] = "p1", ["visualContainers"] = new JsonArray(new JsonObject { ["config"] = config, ["filters"] = filter }) }) };
            return ReportReader.ReadPbipFolder([("report.json", layout.ToJsonString())], "x.Report", default, Print).Snapshot!;
        }
        var (a, b) = (One(At("Vendas", "v")), One(At("fato", "f")));
        Assert.Equal((a.Look, a.Sort, a.Filters[0].Values), (b.Look, b.Sort, b.Filters[0].Values));
        Assert.Equal("Receita", a.Fields.Single().Label);
        Assert.Equal([new FieldRef("fato", "Valor", FieldKind.Column)], b.SortFields);
        Assert.Equal([new FieldRef("fato", "Valor", FieldKind.Column)], b.LookFields);
    }

    [Fact]
    public void A_color_by_another_measure_is_seen()
    {
        string At(string measure) => $$"""{ "name": "v1", "visual": { "visualType": "card", "objects": { "labels": [{ "properties": { "color": { "expr": { "Measure": { "Expression": { "SourceRef": { "Entity": "Vendas" } }, "Property": "{{measure}}" } } } } }] } } }""";
        VisualSnapshot Read(string measure) => One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", At(measure))));
        Assert.Equal(Read("Meta").Look, Read("Meta2").Look);
        Assert.NotEqual(Read("Meta").LookFields, Read("Meta2").LookFields);
    }

    [Fact]
    public void What_a_slicer_has_selected_is_a_filter_and_not_formatting()
    {
        string Slicer(string value) => $$"""
            { "name": "v1", "visual": { "visualType": "slicer", "objects": { "general": [{ "properties": { "filter": { "filter": {{Filter.Replace("CLIENTE7", value)}} } } }] } } }
            """;
        var (a, b) = (One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Slicer("A")))), One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Slicer("B")))));
        Assert.Equal(a.Look, b.Look);
        Assert.Equal("seleção salva", Assert.Single(a.Filters).Type);
        Assert.NotEqual(a.Filters[0].Values, b.Filters[0].Values);
    }

    [Fact]
    public void The_old_format_gives_the_same_visual()
    {
        var config = $$"""
            { "name": "v1", "singleVisual": { "visualType": "columnChart",
              "projections": { "Category": [{ "queryRef": "Vendas.Região" }], "Y": [{ "queryRef": "Sum(Vendas.Valor)" }] },
              "prototypeQuery": { "From": [{ "Name": "v", "Entity": "Vendas" }], "Select": [
                { "Column": { "Expression": { "SourceRef": { "Source": "v" } }, "Property": "Região" }, "Name": "Vendas.Região" },
                { "Aggregation": { "Expression": { "Column": { "Expression": { "SourceRef": { "Source": "v" } }, "Property": "Valor" } }, "Function": 0 }, "Name": "Sum(Vendas.Valor)" }] },
              "vcObjects": { "title": [{ "properties": { "text": { "expr": { "Literal": { "Value": "'Receita'" } } } } }] } } }
            """;
        var layout = new JsonObject
        {
            ["config"] = """{ "bookmarks": [{ "name": "b1", "displayName": "Visão", "explorationState": {} }] }""",
            ["sections"] = new JsonArray(new JsonObject
            {
                ["name"] = "p1", ["displayName"] = "Resumo", ["ordinal"] = 0,
                ["visualContainers"] = new JsonArray(new JsonObject
                {
                    ["x"] = 10, ["y"] = 20, ["z"] = 1, ["width"] = 200, ["height"] = 100, ["config"] = config,
                    ["filters"] = $$"""[{ "name": "f", "expression": {{Column}}, "type": "Categorical", "filter": {{Filter}} }]""",
                }),
            }),
        };
        var report = ReportReader.ReadPbipFolder([("report.json", layout.ToJsonString())], "x.Report", default, Print).Snapshot!;
        var old = One(report);
        var now = One(Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Visual(filters: $$""", "filterConfig": { "filters": [{ "name": "f", "field": {{Column}}, "type": "Categorical", "filter": {{Filter}} }] }"""))));
        Assert.Equal((now.Id, now.Type, now.Title, now.Position), (old.Id, old.Type, old.Title, old.Position));
        Assert.Equal(now.Fields, old.Fields);
        Assert.Equal(now.Filters[0].Values, old.Filters[0].Values);
        Assert.Equal("Visão", Assert.Single(report.Bookmarks).Name);
    }

    [Fact]
    public void No_value_of_a_filter_is_kept()
    {
        var filters = $$""", "filterConfig": { "filters": [{ "name": "f", "field": {{Column}}, "type": "Categorical", "filter": {{Filter}} }] }""";
        var report = Pbir(("report.json", "{" + filters[1..] + "}"), ("pages/p1/page.json", Page(extra: filters)), ("pages/p1/visuals/v1/visual.json", Visual(filters: filters)),
            ("bookmarks/b.bookmark.json", $$"""{ "name": "b", "displayName": "B", "explorationState": { "filters": {{Filter}} } }"""));
        Assert.Single(report.Filters);
        Assert.Single(report.Pages[0].Filters);
        Assert.DoesNotContain("CLIENTE7", JsonSerializer.Serialize(report));
    }

    [Theory]
    [InlineData("{ quebrado")]
    [InlineData("""{ "name": "v2", "name": "v2" }""")]
    [InlineData("""{ "name": "v2", "visual": { "visualType": "card", "objects": { "text": "\ud83d" } } }""")]
    public void What_cannot_be_read_is_counted_and_the_rest_stays(string broken)
    {
        var report = Pbir(("pages/p1/page.json", Page()), ("pages/p1/visuals/v1/visual.json", Visual()), ("pages/p1/visuals/v2/visual.json", broken));
        Assert.Equal(1, report.UnreadableParts);
        Assert.Single(report.Pages[0].Visuals);
    }

    [Fact]
    public void Nothing_more_is_read_unless_asked() =>
        Assert.Null(ReportReader.ReadPbipFolder([("definition/pages/p1/page.json", Page())], "x.Report", default).Snapshot);
}
