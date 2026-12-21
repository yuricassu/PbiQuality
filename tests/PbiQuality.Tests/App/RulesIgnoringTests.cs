using PbiQuality.Analysis.Rules;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class RulesIgnoringTests
{
    private const string ModelPath = @"C:\x\Vendas.pbix";

    // DOC002 (Atenção, 2 medidas), DOC001 (Atenção, 1 medida), DAX003 (Atenção, 1 medida).
    private static ModelSnapshot Model(string dax = "IFERROR ( 1, 0 )") => M.Model(
    [
        M.Measure("a", dax, format: null, description: null),
        M.Measure("b", "1", format: null),
    ]);

    private sealed class MemoryStore : IIgnoreStore
    {
        public List<IgnoredFinding> Saved { get; private set; } = [];
        public Exception? Error { get; set; }
        public IgnoredFile? Moved { get; init; }

        public Task<IReadOnlyList<IgnoredFinding>> LoadAsync(string modelPath) =>
            Error is null ? Task.FromResult<IReadOnlyList<IgnoredFinding>>(Saved.ToList()) : throw Error;

        public Task<IReadOnlyList<IgnoredFinding>> ChangeAsync(string modelPath, Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>> change)
        {
            if (Error is not null) throw Error;
            Saved = change(Saved).ToList();
            return Task.FromResult<IReadOnlyList<IgnoredFinding>>(Saved.ToList());
        }

        public Task<IgnoredFile?> FindMovedAsync(string modelPath) => Task.FromResult(Moved);
    }

    private static async Task<RulesViewModel> Open(IIgnoreStore? store = null, ModelSnapshot? model = null, string? path = ModelPath)
    {
        var vm = new RulesViewModel(model ?? Model(), _ => { }, ignores: new IgnoreList(store, path));
        await vm.RunAsync(null);
        return vm;
    }

    private static async Task Ignore(RulesViewModel vm, string rule, string reason, params string[] names)
    {
        vm.Select(rule);
        vm.SetSelection(vm.SelectedObjects.Where(o => names.Contains(o.Name.Trim('[', ']'))));
        vm.StartIgnoreCommand.Execute(null);
        vm.Reason = reason;
        await vm.ConfirmIgnoreCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task An_ignored_object_leaves_the_rule_and_is_listed_with_its_reason()
    {
        var vm = await Open();

        await Ignore(vm, "DOC002", "É intencional", "a");

        Assert.Equal("b", Assert.Single(vm.Items.Single(r => r.Id == "DOC002").Objects).Name.Trim('[', ']'));
        var row = Assert.Single(vm.IgnoredRows);
        Assert.Equal((IgnoredState.Active, "É intencional", "Voltar a avaliar"), (row.State, row.Reason, row.RestoreText));
        Assert.Equal("1 achado ignorado · não entra na nota", vm.IgnoredHeader);
        Assert.StartsWith("1 achado ignorado. A nota", vm.IgnoreNotice);
        Assert.Equal("Ver 1 ignorado nesta regra", vm.IgnoredInRuleText);
        Assert.False(vm.IsAskingReason);
    }

    [Fact]
    public async Task A_rule_with_everything_ignored_leaves_the_list_but_is_still_counted()
    {
        var vm = await Open();
        var (evaluated, ok) = (vm.EvaluatedCount, vm.OkRules.Count);

        await Ignore(vm, "DOC002", "motivo", "a", "b");

        Assert.DoesNotContain(vm.Items, r => r.Id == "DOC002");
        Assert.Equal((evaluated, ok), (vm.EvaluatedCount, vm.OkRules.Count)); // not praised either
    }

    [Fact]
    public async Task Undo_and_restore_bring_the_findings_back()
    {
        var store = new MemoryStore();
        var vm = await Open(store);

        await Ignore(vm, "DOC002", "motivo", "a", "b");
        Assert.True(vm.CanUndoIgnore);
        await vm.UndoIgnoreCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Items.Single(r => r.Id == "DOC002").Count);
        Assert.Empty(store.Saved);
        Assert.False(vm.CanUndoIgnore);

        await Ignore(vm, "DOC002", "motivo", "a", "b");
        await vm.RestoreCommand.ExecuteAsync(vm.IgnoredRows[0]);
        Assert.Equal(1, vm.Items.Single(r => r.Id == "DOC002").Count);
        Assert.Single(store.Saved);
    }

    [Fact]
    public async Task The_decision_is_there_after_reopening_the_file()
    {
        var store = new MemoryStore();
        await Ignore(await Open(store), "DAX003", "motivo", "a");

        var again = await Open(store);

        Assert.DoesNotContain(again.Items, r => r.Id == "DAX003");
        Assert.Equal(1, again.IgnoredCount);
    }

    [Fact]
    public async Task Changing_the_dax_brings_the_finding_back_saying_why()
    {
        var store = new MemoryStore();
        await Ignore(await Open(store), "DAX003", "motivo", "a");

        var changed = await Open(store, Model("IFERROR ( 2, 0 )"));

        var row = Assert.Single(changed.Items.Single(r => r.Id == "DAX003").Objects);
        Assert.Equal("Ignorado antes (motivo). O DAX mudou desde então.", row.ReopenedText);
        Assert.Contains("O DAX mudou", row.AccessibleName);
        Assert.False(changed.HasIgnored);

        await Ignore(changed, "DAX003", "ainda vale", "a");
        Assert.Equal("ainda vale", Assert.Single(store.Saved).Reason);
        await changed.UndoIgnoreCommand.ExecuteAsync(null);
        Assert.Equal("motivo", Assert.Single(store.Saved).Reason); // the old decision is back as it was
    }

    [Fact]
    public async Task A_decision_whose_problem_is_gone_is_shown_and_can_be_removed()
    {
        var store = new MemoryStore();
        await Ignore(await Open(store), "DAX003", "motivo", "a");

        var vm = await Open(store, Model("1"));

        var row = Assert.Single(vm.IgnoredRows);
        Assert.Equal((IgnoredState.Gone, "Remover da lista"), (row.State, row.RestoreText));
        Assert.Equal("1 decisão sem efeito agora", vm.IgnoredHeader);
        await vm.RestoreCommand.ExecuteAsync(row);
        Assert.False(vm.HasIgnored);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task A_reason_and_a_selection_are_required()
    {
        var vm = await Open();
        vm.Select("DOC002");
        Assert.False(vm.StartIgnoreCommand.CanExecute(null));
        Assert.Contains("selecione os objetos", vm.IgnoreHint);

        vm.SetSelection(vm.SelectedObjects);
        Assert.Equal("Ignorar 2 selecionados…", vm.IgnoreButtonText);
        vm.StartIgnoreCommand.Execute(null);
        vm.Reason = "  ";
        Assert.False(vm.ConfirmIgnoreCommand.CanExecute(null));

        vm.Select("DOC001"); // another rule: the question closes
        Assert.False(vm.IsAskingReason);
    }

    [Fact]
    public async Task Critical_findings_cannot_be_ignored()
    {
        var vm = await Open(model: M.Model([M.Measure("a", "1") with { ErrorMessage = "erro" }]));
        vm.Select("DAX008");

        vm.SetSelection(vm.SelectedObjects);

        Assert.False(vm.ShowIgnoreButton);
        Assert.False(vm.StartIgnoreCommand.CanExecute(null));
        Assert.Contains("não podem ser ignorados", vm.IgnoreHint);
    }

    [Fact]
    public async Task When_it_cannot_be_saved_nothing_changes_and_the_question_stays()
    {
        var store = new MemoryStore();
        var vm = await Open(store);
        store.Error = new UnauthorizedAccessException("negado");

        await Ignore(vm, "DOC002", "motivo", "a");

        Assert.Equal(2, vm.Items.Single(r => r.Id == "DOC002").Count);
        Assert.Contains("negado", vm.IgnoreError);
        Assert.True(vm.IsAskingReason);
        Assert.Equal((vm.IgnoreError, null), (vm.PanelError, vm.TopError)); // next to the button used
        Assert.Null(vm.IgnoreNotice);
        Assert.False(vm.IsSavingIgnores);
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_warns_and_shows_everything()
    {
        var vm = await Open(new MemoryStore { Error = new UnreadableModelFileException("a lista guardada está danificada") });

        Assert.Contains("danificada", vm.IgnoreWarning);
        Assert.Equal(3, vm.Items.Count);
    }

    [Fact]
    public async Task The_list_of_a_moved_file_is_offered_and_copied_only_on_request()
    {
        var first = new MemoryStore();
        await Ignore(await Open(first), "DAX003", "motivo", "a");
        var store = new MemoryStore { Moved = new IgnoredFile(@"C:\antes\Vendas.pbix", first.Saved) };

        var vm = await Open(store);
        Assert.Contains(@"C:\antes\Vendas.pbix", vm.MovedText);
        Assert.Empty(store.Saved);

        await vm.AdoptMovedCommand.ExecuteAsync(null);
        Assert.Null(vm.MovedText);
        Assert.Single(store.Saved);
        Assert.Equal(1, vm.IgnoredCount);
    }

    [Fact]
    public async Task A_declined_list_is_not_offered_again_in_the_session()
    {
        var first = new MemoryStore();
        await Ignore(await Open(first), "DAX003", "motivo", "a");
        var store = new MemoryStore { Moved = new IgnoredFile(@"C:\antes\Vendas.pbix", first.Saved) };
        var declined = new HashSet<string>();
        async Task<RulesViewModel> Load()
        {
            var vm = new RulesViewModel(Model(), _ => { }, ignores: new IgnoreList(store, ModelPath, declined: declined));
            await vm.RunAsync(null);
            return vm;
        }

        var before = await Load();
        before.DeclineMovedCommand.Execute(null);

        Assert.Null(before.MovedText);
        Assert.Null((await Load()).MovedText);
    }

    [Fact]
    public async Task What_was_accepted_without_a_path_is_kept_when_the_path_is_known()
    {
        var store = new MemoryStore();
        var vm = await Open(null, path: null);
        await Ignore(vm, "DAX003", "motivo", "a");
        IReadOnlyList<IgnoredFinding>? left = null;

        var list = new IgnoreList(store, ModelPath, [.. vm.IgnoredRows.Select(r => r.Entry)], l => left = l);
        await list.EnsureLoadedAsync();

        Assert.Single(store.Saved);
        Assert.Empty(left!);
    }

    [Fact]
    public async Task Opening_a_file_with_a_damaged_list_never_replaces_it_even_with_decisions_of_the_session()
    {
        var vm = await Open(null, path: null);
        await Ignore(vm, "DAX003", "motivo", "a");
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pbiq-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IgnoreStore(folder);
            await store.ChangeAsync(ModelPath, _ => [.. vm.IgnoredRows.Select(r => r.Entry)]);
            var file = System.IO.Directory.GetFiles(folder).Single();
            await System.IO.File.WriteAllTextAsync(file, "{ quebrado");

            var list = new IgnoreList(store, ModelPath, [.. vm.IgnoredRows.Select(r => r.Entry)]);
            await list.EnsureLoadedAsync();

            Assert.NotNull(list.Warning);
            Assert.Single(list.Entries);
            Assert.Equal([file], System.IO.Directory.GetFiles(folder));
            Assert.Equal("{ quebrado", await System.IO.File.ReadAllTextAsync(file));
        }
        finally { if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task New_results_do_not_take_away_the_selection_nor_the_reason_being_typed()
    {
        var vm = await Open();
        vm.Select("DOC002");
        vm.SetSelection(vm.SelectedObjects.Take(1));
        vm.StartIgnoreCommand.Execute(null);
        vm.Reason = "É inten";
        IReadOnlyList<FindingRow>? restored = null;
        vm.SelectionRestored += rows => restored = rows;

        await vm.RunAsync(NoUse()); // the report was read meanwhile

        Assert.Equal(("DOC002", true, "É inten"), (vm.SelectedRule!.Id, vm.IsAskingReason, vm.Reason));
        Assert.Equal("Ignorar 1 selecionado…", vm.IgnoreButtonText);
        Assert.Contains(Assert.Single(restored!), vm.SelectedObjects);
        await vm.ConfirmIgnoreCommand.ExecuteAsync(null);
        Assert.Equal(1, vm.IgnoredCount);
    }

    [Fact]
    public async Task Ignoring_while_the_rules_run_again_ends_with_the_decision_in_force()
    {
        var vm = await Open(new MemoryStore());
        vm.Select("DOC002");
        vm.SetSelection(vm.SelectedObjects);
        vm.StartIgnoreCommand.Execute(null);
        vm.Reason = "motivo";

        var run = vm.RunAsync(NoUse());
        await vm.ConfirmIgnoreCommand.ExecuteAsync(null);
        await run;

        Assert.Equal(2, vm.IgnoredCount);
        Assert.DoesNotContain(vm.Items, r => r.Id == "DOC002");
        Assert.False(vm.IsAskingReason);
    }

    [Fact]
    public async Task The_same_notice_twice_is_said_twice()
    {
        var vm = await Open(model: Model("1 / [b]"));
        var notices = new List<string?>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.IgnoreNotice)) notices.Add(vm.IgnoreNotice); };

        await Ignore(vm, "DAX002", "motivo", "a"); // an improvement: the score does not change
        await Ignore(vm, "DAX002", "motivo", "b");

        Assert.Contains("A nota não mudou", notices[0]);
        Assert.Null(notices.Count > 1 ? notices[1] : null);
    }

    private static PbiQuality.Analysis.Usage.UsageAnalysis NoUse() =>
        PbiQuality.Analysis.Usage.UsageAnalyzer.Analyze(Model(), new("x.pbix", PbiQuality.ReportLayout.ReportFormat.PbixLegacy, DateTime.Now, []));

    [Fact]
    public async Task Without_a_path_it_says_that_it_lasts_only_this_session()
    {
        var store = new MemoryStore();
        var vm = await Open(store, path: null);

        await Ignore(vm, "DOC002", "motivo", "a");

        Assert.Empty(store.Saved);
        Assert.Equal(1, vm.IgnoredCount);
        Assert.Contains("só até fechar o PbiQuality", vm.IgnoreScopeText);
    }
}
