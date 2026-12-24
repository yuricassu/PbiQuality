using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Rules;

public class DuplicateMeasuresTests
{
    private static IReadOnlyList<Finding> Run(params MeasureSnapshot[] measures) =>
        M.Run(new DuplicateMeasures(), M.Model([M.Measure("base", "COUNTROWS ( produto )"), .. measures], extraVendas: [M.Col("vendas", "preço")]));

    [Fact]
    public void DAX011_one_finding_per_group()
    {
        var f = Assert.Single(Run(
            M.Measure("c", "SUM ( vendas[preço] )", hidden: true),
            M.Measure("a", "sum(Vendas[Preço]) -- cópia"),
            M.Measure("b", "SUM (\n    'vendas'[preço]\n)"),
            M.Measure("outra", "AVERAGE ( vendas[preço] )")));

        Assert.Equal(new ObjectRef("Measure", "medidas", "a"), f.Target);
        Assert.Equal(["[a]", "[b]", "[c]"], f.Members);
        Assert.Equal("sum ( Vendas[Preço] )", f.Detail);
        Assert.Contains("Vendas[Preço]", f.Dax);
        Assert.Equal(FindingKind.Improvement, f.Kind);
    }

    [Theory]
    [InlineData("[base]")] // it already points to the other one
    [InlineData("medidas[base]")]
    [InlineData("1")]
    [InlineData("BLANK ()")]
    [InlineData("\"SUM ( vendas[preço] )\"")]
    [InlineData("SUMX ( vendas, [preço] )")] // a column without its table
    [InlineData("SUM ( vendas[preço]")] // does not parse
    [InlineData("")]
    public void DAX011_does_not_fire_for(string dax) => Assert.Empty(Run(M.Measure("a", dax), M.Measure("b", dax)));

    [Theory]
    [InlineData("COUNTROWS ( vendas )")]
    [InlineData("[base] + 1")]
    [InlineData("-[base]")]
    [InlineData("SUMX ( ADDCOLUMNS ( vendas, \"@x\", vendas[preço] ), [@x] )")] // virtual column: means the same in both
    public void DAX011_also_fires_for(string dax) => Assert.Single(Run(M.Measure("a", dax), M.Measure("b", dax)));

    [Fact]
    public void DAX011_what_makes_two_measures_different()
    {
        const string dax = "SUM ( vendas[preço] )";
        var a = M.Measure("a", dax);
        Assert.Empty(Run(a, M.Measure("b", dax, format: "0.0%")));
        Assert.Empty(Run(a, a with { Name = "b", FormatStringExpression = "\"0\"" }));
        Assert.Empty(Run(a, a with { Name = "b", DetailRowsExpression = "vendas" }));
        Assert.Empty(Run(a, a with { Name = "b", KpiTargetExpression = "[base]" }));
        Assert.Empty(Run(a with { ErrorMessage = "x" }, M.Measure("b", dax)));
        Assert.Empty(Run(M.Measure("a", "IF ( [base] > 1, \"Alto\" )"), M.Measure("b", "IF ( [base] > 1, \"alto\" )"))); // what is shown differs
    }

    [Fact]
    public void DAX011_ignores_calculation_items()
    {
        CalculationItemSnapshot Item(string name) => new() { Table = "Tempo", Name = name, Expression = "CALCULATE ( SELECTEDMEASURE (), vendas[qtd] > 1 )" };
        var model = M.Model(extraTables: [new TableSnapshot { Name = "Tempo", Kind = TableKind.CalculationGroup, CalculationItems = [Item("x"), Item("y")] }]);
        Assert.Empty(M.Run(new DuplicateMeasures(), model));
    }

    [Fact]
    public void DAX011_cuts_a_long_formula_in_the_row_only()
    {
        var dax = "SUM ( vendas[preço] )" + string.Concat(Enumerable.Repeat(" + SUM ( vendas[preço] )", 20));
        var f = Assert.Single(Run(M.Measure("a", dax), M.Measure("b", dax)));
        Assert.EndsWith("…", f.Detail);
        Assert.True(f.Detail.Length <= 101);
        Assert.DoesNotContain("…", f.Dax);
    }

