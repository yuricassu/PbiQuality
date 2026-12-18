using System.IO;
using PbiQuality.Analysis.Rules;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;
using Wpf.Ui.Controls;

namespace PbiQuality.Tests.App;

public class MeasureDetailsViewModelTests
{
    private const MeasureProperty Format = MeasureProperty.FormatString;
    private static readonly PowerBiInstance Pbi = new(1, "vendas", @"C:\x\vendas.pbix");

    private static MeasureSnapshot M0(string name, string dax = "SUM('vendas'[valor])", string? type = "Double", bool hidden = false) =>
        M.Measure(name, dax, format: null, hidden: hidden, type: type);

    private sealed class Services : IModelService, IBackupStore, IConfirmationService
    {
        public List<string> Log { get; } = [];
        public List<string> Questions { get; } = [];
        public bool Yes { get; init; } = true;
        public Exception? BackupError { get; init; }
        public Func<IReadOnlyList<MeasureChange>, ApplyResult> Apply { get; init; } = c => new(c, []);
        public Task Hold { get; init; } = Task.CompletedTask;
        public List<MeasureChange> Written { get; } = [];
        public string Folder => @"C:\backups";

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
        {
            Questions.Add($"{title}\n{message}\n{primary}");
            return Task.FromResult(Yes);
        }

        public Task<string> SaveAsync(MeasureBackup backup)
        {
            Log.Add("backup");
            return BackupError is null ? Task.FromResult("b.json") : throw BackupError;
        }

        public async Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<MeasureChange> changes)
        {
            Log.Add("write");
            var result = Apply(changes);
            Written.AddRange(result.Applied);
            await Hold;
            return result;
        }

        public void OpenFolder(string? selectFile = null) { }
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>Opens the page as the window does: session first, then the page of that snapshot.</summary>
    private static async Task<MeasureDetailsViewModel> Open(ModelSnapshot model, EditSession? edits = null, Services? services = null)
    {
        edits ??= new EditSession();
        services ??= new Services();
        edits.OpenModel(model, Pbi);
        var flow = new MeasureWriteFlow(model, Pbi, services, services, services);
        flow.Written += edits.AddWrite;
        var vm = new MeasureDetailsViewModel(model, flow, edits);
        await vm.LoadAsync();
        return vm;
    }

    private static Task<MeasureDetailsViewModel> Open(params MeasureSnapshot[] measures) => Open(M.Model(measures));

    private static DetailsItem Item(MeasureDetailsViewModel vm, string name) => vm.Visible.Single(i => i.Name == name);

    private static void Choose(MeasureDetailsViewModel vm, string format, params string[] names)
    {
        vm.SetSelection(vm.Visible.Where(i => names.Contains(i.Name)).ToList());
        var group = Assert.Single(vm.Groups);
        group.Selected = group.Options.Single(f => f.Name == format);
    }

    // ---- List ----

    [Fact]
    public async Task Lists_the_same_measures_as_the_rule_with_nothing_chosen()
    {
        var model = M.Model([
            M0("b"), M0("a"), M0("texto", type: "String"), M0("bool", type: "Boolean"), M0("oculta", hidden: true),
            M.Measure("pronta", "1"), M0("dinamica") with { FormatStringExpression = "\"0\"" },
        ]);

        var vm = await Open(model);

        Assert.Equal(["a", "b"], vm.Visible.Select(i => i.Name));
        Assert.Equal(M.Run(new MeasureWithoutFormat(), model).Count, vm.PendingCount);
        Assert.False(vm.HasToWrite);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.All(vm.Visible, i => Assert.Null(i.Choice)); // suggestions are never applied by themselves
        Assert.Equal("2 medidas sem formato", vm.Subtitle);
    }

    [Fact]
    public async Task States_without_a_list()
    {
        var empty = await Open(M.Model([]));
        Assert.True(empty.NoMeasures);
        Assert.False(empty.HasList);

        var done = await Open(M.Measure("m", "1"));
        Assert.True(done.NothingPending);
        Assert.False(done.NoMeasures);
        Assert.False(done.HasList);
    }

    // ---- Choosing ----

