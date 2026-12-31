using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.ReportLayout;

public class ReportLayoutTests
{
    // Legacy layout: config/filters are JSON inside strings, aliases via From/Source.
    private static string LegacyLayout()
    {
        var visualConfig = new
        {
            name = "v1",
            singleVisual = new
            {
                visualType = "lineChart",
                prototypeQuery = new
                {
                    From = new[] { new { Name = "v", Entity = "vendas" }, new { Name = "m", Entity = "medidas" } },
                    Select = new object[]
                    {
                        new { Column = new { Expression = new { SourceRef = new { Source = "v" } }, Property = "data da venda" } },
                        new { Measure = new { Expression = new { SourceRef = new { Source = "m" } }, Property = "soma_venda" } },
                    },
                },
                vcObjects = new { title = new[] { new { properties = new { text = new { expr = new { Literal = new { Value = "'Vendas por mês'" } } } } } } },
                // Conditional formatting by a measure.
                objects = new { dataPoint = new[] { new { properties = new { fill = new { solid = new { color = new { expr = new { Measure = new { Expression = new { SourceRef = new { Entity = "medidas" } }, Property = "cor_meta" } } } } } } } } },
            },
        };
        var visualFilters = new[] { new { expression = new { Column = new { Expression = new { SourceRef = new { Entity = "produto" } }, Property = "categoria" } } } };
        var pageFilters = new[] { new { expression = new { Column = new { Expression = new { SourceRef = new { Entity = "local" } }, Property = "pais" } } } };
        var reportFilters = new[]
        {
            new { expression = new { HierarchyLevel = new { Expression = new { Hierarchy = new { Expression = new { SourceRef = new { Entity = "calendario" } }, Hierarchy = "Datas" } }, Level = "Ano" } } },
        };
        var reportConfig = new
        {
            bookmarks = new object[]
            {
                new { displayName = "Só Brasil", explorationState = new { filters = new { byExpr = new[] { new { expression = new { Column = new { Expression = new { SourceRef = new { Entity = "local" } }, Property = "regiao" } } } } } } },
            },
        };

        return JsonSerializer.Serialize(new
        {
            filters = JsonSerializer.Serialize(reportFilters),
            config = JsonSerializer.Serialize(reportConfig),
            sections = new[]
            {
                new
                {
                    name = "s1",
                    displayName = "Home",
                    filters = JsonSerializer.Serialize(pageFilters),
                    visualContainers = new[] { new { config = JsonSerializer.Serialize(visualConfig), filters = JsonSerializer.Serialize(visualFilters) } },
                },
            },
        });
    }

    [Fact]
    public void Legacy_layout_finds_visual_filter_bookmark_and_conditional_formatting_fields()
    {
        var parsed = LegacyLayoutParser.Parse(LegacyLayout());
        var uses = parsed.Uses.Select(u => (u.Field.Table, u.Field.Name, u.Field.Kind, u.Location.Source)).ToList();

        Assert.Contains(("vendas", "data da venda", FieldKind.Column, UsageSource.Visual), uses);   // alias "v"
        Assert.Contains(("medidas", "soma_venda", FieldKind.Measure, UsageSource.Visual), uses);   // alias "m"
        Assert.Contains(("medidas", "cor_meta", FieldKind.Measure, UsageSource.Visual), uses);     // conditional formatting
        Assert.Contains(("produto", "categoria", FieldKind.Column, UsageSource.VisualFilter), uses);
        Assert.Contains(("local", "pais", FieldKind.Column, UsageSource.PageFilter), uses);
        Assert.Contains(("calendario", "Datas", FieldKind.HierarchyLevel, UsageSource.ReportFilter), uses);
        Assert.Contains(("local", "regiao", FieldKind.Column, UsageSource.Bookmark), uses);
        Assert.Equal((1, 1), (parsed.PageCount, parsed.VisualCount));
    }

