using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Html;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

/// <summary>The coverage ("Com descrição: 1 de 2 medidas · …") and the list of what is missing: card, rules page and HTML say the same.</summary>
public class MissingDescriptionsTests
{
    // Measures: a missing, b fine, one hidden. Tables: vendas and clientes (missing), produto. Columns: nome, x fine; cidade, uf missing.
    private static readonly ModelSnapshot Model = M.Model(
        [M.Measure("a", "1", description: null), M.Measure("b", "1"), M.Measure("oculta", "1", hidden: true, description: null)],
        extraVendas: [M.Col("vendas", "x")],
        extraTables: [new() { Name = "clientes", Columns = [M.Col("clientes", "cidade", "String", description: "Cidade"), M.Col("clientes", "uf", "String", description: null)] }]);

    private static MetadataCoverage? Coverage(ModelSnapshot model, Func<RuleRun, RuleRun>? change = null)
    {
        var run = RuleEngine.Run(new RuleContext(model));
        return MetadataCoverage.From(change?.Invoke(run) ?? run);
    }

    private static RuleRun Ignoring(RuleRun run, string rule) => run with
    {
        Findings = run.Findings.Where(f => f.RuleId != rule).ToList(),
        Ignored = run.Findings.Where(f => f.RuleId == rule).Select(f => new IgnoredHit(f, new IgnoredFinding(rule, f.Target!, "motivo", DateTime.Now))).ToList(),
    };

    [Fact]
    public void Coverage_counts_what_has_a_useful_description()
    {
        var c = Coverage(Model)!;
        Assert.Equal("Com descrição: 1 de 2 medidas · 2 de 3 tabelas · 2 de 4 colunas", c.Text);
        Assert.True(c.HasPending);
    }

    [Fact]
    public void Ignored_is_not_described_and_is_said_apart()
    {
        var c = Coverage(Model, r => Ignoring(r, "DOC006"))!;
        Assert.Equal("Com descrição: 1 de 2 medidas · 2 de 3 tabelas · 2 de 4 colunas (2 sem descrição foram ignoradas)", c.Text);
        Assert.EndsWith("(1 sem descrição foi ignorada)", Coverage(Model, r => Ignoring(r, "DOC005"))!.Text);

        var only = Coverage(M.Model([M.Measure("a", "1", description: null)]), r => Ignoring(r, "DOC001"))!;
        Assert.False(only.HasPending); // nothing left to write
    }

    [Fact]
    public void A_type_with_nothing_to_describe_or_not_evaluated_is_left_out()
    {
        Assert.Equal("Com descrição: 2 de 2 tabelas · 2 de 2 colunas", Coverage(M.Model(extraVendas: [M.Col("vendas", "x")]))!.Text); // never "0 de 0 medidas"
        Assert.Equal("Com descrição: 0 de 1 medida", Coverage(new() { DatabaseName = "d", DatabaseId = "i", Tables = [new() { Name = "medidas", Measures = [M.Measure("a", "1", description: null)] }] })!.Text);
        Assert.Null(Coverage(new() { DatabaseName = "d", DatabaseId = "i", Tables = [] }));
        Assert.DoesNotContain("colunas", Coverage(Model, r => r with { Evaluated = r.Evaluated.Where(e => e.Id != "DOC006").ToList() })!.Text);
    }

    [Fact]
    public void Large_numbers_are_written_as_in_pt_br()
    {
        var columns = Enumerable.Range(1, 1500).Select(i => M.Col("grande", $"c{i}", description: null)).ToList();
        Assert.EndsWith("2 de 1.502 colunas", Coverage(M.Model(extraVendas: [M.Col("vendas", "x")], extraTables: [new() { Name = "grande", Description = "d", Columns = columns }]))!.Text);
    }

    [Fact]
    public void The_html_says_the_same_under_documentation_only()
    {
        var report = QualityReportBuilder.Build(Model, null, RuleEngine.Run(new RuleContext(Model)), 0, new ReportMetadata("x", DateTime.Now, "1"));

        var html = HtmlReportWriter.Write(report);

        var text = Coverage(Model)!.Text + ".";
        Assert.Equal(2, html.Split(text).Length); // once
        Assert.InRange(html.IndexOf(text, StringComparison.Ordinal), html.IndexOf("<span class=\"name\">Documentação", StringComparison.Ordinal), html.IndexOf("id=\"resumo\"", StringComparison.Ordinal));
    }