    [Fact]
    public async Task One_choice_goes_to_every_selected_measure_as_a_draft()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([M0("a"), M0("b"), M0("c")]), edits);

        Choose(vm, "Moeda (R$)", "a", "b");

        Assert.Equal(2, vm.ToWriteCount);
        Assert.Equal("Moeda (R$)", Item(vm, "a").StatusText);
        Assert.Null(Item(vm, "c").Choice);
        Assert.Equal("\"R$\"\\ #,0.00;-\"R$\"\\ #,0.00;\"R$\"\\ #,0.00", edits.Draft(Item(vm, "b").Measure, Format));
        Assert.Equal("Moeda (R$) para 2 medidas.", vm.Announcement);
    }

    [Fact]
    public async Task The_write_button_counts_choices_not_the_selection()
    {
        var vm = await Open(M0("a"), M0("b"));
        Choose(vm, "Número inteiro", "a");
        vm.SetSelection([Item(vm, "b")]);
        Assert.Equal("Gravar (1)", vm.ApplyText);

        vm.SearchText = "b";
        Assert.Contains("Inclui 1 fora da lista atual.", vm.CardHint);
        Assert.True(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Null_from_the_combo_box_keeps_the_choice_and_clearing_removes_it()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([M0("a")]), edits);
        Choose(vm, "Número inteiro", "a");

        vm.Groups[0].Selected = null;
        Assert.Equal(1, vm.ToWriteCount);

        vm.ClearChoiceCommand.Execute(null);
        Assert.Equal(0, vm.ToWriteCount);
        Assert.Null(edits.Draft(Item(vm, "a").Measure, Format));
        Assert.Null(edits.CloseQuestion);
    }

    [Fact]
    public async Task Different_choices_show_no_common_format()
    {
        var vm = await Open(M0("a"), M0("b"), M0("c"));
        vm.SetSelection(vm.Visible.ToList());
        Assert.Equal("Escolha um formato", vm.Groups[0].Placeholder);

        Choose(vm, "Número inteiro", "a");
        vm.SetSelection(vm.Visible.ToList());

        Assert.Null(vm.Groups[0].Selected);
        Assert.Equal("Formatos diferentes na seleção", vm.Groups[0].Placeholder);
    }

    [Fact]
    public async Task Numbers_and_dates_have_separate_fields()
    {
        var vm = await Open(M0("n1"), M0("n2"), M0("d", "MAX('vendas'[data])", "DateTime"));
        vm.SetSelection(vm.Visible.ToList());

        Assert.Equal(["Formato dos números (2 medidas)", "Formato das datas (1 medida)"], vm.Groups.Select(g => g.Label));
        Assert.All(vm.Groups[0].Options, f => Assert.False(f.IsDate));
        Assert.All(vm.Groups[1].Options, f => Assert.True(f.IsDate));

        vm.Groups[1].Selected = vm.Groups[1].Options[0];
        Assert.Equal(["d"], vm.Visible.Where(i => i.WillWrite).Select(i => i.Name));
    }

    [Fact]
    public async Task Suggestions_are_used_only_where_nothing_was_chosen()
    {
        var vm = await Open(M0("a", "COUNTROWS('vendas')", "Int64"), M0("b", "COUNTROWS('vendas')", "Int64"));
        Choose(vm, "Moeda (R$)", "a");
        vm.SetSelection(vm.Visible.ToList());
        Assert.Equal("Usar sugestões (1)", vm.Groups[0].UseText);

        vm.Groups[0].UseSuggestionCommand.Execute(null);

        Assert.Equal("Moeda (R$)", Item(vm, "a").Choice!.Name);
        Assert.Equal("Número inteiro", Item(vm, "b").Choice!.Name);
        Assert.False(vm.Groups[0].HasSuggestion);
    }

    [Fact]
    public async Task The_suggestion_of_one_measure_shows_its_reason()
    {
        var vm = await Open(M0("a", "COUNTROWS('vendas')", "Int64"));
        vm.SetSelection([vm.Visible[0]]);
        Assert.Equal("Sugestão: Número inteiro", vm.Groups[0].SuggestionTitle);
        Assert.NotEmpty(vm.Groups[0].SuggestionReason);
        Assert.Equal(DetailsStatus.Suggested, vm.Visible[0].Status);
    }

    [Fact]
    public async Task Percentage_warns_and_warns_more_when_the_dax_already_multiplies()
    {
        var vm = await Open(M0("a", "DIVIDE(1, 2)"), M0("b", "DIVIDE(1, 2) * 100"));
        Choose(vm, "Porcentagem com 2 casas", "a");
        Assert.NotNull(vm.Groups[0].Warning);
        Assert.False(vm.Groups[0].HasTwice);

        Choose(vm, "Porcentagem com 2 casas", "b");
        Assert.True(vm.Groups[0].HasTwice);
        Assert.Null(vm.Groups[0].Warning);

        Choose(vm, "Número com 2 casas", "b");
        Assert.False(vm.Groups[0].HasTwice);
    }

    [Fact]
    public async Task Filters_drop_hidden_measures_from_the_selection_but_keep_the_choices()
    {
        var vm = await Open(M0("a"), M0("b"));
        Choose(vm, "Número inteiro", "a", "b");

        vm.SearchText = "b";

        Assert.Equal(["b"], vm.Selection.Select(i => i.Name));
        Assert.Equal(2, vm.ToWriteCount);

        vm.SearchText = "";
        vm.IsToWriteFilter = true;
        vm.SetSelection(vm.Visible.ToList());
        vm.ClearChoiceCommand.Execute(null);
        Assert.Equal(DetailsFilter.WithoutFormat, vm.Filter); // never stuck on an empty, disabled filter
    }

    [Fact]
    public async Task Filtering_many_selected_measures_updates_the_selection_once()
    {
        var vm = await Open(Enumerable.Range(1, 60).Select(i => M0($"m{i:00}")).ToArray());
        var selected = vm.Visible.ToList();
        vm.SetSelection(selected);
        Assert.Equal(50, vm.Rows.Count);
        Assert.Equal("e mais 10", vm.MoreRowsText);

        vm.Visible.CollectionChanged += (_, _) => vm.SetSelection(selected.Where(vm.Visible.Contains)); // what the list does
        var changes = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Selection)) changes++; };
        vm.SearchText = "m07";

        Assert.Equal(["m07"], vm.Selection.Select(i => i.Name));
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task No_results_can_be_cleared()
    {
        var vm = await Open(M0("a"));
        vm.SearchText = "zzz";
        Assert.True(vm.NoResults);

        vm.ClearFiltersCommand.Execute(null);

        Assert.False(vm.NoResults);
        Assert.Equal("", vm.SearchText);
    }

    [Fact]
    public async Task A_failure_while_loading_stays_on_this_page()
    {
        var vm = await Open(M0("a") with { Expression = null! }, M0("b") with { Name = null! });

        Assert.False(vm.IsLoading);
        Assert.NotNull(vm.ErrorTitle);
        Assert.False(vm.NoMeasures);
        Assert.False(vm.HasList);
    }

    // ---- Drafts the model no longer accepts ----

    public static TheoryData<string, MeasureSnapshot> Changed => new()
    {
        { "já tem formato", M0("a") with { FormatString = "0" } },
        { "formato dinâmico", M0("a") with { FormatStringExpression = "\"0\"" } },
        { "oculta", M0("a") with { IsHidden = true } },
        { "texto ou verdadeiro/falso", M0("a", type: "String") },
        { "tipo da medida mudou", M0("a", type: "DateTime") },
    };

    [Theory]
    [MemberData(nameof(Changed))]
    public async Task A_draft_the_measure_no_longer_accepts_is_shown_and_not_written(string reason, MeasureSnapshot after)
    {
        var edits = new EditSession();
        Choose(await Open(M.Model([M0("a")]), edits), "Número inteiro", "a");

        var vm = await Open(M.Model([after, M0("outra")]), edits);

        Assert.Equal(0, vm.ToWriteCount);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Equal("Não serão gravadas 1", vm.BlockedChip);
        vm.IsBlockedFilter = true;
        vm.SetSelection(vm.Visible.ToList());
        Assert.Contains(reason, vm.BlockedMessage);

        vm.DiscardCommand.Execute(null);
        Assert.False(vm.HasBlocked);
        Assert.Null(edits.CloseQuestion);
    }

    [Fact]
    public async Task Opens_on_the_blocked_drafts_when_nothing_else_is_left()
    {
        var edits = new EditSession();
        Choose(await Open(M.Model([M0("a")]), edits), "Número inteiro", "a");

        var vm = await Open(M.Model([M0("a") with { FormatString = "0" }]), edits);

        Assert.True(vm.HasList);
        Assert.Equal(["a"], vm.Visible.Select(i => i.Name));
    }

    [Fact]
    public async Task A_measure_whose_type_changed_gets_a_new_choice()
    {
        var edits = new EditSession();
        Choose(await Open(M.Model([M0("a")]), edits), "Número inteiro", "a");
        var vm = await Open(M.Model([M0("a", type: "DateTime")]), edits);
        vm.SetSelection([vm.Visible[0]]);
        Assert.Null(vm.Groups[0].Selected);
        Assert.Equal("Escolha um formato", vm.Groups[0].Placeholder);

        vm.Groups[0].Selected = vm.Groups[0].Options[0];

        Assert.Equal(1, vm.ToWriteCount);
        Assert.Null(vm.BlockedTitle);
    }

    [Fact]
    public async Task Choices_of_measures_that_are_gone_are_listed_until_dismissed()
    {
        var edits = new EditSession();
        Choose(await Open(M.Model([M0("a")]), edits), "Moeda (R$)", "a");

        var vm = await Open(M.Model([M0("b")]), edits);

        Assert.Equal("1 escolha ficou sem medida", vm.LostTitle);
        Assert.Contains("[a] (medidas): Moeda (R$)", vm.LostMessage);
        Assert.Contains("1 escolha de medida que não existe mais", edits.CloseQuestion);

        vm.DismissLostCommand.Execute(null);
        Assert.False(vm.HasLost);
        Assert.Null(edits.CloseQuestion);
    }

    // ---- Writing and undoing ----

    [Fact]
    public async Task The_confirmation_shows_before_after_and_example_and_then_writes()
    {
        var s = new Services();
        var vm = await Open(M.Model([M0("a"), M0("b"), M0("c")]), services: s);
        Choose(vm, "Moeda (R$)", "a", "b");

        await vm.ApplyCommand.ExecuteAsync(null);

        var question = Assert.Single(s.Questions);
        Assert.StartsWith("Gravar o formato de 2 medidas?", question);
        Assert.EndsWith("Gravar 2 medidas", question);
        Assert.Contains("[a] (medidas): sem formato → Moeda (R$). Exemplo: R$ 1.234,50", question);
        Assert.Contains("backup", question);
        Assert.DoesNotContain("Atenção", question);
        Assert.DoesNotContain("grupos de cálculo", question);
        Assert.Equal(["backup", "write"], s.Log);
        Assert.Equal(["a", "b"], s.Written.Select(c => c.Name));
        Assert.All(s.Written, c => Assert.Equal(Format, c.Property));
    }

    [Fact]
    public async Task Long_confirmations_are_cut_and_warn_about_multiplying_twice_and_calculation_groups()
    {
        var group = new TableSnapshot
        {
            Name = "grupo", Kind = TableKind.CalculationGroup,
            CalculationItems = [new() { Table = "grupo", Name = "i", Expression = "SELECTEDMEASURE()", FormatStringExpression = "selectedmeasureformatstring()" }],
        };
        var s = new Services();
        var measures = Enumerable.Range(1, 7).Select(i => M0($"m{i}", "DIVIDE(1, 2) * 100")).ToArray();
        var vm = await Open(M.Model(measures, extraTables: [group]), services: s);
        Choose(vm, "Porcentagem sem casas", measures.Select(m => m.Name).ToArray());

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Contains("e mais 2 (veja todas no filtro A gravar)", s.Questions[0]);
        Assert.Contains("Atenção: 7 medidas com porcentagem", s.Questions[0]);
        Assert.Contains("grupos de cálculo", s.Questions[0]);
    }

    [Fact]
    public async Task Cancel_and_backup_failure_write_nothing_and_keep_the_choices()
    {
        var no = new Services { Yes = false };
        var vm = await Open(M.Model([M0("a")]), services: no);
        Choose(vm, "Número inteiro", "a");
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Empty(no.Log);
        Assert.Equal(1, vm.ToWriteCount);
        Assert.Null(vm.ErrorTitle);

        var broken = new Services { BackupError = new IOException("disco cheio") };
        vm = await Open(M.Model([M0("a")]), services: broken);
        Choose(vm, "Número inteiro", "a");
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(["backup"], broken.Log);
        Assert.NotNull(vm.ErrorTitle);
        Assert.Equal(1, vm.ToWriteCount);
        Assert.False(vm.IsWriting);
    }

    [Fact]
    public async Task After_writing_the_measure_leaves_the_list_and_undo_brings_it_back()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([M0("a"), M0("b")]), edits);
        Choose(vm, "Número inteiro", "a");
        await vm.ApplyCommand.ExecuteAsync(null);

        var written = M.Model([M0("a") with { FormatString = "#,0", Description = "nova" }, M0("b")]);
        var s = new Services();
        vm = await Open(written, edits, s);
        Assert.Equal(["b"], vm.Visible.Select(i => i.Name));
        Assert.DoesNotContain(M.Run(new MeasureWithoutFormat(), written), f => f.Target?.Name == "a");
        Assert.Equal("Formato gravado em 1 medida", vm.LastWriteTitle);
        Assert.Contains("Ctrl+S", vm.LastWriteMessage);
        Assert.Equal(InfoBarSeverity.Success, vm.LastWriteSeverity);

        await vm.UndoCommand.ExecuteAsync(null);
        Assert.Equal([new MeasureChange("medidas", "a", "#,0", "", Format)], s.Written); // the description stays
        Assert.Contains(@"C:\backups", s.Questions[0]);

        vm = await Open(M.Model([M0("a"), M0("b")]), edits);
        Assert.Equal("Formato removido de 1 medida", vm.LastWriteTitle);
        Assert.Contains("Ela voltou a ficar sem formato", vm.LastWriteMessage);
        Assert.False(vm.CanUndoLastWrite);
        Assert.Equal(2, vm.PendingCount);
    }

    [Fact]
    public async Task Nothing_can_be_chosen_while_writing()
    {
        var hold = new TaskCompletionSource();
        var vm = await Open(M.Model([M0("a"), M0("b")]), services: new Services { Hold = hold.Task });
        Choose(vm, "Número inteiro", "a");
        var write = vm.ApplyCommand.ExecuteAsync(null);

        Assert.True(vm.IsWriting);
        Assert.False(vm.CanEdit);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        vm.Groups[0].Selected = vm.Groups[0].Options[1];
        Assert.Equal("Número inteiro", Item(vm, "a").Choice!.Name);

        hold.SetResult();
        await write;
        Assert.False(vm.IsWriting);
    }

    [Fact]
    public async Task Undo_leaves_alone_what_changed_afterwards()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([M0("a"), M0("b")]), edits);
        Choose(vm, "Número inteiro", "a", "b");
        await vm.ApplyCommand.ExecuteAsync(null);

        var s = new Services();
        vm = await Open(M.Model([M0("a") with { FormatString = "#,0" }, M0("b") with { FormatString = "0.0" }]), edits, s);
        await vm.UndoCommand.ExecuteAsync(null);

        Assert.Equal(["a"], s.Written.Select(c => c.Name));
        Assert.Contains("1 medida fica como está porque mudou no Power BI", s.Questions[0]);
    }

    [Fact]
    public async Task The_confirmation_for_dates_does_not_talk_about_numbers()
    {
        var s = new Services();
        var vm = await Open(M.Model([M0("d", "MAX('vendas'[data])", "DateTime")]), services: s);
        Choose(vm, "Data", "d");
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.DoesNotContain("1.574", s.Questions[0]);
    }

    [Fact]
    public async Task Undo_refuses_when_every_format_changed_afterwards()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([M0("a")]), edits);
        Choose(vm, "Número inteiro", "a");
        await vm.ApplyCommand.ExecuteAsync(null);

        var s = new Services();
        vm = await Open(M.Model([M0("a") with { FormatString = "0.0" }]), edits, s);
        await vm.UndoCommand.ExecuteAsync(null);

        Assert.Equal("Nada a desfazer", vm.ErrorTitle);
        Assert.Empty(s.Questions);
    }

    [Theory]
    [InlineData(SkipReason.DynamicFormat, "1 medida foi pulada porque agora usa formato dinâmico.")]
    [InlineData(SkipReason.ChangedSinceRead, "1 medida foi pulada porque o formato dela mudou no Power BI desde a leitura.")]
    [InlineData(SkipReason.NotFound, "1 medida foi pulada porque não existe mais com esse nome e tabela.")]
    public async Task Skipped_measures_are_explained(SkipReason reason, string text)
    {
        var edits = new EditSession();
        var model = M.Model([M0("a")]);
        var vm = await Open(model, edits, new Services { Apply = c => new([], c.Select(x => new SkippedChange(x, reason)).ToList()) });
        Choose(vm, "Número inteiro", "a");
        await vm.ApplyCommand.ExecuteAsync(null);

        vm = await Open(model, edits);

        Assert.Equal("Nada foi gravado", vm.LastWriteTitle);
        Assert.Contains(text, vm.LastWriteMessage);
        Assert.Equal(InfoBarSeverity.Warning, vm.LastWriteSeverity);
        Assert.False(vm.CanUndoLastWrite);
        Assert.Equal(1, vm.ToWriteCount); // what was skipped is still a choice
    }

    [Fact]
    public async Task Measure_with_error_or_variant_is_flagged()
    {
        var vm = await Open(M0("erro", "X") with { ErrorMessage = "falhou" }, M0("var", "1", "Variant"));
        Assert.Equal("Com erro", Item(vm, "erro").StatusText);
        Assert.Null(Item(vm, "erro").Suggestion);
        Assert.True(Item(vm, "var").IsVariant);
    }
}
