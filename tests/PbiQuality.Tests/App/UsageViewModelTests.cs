using System.IO;
using PbiQuality.Analysis.Overview;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.App;

public class UsageViewModelTests
{
    private static readonly ModelSnapshot Model = new()
    {
        DatabaseName = "db",
        DatabaseId = "id",
        Tables =
        [
            new() { Name = "vendas", Columns = [new() { Table = "vendas", Name = "valor", DataType = "Double" }, new() { Table = "vendas", Name = "obs; nota", DataType = "String", IsHidden = true }] },
            new() { Name = "medidas", Measures = [new() { Table = "medidas", Name = "Total", Expression = "SUM ( vendas[valor] )" }, new() { Table = "medidas", Name = "Velha", Expression = "1" }] },
        ],
    };

    private sealed class Throwing(Exception ex) : IReportService
    {
        public string? Locate(PowerBiInstance instance) => "x.pbix";
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) => Task.FromException<ReportUsage>(ex);
    }

    [Fact]
    public async Task Unexpected_exception_becomes_an_error_state()
    {
        var vm = new UsageViewModel(Model, new Throwing(new ArgumentException("caminho")), new FakeFiles(), _ => { });

        await vm.LoadAsync("x.pbix");

        Assert.True(vm.IsError);
        Assert.Equal("Não foi possível ler o relatório", vm.ProblemTitle);
    }

    [Fact]
    public async Task The_line_under_the_name_is_the_table_except_for_a_table()
    {
        var nothingUsed = new ReportUsage("x.pbix", ReportFormat.PbixLegacy, DateTime.Now, []) { VisualCount = 1 };
        var vm = new UsageViewModel(Model, new FakeReports(nothingUsed), new FakeFiles(), _ => { });

        await vm.LoadAsync("x.pbix");

        Assert.Equal("medidas", vm.Items.First(i => i.Name == "Velha").TableLine);
        Assert.All(vm.Items.Where(i => i.Type == "Tabela"), i => Assert.Equal("", i.TableLine));
        Assert.Contains(vm.Items, i => i.Type == "Tabela");
        Assert.Equal("Velha, Medida da tabela medidas, Sem uso", vm.Items.First(i => i.Name == "Velha").ToString());
    }

    [Fact]
    public async Task Only_the_load_that_owns_the_page_reports_success()
    {
        var first = new TaskCompletionSource<ReportUsage>();
        var vm = new UsageViewModel(Model, new Held(first.Task), new FakeFiles(), _ => { });

        var older = vm.LoadAsync("lento.pbix");
        Assert.True(await vm.LoadAsync("novo.pbix"));
        first.SetResult(new ReportUsage("lento.pbix", ReportFormat.PbixLegacy, DateTime.Now, []));

        Assert.False(await older);
        Assert.Equal("novo.pbix", vm.Analysis!.Report.Path);
    }

    private sealed class Held(Task<ReportUsage> slow) : IReportService
    {
        public string? Locate(PowerBiInstance instance) => null;
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) =>
            path == "lento.pbix" ? slow : Task.FromResult(new ReportUsage(path, ReportFormat.PbixLegacy, DateTime.Now, []));
    }

    [Fact]
    public async Task Report_with_only_unreadable_parts_is_an_error_not_a_list_of_everything()
    {
        var broken = new ReportUsage("x.pbix", ReportFormat.PbixLegacy, DateTime.Now, []) { VisualCount = 3, UnreadableParts = 3 };
        var vm = new UsageViewModel(Model, new FakeReports(broken), new FakeFiles(), _ => { });

        await vm.LoadAsync("x.pbix");

        Assert.True(vm.IsError);
        Assert.Empty(vm.Items);
    }

    [Fact]
    public async Task Partially_unreadable_report_shows_a_warning()
    {
        var partial = UsesTotal() with { };
        var vm = new UsageViewModel(Model, new FakeReports(partial with { UnreadableParts = 1 }), new FakeFiles(), _ => { });

        await vm.LoadAsync("x.pbix");

        Assert.Contains("1 parte do relatório não pôde ser lida", vm.WarningText);
    }

    private sealed class FakeReports(ReportUsage? usage) : IReportService
    {
        public string? Locate(PowerBiInstance instance) => usage is null ? null : "x.pbix";
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) =>
            usage is null ? Task.FromException<ReportUsage>(new FileNotFoundException("sumiu")) : Task.FromResult(usage);
    }

    private sealed class FakeFiles : IUserFiles
    {
        public string? Written { get; private set; }
        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => "saida.csv";
        public Task WriteTextAsync(string path, string content) { Written = content; return Task.CompletedTask; }
    }

    private static ReportUsage UsesTotal() => new("C:\\r\\projeto.pbix", ReportFormat.PbixLegacy, new DateTime(2026, 12, 15, 21, 40, 0),
        [new FieldUse(new FieldRef("medidas", "Total", FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Home", "card"))]) { PageCount = 1, VisualCount = 1 };

    [Fact]
    public async Task Unknown_report_lists_nothing()
    {
        var vm = new UsageViewModel(Model, new FakeReports(null), new FakeFiles(), _ => { });

        await vm.LoadAsync(null);

        Assert.True(vm.IsNotFound);
        Assert.Empty(vm.Items);
    }

    [Fact]
    public async Task Unreadable_report_is_an_error_state_not_a_crash()
    {
        var vm = new UsageViewModel(Model, new FakeReports(null), new FakeFiles(), _ => { });

        await vm.LoadAsync("x.pbix");

        Assert.True(vm.IsError);
        Assert.Contains("sumiu", vm.ErrorMessage);
    }

    [Fact]
    public async Task Ready_lists_unused_and_filters_hidden_and_type()
    {
        var vm = new UsageViewModel(Model, new FakeReports(UsesTotal()), new FakeFiles(), _ => { });

        await vm.LoadAsync("x.pbix");

        Assert.Equal(["obs; nota", "Velha"], vm.Items.Select(i => i.Name));
        Assert.Equal("1 coluna e 1 medida", vm.Summary);
        Assert.StartsWith("Lido de projeto.pbix · salvo em 15/12/2026", vm.ReportInfo);

        vm.IncludeHidden = false;
        Assert.Equal(["Velha"], vm.Items.Select(i => i.Name));

        vm.IncludeHidden = true;
        vm.OnlyColumns = true;
        Assert.Equal(["obs; nota"], vm.Items.Select(i => i.Name));
    }

    [Fact]
    public async Task Csv_is_semicolon_separated_and_quotes_values_with_separators()
    {
        var files = new FakeFiles();
        var vm = new UsageViewModel(Model, new FakeReports(UsesTotal()), files, _ => { });
        await vm.LoadAsync("x.pbix");

        await vm.ExportCsvCommand.ExecuteAsync(null);

        var lines = files.Written!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Tipo;Tabela;Nome;Oculto;Situação;Motivo;Usado por", lines[0]);
        Assert.StartsWith("Coluna;vendas;\"obs; nota\";Sim;Sem uso;", lines[1]);
        Assert.Equal("Exportado para saida.csv.", vm.ActionMessage);
    }

    [Fact]
    public void Csv_keeps_formula_like_names_as_text()
    {
        var usage = new PbiQuality.Analysis.Usage.ObjectUsage(
            new ObjectRef("Measure", "medidas", "=HYPERLINK(\"x\")"), PbiQuality.Analysis.Usage.UsageStatus.Unused, false, [], [], "-motivo");

        var line = UsageViewModel.ToCsv([new UnusedItem(usage)]).Split(Environment.NewLine)[1];

        Assert.Equal("Medida;medidas;\"'=HYPERLINK(\"\"x\"\")\";Não;Sem uso;'-motivo;", line);
    }

    [Fact]
    public async Task Report_usage_reruns_the_rules_and_measures_get_locations()
    {
        var instance = new PowerBiInstance(1, "projeto", null);
        var model = new ModelViewModel(Model, instance, DateTime.Now, _ => { }, new FakeReports(UsesTotal()), new FakeFiles());

        await model.AnalyzeAsync();
        Assert.True(model.Rules.ReportRulesPending);
        Assert.DoesNotContain(model.Rules.All, r => r.Id.StartsWith("USO", StringComparison.Ordinal));

        await model.Usage.LoadAsync("x.pbix");
        await model.AnalyzeAsync(); // the run started by the report is not awaited by LoadAsync

        Assert.False(model.Rules.ReportRulesPending);
        var unused = model.Rules.All.Single(r => r.Id == "USO002");
        Assert.Equal("1 medida não usada neste relatório", unused.Title);
        Assert.Contains(model.Observations, o => o.RuleId is not null);

        model.Measures.SelectedMeasure = model.Measures.Measures.Single(m => m.Name == "Velha");
        Assert.Contains(model.Measures.SelectedFindings, f => f.RuleId == "USO002");

        model.Measures.SelectedMeasure = model.Measures.Measures.Single(m => m.Name == "Total");
        Assert.Equal(["Home › card"], model.Measures.SelectedReportUse);
    }

    [Fact]
    public async Task Unreadable_report_adds_a_note_to_the_overview()
    {
        var model = new ModelViewModel(Model, new PowerBiInstance(1, "projeto", null), DateTime.Now, _ => { },
            new Throwing(new IOException("bloqueado")), new FakeFiles());

        await model.AnalyzeAsync();
        await model.Usage.LoadAsync("x.pbix");

        var note = model.Observations.Last();
        Assert.Equal((ObservationArea.Usage, "Uso nos visuais não verificado"), (note.Area, note.Title));
    }
}
