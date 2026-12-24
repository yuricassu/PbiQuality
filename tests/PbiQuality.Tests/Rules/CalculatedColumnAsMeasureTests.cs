using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.App;

namespace PbiQuality.Tests.Rules;

public class CalculatedColumnAsMeasureTests
{
    private static readonly StorageSnapshot Big = Rows(2_000_000);

    private static StorageSnapshot Rows(long rows) => new([new TableSize("vendas", rows, 1), new TableSize("produto", 10, 1)], []);

    private static ColumnSnapshot Total(string dax = "vendas[valor] * vendas[qtd]") =>
        M.Col("vendas", "total") with { Kind = ColumnKind.Calculated, Expression = dax };

    private static readonly MeasureSnapshot Sum = M.Measure("soma", "SUM ( vendas[total] )");

    private static ModelSnapshot Model(ColumnSnapshot column, params MeasureSnapshot[] measures) => M.Model(measures, extraVendas: [column]);

    private static UsageAnalysis Usage(ModelSnapshot model, params FieldUse[] uses) => UsageAnalyzer.Analyze(model,
        new ReportUsage("r.pbix", ReportFormat.PbixPbir, DateTime.Now, [new(new("medidas", "soma", FieldKind.Measure), new(UsageSource.Visual, "Home", "Cartão")), .. uses]));

    private static IReadOnlyList<Finding> Run(ModelSnapshot model, StorageSnapshot? storage = null, UsageAnalysis? usage = null) =>
        RuleEngine.Run(new RuleContext(model, usage ?? Usage(model)).WithStorage(storage ?? Big), [new CalculatedColumnAsMeasure()]) is { Failures.Count: 0 } run
            ? run.Findings : throw new InvalidOperationException("The rule failed.");

    [Fact]
    public void MOD011_fires_for_a_column_that_is_only_summed()
    {
        var f = Assert.Single(Run(Model(Total(), Sum, M.Measure("média", "DIVIDE ( SUM ( 'Vendas'[Total] ), COUNTROWS ( vendas ) )"))));
        Assert.Equal(new ObjectRef("Column", "vendas", "total"), f.Target);
        Assert.Equal("Tabela com 2.000.000 linhas. Somada em [média], [soma].", f.Detail);
        Assert.Equal(FindingKind.Improvement, f.Kind);
    }

    [Theory]
    [InlineData("[valor] * 2")]
    [InlineData("IF ( vendas[qtd] > 0, DIVIDE ( vendas[valor], vendas[qtd] ), 0 )")]
    [InlineData("ROUND ( vendas[valor] * -1.5, 2 ) // RELATED ( produto[nome] )")]
    public void MOD011_accepts_a_formula_with_the_own_row(string dax) => Assert.Single(Run(Model(Total(dax), Sum)));

    [Theory]
    [InlineData("RELATED ( produto[id] ) * vendas[qtd]")]
    [InlineData("SUM ( vendas[valor] )")]
    [InlineData("CALCULATE ( SUM ( vendas[valor] ) )")]
    [InlineData("[outra] * vendas[qtd]")] // a measure: context transition
    [InlineData("VAR x = vendas[valor] RETURN x")]
    [InlineData("vendas[qtd] * RAND ()")]
    [InlineData("1")]
    [InlineData("vendas[valor] * (")]
    [InlineData("vendas[apagada] * 2")]
    public void MOD011_does_not_fire_for_another_formula(string dax) => Assert.Empty(Run(Model(Total(dax), Sum, M.Measure("outra", "1"))));

    [Theory]
    [InlineData("AVERAGE ( vendas[total] )")]
    [InlineData("SUMX ( vendas, vendas[total] )")]
    [InlineData("CALCULATE ( SUM ( vendas[total] ), vendas[total] > 10 )")]
    [InlineData("SUM ( vendas[total] ) + SUMX ( vendas, [total] )")]
    [InlineData("SUM ( vendas[total]")]
    public void MOD011_does_not_fire_when_a_measure_reads_it_in_another_way(string dax) => Assert.Empty(Run(Model(Total(), Sum, M.Measure("x", dax))));