    [Fact]
    public void Visual_location_uses_page_and_title()
    {
        var use = LegacyLayoutParser.Parse(LegacyLayout()).Uses.First(u => u.Field.Name == "soma_venda");

        Assert.Equal("Home › Vendas por mês (Gráfico de linhas)", use.Location.Describe());
    }

    [Fact]
    public void Unknown_alias_keeps_the_field_with_unknown_table()
    {
        var json = """{"Select":[{"Column":{"Expression":{"SourceRef":{"Source":"x"}},"Property":"c"}}]}""";

        var field = Assert.Single(FieldWalker.Collect(FieldWalker.TryParse(json)));
        Assert.True(field.IsUnresolved);
        Assert.Equal("c", field.Name);
    }

    [Fact]
    public void Unreadable_visual_config_is_counted()
    {
        var layout = """{"sections":[{"displayName":"P","visualContainers":[{"config":"{ quebrado"},{"config":"{\"singleVisual\":{\"visualType\":\"card\"}}"}]}]}""";

        var parsed = LegacyLayoutParser.Parse(layout);

        Assert.Equal((1, 1), (parsed.UnreadableParts, parsed.VisualCount));
    }

    [Fact]
    public void Unreadable_pbir_visual_is_counted()
    {
        var parsed = PbirParser.Parse([("pages/p1/page.json", """{"displayName":"P"}"""), ("pages/p1/visuals/v1/visual.json", "nao e json")]);

        Assert.Equal(1, parsed.UnreadableParts);
    }

    /// <summary>.NET finds these only when it opens the object or the text, long after the parsing.</summary>
    [Theory]
    [InlineData("pages/p1/visuals/b/visual.json", """{"name":"b","name":"b","visual":{"visualType":"card"}}""")]
    [InlineData("pages/p1/visuals/b/visual.json", """{"name":"b","visual":{"visualType":"card","query":{"a":1,"a":2}}}""")]
    [InlineData("pages/p1/visuals/b/visual.json", """{"name":"b","visual":{"visualType":"card","x":"{\"a\":1,\"a\":2}"}}""")]
    [InlineData("pages/p2/page.json", """{"name":"p2","displayName":"Vendas \ud83d"}""")]
    [InlineData("pages/p2/page.json", """{"name":"p2","\ud83d":1}""")]
    [InlineData("pages/p2/page.json", "[]")]
    [InlineData("bookmarks/b2.bookmark.json", """{"displayName":"\ud83d"}""")]
    public void A_file_that_only_fails_when_opened_is_a_part_not_read(string path, string json)
    {
        var parsed = PbirParser.Parse([.. PbirFiles(), (path, json)]);

        Assert.Equal((1, 1), (parsed.UnreadableParts, parsed.VisualCount));
        Assert.Equal(PbirParser.Parse(PbirFiles()).Uses, parsed.Uses); // the rest of the report stays
    }

    [Fact]
    public void A_page_with_a_cut_name_still_has_its_visuals()
    {
        var files = PbirFiles().Select(f => f.Item1 == "pages/p1/page.json" ? (f.Item1, """{"name":"p1","displayName":"Resumo \ud83d"}""") : f);

        var parsed = PbirParser.Parse(files);

        Assert.Equal(1, parsed.UnreadableParts);
        Assert.Equal("p1", Assert.Single(parsed.Pages).Name);
        Assert.Contains(parsed.Uses, u => u.Field.Name == "venda_total" && u.Location.Page == "p1");
    }

