using PbiQuality.Analysis.Rules;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class RulesViewModelTests
{
    // DOC002 (Atenção, 2 medidas), DOC001 (Atenção, 1 medida), DAX003 (Atenção, 1 medida).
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
    public void Each_group_has_its_own_word_and_never_sugestao()
    {
        var words = Enum.GetValues<RuleGroup>().Select(RulesViewModel.Label).ToList();
        Assert.Equal(["Crítico", "Atenção", "Leve", "Melhoria"], words);
    }

    [Fact]
    public async Task Rules_are_grouped_by_severity_then_count()
    {
        var vm = await Loaded();

        Assert.False(vm.IsLoading);
        Assert.Equal(["DOC002", "DAX003", "DOC001"], vm.Items.Select(r => r.Id));
        Assert.Equal((0, 3, 0, 0), (vm.CriticalCount, vm.AttentionCount, vm.LightCount, vm.ImprovementCount));
        Assert.Equal(("3 atenção", "0 leves", "0 melhorias"), (vm.AttentionChip, vm.LightChip, vm.ImprovementChip));
        Assert.Equal("Atenção", vm.Items.Single(r => r.Id == "DOC001").GroupLabel);
        Assert.Equal(3, vm.ProblemCount);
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
        Assert.Equal(report.RulesNotApplicable, vm.NotApplicableCount);
        Assert.Equal(vm.EvaluatedCount, report.GoodPoints.Count + report.Problems.Count + report.Improvements.Count + report.RulesNotApplicable);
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
        Assert.Equal("1 regra não se aplica a este modelo", PbiQuality.Analysis.Report.Labels.NotApplicable(1));
        Assert.Equal("2 regras não se aplicam a este modelo", PbiQuality.Analysis.Report.Labels.NotApplicable(2));
    }

    [Fact]
    public void The_app_names_every_rule_with_the_same_word_as_the_html_report()
    {
        foreach (var r in RuleCatalog.All.Select(r => r.Info))
            Assert.Equal(PbiQuality.Analysis.Report.Labels.Group(r.Kind, r.Severity), RulesViewModel.Label(RulesViewModel.GroupOf(r)));
    }

    /// <summary>Finds one object, whatever the model: lets a test choose how many rules of each group have findings.</summary>
    private sealed class AlwaysHits(RuleInfo info) : Rule
    {
        public override RuleInfo Info { get; } = info;
        public override IEnumerable<Finding> Evaluate(RuleContext context) => [Hit(null, "x")];
    }

    private static async Task<RulesViewModel> WithHits(int each)
    {
        // The catalog may have a single rule of a group: copies with another id stand for more.
        IEnumerable<RuleInfo> Take(string prefix, Func<RuleInfo, bool> where) =>
            Enumerable.Range(0, each).Select(i => RuleCatalog.All.Select(r => r.Info).First(where) with { Id = $"{prefix}{i}" });
        var rules = Take("E", r => r is { Kind: FindingKind.Problem, Severity: Severity.Error })
            .Concat(Take("W", r => r is { Kind: FindingKind.Problem, Severity: Severity.Warning }))
            .Concat(Take("I", r => r is { Kind: FindingKind.Problem, Severity: Severity.Info }))
            .Concat(Take("M", r => r is { Kind: FindingKind.Improvement, NeedsReport: false }))
            .Select(i => (IRule)new AlwaysHits(i)).ToList();
        var vm = new RulesViewModel(Model, _ => { }, rules);
        await vm.RunAsync(null);
        return vm;
    }

    [Theory]
    [InlineData(1, "1 crítico", "1 atenção", "1 leve", "1 melhoria", "2 problemas", "1 ajuste leve")]
    [InlineData(2, "2 críticos", "2 atenção", "2 leves", "2 melhorias", "4 problemas", "2 ajustes leves")]
    public async Task Counters_and_subtitle_use_singular_and_plural(int each, string critical, string attention, string light, string improvement, string problems, string lightPhrase)
    {
        var vm = await WithHits(each);

        Assert.Equal((critical, attention, light, improvement), (vm.CriticalChip, vm.AttentionChip, vm.LightChip, vm.ImprovementChip));
        Assert.Contains($"{problems}, {lightPhrase} e {improvement}", vm.Subtitle); // problems = critical + attention
    }

    [Fact]
    public async Task Leve_and_melhoria_filter_on_their_own_and_together()
    {
        var vm = await WithHits(1);

        vm.OnlyLight = true;
        Assert.Equal([RuleGroup.Light], vm.Items.Select(r => r.Group).Distinct());
        vm.OnlyImprovement = true;
        Assert.Equal([RuleGroup.Light, RuleGroup.Improvement], vm.Items.Select(r => r.Group).Distinct());
        vm.ClearFiltersCommand.Execute(null);
        Assert.Equal(4, vm.Items.Count);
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
    public async Task A_result_that_cannot_be_shown_is_told_to_the_other_pages()
    {
        var vm = new RulesViewModel(Model, _ => { });
        var failed = 0;
        vm.ShowFailed += () => failed++;
        vm.Completed += _ => throw new InvalidOperationException("x");
        await vm.RunAsync(null);
        Assert.Equal((1, false), (failed, vm.IsLoading));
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

    [Fact]
    public async Task The_page_lists_rules_in_the_same_order_as_the_html_report()
    {
        var vm = await Loaded();
        var report = PbiQuality.Analysis.Report.QualityReportBuilder.Build(Model, null, vm.LastRun!, 0,
            new PbiQuality.Analysis.Report.ReportMetadata("m", new DateTime(2026, 12, 17), "1.0.0"));

        Assert.NotEmpty(vm.Items);
        Assert.Equal(report.Problems.Concat(report.Improvements).Select(s => s.Rule.Id), vm.Items.Select(r => r.Id));
    }

    [Fact]
    public async Task A_count_that_failed_is_explained_without_saying_the_rule_did_not_run()
    {
        var info = RuleFakes.CountedOnReportFields();
        var vm = new RulesViewModel(Model, _ => { }, [new RuleFakes.Silent(info)]);

        await vm.RunAsync(RuleFakes.BrokenUsage());

        Assert.Equal("Resultado parcial de algumas regras", vm.FailuresTitle);
        Assert.Equal(Wpf.Ui.Controls.InfoBarSeverity.Informational, vm.FailuresSeverity);
        Assert.Equal($"{info.Id} ({info.Plural}) não encontrou nada, mas não foi possível saber se havia o que examinar neste modelo. "
            + "Por isso ela não aparece entre as regras sem problema.", vm.FailuresText);
        Assert.Equal(1, vm.NotApplicableCount);
    }

    [Fact]
    public void Several_uncounted_rules_use_the_plural()
    {
        var text = RulesViewModel.UncountedText([new RuleFailure("DAX001", "a"), new RuleFailure("ZZZ", "b")]);

        Assert.StartsWith("DAX001 (", text);
        Assert.Contains(", ZZZ não encontraram nada", text);
        Assert.EndsWith("Por isso elas não aparecem entre as regras sem problema.", text);
    }

    [Fact]
    public async Task A_failed_rule_keeps_the_warning_and_the_partial_result_goes_on_its_own_line()
    {
        var info = RuleFakes.CountedOnReportFields();
        var vm = new RulesViewModel(Model, _ => { }, [new RuleFakes.Silent(info), new Broken()]);

        await vm.RunAsync(RuleFakes.BrokenUsage());

        Assert.Equal("Algumas regras não foram avaliadas", vm.FailuresTitle);
        Assert.Equal(Wpf.Ui.Controls.InfoBarSeverity.Warning, vm.FailuresSeverity);
        var lines = vm.FailuresText!.Split(Environment.NewLine);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Não foi possível avaliar: BRK.", lines[0]);
        Assert.StartsWith($"{info.Id} (", lines[1]);
    }

    [Fact]
    public async Task Without_failures_the_warning_is_hidden()
    {
        var vm = await Loaded();
        Assert.Null(vm.FailuresText);
        Assert.Equal(Wpf.Ui.Controls.InfoBarSeverity.Warning, vm.FailuresSeverity);
    }

    private sealed class Broken : PbiQuality.Analysis.Rules.Rule
    {
        public override RuleInfo Info { get; } = RuleCatalog.All[0].Info with { Id = "BRK" };
        public override IEnumerable<Finding> Evaluate(RuleContext context) => throw new InvalidOperationException("x");
    }

    [Fact]
    public async Task Only_the_rules_this_tool_can_fix_offer_it()
    {
        var vm = await Loaded();
        var asked = new List<DetailsFilter>();
        vm.FixRequested += asked.Add;

        foreach (var id in new[] { "DOC002", "DOC001", "DAX003" })
        {
            vm.SelectedRule = vm.Items.Single(r => r.Id == id);
            vm.FixHereCommand.Execute(null);
        }

        Assert.Equal([DetailsFilter.WithoutFormat, DetailsFilter.WithoutDescription], asked);
        Assert.Equal(["Definir formatos", "Escrever descrições"], new[] { "DOC002", "DOC001" }.Select(id => vm.Items.Single(r => r.Id == id).FixHereText));
        Assert.False(vm.Items.Single(r => r.Id == "DAX003").CanFixHere);
        Assert.Contains("Power BI Desktop", vm.Items.Single(r => r.Id == "DAX003").FixNote);
    }
}