    [Fact]
    public void MOD011_does_not_fire_when_something_else_uses_the_column()
    {
        var model = Model(Total(), Sum);
        ModelSnapshot Vendas(Func<TableSnapshot, TableSnapshot> change) => model with { Tables = model.Tables.Select(t => t.Name == "vendas" ? change(t) : t).ToList() };
        Assert.Single(Run(model));

        Assert.Empty(Run(model, usage: Usage(model, new FieldUse(new("vendas", "total", FieldKind.Column), new(UsageSource.PageFilter, "Home", null)))));
        Assert.Empty(Run(model with { Relationships = [M.Rel(fromCol: "total")] }));
        Assert.Empty(Run(model with { Roles = [new RoleSnapshot { Name = "r", TablePermissions = [new TablePermissionSnapshot("vendas", "[total] > 1")] }] }));
        Assert.Empty(Run(Vendas(t => t with { Columns = [.. t.Columns, M.Col("vendas", "faixa") with { Kind = ColumnKind.Calculated, Expression = "vendas[total] / 10" }] })));
        Assert.Empty(Run(Vendas(t => t with { Columns = [.. t.Columns, M.Col("vendas", "nome") with { SortByColumn = "total" }] })));
        Assert.Empty(Run(Vendas(t => t with { Hierarchies = [new HierarchySnapshot { Table = "vendas", Name = "h", LevelColumns = ["total"] }] })));
        Assert.Empty(Run(model with { Tables = [.. model.Tables, new TableSnapshot { Name = "cópia", Expression = "FILTER ( vendas, vendas[qtd] > 1 )" }] }));
        Assert.Empty(Run(Model(Total(), Sum with { FormatStringExpression = "IF ( MAX ( vendas[total] ) > 1, \"0\" )" })));
        Assert.Empty(Run(Model(Total(), Sum, M.Measure("novas", "COUNTROWS ( EXCEPT ( vendas, produto ) )"))));
        Assert.Empty(Run(Model(Total()))); // nothing sums it: that is another rule
        Assert.Empty(Run(Model(Total() with { DataType = "String" }, Sum)));
        Assert.Empty(Run(Model(M.Col("vendas", "total"), Sum))); // comes from the source
    }

    [Fact]
    public void MOD011_does_not_fire_when_a_role_cannot_see_a_column()
    {
        ModelSnapshot With(TablePermissionSnapshot permission) => Model(Total(), Sum) with { Roles = [new RoleSnapshot { Name = "r", TablePermissions = [permission] }] };
        Assert.Empty(Run(With(new("vendas", null) { HiddenColumns = ["Valor"] }))); // in the formula
        Assert.Empty(Run(With(new("vendas", null) { HiddenColumns = ["total"] })));
        Assert.Empty(Run(With(new("vendas", null) { MetadataPermission = "None" })));
        Assert.Single(Run(With(new("vendas", null) { HiddenColumns = ["outra"] })));
        Assert.Single(Run(With(new("produto", null) { HiddenColumns = ["valor"] })));
    }

    [Theory]
    [InlineData("vendas[qtd] * 2 + vendas[id produto]", 1)]
    [InlineData("vendas[qtd] / 3", 0)]
    [InlineData("DIVIDE ( vendas[qtd], 3 )", 0)]
    [InlineData("vendas[qtd] * 0.4", 0)]
    [InlineData("vendas[valor] * 2", 0)]
    public void MOD011_does_not_fire_when_a_whole_number_may_round_each_row(string dax, int count) =>
        Assert.Equal(count, Run(Model(Total(dax) with { DataType = "Int64" }, Sum)).Count);

    [Fact]
    public void MOD011_waits_for_the_sizes_and_for_every_report()
    {
        var model = Model(Total(), Sum);
        Assert.Empty(Run(model, Rows(999_999)));
        Assert.Single(Run(model, Rows(1_000_000)));

        IRule[] rule = [new CalculatedColumnAsMeasure()];
        Assert.Empty(RuleEngine.Run(new RuleContext(model, Usage(model)), rule).Evaluated);
        Assert.Empty(RuleEngine.Run(new RuleContext(model).WithStorage(Big), rule).Evaluated);
        var partial = UsageAnalyzer.Analyze(model, Usage(model).Reports, [new ReportFailure("outro.pbix", "x")]);
        Assert.Empty(RuleEngine.Run(new RuleContext(model, partial).WithStorage(Big), rule).Evaluated);
    }