    [Fact]
    public void Valid_text_that_looks_like_the_broken_one_is_read_as_before()
    {
        var parsed = PbirParser.Parse(
        [
            .. PbirFiles(),
            ("pages/p2/page.json", """{"name":"p2","displayName":"Vendas \ud83d\ude00"}"""),
            ("pages/p2/visuals/b/visual.json", """
                {"name":"b","visual":{"name":"b","visualType":"card","text":"{ não é JSON","list":"[Valor]","empty":null,
                  "field":{"Column":{"Expression":{"SourceRef":{"Entity":"vendas"}},"Property":"\ud83d\ude00"}}}}
                """),
        ]);

        Assert.Equal((0, 2), (parsed.UnreadableParts, parsed.VisualCount));
        Assert.Equal(["Resumo", "Vendas 😀"], parsed.Pages.Select(p => p.Name));
        Assert.Contains(parsed.Uses, u => u.Field == new FieldRef("vendas", "😀", FieldKind.Column) && u.Location.Page == "Vendas 😀");
    }

    [Theory]
    [InlineData("config")]
    [InlineData("query")]
    [InlineData("dataTransforms")]
    [InlineData("filters")]
    public void In_the_old_format_only_the_broken_text_is_not_read(string part)
    {
        const string good = """{"config":"{\"singleVisual\":{\"visualType\":\"card\",\"f\":{\"Measure\":{\"Expression\":{\"SourceRef\":{\"Entity\":\"m\"}},\"Property\":\"total\"}}}}"}""";
        var bad = $$"""{"{{part}}":"{\"name\":1,\"name\":2}"}""";

        var usage = ReportReader.ReadPbipFolder([("report.json", $$"""{"sections":[{"displayName":"P","visualContainers":[{{good}},{{bad}}]}]}""")], "x.Report", default, Core.Fingerprint.Temporary());

        Assert.Equal((1, 1), (usage.UnreadableParts, usage.VisualCount));
        Assert.Equal("total", Assert.Single(usage.Uses).Field.Name);
        Assert.Equal(2, Assert.Single(usage.Snapshot!.Pages).Visuals.Count);
    }

    [Fact]
    public void An_old_layout_that_only_fails_when_opened_is_said_in_portuguese()
    {
        var ex = Assert.Throws<FormatException>(() => LegacyLayoutParser.Parse("""{"sections":[],"sections":[]}"""));
        Assert.Equal("O layout do relatório não é um JSON válido.", ex.Message);
    }

    private const string Extension = """
        {"name":"extension","entities":[
          {"name":"vendas","measures":[{"name":"Margem %","dataType":"Double","expression":"DIVIDE ( [a], [b] )"},{"dataType":"Double"}]},
          {"name":"sem medidas"},{"measures":[{"name":"sem tabela","expression":"1"}]}]}
        """;

    [Fact]
    public void Pbir_report_measures_are_read()
    {
        var parsed = PbirParser.Parse([.. PbirFiles(), ("reportExtensions.json", Extension)]);

        Assert.Equal([new ReportMeasure("vendas", "Margem %", "DIVIDE ( [a], [b] )")], parsed.Measures);
        Assert.Equal(0, parsed.UnreadableParts);
        Assert.Empty(PbirParser.Parse(PbirFiles()).Measures);
    }

    [Fact]
    public void Report_measures_reach_the_usage_through_the_folder()
    {
        var files = PbirFiles().Append(("reportExtensions.json", Extension)).Select(f => ("definition\\" + f.Item1, f.Item2));

        Assert.Single(ReportReader.ReadPbipFolder(files, "x", DateTime.Now).Measures);
    }

    [Theory]
    [InlineData("nao e json", 1)]
    [InlineData("[]", 1)]
    [InlineData("{}", 0)]
    [InlineData("{\"entities\":{}}", 0)]
    public void Broken_report_measures_do_not_stop_the_reading(string json, int unreadable)
    {
        var parsed = PbirParser.Parse([.. PbirFiles(), ("reportExtensions.json", json)]);

        Assert.Empty(parsed.Measures);
        Assert.Equal((unreadable, 1), (parsed.UnreadableParts, parsed.VisualCount));
        Assert.Equal(unreadable > 0, parsed.MeasuresUnreadable);
    }