    [Fact]
    public void An_ignored_group_comes_back_when_another_measure_joins()
    {
        const string dax = "SUM ( vendas[preço] )";
        ModelSnapshot Model(params string[] names) => M.Model(names.Select(n => M.Measure(n, dax)).ToList(), extraVendas: [M.Col("vendas", "preço")]);
        static RuleRun Apply(ModelSnapshot model, IReadOnlyList<IgnoredFinding> list)
        {
            var context = new RuleContext(model);
            return IgnoreFilter.Apply(RuleEngine.Run(context, [new DuplicateMeasures()]), context, list);
        }

        var context = new RuleContext(Model("a", "b"));
        var list = IgnoreFilter.Create(new DuplicateMeasures().Evaluate(context), context, "De propósito", DateTime.Now);

        Assert.Empty(Apply(Model("a", "b"), list).Findings);
        Assert.Single(Apply(Model("a", "b", "c"), list).Reopened);
        Assert.Equal("[a], [b]", new IgnoredRow(list[0], IgnoredState.Active).Name);
    }

    [Fact]
    public void An_ignored_group_is_recognized_when_its_first_measure_changes()
    {
        ModelSnapshot Model(string a, params string[] others) => M.Model(
            [M.Measure("base", "COUNTROWS ( produto )"), M.Measure("b", a), .. others.Select(n => M.Measure(n, "SUM ( vendas[preço] )"))], extraVendas: [M.Col("vendas", "preço")]);
        static RuleRun Apply(ModelSnapshot model, IReadOnlyList<IgnoredFinding> list)
        {
            var context = new RuleContext(model);
            return IgnoreFilter.Apply(RuleEngine.Run(context, [new DuplicateMeasures()]), context, list);
        }

        // The first one is written in another way: the signature does not depend on which one gives the name.
        var before = new RuleContext(Model("sum('vendas'[preço])", "c", "d"));
        var list = IgnoreFilter.Create(new DuplicateMeasures().Evaluate(before), before, "De propósito", DateTime.Now);

        var pointed = Apply(Model("[c]", "c", "d"), list); // the fix the rule suggests, in the first one
        Assert.Empty(pointed.Findings);
        Assert.Single(pointed.Ignored);
        Assert.Empty(pointed.NoLongerFound);

        var joined = Apply(Model("sum('vendas'[preço])", "a", "c", "d"), list); // a copy that comes first
        Assert.Equal("De propósito", Assert.Single(joined.Reopened).Entry.Reason);

        Assert.Empty(Apply(Model("[c]", "x", "y"), list).Reopened); // the same DAX, but none of the accepted measures
    }

    [Fact]
    public void The_score_does_not_change()
    {
        var model = M.Model([M.Measure("a", "SUM ( vendas[preço] )"), M.Measure("b", "SUM ( vendas[preço] )")], extraVendas: [M.Col("vendas", "preço")]);
        var with = RuleEngine.Run(new RuleContext(model));
        var without = RuleEngine.Run(new RuleContext(model), RuleCatalog.All.Where(r => r.Info.Id != "DAX011"));
        Assert.Contains(with.Findings, f => f.RuleId == "DAX011");
        Assert.Equal(PbiQuality.Analysis.Scoring.ScoreCalculator.Calculate(without, model, null).Overall, PbiQuality.Analysis.Scoring.ScoreCalculator.Calculate(with, model, null).Overall);
    }

    private static readonly ModelSnapshot TwoGroups = M.Model(
        [
            M.Measure("a", "SUM ( vendas[preço] )"), M.Measure("b", "SUM ( vendas[preço] )"), M.Measure("usa", "[b] * 2"),
            M.Measure("c", "MAX ( vendas[preço] )"), M.Measure("d", "MAX ( vendas[preço] )"),
        ],
        extraVendas: [M.Col("vendas", "preço")]);

