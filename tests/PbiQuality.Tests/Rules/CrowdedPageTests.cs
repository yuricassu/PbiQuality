using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Rules;

public class CrowdedPageTests
{
    // ---- Reading: the same page in the three formats ----

    private const string Field = """{"Measure":{"Expression":{"SourceRef":{"Entity":"medidas"}},"Property":"a"}}""";

    /// <param name="Where">The field is in the visual, only in its filter, or nowhere.</param>
    private sealed record V(string Id, string Type, string Where = "visual", bool Hidden = false, string? Group = null);

    private static readonly V[] Visuals =
    [
        new("v1", "card"), new("v2", "card"), new("v3", "lineChart"),
        new("v4", "textbox"), new("v5", "actionButton"), new("v6", "image"), new("v7", "shape"), // decoration, even with a field
        new("v8", "card", Where: "filter"), new("v9", "card", Where: "none"),
        new("v10", "card", Hidden: true),
        new("g1", "", Hidden: true), new("g2", "", Group: "g1"), new("v11", "card", Group: "g2"), // inside a hidden group, two levels down
        new("g3", ""), new("v12", "slicer", Group: "g3"),
    ];

    private static List<(string, string)> Pbir(string pageExtra = "")
    {
        var files = new List<(string, string)> { ("report.json", "{}"), ("pages/p1/page.json", $$"""{"name":"p1","displayName":"Home"{{pageExtra}}}""") };
        foreach (var v in Visuals)
        {
            var json = new JsonObject { ["name"] = v.Id };
            if (v.Type.Length == 0) json["visualGroup"] = new JsonObject { ["displayName"] = "Grupo" };
            else json["visual"] = new JsonObject { ["visualType"] = v.Type, ["query"] = v.Where == "visual" ? JsonNode.Parse(Field) : null };
            if (v.Where == "filter") json["filterConfig"] = new JsonObject { ["filters"] = new JsonArray(new JsonObject { ["field"] = JsonNode.Parse(Field) }) };
            if (v.Hidden) json["isHidden"] = true;
            if (v.Group is not null) json["parentGroupName"] = v.Group;
            files.Add(($"pages/p1/visuals/{v.Id}/visual.json", json.ToJsonString()));
        }
        return files;
    }

    private static string Legacy(string pageConfig = "{}")
    {
        var containers = new JsonArray();
        foreach (var v in Visuals)
        {
            var body = new JsonObject();
            if (v.Hidden) body["display"] = new JsonObject { ["mode"] = "hidden" };
            var config = new JsonObject { ["name"] = v.Id };
            if (v.Type.Length == 0) config["singleVisualGroup"] = body;
            else
            {
                body["visualType"] = v.Type;
                if (v.Where == "visual") body["prototypeQuery"] = JsonNode.Parse(Field);
                config["singleVisual"] = body;
            }
            if (v.Group is not null) config["parentGroupName"] = v.Group;
            var container = new JsonObject { ["config"] = config.ToJsonString() };
            if (v.Where == "filter") container["filters"] = $"[{Field}]";
            containers.Add(container);
        }
        return new JsonObject
        {
            ["sections"] = new JsonArray(new JsonObject { ["displayName"] = "Home", ["config"] = pageConfig, ["visualContainers"] = containers }),
        }.ToJsonString();
    }