    [Fact]
    public void Legacy_report_measures_are_read()
    {
        var config = new System.Text.Json.Nodes.JsonObject { ["modelExtensions"] = new System.Text.Json.Nodes.JsonArray(FieldWalker.TryParse(Extension)) };
        var layout = new System.Text.Json.Nodes.JsonObject { ["sections"] = new System.Text.Json.Nodes.JsonArray(), ["config"] = config.ToJsonString() };

        Assert.Equal("Margem %", Assert.Single(LegacyLayoutParser.Parse(layout.ToJsonString()).Measures).Name);
    }

    [Fact]
    public void Auto_date_hierarchy_counts_as_the_date_column()
    {
        var json = """
            {"HierarchyLevel":{"Expression":{"Hierarchy":{"Expression":{"PropertyVariationSource":{
              "Expression":{"SourceRef":{"Entity":"vendas"}},"Name":"Variation","Property":"data da venda"}},
              "Hierarchy":"Date Hierarchy"}},"Level":"Year"}}
            """;

        Assert.Equal([new FieldRef("vendas", "data da venda", FieldKind.Column)], FieldWalker.Collect(FieldWalker.TryParse(json)));
    }

    private static List<(string, string)> PbirFiles() =>
    [
        ("report.json", """{"filterConfig":{"filters":[{"field":{"Column":{"Expression":{"SourceRef":{"Entity":"local"}},"Property":"pais"}}}]}}"""),
        ("pages/p1/page.json", """{"name":"p1","displayName":"Resumo"}"""),
        ("pages/p1/visuals/a/visual.json", """
            {"name":"a","visual":{"visualType":"card","query":{"queryState":{"Values":{"projections":[
              {"field":{"Measure":{"Expression":{"SourceRef":{"Entity":"medidas"}},"Property":"venda_total"}}}]}}}},
             "filterConfig":{"filters":[{"field":{"Column":{"Expression":{"SourceRef":{"Entity":"produto"}},"Property":"nome"}}}]}}
            """),
        ("pages/p1/visuals/g/visual.json", """{"name":"g","visualGroup":{"displayName":"Grupo"}}"""),
        ("bookmarks/b1.bookmark.json", """{"displayName":"Topo","explorationState":{"x":{"Column":{"Expression":{"SourceRef":{"Entity":"vendas"}},"Property":"valor"}}}}"""),
    ];

    [Fact]
    public void Pbir_folder_finds_visual_filters_and_bookmarks()
    {
        var parsed = PbirParser.Parse(PbirFiles());
        var uses = parsed.Uses.Select(u => (u.Field.Name, u.Location.Source, u.Location.Page)).ToList();

        Assert.Contains(("venda_total", UsageSource.Visual, "Resumo"), uses);
        Assert.Contains(("nome", UsageSource.VisualFilter, "Resumo"), uses);
        Assert.Contains(("pais", UsageSource.ReportFilter, (string?)null), uses);
        Assert.Contains(("valor", UsageSource.Bookmark, (string?)null), uses);
        Assert.Equal((1, 1), (parsed.PageCount, parsed.VisualCount)); // the group is not a visual
    }

    [Fact]
    public void Pbix_reader_picks_the_legacy_layout_in_utf16()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("Report/Layout").Open(), new UnicodeEncoding(false, false));
            writer.Write(LegacyLayout());
        }
        stream.Position = 0;

        var usage = ReportReader.ReadPbix(stream, "x.pbix", new DateTime(2026, 1, 1));

        Assert.Equal(ReportFormat.PbixLegacy, usage.Format);
        Assert.Contains(usage.Uses, u => u.Field.Name == "soma_venda");
    }

    [Fact]
    public void Pbip_folder_with_definition_is_read_as_pbir()
    {
        var files = PbirFiles().Select(f => ("definition/" + f.Item1, f.Item2));

        var usage = ReportReader.ReadPbipFolder(files, "x.Report", DateTime.Now);

        Assert.Equal(ReportFormat.PbipPbir, usage.Format);
        Assert.Contains(usage.Uses, u => u.Field.Name == "venda_total");
    }
}