    [Fact]
    public async Task The_page_shows_the_formula_and_where_each_measure_is()
    {
        string? copied = null;
        var vm = new RulesViewModel(TwoGroups, t => copied = t, [new DuplicateMeasures()]);
        var report = new ReportUsage("r.pbix", ReportFormat.PbixPbir, DateTime.Now,
            [new FieldUse(new FieldRef("medidas", "a", FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Home", "Cartão"))]);
        await vm.RunAsync(PbiQuality.Analysis.Usage.UsageAnalyzer.Analyze(TwoGroups, report));

        Assert.Equal("2 grupos de medidas com o mesmo DAX", vm.SelectedRule!.Title);
        Assert.Null(vm.OpenGroup);
        Assert.StartsWith("Selecione um grupo", vm.OpenHint);

        var row = vm.SelectedObjects.Single(o => o.Name == "[a], [b]");
        vm.SetSelection([row]);
        Assert.Same(row, vm.OpenGroup);
        Assert.Null(vm.OpenHint);
        Assert.Equal(["medidas · aparece em 1 lugar dos relatórios", "medidas · usada por 1 outro cálculo"], row.GroupMembers.Select(m => m.Caption));
        Assert.StartsWith("[a], [b], 2 medidas", row.AccessibleName);
        Assert.Equal(("2 medidas: [a], [b]", ""), (row.Title, row.TypeText));
        Assert.StartsWith("Vale para o grupo", vm.IgnoreScopeText);
        Assert.DoesNotContain("grupo", vm.KeptWhereText);

        vm.CopyGroupDaxCommand.Execute(null);
        Assert.Equal("SUM ( vendas[preço] )", copied);
        vm.CopyReferencesCommand.Execute(null);
        Assert.Equal("[a]" + Environment.NewLine + "[b]", copied); // only what is selected
        vm.SetSelection([]);
        vm.CopyReferencesCommand.Execute(null);
        Assert.Equal(["[a]", "[b]", "[c]", "[d]"], copied!.Split(Environment.NewLine).Order());
        Assert.Equal("4 referências copiadas.", vm.ActionMessage);
    }

    [Fact]
    public async Task The_measures_in_use_come_first()
    {
        const string dax = "COUNTROWS ( vendas )";
        var model = M.Model([M.Measure("a", dax), M.Measure("b", dax), M.Measure("c", dax), M.Measure("usa", "[b] * 2")]);
        var vm = new RulesViewModel(model, _ => { }, [new DuplicateMeasures()]);
        await vm.RunAsync(PbiQuality.Analysis.Usage.UsageAnalyzer.Analyze(model, new ReportUsage("r.pbix", ReportFormat.PbixPbir, DateTime.Now,
            [new FieldUse(new FieldRef("medidas", "c", FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Home", "Cartão"))])));
        Assert.Equal(["[c]", "[b]", "[a]"], vm.OpenGroup!.GroupMembers.Select(m => m.Name));
        Assert.Equal(["[a]", "[b]", "[c]"], vm.OpenGroup.Finding.Members); // what is ignored does not depend on the use
    }

    [Fact]
    public async Task A_single_group_is_open_without_a_click()
    {
        var vm = new RulesViewModel(M.Model([M.Measure("a", "COUNTROWS ( vendas )"), M.Measure("b", "COUNTROWS ( vendas )")]), _ => { }, [new DuplicateMeasures()]);
        await vm.RunAsync(null);
        Assert.Equal(["medidas", "medidas"], vm.OpenGroup!.GroupMembers.Select(m => m.Caption)); // no report was read
    }

    [Fact]
    public void A_group_is_not_the_only_kind_of_finding_with_members()
    {
        Assert.False(Observations.IsGroup(new ObjectRef("Table", null, "vendas"), ["[a]"]));
        Assert.Equal("vendas", Observations.Display(new ObjectRef("Table", null, "vendas"), ["[a]"]));
    }
}
