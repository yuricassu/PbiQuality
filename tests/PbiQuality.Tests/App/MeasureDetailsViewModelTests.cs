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
    private const ModelProperty Format = ModelProperty.FormatString;
    private static readonly PowerBiInstance Pbi = new(1, "vendas", @"C:\x\vendas.pbix");

    private static MeasureSnapshot M0(string name, string dax = "SUM('vendas'[valor])", string? type = "Double", bool hidden = false) =>
        M.Measure(name, dax, format: null, hidden: hidden, type: type);

    private sealed class Services : IModelService, IBackupStore, IConfirmationService
    {
        public List<string> Log { get; } = [];
        public List<string> Questions { get; } = [];
        public bool Yes { get; init; } = true;
        public Exception? BackupError { get; init; }
        public Func<IReadOnlyList<ModelChange>, ApplyResult> Apply { get; init; } = c => new(c, []);
        public Task Hold { get; init; } = Task.CompletedTask;
        public List<ModelChange> Written { get; } = [];
        public List<ModelBackup> Backups { get; } = [];
        public string? Opened { get; private set; }
        public string Folder => @"C:\backups";

        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
        {
            Questions.Add($"{title}\n{message}\n{primary}");
            return Task.FromResult(Yes);
        }

        public Task<string> SaveAsync(ModelBackup backup)
        {
            Log.Add("backup");
            Backups.Add(backup);
            return BackupError is null ? Task.FromResult($"b{Backups.Count}.json") : throw BackupError;
        }

        public async Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes)
        {
            Log.Add("write");
            var result = Apply(changes);
            Written.AddRange(result.Applied);
            await Hold;
            return result;
        }

        public Task<PbiQuality.App.Services.BackupList> ListAsync(string? modelPath, string databaseId) => Task.FromResult(new PbiQuality.App.Services.BackupList([], 0));
        public void OpenFolder(string? selectFile = null) => Opened = selectFile;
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
        var flow = new ModelWriteFlow(model, Pbi, services, services, services);
        flow.Written += edits.AddWrite;
        var vm = new MeasureDetailsViewModel(model, flow, edits);
        await vm.LoadAsync();
        return vm;
    }

    private static Task<MeasureDetailsViewModel> Open(params MeasureSnapshot[] measures) => Open(M.Model(measures));

    private static IgnoredHit Ignored(string rule, string measure)
    {
        var target = new ObjectRef("Measure", "medidas", measure);
        return new(new Finding(rule, Categories.Documentation, FindingKind.Problem, Severity.Warning, "t", "d", target, "f"),
            new IgnoredFinding(rule, target, "motivo", DateTime.Now));
    }

    [Fact]
    public async Task Measures_ignored_on_the_rules_page_are_not_pending_but_a_draft_is_never_hidden()
    {
        var vm = await Open(M0("a") with { Description = null }, M0("b") with { Description = null });
        Assert.Equal(2, vm.WithoutFormatCount);

        var said = new List<string?>();
        vm.Visible.Single(i => i.Name == "a").PropertyChanged += (_, e) => said.Add(e.PropertyName);
        vm.ApplyIgnored([Ignored("DOC002", "a")]);
        Assert.Equal([""], said); // the row on screen changes too
        Assert.Equal((1, 1), (vm.WithoutFormatCount, vm.IgnoredCount));
        Assert.Equal(["b"], vm.Visible.Select(i => i.Name));
        Assert.Equal("1 medida ignorada na página Regras", vm.Subtitle);

        vm.ApplyIgnored([]);
        Assert.Equal(["a", "b"], vm.Visible.Select(i => i.Name));

        vm.SetSelection(vm.Visible.Where(i => i.Name == "a"));
        vm.Single!.Description = "Soma das vendas do mês corrente";
        vm.ApplyIgnored([Ignored("DOC002", "a"), Ignored("DOC002", "b"), Ignored("DOC001", "a"), Ignored("DOC001", "b")]);
        Assert.True(vm.HasList); // what was typed is still there to be written
        Assert.Equal((DetailsFilter.ToWrite, 1), (vm.Filter, vm.Visible.Count));
        Assert.False(vm.NothingPending);
    }

    [Fact]
    public async Task With_everything_ignored_the_page_says_so()
    {
        var vm = await Open(M0("a"));

        vm.ApplyIgnored([Ignored("DOC002", "a"), Ignored("DOC001", "a")]);

        Assert.True(vm.NothingPending);
        Assert.Equal("Nenhuma medida pendente. 1 medida foi ignorada na página Regras.", vm.NothingPendingText);
    }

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
        Assert.Equal(M.Run(new MeasureWithoutFormat(), model).Count, vm.WithoutFormatCount);
        Assert.False(vm.HasToWrite);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.All(vm.Visible, i => Assert.Null(i.Choice)); // suggestions are never applied by themselves
        Assert.Equal(("Sem formato 2", "Sem descrição 0", ""), (vm.WithoutFormatChip, vm.WithoutDescriptionChip, vm.Subtitle));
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
        Assert.Equal("\"R$\"\\ #,0.00;-\"R$\"\\ #,0.00;\"R$\"\\ #,0.00", edits.Draft(Item(vm, "b").Measure, Format)?.Value);
        Assert.Equal("Moeda (R$) para 2 medidas.", vm.Announcement);
    }

    [Fact]
    public async Task The_write_button_counts_choices_not_the_selection()
    {
        var vm = await Open(M0("a"), M0("b"));
        Choose(vm, "Número inteiro", "a");
        vm.SetSelection([Item(vm, "b")]);
        Assert.Equal("Gravar 1 medida", vm.ApplyText);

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
        Assert.Equal(["d"], vm.Visible.Where(i => i.WillWriteFormat).Select(i => i.Name));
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

        Assert.Equal("1 rascunho ficou sem medida", vm.LostTitle);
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
        Assert.Equal("Formato gravado em 1 medida", Assert.Single(vm.LastWrites).Title);
        Assert.Equal("", vm.LastWrites[0].Message);
        Assert.Equal(InfoBarSeverity.Success, vm.LastWrites[0].Severity);

        await vm.LastWrites[0].UndoCommand.ExecuteAsync(null);
        Assert.Equal([new ModelChange("medidas", "a", "#,0", "", Format)], s.Written); // the description stays
        Assert.Contains(@"C:\backups", s.Questions[0]);

        vm = await Open(M.Model([M0("a"), M0("b")]), edits);
        Assert.Equal("Formato removido de 1 medida", Assert.Single(vm.LastWrites).Title);
        Assert.Contains("Ela voltou a ficar sem formato", vm.LastWrites[0].Message);
        Assert.False(vm.LastWrites[0].CanUndo);
        Assert.Equal(2, vm.WithoutFormatCount);
    }

    [Fact]
    public async Task Undoing_a_restore_says_which_format_comes_back()
    {
        var edits = new EditSession();
        var model = M.Model([M0("a") with { FormatString = "0.0" }, M0("b")]);
        edits.OpenModel(model, Pbi);
        edits.AddWrite(new WriteBatch("id", [new("medidas", "a", "#,0", "0.0", Format), new("medidas", "b", "0.0", "", Format)], [], "b.json", WriteKind.Restore));
        var s = new Services();
        var vm = await Open(model, edits, s);

        await vm.LastWrites[0].UndoCommand.ExecuteAsync(null);

        var question = Assert.Single(s.Questions);
        Assert.StartsWith("Desfazer o formato gravado em 2 medidas?", question);
        Assert.Contains("[a] (medidas): volta a Número inteiro", question);
        Assert.Contains("[b] (medidas): volta a 0.0", question);
        Assert.DoesNotContain("sem formato", question);
        Assert.Equal(WriteKind.Undo, Assert.Single(s.Backups).Kind);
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
        await vm.LastWrites[0].UndoCommand.ExecuteAsync(null);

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
        await vm.LastWrites[0].UndoCommand.ExecuteAsync(null);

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

        Assert.Equal("Nenhum formato foi gravado", Assert.Single(vm.LastWrites).Title);
        Assert.Contains(text, vm.LastWrites[0].Message);
        Assert.Equal(InfoBarSeverity.Warning, vm.LastWrites[0].Severity);
        Assert.False(vm.LastWrites[0].CanUndo);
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

    // ---- Descriptions ----

    private static MeasureSnapshot D0(string name, string? description = null, string dax = "SUM ( 'vendas'[valor] )") => M.Measure(name, dax, description: description);

    [Fact]
    public async Task Descriptions_start_empty_and_use_the_same_measures_as_the_rule()
    {
        var model = M.Model([D0("a"), D0("b", "b"), D0("ok", "Soma do valor vendido."), D0("oculta") with { IsHidden = true }]);
        var vm = await Open(model);

        Assert.Equal(DetailsFilter.WithoutDescription, vm.Filter); // no measure without format
        Assert.Equal(["a", "b"], vm.Visible.Select(i => i.Name));
        Assert.Equal(M.Run(new MeasureWithoutDescription(), model).Count, vm.WithoutDescriptionCount);
        Assert.Equal(0, vm.WithoutFormatCount);
        Assert.All(vm.Visible, i => Assert.Equal("", i.Description)); // not even the text that is there
        Assert.Equal("b", Item(vm, "b").CurrentDescription);
        Assert.False(vm.HasToWrite);
    }

    [Theory]
    [InlineData("  ", false)]
    [InlineData("Total, Vendas!", false)] // the name
    [InlineData("sum(vendas[valor])", false)] // the DAX
    [InlineData("Soma do valor vendido.", true)]
    public async Task Only_a_useful_description_is_written(string text, bool written)
    {
        var vm = await Open(D0("Total Vendas"));
        vm.Visible[0].Description = text;
        Assert.Equal(written, vm.Visible[0].WillWriteDescription);
        Assert.Equal(written, vm.ApplyCommand.CanExecute(null));
        Assert.Equal(!written && text.Trim().Length > 0, vm.Visible[0].DescriptionProblem is not null);
    }

    [Fact]
    public async Task Accents_and_line_breaks_are_kept_and_the_confirmation_shows_before_and_after()
    {
        var s = new Services();
        var edits = new EditSession();
        var vm = await Open(M.Model([D0("a", "A.")]), edits, s);
        vm.Visible[0].Description = " Média de çãé.\r\nSegunda linha 🙂 ";
        Assert.NotNull(edits.CloseQuestion);

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Equal([new ModelChange("medidas", "a", "A.", "Média de çãé.\nSegunda linha 🙂", ModelProperty.Description)], s.Written);
        Assert.StartsWith("Gravar a descrição de 1 medida?", s.Questions[0]);
        Assert.Contains("[a] (medidas): \"A.\" → \"Média de çãé. Segunda linha 🙂\"", s.Questions[0]);
        Assert.DoesNotContain("1.574", s.Questions[0]);
        Assert.Null(edits.CloseQuestion); // the draft became the written value
    }

    [Fact]
    public async Task Formats_and_descriptions_go_together_and_are_undone_apart()
    {
        var s = new Services();
        var edits = new EditSession();
        var a = M0("a") with { Description = null };
        var vm = await Open(M.Model([a, M0("b")]), edits, s);
        Choose(vm, "Número inteiro", "a", "b");
        Item(vm, "a").Description = "Soma do valor.";
        Assert.Equal("A gravar: 2 formatos e 1 descrição", vm.CardTitle);
        Assert.Equal("Gravar 2 medidas", vm.ApplyText); // measures
        Assert.Equal("Formato e descrição", Item(vm, "a").StatusText);

        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.StartsWith("Gravar 2 formatos e 1 descrição?", s.Questions[0]);
        Assert.Equal(3, s.Written.Count);
        Assert.Equal(1, s.Log.Count(l => l == "write"));

        var undo = new Services();
        vm = await Open(M.Model([a with { FormatString = "#,0", Description = "Soma do valor." }, M0("b") with { FormatString = "#,0" }]), edits, undo);
        Assert.True(vm.NothingPending);
        Assert.Equal(["Formato gravado em 2 medidas", "Descrição gravada em 1 medida"], vm.LastWrites.Select(w => w.Title));

        await vm.LastWrites[1].UndoCommand.ExecuteAsync(null);
        Assert.Equal([new ModelChange("medidas", "a", "Soma do valor.", "", ModelProperty.Description)], undo.Written);
        Assert.Contains("volta a ficar sem descrição", undo.Questions[0]);

        vm = await Open(M.Model([a with { FormatString = "#,0" }, M0("b") with { FormatString = "#,0" }]), edits);
        Assert.True(vm.LastWrites[0].CanUndo); // formats still can
        Assert.Equal("Descrição desfeita em 1 medida", vm.LastWrites[1].Title);
        Assert.False(vm.LastWrites[1].CanUndo);
    }

    [Fact]
    public async Task Typing_keeps_the_measure_in_the_list_and_the_draft_across_reads()
    {
        var edits = new EditSession();
        var model = M.Model([D0("a"), D0("b")]);
        var vm = await Open(model, edits);
        Item(vm, "a").Description = "Soma.";
        vm.IsToWriteFilter = true;
        var item = Assert.Single(vm.Visible);
        vm.SetSelection([item]);

        item.Description = "";
        Assert.Same(item, vm.Single); // still being edited
        item.Description = "Soma do valor.";

        vm = await Open(model, edits);
        Assert.Equal("Soma do valor.", Item(vm, "a").Description);
        Assert.Equal(1, vm.ToWriteCount);
    }

    [Fact]
    public async Task A_refused_description_is_mentioned_and_kept()
    {
        var s = new Services();
        var vm = await Open(M.Model([D0("a"), D0("b")]), services: s);
        Item(vm, "a").Description = "A";
        Item(vm, "b").Description = "Soma.";
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(["b"], s.Written.Select(c => c.Name));
        Assert.Contains("1 descrição recusada não será gravada", s.Questions[0]);
        Assert.Equal("Descrição recusada", Item(vm, "a").StatusText);
    }

    [Fact]
    public async Task A_description_written_meanwhile_in_the_desktop_is_not_replaced()
    {
        var edits = new EditSession();
        Item(await Open(M.Model([D0("a")]), edits), "a").Description = "Soma.";

        var vm = await Open(M.Model([D0("a", "Outra pessoa escreveu isto.")]), edits);

        Assert.Equal(0, vm.ToWriteCount);
        Assert.True(vm.IsBlockedFilter);
        vm.SetSelection(vm.Visible.ToList());
        Assert.Contains("já tem descrição", vm.BlockedMessage);
        vm.DiscardCommand.Execute(null);
        Assert.Null(edits.CloseQuestion);
    }

    [Fact]
    public async Task Discarding_a_blocked_format_keeps_the_description_typed()
    {
        var edits = new EditSession();
        var a = M0("a") with { Description = null };
        var vm = await Open(M.Model([a]), edits);
        Choose(vm, "Número inteiro", "a");
        Item(vm, "a").Description = "Soma.";

        vm = await Open(M.Model([a with { FormatString = "0" }]), edits);
        vm.IsBlockedFilter = true;
        vm.SetSelection(vm.Visible.ToList());
        vm.DiscardCommand.Execute(null);

        Assert.False(vm.HasBlocked);
        Assert.Equal("Soma.", Item(vm, "a").Description);
        Assert.Equal(1, vm.ToWriteCount);
    }

    [Fact]
    public async Task A_blocked_description_does_not_hide_the_format_that_is_written()
    {
        var edits = new EditSession();
        var a = M0("a") with { Description = null };
        var vm = await Open(M.Model([a]), edits);
        Choose(vm, "Número inteiro", "a");
        Item(vm, "a").Description = "Soma.";

        vm = await Open(M.Model([a with { Description = "Outra pessoa escreveu isto." }]), edits);
        var item = Item(vm, "a");
        Assert.Equal("Grava só o formato", item.StatusText);
        Assert.Contains("a gravar: Número inteiro. A descrição não será gravada: A medida já tem descrição", item.AutomationName);
        Assert.Contains("Sem formato → Número inteiro", item.Summary);
        Assert.Contains("Descrição não será gravada.", item.Summary);
        Assert.Equal("Texto atual, que será mantido:", item.CurrentDescriptionLabel);
        Assert.True(item.IsDescriptionReadOnly);

        vm.SetSelection([item]);
        Assert.Equal("A descrição não será gravada", vm.BlockedTitle);
        vm.DiscardCommand.Execute(null);
        Assert.Equal("Número inteiro", item.Choice!.Name);
        Assert.Equal("Descartado em 1 medida o que não seria gravado.", vm.Announcement);
    }

    [Fact]
    public async Task A_blocked_format_does_not_hide_the_description_that_is_written()
    {
        var edits = new EditSession();
        var a = M0("a") with { Description = null };
        var vm = await Open(M.Model([a]), edits);
        Choose(vm, "Número inteiro", "a");
        Item(vm, "a").Description = "Soma.";

        vm = await Open(M.Model([a with { FormatString = "0" }]), edits);
        Assert.Equal("Grava só a descrição", Item(vm, "a").StatusText);
        Assert.StartsWith("Formato não será gravado.", Item(vm, "a").Summary);
        Assert.EndsWith("Com descrição a gravar", Item(vm, "a").Summary);
    }

    [Fact]
    public async Task A_refused_description_shows_even_with_a_format_chosen()
    {
        var vm = await Open(M0("a") with { Description = null });
        Choose(vm, "Número inteiro", "a");
        var item = Item(vm, "a");
        item.Description = "A";
        Assert.Equal(DetailsStatus.Refused, item.Status);
        Assert.EndsWith("A gravar: Número inteiro", item.AutomationName);
        Assert.Equal("A descrição só repete o nome da medida. Não será gravada.", item.DescriptionProblemText);
        Assert.Equal(1, vm.ToWriteCount);
    }

    [Fact]
    public async Task Discarding_the_only_thing_left_shows_that_nothing_is_pending()
    {
        var edits = new EditSession();
        Item(await Open(M.Model([D0("a")]), edits), "a").Description = "Soma.";
        var vm = await Open(M.Model([D0("a", "Outra pessoa escreveu isto.")]), edits);
        vm.SetSelection(vm.Visible.ToList());
        vm.DiscardCommand.Execute(null);
        Assert.True(vm.NothingPending);
        Assert.False(vm.HasList);
        Assert.False(vm.NoResults);
    }

    [Fact]
    public async Task A_row_emptied_while_typing_leaves_the_filter_when_the_user_moves_on()
    {
        var vm = await Open(D0("a"), D0("b"));
        Item(vm, "a").Description = "Soma.";
        Item(vm, "b").Description = "Soma.";
        vm.IsToWriteFilter = true;
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Item(vm, "a").Description = "";
        Assert.Equal(2, vm.Visible.Count);
        Assert.Contains(nameof(vm.ToWriteChip), changed);

        vm.SetSelection([Item(vm, "b")]);
        vm.DropStaleRows();
        Assert.Equal(["b"], vm.Visible.Select(i => i.Name));

        vm.Visible[0].Description = "";
        vm.DropStaleRows();
        Assert.True(vm.IsWithoutDescriptionFilter); // not left on a disabled filter
    }

    [Theory]
    [InlineData("a\rb", "a\nb")]
    [InlineData("a\vb", "a\nb")] // line break pasted from Word
    [InlineData("a\u0001\tb\0", "a\tb")]
    public async Task Pasted_control_characters_never_reach_the_model(string typed, string written)
    {
        var vm = await Open(D0("x"));
        vm.Visible[0].Description = typed;
        Assert.Equal(written, vm.Visible[0].DescriptionToWrite);
    }

    [Fact]
    public async Task A_partial_write_reports_each_property_and_keeps_the_skipped_draft()
    {
        var s = new Services { Apply = c => new(c.Where(x => x.Property == Format).ToList(),
            c.Where(x => x.Property != Format).Select(x => new SkippedChange(x, SkipReason.ChangedSinceRead)).ToList()) };
        var edits = new EditSession();
        var a = M0("a") with { Description = "A" };
        var vm = await Open(M.Model([a]), edits, s);
        Choose(vm, "Número inteiro", "a");
        Item(vm, "a").Description = "Soma.";
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal([("", "#,0"), ("A", "Soma.")], Assert.Single(s.Backups).Changes.Select(c => (c.Before, c.After)));

        vm = await Open(M.Model([a with { FormatString = "#,0" }]), edits);
        Assert.Equal(["Formato gravado em 1 medida", "Nenhuma descrição foi gravada"], vm.LastWrites.Select(w => w.Title));
        Assert.Equal([true, false], vm.LastWrites.Select(w => w.CanUndo));
        Assert.Contains("a descrição dela mudou", vm.LastWrites[1].Message);
        Assert.Equal("Soma.", Item(vm, "a").Description);
    }

    [Fact]
    public async Task Undo_returns_the_exact_text_that_was_replaced_and_skips_what_changed()
    {
        var s = new Services();
        var edits = new EditSession();
        var vm = await Open(M.Model([D0("a", " A. "), D0("b")]), edits, s);
        Item(vm, "a").Description = "Soma.";
        Item(vm, "b").Description = "Soma.";
        await vm.ApplyCommand.ExecuteAsync(null);

        var undo = new Services();
        vm = await Open(M.Model([D0("a", "Soma."), D0("b", "Mudou depois.")]), edits, undo);
        await vm.LastWrites[0].UndoCommand.ExecuteAsync(null);
        Assert.Equal([("a", " A. ")], undo.Written.Select(c => (c.Name, c.After)));
        Assert.Contains("volta a \"A.\"", undo.Questions[0]);
        Assert.Contains("1 medida fica como está", undo.Questions[0]);
    }

    [Fact]
    public async Task The_backup_folder_opens_on_the_most_recent_write()
    {
        var s = new Services();
        var edits = new EditSession();
        var vm = await Open(M.Model([M0("a") with { Description = null }]), edits, s);
        Item(vm, "a").Description = "Soma.";
        await vm.ApplyCommand.ExecuteAsync(null);
        vm = await Open(M.Model([M0("a") with { Description = "Soma." }]), edits, s);
        Choose(vm, "Número inteiro", "a");
        await vm.ApplyCommand.ExecuteAsync(null);
        vm.OpenBackupFolderCommand.Execute(null);
        Assert.Equal("b2.json", s.Opened);
    }

    [Fact]
    public async Task A_description_whose_measure_is_gone_is_shown_whole()
    {
        var edits = new EditSession();
        var text = string.Join(" ", Enumerable.Repeat("palavra", 40));
        Item(await Open(M.Model([D0("a"), D0("b")]), edits), "a").Description = text;
        var vm = await Open(M.Model([D0("b")]), edits);
        Assert.Contains(text, vm.LostMessage);
    }

    [Fact]
    public async Task Every_draft_without_a_measure_is_listed()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model(Enumerable.Range(10, 25).Select(i => D0($"m{i}")).ToArray()), edits);
        foreach (var i in vm.Visible) i.Description = "Texto.";
        vm = await Open(M.Model([D0("x")]), edits);
        Assert.All(Enumerable.Range(10, 25), i => Assert.Contains($"[m{i}]", vm.LostMessage));
    }

    // ---- Opened from a rule ----

    [Fact]
    public async Task Opens_on_the_filter_a_rule_asks_for()
    {
        var vm = await Open(M0("a") with { Description = null }, D0("b"));
        vm.SearchText = "zzz";
        vm.Show(DetailsFilter.WithoutDescription);
        Assert.Equal(["a", "b"], vm.Visible.Select(i => i.Name)); // the search does not hide them
        vm.Show(DetailsFilter.WithoutFormat);
        Assert.Equal(["a"], vm.Visible.Select(i => i.Name));

        vm = await Open(D0("b"));
        vm.Show(DetailsFilter.WithoutFormat); // nothing there
        Assert.True(vm.IsWithoutDescriptionFilter);
    }

    [Fact]
    public async Task A_filter_asked_for_while_loading_is_kept()
    {
        var model = M.Model([M0("a") with { Description = null }]);
        var s = new Services();
        var vm = new MeasureDetailsViewModel(model, new ModelWriteFlow(model, Pbi, s, s, s), new EditSession());
        vm.Show(DetailsFilter.WithoutDescription);
        await vm.LoadAsync();
        Assert.True(vm.IsWithoutDescriptionFilter);
        Assert.Single(vm.Visible);
    }

    [Fact]
    public async Task A_page_that_failed_keeps_its_error_when_asked_for_a_filter_or_when_another_page_writes()
    {
        var model = M.Model([M0("a") with { Expression = null! }, M0("b") with { Name = null! }]);
        var s = new Services();
        var writes = new ModelWriteFlow(model, Pbi, s, s, s);
        var vm = new MeasureDetailsViewModel(model, writes, new EditSession());
        vm.Show(DetailsFilter.WithoutFormat); // before the failure
        await vm.LoadAsync();
        vm.Show(DetailsFilter.WithoutDescription); // and after it
        await writes.RunAsync([new ModelChange("t", "m", "a", "b")], new("x", "x", "x"), WriteKind.Write);
        Assert.NotNull(vm.ErrorTitle);
        Assert.False(vm.NoMeasures);
    }

    // ---- Changing what a measure already has ----

    private const string Reais = "\"R$\"\\ #,0.00;-\"R$\"\\ #,0.00;\"R$\"\\ #,0.00";

    private static MeasureSnapshot Done(string name, string format = Reais, string description = "Soma do valor vendido.") =>
        M.Measure(name, "SUM('vendas'[valor])", format: format, description: description);

    private static async Task<MeasureDetailsViewModel> OpenAll(ModelSnapshot model, EditSession? edits = null, Services? services = null)
    {
        var vm = await Open(model, edits, services);
        vm.ShowAllCommand.Execute(null);
        return vm;
    }

    private static void Change(MeasureDetailsViewModel vm, string format, params string[] names)
    {
        vm.SetSelection(vm.Visible.Where(i => names.Contains(i.Name)).ToList());
        vm.StartFormatCommand.Execute(null);
        var group = Assert.Single(vm.Groups);
        group.Selected = group.Options.Single(f => f.Name == format);
    }

    [Fact]
    public async Task Every_visible_measure_is_one_filter_away_and_the_page_still_opens_on_what_is_missing()
    {
        var vm = await Open(M0("a"), Done("pronta"), Done("oculta") with { IsHidden = true }, M0("texto", type: "String"));

        Assert.Equal(DetailsFilter.WithoutFormat, vm.Filter);
        Assert.Equal(["a"], vm.Visible.Select(i => i.Name));
        vm.IsAllFilter = true;

        Assert.Equal(["a", "pronta", "texto"], vm.Visible.Select(i => i.Name));
        Assert.Equal("Todas as medidas 3", vm.AllChip);
        Assert.Equal(["", "Moeda (R$)", "Não usa formato"], vm.Visible.Select(i => i.StatusText));
        Assert.Equal("pronta, tabela medidas, formato Moeda (R$)", Item(vm, "pronta").AutomationName);
        vm.SearchText = "moeda";
        Assert.Equal(["pronta"], vm.Visible.Select(i => i.Name));
    }

    [Fact]
    public async Task With_nothing_missing_the_message_leads_to_every_measure_and_a_reread_stays_there()
    {
        var edits = new EditSession();
        var vm = await Open(M.Model([Done("a")]), edits);
        Assert.True(vm.ShowsNothingPending);
        Assert.False(vm.HasList);

        vm.ShowAllCommand.Execute(null);
        Assert.False(vm.ShowsNothingPending);
        Assert.Equal(["a"], vm.Visible.Select(i => i.Name));
        vm.SearchText = "zzz";
        vm.ClearFiltersCommand.Execute(null);
        Assert.True(vm.IsAllFilter); // there is no other list to go to

        Assert.True((await Open(M.Model([Done("a")]), edits)).IsAllFilter);
        Assert.False((await Open(M.Model([Done("a")]))).IsAllFilter);
    }

    [Fact]
    public async Task The_field_of_a_measure_with_format_opens_only_when_asked_and_starts_at_what_it_has()
    {
        var vm = await OpenAll(M.Model([Done("a"), Done("b")]));
        vm.SetSelection([Item(vm, "a")]);
        Assert.Empty(vm.Groups);
        Assert.Equal("Trocar formato", vm.StartFormatText);
        Assert.Equal("Moeda (R$) · ex.: R$ 1.234,50", vm.Single!.CurrentFormatText);

        vm.StartFormatCommand.Execute(null);
        Assert.Equal("Moeda (R$)", Assert.Single(vm.Groups).Selected!.Name);
        Assert.False(vm.CanStartFormat);
        Assert.False(vm.HasToWrite);

        vm.SetSelection([Item(vm, "b")]);
        vm.SetSelection([Item(vm, "a")]);
        Assert.Empty(vm.Groups); // left without a choice: closed again
    }

    [Fact]
    public async Task Changing_several_formats_shows_each_one_before_and_after_and_undo_brings_each_back()
    {
        var s = new Services();
        var edits = new EditSession();
        var vm = await OpenAll(M.Model([Done("a"), Done("b", "0.000 \"kg\""), Done("c", "#,0")]), edits, s);
        vm.SetSelection(vm.Visible.ToList());
        Assert.Equal("1 com Moeda (R$) · 1 com 0.000 \"kg\" · 1 com Número inteiro", vm.CurrentFormatsText);
        Assert.Equal("Trocar o formato de 3 medidas", vm.StartFormatText);

        Change(vm, "Número inteiro", "a", "b", "c");

        Assert.Equal(2, vm.ToWriteCount); // c already has it
        Assert.Equal("Número inteiro", vm.Groups[0].Selected!.Name);
        Assert.Equal("A gravar: 2 trocas de formato", vm.CardTitle);
        Assert.Equal(SymbolRegular.ArrowSwap20, Item(vm, "a").StatusIcon);

        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.StartsWith("Trocar o formato de 2 medidas?", s.Questions[0]);
        Assert.Contains("O formato que elas têm hoje será substituído.", s.Questions[0]);
        Assert.Contains("[a] (medidas): Moeda (R$) → Número inteiro. Exemplo: 1.235", s.Questions[0]);
        Assert.Contains("[b] (medidas): 0.000 \"kg\" → Número inteiro", s.Questions[0]);
        Assert.Equal([new("medidas", "a", Reais, "#,0", Format), new("medidas", "b", "0.000 \"kg\"", "#,0", Format)], s.Written);

        var undo = new Services();
        vm = await Open(M.Model([Done("a", "#,0"), Done("b", "#,0"), Done("c", "#,0")]), edits, undo);
        Assert.Equal("Formato trocado em 2 medidas", Assert.Single(vm.LastWrites).Title);
        await vm.LastWrites[0].UndoCommand.ExecuteAsync(null);
        Assert.Equal([Reais, "0.000 \"kg\""], undo.Written.Select(c => c.After));
    }

    [Fact]
    public async Task A_mix_of_new_and_changed_says_how_many_are_changes()
    {
        var s = new Services();
        var vm = await OpenAll(M.Model([M0("a"), Done("b"), M0("c")]), services: s);
        vm.SetSelection(vm.Visible.ToList());
        Assert.Equal("2 sem formato · 1 com Moeda (R$)", vm.CurrentFormatsText);

        Assert.Equal("Formato para 2 medidas", vm.Groups[0].Label);
        Change(vm, "Número inteiro", "a", "b", "c");
        Assert.Equal("Formato para 3 medidas (2 sem formato e 1 para trocar)", vm.Groups[0].Label);
        Assert.Equal("A gravar: 3 formatos (1 troca)", vm.CardTitle);
        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.StartsWith("Gravar o formato de 3 medidas?\n1 medida já tem formato, que será substituído; as outras 2 estão sem formato.", s.Questions[0]);
        Assert.Contains("[b] (medidas): Moeda (R$) →", s.Questions[0].Split("\n\n")[1].Split('\n')[0]); // changes first
    }

    [Fact]
    public async Task Canceling_a_change_or_choosing_what_it_has_writes_nothing()
    {
        var edits = new EditSession();
        var vm = await OpenAll(M.Model([Done("a")]), edits);
        Change(vm, "Número inteiro", "a");
        vm.Groups[0].Selected = vm.Groups[0].Options.Single(f => f.Name == "Moeda (R$)");
        Assert.False(vm.HasToWrite);
        Assert.Null(edits.CloseQuestion);

        vm.Groups[0].Selected = vm.Groups[0].Options[0];
        Assert.Equal("Cancelar troca", vm.ClearText);
        vm.ClearChoiceCommand.Execute(null);
        Assert.False(vm.HasToWrite);
        Assert.Empty(vm.Groups);
        Assert.True(vm.CanStartFormat);
        Assert.Null(edits.CloseQuestion);
    }

    [Fact]
    public async Task Dynamic_formats_and_text_measures_have_no_field_and_say_why()
    {
        var vm = await OpenAll(M.Model([Done("d") with { FormatStringExpression = "\"0\"" }, Done("t") with { DataType = "String", FormatString = null }]));

        foreach (var (name, reason) in new[] { ("d", "dinâmico"), ("t", "texto") })
        {
            vm.SetSelection([Item(vm, name)]);
            Assert.Empty(vm.Groups);
            Assert.False(vm.CanStartFormat);
            Assert.Contains(reason, vm.Single!.NoFormatReason);
            Assert.True(vm.Single.CanStartDescription);
        }
    }

    [Fact]
    public async Task A_change_made_over_another_value_waits_for_the_user()
    {
        var edits = new EditSession();
        Change(await OpenAll(M.Model([Done("a")]), edits), "Número inteiro", "a");

        var s = new Services();
        var vm = await Open(M.Model([Done("a", "0.0")]), edits, s);
        Assert.Equal((0, 1), (vm.ToWriteCount, vm.BlockedCount));
        vm.SetSelection(vm.Visible.ToList());
        Assert.Equal("O formato mudou no Power BI depois da sua escolha. Agora é: 0.0.", vm.BlockedMessage);
        Assert.True(vm.CanKeepMine);

        vm.KeepMineCommand.Execute(null);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal([new ModelChange("medidas", "a", "0.0", "#,0", Format)], s.Written);
    }

    [Fact]
    public async Task Keeping_the_choice_lasts_after_another_read()
    {
        var edits = new EditSession();
        Change(await OpenAll(M.Model([Done("a")]), edits), "Número inteiro", "a");
        var changed = M.Model([Done("a", "0.0")]);
        var vm = await Open(changed, edits);
        vm.SetSelection(vm.Visible.ToList());
        vm.KeepMineCommand.Execute(null);

        Assert.Equal((1, 0), await Open(changed, edits) is var again ? (again.ToWriteCount, again.BlockedCount) : default);
    }

    [Fact]
    public async Task A_description_is_edited_from_the_text_the_measure_has()
    {
        var s = new Services();
        var edits = new EditSession();
        var vm = await OpenAll(M.Model([Done("a"), Done("b")]), edits, s);
        vm.SetSelection([Item(vm, "a")]);
        Assert.True(vm.Single!.CanStartDescription);
        Assert.False(vm.Single.ShowsDescriptionBox);

        vm.StartDescriptionCommand.Execute(null);
        Assert.Equal("Soma do valor vendido.", vm.Single.Description);
        Assert.False(vm.HasToWrite); // the same text is no change
        Assert.Null(edits.CloseQuestion);

        vm.Single.Description = "";
        Assert.Contains("não pode ficar vazia", vm.Single.DescriptionProblemText);
        Assert.False(vm.HasToWrite);
        vm.Single.Description = "A!";
        Assert.Contains("só repete o nome", vm.Single.DescriptionProblemText);
        Assert.False(vm.HasToWrite);

        vm.Single.Description = "Soma do valor vendido, sem devoluções.";
        Assert.Equal("A gravar: 1 troca de descrição", vm.CardTitle);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.StartsWith("Trocar a descrição de 1 medida?", s.Questions[0]);
        Assert.Contains("\"Soma do valor vendido.\" → \"Soma do valor vendido, sem devoluções.\"", s.Questions[0]);
        Assert.Equal([new ModelChange("medidas", "a", "Soma do valor vendido.", "Soma do valor vendido, sem devoluções.", ModelProperty.Description)], s.Written);
    }

    [Fact]
    public async Task Leaving_or_canceling_the_edit_brings_the_text_back()
    {
        var edits = new EditSession();
        var vm = await OpenAll(M.Model([Done("a"), Done("b")]), edits);
        vm.SetSelection([Item(vm, "a")]);
        vm.StartDescriptionCommand.Execute(null);
        vm.SetSelection([Item(vm, "b")]);
        Assert.True(Item(vm, "a").CanStartDescription);

        vm.StartDescriptionCommand.Execute(null);
        vm.Single!.Description = "Outra coisa.";
        vm.CancelDescriptionCommand.Execute(null);
        Assert.True(vm.Single.CanStartDescription);
        Assert.False(vm.HasToWrite);
        Assert.Null(edits.CloseQuestion);
    }

    [Fact]
    public async Task A_description_that_changed_in_the_model_is_not_overwritten_without_asking()
    {
        var edits = new EditSession();
        var vm = await OpenAll(M.Model([Done("a")]), edits);
        vm.SetSelection([Item(vm, "a")]);
        vm.StartDescriptionCommand.Execute(null);
        vm.Single!.Description = "Minha versão.";

        vm = await Open(M.Model([Done("a", description: "Versão do colega.")]), edits);
        vm.SetSelection(vm.Visible.ToList());
        Assert.Equal((0, 1), (vm.ToWriteCount, vm.BlockedCount));
        Assert.Contains("mudou no Power BI", vm.BlockedMessage);
        Assert.True(vm.Single!.IsDescriptionReadOnly);
        Assert.Equal("Versão do colega.", vm.Single.CurrentDescription);

        vm.KeepMineCommand.Execute(null);
        Assert.Equal((1, 0), (vm.ToWriteCount, vm.BlockedCount));
        Assert.False(vm.Single.IsDescriptionReadOnly);
    }

    // ---- A format typed by the user ----

    private static async Task<(MeasureDetailsViewModel Vm, FormatGroup Group)> OpenOwn(ModelSnapshot model, EditSession? edits = null, Services? services = null)
    {
        var vm = await OpenAll(model, edits, services);
        vm.SetSelection(vm.Visible.ToList());
        vm.StartFormatCommand.Execute(null);
        var group = Assert.Single(vm.Groups);
        group.Selected = FormatGroup.Own;
        return (vm, group);
    }

    [Fact]
    public async Task A_typed_format_is_written_once_it_is_accepted_and_survives_a_reread()
    {
        var s = new Services();
        var edits = new EditSession();
        var (vm, g) = await OpenOwn(M.Model([M0("a"), M0("b")]), edits);
        Assert.Null(g.OwnProblem); // empty is not a mistake yet
        Assert.False(vm.HasToWrite);

        g.OwnText = "#,0.0 kg";
        Assert.False(vm.HasToWrite);
        Assert.NotNull(g.OwnProblem);
        Assert.Equal("Usar #,0.0\" kg\"", g.UseFixText);
        g.UseFixCommand.Execute(null);
        Assert.Null(g.OwnProblem);
        Assert.Equal(new("1.234,5", "1.234,5 kg", "-1.234,5 kg", "0,0 kg"), g.OwnExample);
        Assert.Equal(2, vm.ToWriteCount);

        vm = await Open(M.Model([M0("a"), M0("b")]), edits, s);
        vm.SetSelection(vm.Visible.ToList());
        Assert.Equal(FormatGroup.Own, vm.Groups[0].Selected);
        Assert.Equal("#,0.0\" kg\"", vm.Groups[0].OwnText);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("[a] (medidas): sem formato → Formato próprio #,0.0\" kg\". Exemplo: 1.234,5 kg", s.Questions[0]);
        Assert.All(s.Written, c => Assert.Equal("#,0.0\" kg\"", c.After));
        Assert.Equal(2, s.Written.Count);
    }

    [Theory]
    [InlineData("#.##0,00")]
    [InlineData("0,00")]
    [InlineData("abc")]
    [InlineData("#,0 kg")]
    [InlineData("#,0,\" mil")]
    [InlineData("#,0,\" mil\"")]
    [InlineData("#,0.0,,\" Mi\"")]
    [InlineData("[Red]#,0")]
    [InlineData("0;0;0;0")]
    [InlineData("\"texto\"")]
    [InlineData("  ")]
    public async Task A_refused_text_takes_back_the_choice_and_is_never_written(string text)
    {
        var edits = new EditSession();
        var (vm, g) = await OpenOwn(M.Model([M0("a")]), edits);
        g.OwnText = "0.0";
        Assert.True(vm.HasToWrite);

        g.OwnText = text;

        Assert.False(vm.HasToWrite);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Null(edits.CloseQuestion);
        Assert.Null(g.OwnExample);
    }

    [Fact]
    public async Task Typing_does_not_take_the_measure_out_of_the_list()
    {
        var (vm, g) = await OpenOwn(M.Model([M0("a")]));
        g.OwnText = "0.0";
        vm.IsToWriteFilter = true;
        g = vm.Groups[0];

        g.OwnText = "0.0 x";
        Assert.Single(vm.Visible);
        Assert.Same(g, vm.Groups[0]); // the box is not rebuilt: it would lose the focus

        vm.SetSelection([]);
        Assert.Contains("não foi guardado", vm.CardHint);
        vm.DropStaleRows();
        Assert.False(vm.IsToWriteFilter);
    }

    [Fact]
    public async Task The_box_starts_at_what_was_chosen_and_the_list_closes_it()
    {
        var (vm, g) = await OpenOwn(M.Model([Done("a")]));
        Assert.Equal(Reais, g.OwnText);
        Assert.False(vm.HasToWrite);

        g.OwnText = "0.0";
        g.Selected = g.Options.Single(f => f.Name == "Número inteiro");
        Assert.False(g.IsOwn);
        Assert.Equal("Número inteiro", g.Selected!.Name);
        Assert.Equal("Número inteiro", Item(vm, "a").StatusText);

        vm.ClearChoiceCommand.Execute(null);
        Assert.False(vm.HasToWrite);
    }

    [Fact]
    public async Task Dates_only_have_the_list()
    {
        var vm = await Open(M0("d", type: "DateTime"));
        vm.SetSelection(vm.Visible.ToList());

        Assert.DoesNotContain(FormatGroup.Own, vm.Groups[0].Options);
    }

    [Fact]
    public async Task A_format_that_goes_wrong_in_the_visual_has_its_own_filter_and_opens_with_the_fix()
    {
        var s = new Services();
        var vm = await Open(M.Model([Done("certa"), Done("mil", "#,0,\" mil\""), Done("estranha", "[$-416]#,0.00"), Done("oculta", "0,00") with { IsHidden = true },
            Done("data", "0,00") with { DataType = "DateTime" }]), services: s);

        Assert.True(vm.IsBadFormatFilter); // nothing else is pending
        Assert.Equal("Formato com problema 1", vm.BadFormatChip);
        Assert.Equal(["mil"], vm.Visible.Select(i => i.Name));
        Assert.Equal("Formato com problema", vm.Visible[0].StatusText);

        vm.SetSelection(vm.Visible.ToList());
        vm.StartFormatCommand.Execute(null);
        var g = vm.Groups[0];
        Assert.Equal("#,0,\" mil\"", g.OwnText);
        Assert.False(vm.HasToWrite);
        g.UseFixCommand.Execute(null);
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal([new ModelChange("medidas", "mil", "#,0,\" mil\"", "#,0,.0\" mil\"", Format)], s.Written);
    }

    [Fact]
    public async Task The_page_still_opens_on_what_is_missing_when_there_is_also_a_bad_format()
    {
        var vm = await Open(M0("a"), Done("mil", "#,0,\" mil\""));
        Assert.Equal(DetailsFilter.WithoutFormat, vm.Filter);
        Assert.True(vm.HasBadFormat);
    }

    [Fact]
    public async Task Several_stale_descriptions_are_kept_one_at_a_time()
    {
        var edits = new EditSession();
        var vm = await OpenAll(M.Model([Done("a"), Done("b")]), edits);
        foreach (var name in new[] { "a", "b" })
        {
            vm.SetSelection([Item(vm, name)]);
            vm.StartDescriptionCommand.Execute(null);
            vm.Single!.Description = $"Texto novo de {name}, meu.";
        }

        vm = await OpenAll(M.Model([Done("a", description: "Outro texto."), Done("b", description: "Mais um texto.")]), edits);
        vm.SetSelection(vm.Visible.ToList());
        Assert.False(vm.CanKeepMine);
        vm.KeepMineCommand.Execute(null);
        Assert.False(vm.HasToWrite);

        vm.SetSelection([Item(vm, "a")]);
        vm.KeepMineCommand.Execute(null);
        Assert.Equal(1, vm.ToWriteCount);
    }

    [Fact]
    public async Task Thousands_of_measures_change_filter_without_a_noticeable_wait()
    {
        var vm = await Open(M.Model([.. Enumerable.Range(0, 3000).Select(i => i % 3 == 0 ? M0($"m{i:0000}") : Done($"m{i:0000}"))]));
        var elapsed = TimeSpan.Zero;
        var ui = new Thread(() =>
        {
            var list = new System.Windows.Controls.ListView { ItemsSource = vm.Visible, Height = 600, Width = 400 };
            list.Measure(new(400, 600));
            list.Arrange(new(0, 0, 400, 600));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            vm.IsAllFilter = true;
            list.SelectAll();
            vm.SetSelection(list.SelectedItems.OfType<DetailsItem>().ToList());
            vm.StartFormatCommand.Execute(null);
            vm.Groups[0].Selected = FormatGroup.Own;
            vm.Groups[0].OwnText = "#,0.0";
            elapsed = clock.Elapsed;
        });
        ui.SetApartmentState(ApartmentState.STA); // WPF controls need it
        ui.Start();
        ui.Join();
        Assert.Equal(3000, vm.ToWriteCount);
        Assert.True(elapsed < TimeSpan.FromSeconds(3), $"{elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public async Task Coming_back_after_a_refused_text_starts_again_at_the_current_format()
    {
        var (vm, g) = await OpenOwn(M.Model([Done("a")]));
        g.OwnText = "0,00";
        vm.SetSelection([]);
        vm.SetSelection(vm.Visible.ToList());

        Assert.Empty(vm.Groups);
        vm.StartFormatCommand.Execute(null);
        Assert.Equal("Moeda (R$)", vm.Groups[0].Selected!.Name);
    }

    [Fact]
    public async Task A_typed_text_that_is_in_the_list_shows_as_the_list_option_later()
    {
        var (vm, g) = await OpenOwn(M.Model([M0("a")]));
        g.OwnText = "#,0";
        Assert.True(g.IsOwn); // not while typing: "#,0.00" goes through "#,0"

        vm.SetSelection([]);
        vm.SetSelection(vm.Visible.ToList());
        Assert.False(vm.Groups[0].IsOwn);
        Assert.Equal("Número inteiro", vm.Groups[0].Selected!.Name);
    }
}
