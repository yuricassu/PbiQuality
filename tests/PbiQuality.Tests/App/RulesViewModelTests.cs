using PbiQuality.App.ViewModels;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class RulesViewModelTests
{
    // DOC002 (Atenção, 2 medidas), DOC001 (Sugestão), DAX003 (Atenção, 1 medida).
    private static readonly PbiQuality.Core.Model.ModelSnapshot Model = M.Model(
    [
        M.Measure("a", "IFERROR ( 1, 0 )", format: null, description: null),
        M.Measure("b", "1", format: null),
    ]);

    private static async Task<RulesViewModel> Loaded()
    {
        var vm = new RulesViewModel(Model, _ => { });
        await vm.RunAsync(null);
        return vm;
    }

    [Fact]
    public async Task Rules_are_grouped_by_severity_then_count()
    {
        var vm = await Loaded();

        Assert.False(vm.IsLoading);
        Assert.Equal(["DOC002", "DAX003", "DOC001"], vm.Items.Select(r => r.Id));
        Assert.Equal((0, 2, 1), (vm.CriticalCount, vm.AttentionCount, vm.SuggestionCount));
        Assert.Equal(2, vm.ProblemCount);
        Assert.Equal("DOC002", vm.SelectedRule!.Id);
        Assert.Equal(["a", "b"], vm.SelectedObjects.Select(o => o.Name.Trim('[', ']')));
    }

    [Fact]
    public async Task Filters_combine_severity_category_and_search()
    {
        var vm = await Loaded();

        vm.OnlyAttention = true;
        vm.OnlyDax = true;
        Assert.Equal(["DAX003"], vm.Items.Select(r => r.Id));

        vm.SearchText = "nada disso";
        Assert.True(vm.NoResults);

        vm.ClearFiltersCommand.Execute(null);
        Assert.Equal(3, vm.Items.Count);
    }

    [Fact]
    public async Task Search_finds_rules_by_affected_object()
    {
        var vm = await Loaded();

        vm.SearchText = "IFERROR";

        Assert.Equal(["DAX003"], vm.Items.Select(r => r.Id));
    }

    [Fact]
    public async Task Selecting_a_hidden_rule_clears_the_filters()
    {
        var vm = await Loaded();
        vm.OnlyDax = true;

        vm.Select("DOC001");

        Assert.False(vm.OnlyDax);
        Assert.Equal("DOC001", vm.SelectedRule!.Id);
    }

    [Fact]
    public async Task Rules_without_findings_go_to_the_ok_group()
    {
        var vm = await Loaded();

        Assert.Contains("Todos os relacionamentos filtram em uma direção", vm.OkRules);
        Assert.Equal(vm.Items.Count + vm.OkCount + vm.NotApplicableCount, vm.EvaluatedCount);
        Assert.Equal(vm.LastRun!.Evaluated.Count, vm.EvaluatedCount);
        Assert.True(vm.ReportRulesPending);
    }

    [Fact]
    public async Task Rules_with_nothing_to_evaluate_are_not_praised_and_are_counted_in_one_line()
    {
        // Measures "IFERROR ( 1, 0 )" and "1": no time intelligence, no CALCULATE, no inactive relationship, no big table.
        var vm = await Loaded();

        Assert.DoesNotContain("A inteligência de tempo usa uma tabela de datas válida", vm.OkRules);
        Assert.DoesNotContain("Todo relacionamento inativo é usado por alguma medida", vm.OkRules);
        Assert.DoesNotContain("Tabelas com muitas medidas estão organizadas em pastas", vm.OkRules);
        Assert.True(vm.HasNotApplicable);
        Assert.False(vm.ShowNotApplicableOnly); // the line goes in the header of the group
        Assert.Equal($"{vm.NotApplicableCount} regras não se aplicam a este modelo", vm.NotApplicableText);
        Assert.Equal($"{vm.OkHeader}. {vm.NotApplicableText}", vm.OkGroupAccessibleName);
    }

    [Fact]
    public async Task The_page_shows_the_same_good_points_as_the_html_report()
    {
        var vm = await Loaded();

        var report = PbiQuality.Analysis.Report.QualityReportBuilder.Build(Model, vm.LastRunUsage, vm.LastRun!, 0,
            new PbiQuality.Analysis.Report.ReportMetadata("x", DateTime.Now, "1.0.0"));

        Assert.Equal(report.GoodPoints, vm.OkRules);
    }

    [Fact]
    public async Task Without_any_rule_to_praise_only_the_not_applicable_line_shows()
    {
        var empty = new PbiQuality.Core.Model.ModelSnapshot { DatabaseName = "db", DatabaseId = "id" };
        var vm = new RulesViewModel(empty, _ => { });
        await vm.RunAsync(null);

        Assert.False(vm.HasOk);              // no empty group with a check icon
        Assert.True(vm.ShowNotApplicableOnly);
        Assert.Equal(vm.EvaluatedCount, vm.NotApplicableCount);
    }

    [Fact]
    public void One_rule_that_does_not_apply_reads_in_the_singular()
    {
        Assert.Equal("1 regra não se aplica a este modelo", RulesViewModel.NotApplicableLabel(1));
        Assert.Equal("2 regras não se aplicam a este modelo", RulesViewModel.NotApplicableLabel(2));
    }

    [Fact]
    public async Task Without_findings_the_page_does_not_praise_a_model_where_no_rule_applies()
    {
        var empty = new PbiQuality.Core.Model.ModelSnapshot { DatabaseName = "db", DatabaseId = "id" };
        var vm = new RulesViewModel(empty, _ => { });
        await vm.RunAsync(null);
        Assert.Equal("Nenhuma regra se aplica a este modelo.", vm.NoFindingsText);

        var clean = new RulesViewModel(M.Model([M.Measure("total", "SUM ( vendas[valor] )")]), _ => { });
        await clean.RunAsync(null);
        Assert.True(clean.NoFindings);
        Assert.Equal($"Nenhum problema encontrado nas {clean.EvaluatedCount} regras.", clean.NoFindingsText);
    }

    [Fact]
    public async Task Copy_failure_is_reported_not_thrown()
    {
        var vm = new RulesViewModel(Model, _ => throw new System.Runtime.InteropServices.ExternalException("ocupado"));
        await vm.RunAsync(null);

        vm.CopyReferencesCommand.Execute(null);

        Assert.Equal("Não foi possível copiar. Tente de novo.", vm.ActionMessage);
    }

    /// <summary>Holds the first run inside the engine until released; later runs pass straight through.</summary>
    private sealed class Gate : PbiQuality.Analysis.Rules.Rule
    {
        private int _calls;
        public readonly ManualResetEventSlim Release = new();
        public readonly ManualResetEventSlim FirstEntered = new();

        public override PbiQuality.Analysis.Rules.RuleInfo Info { get; } = new("TST001", "TST", PbiQuality.Core.Severity.Info, "x", "x", "ok", "w", "f");

        public override IEnumerable<PbiQuality.Core.Finding> Evaluate(PbiQuality.Analysis.Rules.RuleContext context)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstEntered.Set();
                Release.Wait(TimeSpan.FromSeconds(10));
            }
            return [];
        }
    }

    [Fact]
    public async Task Only_the_newest_run_is_shown_and_same_input_is_not_run_twice()
    {
        var gate = new Gate();
        var vm = new RulesViewModel(Model, _ => { }, [gate]);
        var completed = 0;
        vm.Completed += _ => Interlocked.Increment(ref completed);
        var usage = PbiQuality.Analysis.Usage.UsageAnalyzer.Analyze(Model,
            new PbiQuality.ReportLayout.ReportUsage("x.pbix", PbiQuality.ReportLayout.ReportFormat.PbixLegacy, DateTime.Now, []));

        var first = vm.RunAsync(null);
        Assert.Same(first, vm.RunAsync(null));      // same input: same run
        Assert.True(gate.FirstEntered.Wait(TimeSpan.FromSeconds(10)));

        await vm.RunAsync(usage);                    // newer run finishes while the first is held
        Assert.Equal(1, completed);

        gate.Release.Set();
        await first;                                 // the older run ends and is discarded

        Assert.Equal(1, completed);
        Assert.False(vm.ReportRulesPending);
    }
}