    private static ReportUsage Pbix(string entry, params (string Path, string Json)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, json) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry + path).Open(), entry.EndsWith("Layout") ? new UnicodeEncoding(false, false) : new UTF8Encoding(false));
                writer.Write(json);
            }
        }
        stream.Position = 0;
        return ReportReader.ReadPbix(stream, "x.pbix", DateTime.Now);
    }

    [Fact]
    public void The_same_page_counts_the_same_in_every_format()
    {
        string[] expected = ["Cartão", "Cartão", "Gráfico de linhas", "Segmentação de dados"];
        ReportUsage[] reports =
        [
            Pbix("Report/Layout", ("", Legacy())),
            Pbix("Report/definition/", [.. Pbir()]),
            ReportReader.ReadPbipFolder(Pbir().Select(f => ("definition/" + f.Item1, f.Item2)), "x.Report", DateTime.Now),
            ReportReader.ReadPbipFolder([("report.json", Legacy())], "x.Report", DateTime.Now),
        ];
        Assert.Equal([ReportFormat.PbixLegacy, ReportFormat.PbixPbir, ReportFormat.PbipPbir, ReportFormat.PbipLegacy], reports.Select(r => r.Format));
        Assert.All(reports, r =>
        {
            var page = Assert.Single(r.Pages);
            Assert.Equal(("Home", false, false), (page.Name, page.IsHidden, page.IsTooltip));
            Assert.Equal(expected, page.DataVisuals.Order());
        });
    }

    [Fact]
    public void Hidden_and_tooltip_pages_are_recognized()
    {
        Assert.True(PbirParser.Parse(Pbir(""","visibility":"HiddenInViewMode" """)).Pages[0].IsHidden);
        Assert.True(PbirParser.Parse(Pbir(""","type":"Tooltip" """)).Pages[0].IsTooltip);
        Assert.True(LegacyLayoutParser.Parse(Legacy("""{"visibility":1}""")).Pages[0].IsHidden);
        Assert.True(LegacyLayoutParser.Parse(Legacy("""{"type":1}""")).Pages[0].IsTooltip);
        Assert.False(LegacyLayoutParser.Parse(Legacy("""{"visibility":0,"type":0}""")).Pages[0].IsHidden);
    }

    // ---- The rule ----

    private static readonly ModelSnapshot Model = M.Model([M.Measure("a", "1")]);

    private static PageInfo Page(string name, int cards, int charts = 0, bool hidden = false, bool tooltip = false) =>
        new(name, hidden, tooltip, [.. Enumerable.Repeat("Cartão", cards), .. Enumerable.Repeat("Gráfico de linhas", charts)]);

    private static ReportUsage Report(string path, params PageInfo[] pages) => new(path, ReportFormat.PbixPbir, DateTime.Now, []) { Pages = pages };

    private static UsageAnalysis Usage(params ReportUsage[] reports) => UsageAnalyzer.Analyze(Model, reports, []);

    private static IReadOnlyList<Finding> Run(params ReportUsage[] reports) => M.Run(new CrowdedPage(), Model, Usage(reports));

    [Fact]
    public void USO006_fires_above_the_limit()
    {
        var f = Assert.Single(Run(Report(@"C:\x\Vendas.pbix", Page("Home", 13, 3), Page("Detalhe", 15))));
        Assert.Equal(new ObjectRef(ObjectTypes.Page, "Vendas.pbix", "Home"), f.Target);
        Assert.Equal("16 visuais com campos (referência: 15)", f.Detail);
        Assert.Equal(["Cartão: 13", "Gráfico de linhas: 3"], f.Breakdown);
        Assert.Equal(FindingKind.Improvement, f.Kind);
    }

    [Fact]
    public void USO006_leaves_out_hidden_and_tooltip_pages() =>
        Assert.Empty(Run(Report("r.pbix", Page("a", 20, hidden: true), Page("b", 20, tooltip: true))));

    [Fact]
    public void USO006_does_not_run_without_a_report() =>
        Assert.DoesNotContain(RuleEngine.Run(new RuleContext(Model)).Evaluated, r => r.Id == "USO006");

    [Fact]
    public void Pages_with_the_same_name_are_not_the_same_finding()
    {
        var targets = Run(Report("a.pbix", Page("Home", 16), Page("home", 17)), Report("b.pbix", Page("Home", 18))).Select(f => f.Target).ToList();
        Assert.Equal(3, targets.Distinct().Count());
        Assert.Contains(new ObjectRef(ObjectTypes.Page, "a.pbix", "home (2)"), targets);
    }

    [Fact]
    public void An_ignored_page_stays_ignored_when_another_report_joins()
    {
        var report = Report(@"C:\2025\Vendas.pbix", Page("Home", 16));
        var before = new RuleContext(Model, Usage(report));
        var list = IgnoreFilter.Create(new CrowdedPage().Evaluate(before), before, "É intencional", DateTime.Now);

        var after = new RuleContext(Model, Usage(report, Report("Outro.pbix", Page("Home", 2))));
        var run = IgnoreFilter.Apply(RuleEngine.Run(after, [new CrowdedPage()]), after, list);
        Assert.Empty(run.Findings);
        Assert.Equal("Home (Vendas.pbix)", new IgnoredRow(Assert.Single(run.Ignored).Entry, IgnoredState.Active).Name);

        // The report left the list: nothing says the page is fine now.
        var without = new RuleContext(Model, Usage(Report("Outro.pbix", Page("Home", 2))));
        Assert.Empty(IgnoreFilter.Apply(RuleEngine.Run(without, [new CrowdedPage()]), without, list).NoLongerFound);
        var smaller = new RuleContext(Model, Usage(Report("Vendas.pbix", Page("Home", 3))));
        Assert.Single(IgnoreFilter.Apply(RuleEngine.Run(smaller, [new CrowdedPage()]), smaller, list).NoLongerFound);
    }

    [Fact]
    public async Task The_page_of_rules_shows_the_visuals_and_says_the_limit_is_a_reference()
    {
        var vm = new RulesViewModel(Model, _ => { }, [new CrowdedPage()]);
        await vm.RunAsync(Usage(Report(@"C:\x\Vendas.pbix", Page("Home", 16), Page("Mapa", 17))));

        Assert.Equal("Selecione uma página para ver os visuais dela.", vm.OpenHint);
        Assert.True(vm.SelectedObjects[0].Matches("vendas.pbix"));
        Assert.Null(vm.OpenGroup);
        Assert.Contains("referência, não uma regra", vm.SelectedRule!.Reference);
        vm.SetSelection([vm.SelectedObjects.Single(o => o.Name == "Home (Vendas.pbix)")]);
        Assert.Equal(["Cartão: 16"], vm.OpenPage!.Finding.Breakdown);
        Assert.Equal(("Home (Vendas.pbix)", "Página"), (vm.OpenPage.Name, vm.OpenPage.Type));
        Assert.StartsWith("Vale para esta página", vm.IgnoreScopeText);
    }

    [Fact]
    public void The_overview_opens_the_rule_and_not_the_unused_page()
    {
        var o = Observations.From(RuleSummary.From(RuleEngine.Run(new RuleContext(Model, Usage(Report("r.pbix", Page("Home", 16)))), [new CrowdedPage()]))).Single();
        Assert.Equal((ObservationArea.Rules, "Home (r.pbix)"), (o.Area, o.Detail));
    }
}