    [Fact]
    public async Task The_sizes_run_the_rules_again_without_losing_the_selection()
    {
        var model = Model(Total(), Sum, M.Measure("igual", "SUM ( vendas[total] )"));
        var vm = new RulesViewModel(model, _ => { }, [new DuplicateMeasures(), new CalculatedColumnAsMeasure()]);
        var usage = Usage(model);
        await vm.RunAsync(usage);
        Assert.Equal("DAX011", vm.SelectedRule!.Id);
        vm.SetSelection(vm.SelectedObjects);
        vm.StartIgnoreCommand.Execute(null);
        vm.Reason = "digitando";

        var wasRefreshing = false;
        vm.PropertyChanged += (_, e) => wasRefreshing |= e.PropertyName == nameof(vm.IsRefreshing);
        await vm.ApplyStorageAsync(Big);

        Assert.Equal(["DAX011", "MOD011"], vm.All.Select(r => r.Id).Order());
        Assert.Equal(("DAX011", 1, true, "digitando"), (vm.SelectedRule!.Id, vm.Selection.Count, vm.IsAskingReason, vm.Reason));
        Assert.False(wasRefreshing);
        var run = vm.LastRun;
        await vm.RunAsync(usage); // the same input: nothing to do
        Assert.Same(run, vm.LastRun);
    }

    /// <summary>A door that the code under test reaches and the test opens.</summary>
    private sealed class Door
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _open = new();
        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        public void Open() => _open.Set();
        public void Pass() { _reached.TrySetResult(); _open.Wait(TimeSpan.FromSeconds(10)); }
    }

    /// <summary>Names that stop whoever reads them: the filter of the ignored findings does.</summary>
    private sealed class Names(Door door) : IReadOnlyList<string>
    {
        public int Count => 1;
        public string this[int index] => "x";
        public IEnumerator<string> GetEnumerator() { door.Pass(); yield return "x"; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Finds something only in the first run; the second one stops at the door.</summary>
    private sealed class Slow(Door run, Door filter) : Rule
    {
        private int _runs;
        public override RuleInfo Info => new DuplicateMeasures().Info with { Id = "TST001" };
        public override IEnumerable<Finding> Evaluate(RuleContext ctx)
        {
            if (Interlocked.Increment(ref _runs) == 1) return [Hit(new ObjectRef("Table", "vendas", "vendas"), "x") with { Members = new Names(filter) }];
            run.Pass();
            return [];
        }
    }

    [Fact]
    public Task Ignoring_while_the_rules_run_with_the_sizes_does_not_bring_the_old_result_back() => UiThread.Run(async () =>
    {
        var (run, filter) = (new Door(), new Door());
        var model = Model(Total(), Sum);
        var vm = new RulesViewModel(model, _ => { }, [new CalculatedColumnAsMeasure(), new Slow(run, filter)]);
        await vm.RunAsync(Usage(model));
        vm.SetSelection(vm.SelectedObjects);
        vm.StartIgnoreCommand.Execute(null);
        vm.Reason = "aceito";

        var sizes = vm.ApplyStorageAsync(Big);
        await run.Reached;
        var ignore = vm.ConfirmIgnoreCommand.ExecuteAsync(null);
        await filter.Reached; // the old result is being filtered with the new decision…
        run.Open();
        await sizes;          // …the run with the sizes ends first…
        Assert.Equal(["MOD011"], vm.All.Select(r => r.Id));
        filter.Open();
        await ignore;         // …and the old result arrives after it

        Assert.Equal(["MOD011"], vm.All.Select(r => r.Id));
    });

    [Fact]
    public async Task Sizes_that_arrive_first_are_kept_for_the_first_run()
    {
        var model = Model(Total(), Sum);
        var vm = new RulesViewModel(model, _ => { }, [new CalculatedColumnAsMeasure()]);
        await vm.ApplyStorageAsync(Big);
        Assert.Null(vm.LastRun);
        await vm.RunAsync(Usage(model));
        Assert.True(vm.SelectedRule!.ShowSizesLink);
        Assert.Contains("referência", vm.SelectedRule.Reference);
    }
}