    private sealed class Files : IUserFiles
    {
        public string? Name { get; private set; }
        public string? Written { get; private set; }
        public Exception? Error { get; init; }
        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => Name = suggestedName;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content)
        {
            if (Error is not null) throw Error;
            Written = content;
            return Task.CompletedTask;
        }
    }

    private static UsageAnalysis Uses(params string[] columns) => UsageAnalyzer.Analyze(Model, [Report(columns)], []);

    private static ReportUsage Report(params string[] columns) =>
        new(@"C:\r\p.pbix", ReportFormat.PbixLegacy, DateTime.Now,
            [.. columns.Select(c => new FieldUse(new FieldRef("clientes", c, FieldKind.Column), new UsageLocation(UsageSource.Visual, "Home", "table")))]) { PageCount = 1, VisualCount = 1 };

    [Fact]
    public async Task The_list_starts_with_what_the_report_shows_and_the_csv_follows_it()
    {
        var files = new Files();
        var vm = new RulesViewModel(Model, _ => { }, files: files);
        await vm.RunAsync(null);
        vm.Select("DOC006");
        Assert.Equal(["clientes[cidade]", "clientes[uf]"], vm.SelectedObjects.Select(o => o.Name));
        Assert.All(vm.SelectedObjects, o => Assert.Null(o.InReportText)); // no report read: nothing is claimed

        await vm.RunAsync(Uses("uf"));
        vm.Select("DOC006");
        Assert.Equal(["clientes[uf]", "clientes[cidade]"], vm.SelectedObjects.Select(o => o.Name));
        Assert.Equal(["Usada no relatório", null], vm.SelectedObjects.Select(o => o.InReportText));
        Assert.Equal("clientes[uf], Coluna, usada no relatório", vm.SelectedObjects[0].AccessibleName);

        await vm.ExportDescriptionsCommand.ExecuteAsync(null);
        Assert.Equal("sem-descricao-colunas.csv", files.Name);
        Assert.Equal(
        [
            "Tabela;Nome;Tipo;O que falta;Descrição atual;Nova descrição;Usado nos relatórios lidos;Arquivo;Id",
            "clientes;uf;Coluna;Sem descrição.;;;Sim;;",
            "clientes;cidade;Coluna;A descrição só repete o nome da coluna.;Cidade;;Não;;",
        ], files.Written!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));

        vm.ObjectSearch = "cid";
        await vm.ExportDescriptionsCommand.ExecuteAsync(null);
        Assert.DoesNotContain(";uf;", files.Written);

        vm.Select("DOC005");
        Assert.Equal("Usada no relatório", Assert.Single(vm.SelectedObjects).InReportText); // one of its columns is
        await vm.ExportDescriptionsCommand.ExecuteAsync(null);
        Assert.Contains("clientes;clientes;Tabela;Sem descrição.;;;Sim", files.Written);
    }

    [Fact]
    public async Task With_a_report_that_could_not_be_read_not_used_is_not_claimed()
    {
        var files = new Files();
        var vm = new RulesViewModel(Model, _ => { }, files: files);
        await vm.RunAsync(UsageAnalyzer.Analyze(Model, [Report("uf")], [new ReportFailure("outro.pbix", "sumiu")]));
        vm.Select("DOC006");

        Assert.Equal([true, null], vm.SelectedObjects.Select(o => o.IsInReport));
        await vm.ExportDescriptionsCommand.ExecuteAsync(null);
        Assert.Contains(";Cidade;;;;" + Environment.NewLine, files.Written);
    }

    [Theory]
    [InlineData("=1+1; \"x\"\nfim", "\"'=1+1; \"\"x\"\"\nfim\"")]
    public async Task A_hostile_description_stays_text_in_the_csv(string description, string expected)
    {
        // Only the DAX of the measure is repeated, so it is listed with its description.
        var files = new Files();
        var vm = new RulesViewModel(M.Model([M.Measure("a", description, description: description)]), _ => { }, files: files);
        await vm.RunAsync(null);
        vm.Select("DOC001");
        await vm.ExportDescriptionsCommand.ExecuteAsync(null);
        Assert.Contains(expected, files.Written);
    }

    [Fact]
    public async Task The_card_does_not_repeat_the_missing_descriptions_in_its_list()
    {
        var model = new ModelViewModel(Model, new PowerBiInstance(1, "p", null), DateTime.Now, _ => { }, new Reports(), new Files());
        await model.AnalyzeAsync();
        Assert.NotEmpty(model.Rules.Items);
        Assert.DoesNotContain(model.Observations, o => o.RuleId is "DOC001" or "DOC005" or "DOC006");
        Assert.False(model.ShowNoProblems);
        Assert.Equal($"Ver as {model.Rules.All.Count} regras com achados", model.MoreRulesText);
    }

    [Fact]
    public async Task Only_rules_about_descriptions_are_exported_and_a_failure_is_told()
    {
        var model = M.Model([M.Measure("a", "1", format: null, description: null)]);
        var files = new Files { Error = new UnauthorizedAccessException("negado") };
        var vm = new RulesViewModel(model, _ => { }, files: files);
        await vm.RunAsync(null);

        vm.Select("DOC002");
        Assert.False(vm.SelectedRule!.IsAboutDescriptions);
        await vm.ExportDescriptionsCommand.ExecuteAsync(null);
        Assert.Null(files.Name);

        vm.Select("DOC001");
        await vm.ExportDescriptionsCommand.ExecuteAsync(null);
        Assert.Equal("Não foi possível salvar: negado", vm.ActionMessage);
    }

    [Fact]
    public async Task The_link_opens_documentation_on_the_first_missing_description()
    {
        var vm = new RulesViewModel(M.Model([M.Measure("a", "IFERROR ( 1, 0 )", format: null, description: null), M.Measure("b", "1", format: null)]), _ => { });
        await vm.RunAsync(null);
        vm.SearchText = "DAX003";

        vm.ShowMissingDescriptions();

        Assert.True(vm.OnlyDoc);
        Assert.Equal("", vm.SearchText);
        Assert.Equal("DOC001", vm.SelectedRule!.Id); // not DOC002, which comes first in the list
    }

    [Fact]
    public async Task The_card_has_the_coverage_only_under_documentation()
    {
        var rules = new RulesViewModel(Model, _ => { });
        var usage = new ModelViewModel(Model, new PowerBiInstance(1, "p", null), DateTime.Now, _ => { }, new Reports(), new Files()).Usage;
        var card = new QualityReportViewModel(Model, "p", DateTime.Now, rules, usage, null, null);
        await rules.RunAsync(null);

        var line = Assert.Single(card.Categories, c => c.Coverage is not null);
        Assert.Equal(("Documentação", Coverage(Model)!.Text, true), (line.Label, line.Coverage, line.HasMissingDescriptions));
    }

    private sealed class Reports : IReportService
    {
        public Task<ReportTarget> ResolveAsync(string path, string? own) => throw new NotSupportedException();
        public string? Locate(PowerBiInstance instance) => null;
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
