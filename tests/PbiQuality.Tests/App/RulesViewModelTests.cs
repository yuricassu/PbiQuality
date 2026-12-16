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

        Assert.Contains(vm.OkRules, ok => ok.Contains("relacionamento", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(vm.Items.Count + vm.OkCount, vm.EvaluatedCount);
        Assert.True(vm.ReportRulesPending);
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
