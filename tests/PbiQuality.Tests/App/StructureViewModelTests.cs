using System.Diagnostics;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class StructureViewModelTests
{
    private static readonly PowerBiInstance Pbi = new(1, "vendas", @"C:\x\vendas.pbix");

    private sealed class Services : IModelService, IBackupStore, IConfirmationService
    {
        public List<string> Questions { get; } = [];
        public List<ModelChange> Written { get; } = [];
        public List<WriteBatch> Batches { get; } = [];
        public string Folder => @"C:\backups";
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) { Questions.Add($"{title}\n{message}\n{primary}"); return Task.FromResult(true); }
        public Task<string> SaveAsync(ModelBackup backup) => Task.FromResult("b.json");
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) { Written.AddRange(changes); return Task.FromResult(new ApplyResult(changes, [])); }
        public Task<BackupList> ListAsync(string? modelPath, string databaseId) => Task.FromResult(new BackupList([], 0));
        public void OpenFolder(string? selectFile = null) { }
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => throw new NotSupportedException();
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => throw new NotSupportedException();
        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static TableSnapshot Table(string name, params ColumnSnapshot[] columns) => new() { Name = name, Description = "Tem descrição", Columns = columns };

    private static ModelSnapshot Model(params TableSnapshot[] tables) => new() { DatabaseName = "db", DatabaseId = "id", Tables = tables };

    /// <summary>vendas: a foreign key, a year that is summed and a plain column without description. produto: key and name.</summary>
    private static ModelSnapshot Sample(bool measures = false) => Model(
        Table("vendas", M.Col("vendas", "id_produto", "Int64", summarize: "Sum"), M.Col("vendas", "ano", "Int64", summarize: "Sum"), M.Col("vendas", "obs", "String", description: null))
            with { Measures = measures ? [M.Measure("Total", "1") with { Table = "vendas" }] : [] },
        Table("produto", M.Col("produto", "id", "Int64", summarize: "None", key: true), M.Col("produto", "nome", "String")))
        with { Relationships = [M.Rel("vendas", "id_produto", "produto", "id")] };

    private static UsageAnalysis Usage(ModelSnapshot model, string[] used, bool failed = false) => UsageAnalyzer.Analyze(model,
        [new ReportUsage("r.pbix", ReportFormat.PbixLegacy, DateTime.Now, used.Select(c => new FieldUse(new FieldRef("vendas", c, FieldKind.Column), new UsageLocation(UsageSource.Visual, "Home", "Cartão"))).ToList())],
        failed ? [new ReportFailure("x.pbix", "não abriu")] : []);

    private static StructureViewModel Open(ModelSnapshot model, EditSession? edits = null, Services? services = null, UsageAnalysis? usage = null)
    {
        services ??= new Services();
        edits ??= new EditSession();
        edits.OpenModel(model, Pbi);
        var writes = new ModelWriteFlow(model, Pbi, services, services, services);
        writes.Written += batch => { services.Batches.Add(batch); edits.AddWrite(batch); };
        var vm = new StructureViewModel(model, writes, edits);
        vm.Load();
        if (usage is not null) vm.ApplyUsage(usage);
        vm.ApplyRules(RuleEngine.Run(new RuleContext(model, usage)).Findings);
        return vm;
    }

    private static StructureItem Item(StructureViewModel vm, string reference)
    {
        vm.IsAllFilter = true;
        return vm.Visible.Single(i => i.Reference == reference);
    }

    private static void Select(StructureViewModel vm, params string[] references)
    {
        var items = references.Select(r => Item(vm, r)).ToList();
        vm.SetSelection(items);
    }

    [Fact]
    public void The_lists_are_the_findings_of_the_rules()
    {
        var model = Sample();
        var vm = Open(model);
        string[] In(StructureFilter f) { vm.Filter = f; return vm.Visible.Select(i => i.Reference).ToArray(); }

        Assert.True(vm.IsHideFilter);
        Assert.Equal(["vendas[id_produto]"], In(StructureFilter.Hide));
        Assert.Equal(["vendas[ano]"], In(StructureFilter.NoSummary));
        Assert.Equal(["vendas[obs]"], In(StructureFilter.WithoutDescription));
        Assert.Equal(["produto", "produto[id]", "produto[nome]", "vendas", "vendas[ano]", "vendas[id_produto]", "vendas[obs]"], In(StructureFilter.All));
        Assert.Equal((2, "2 colunas para ajustar"), (vm.PendingCount, vm.PendingText));
        Assert.Equal(["vendas[id_produto] → produto[id]"], Item(vm, "produto[id]").Relationships);
    }

    [Fact]
    public async Task What_was_chosen_is_written_together_after_one_question()
    {
        var services = new Services();
        var vm = Open(Sample(), services: services, usage: Usage(Sample(), ["id_produto"]));
        Select(vm, "vendas[id_produto]");
        Assert.Contains("continuam iguais", vm.HideNote);
        Assert.Equal(("Onde aparece (1)", "Home › Cartão"), (vm.PlacesTitle, vm.PlacesText));
        vm.IsHideMarked = true;
        Select(vm, "vendas[ano]");
        vm.IsStopMarked = true;
        Select(vm, "vendas");
        vm.StartDescriptionCommand.Execute(null);
        vm.Single!.Description = "  Uma linha por venda.\r\nSem devoluções. ";
        Assert.Equal(("A gravar: 1 para ocultar, 1 para não resumir e 1 descrição", "Gravar 3 alterações"), (vm.CardTitle, vm.ApplyText));

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(
        [
            new("vendas", "", "Tem descrição", "Uma linha por venda.\nSem devoluções.", ModelProperty.TableDescription),
            new("vendas", "ano", "Sum", "None", ModelProperty.ColumnSummarizeBy),
            new("vendas", "id_produto", "false", "true", ModelProperty.ColumnIsHidden),
        ], services.Written);
        var question = Assert.Single(services.Questions);
        Assert.StartsWith("Gravar 3 alterações?", question);
        Assert.Contains("vendas[id_produto]: aparece em 1 lugar dos relatórios", question);
        Assert.Contains("vendas[ano]: Soma → Não resumir", question);
        Assert.Contains("vendas (tabela): \"Tem descrição\" → \"Uma linha por venda. Sem devoluções.\"", question);
        Assert.Contains("backup", question);
    }

    [Fact]
    public void The_shortcut_needs_every_report_and_leaves_out_what_a_visual_uses()
    {
        var model = Model(Table("vendas", M.Col("vendas", "k1", "Int64"), M.Col("vendas", "k2", "Int64"), M.Col("vendas", "nome", "String")), Table("d", M.Col("d", "id", "Int64", key: true, summarize: "None"), M.Col("d", "x", "String")))
            with { Relationships = [M.Rel("vendas", "k1", "d", "id"), M.Rel("vendas", "k2", "d", "id", active: false)] };

        var none = Open(model);
        Assert.False(none.MarkHideCommand.CanExecute(null));
        Assert.Contains("é preciso ler o relatório", none.ShortcutNote);
        none.SetSelection(none.Visible.Take(1));
        Assert.Contains("Nenhum relatório foi lido", none.HideNote);
        none.IsHideMarked = true; // by hand it is always possible
        Assert.Equal(1, none.ToWriteCount);

        var some = Open(model, usage: Usage(model, [], failed: true));
        Assert.False(some.MarkHideCommand.CanExecute(null));
        Assert.Contains("todos os relatórios", some.ShortcutNote);

        var all = Open(model, usage: Usage(model, ["k1"]));
        Assert.Contains("1 aparece em relatório e fica de fora", all.ShortcutNote);
        Assert.True(all.ShowsShortcutNote);
        Assert.Equal("Marcar 1 para ocultar", all.MarkHideText);
        all.MarkHideCommand.Execute(null);
        Assert.Equal((false, true), (Item(all, "vendas[k1]").WillHide, Item(all, "vendas[k2]").WillHide));
        Assert.Equal("1 coluna para ocultar.", all.Announcement);

        var onlyUsed = Open(model, usage: Usage(model, ["k1", "k2"]));
        Assert.Equal((false, true, "As 2 aparecem em relatório: decida uma a uma."), (onlyUsed.ShowsMarkHide, onlyUsed.ShowsShortcut, onlyUsed.ShortcutNote));
    }

    [Fact]
    public void The_last_visible_column_of_a_table_without_measures_stays()
    {
        var vm = Open(Sample());
        Select(vm, "produto[id]", "produto[nome]");
        vm.IsHideMarked = true; // both at once: the second one would empty the table

        Assert.Equal((true, false), (Item(vm, "produto[id]").WillHide, Item(vm, "produto[nome]").WillHide));
        Assert.Equal("1 coluna para ocultar. produto[nome] continua visível: sem ela e sem medidas visíveis, a tabela sumiria do painel de campos.", vm.Announcement);
        Assert.Null(vm.IsHideMarked); // one yes, one no

        var withMeasure = Open(Sample(measures: true));
        Select(withMeasure, "vendas[id_produto]", "vendas[ano]", "vendas[obs]");
        withMeasure.IsHideMarked = true;
        Assert.Equal(3, withMeasure.ToWriteCount);
    }

    [Fact]
    public void A_choice_that_would_now_empty_the_table_is_undone_when_the_model_is_read_again()
    {
        var edits = new EditSession();
        var vm = Open(Sample(), edits);
        Select(vm, "produto[id]");
        vm.IsHideMarked = true;

        var changed = Sample();
        changed = changed with { Tables = [changed.Tables[0], changed.Tables[1] with { Columns = [changed.Tables[1].Columns[0], changed.Tables[1].Columns[1] with { IsHidden = true }] }] };
        Assert.Equal(0, Open(changed, edits).ToWriteCount);
        Assert.Null(edits.Draft("produto", "id", ModelProperty.ColumnIsHidden));
    }

    [Theory]
    [InlineData(TableKind.CalculationGroup, "grupo de cálculo")]
    [InlineData(TableKind.FieldParameter, "parâmetro de campo")]
    public void What_power_bi_keeps_can_be_seen_but_not_changed(TableKind kind, string reason)
    {
        var model = Model(Table("t", M.Col("t", "c", "Int64", summarize: "Sum", description: null)) with { Kind = kind }, Table("LocalDateTable_1", M.Col("LocalDateTable_1", "Ano")) with { Kind = TableKind.AutoDate });
        var vm = Open(model);
        Select(vm, "t[c]");
        Assert.Contains(reason, vm.Single!.ProtectedReason);
        Assert.Equal((false, false, false, false), (vm.CanHideAny, vm.CanStopAny, vm.HasColumns, vm.Single.ShowsDescriptionBox));
        Assert.DoesNotContain(vm.Visible, i => i.Table.StartsWith("LocalDateTable_"));
    }

    [Theory]
    [InlineData("OBS", "só repete o nome da coluna")]
    [InlineData("vendas obs", "só repete o nome da tabela e da coluna")]
    [InlineData("Vendas[obs]", "só repete o nome da tabela e da coluna")]
    [InlineData("...", "não tem texto")]
    [InlineData("Observação do vendedor", null)]
    public void A_description_that_only_repeats_the_name_is_refused(string text, string? problem)
    {
        var vm = Open(Sample());
        Select(vm, "vendas[obs]");
        vm.Single!.Description = text;
        Assert.Equal((problem is null, problem is null), (vm.HasToWrite, vm.ApplyCommand.CanExecute(null)));
        if (problem is not null) Assert.Contains(problem, vm.Single.DescriptionProblem);
        Assert.True(vm.HasDrafts);
    }

    [Fact]
    public void A_text_that_changed_in_power_bi_is_not_overwritten_until_the_user_says_so()
    {
        var edits = new EditSession();
        var vm = Open(Sample(), edits);
        Select(vm, "vendas[obs]");
        vm.Single!.Description = "Minha descrição";

        var model = Sample();
        model = model with { Tables = [model.Tables[0] with { Columns = [.. model.Tables[0].Columns.Take(2), model.Tables[0].Columns[2] with { Description = "De outra pessoa" }] }, model.Tables[1]] };
        vm = Open(model, edits);
        Select(vm, "vendas[obs]");
        Assert.Equal((false, true), (vm.HasToWrite, vm.Single!.IsDescriptionStale));

        vm.KeepMineCommand.Execute(null);
        Assert.Equal(new ModelChange("vendas", "obs", "De outra pessoa", "Minha descrição", ModelProperty.ColumnDescription), Assert.Single(vm.Single!.Changes()));
        Assert.Equal("De outra pessoa", edits.Draft("vendas", "obs", ModelProperty.ColumnDescription)!.Before);

        vm.CancelDescriptionCommand.Execute(null);
        Assert.False(vm.HasDrafts);
        Assert.Null(edits.Draft("vendas", "obs", ModelProperty.ColumnDescription));
    }

    [Fact]
    public async Task Fixing_takes_the_finding_away_when_the_model_is_read_again_and_undo_brings_it_back()
    {
        var model = Sample();
        static string[] Rules(ModelSnapshot m) => RuleEngine.Run(new RuleContext(m)).Findings.Select(f => f.RuleId).Where(r => r is "MOD004" or "MOD010" or "DOC005" or "DOC006").Order().ToArray();
        Assert.Equal(["DOC006", "MOD004", "MOD010"], Rules(model));
        var vendas = model.Tables[0];
        var written = model with { Tables = [vendas with { Columns = [vendas.Columns[0] with { IsHidden = true }, vendas.Columns[1] with { SummarizeBy = "None" }, vendas.Columns[2] with { Description = "Observação do vendedor" }] }, model.Tables[1]] };
        Assert.Empty(Rules(written));

        var (edits, services) = (new EditSession(), new Services());
        var vm = Open(model, edits, services);
        Select(vm, "vendas[id_produto]");
        vm.IsHideMarked = true;
        await vm.ApplyCommand.ExecuteAsync(null);

        vm = Open(written, edits, services);
        Assert.True(vm.NothingPending);
        var notice = Assert.Single(vm.LastWrites);
        Assert.Equal("1 coluna ocultada", notice.Title);
        await notice.UndoCommand.ExecuteAsync(null);
        Assert.Equal(new ModelChange("vendas", "id_produto", "true", "false", ModelProperty.ColumnIsHidden), services.Written[^1]);
    }

    [Fact]
    public void With_several_writes_only_the_most_recent_stays_open()
    {
        var model = Sample();
        ModelChange Of(ModelProperty p, string before, string after) => new("vendas", p == ModelProperty.TableDescription ? "" : "ano", before, after, p);
        var (hide, stop, text, table) = (Of(ModelProperty.ColumnIsHidden, "false", "true"), Of(ModelProperty.ColumnSummarizeBy, "Sum", "None"),
            Of(ModelProperty.ColumnDescription, "", "x"), Of(ModelProperty.TableDescription, "", "y"));
        var edits = new EditSession();
        WriteBatch Batch(string path, ModelChange[] changes, params SkippedChange[] skipped) => new(model.DatabaseId, changes, skipped, path, WriteKind.Write);

        edits.AddWrite(Batch("1", [text, hide]));
        var two = Open(model, edits);
        Assert.Equal((2, 1, 1), (two.LastWrites.Count, two.FirstWrites.Count, two.MoreWrites.Count));
        Assert.Equal("Mais 1 resultado desta gravação", two.MoreWritesText);

        edits.AddWrite(Batch("2", [], new SkippedChange(stop, SkipReason.ChangedSinceRead)));
        edits.AddWrite(Batch("3", [table]));
        var vm = Open(model, edits);
        Assert.Equal(4, vm.LastWrites.Count);
        Assert.Equal(ModelProperty.TableDescription, Assert.Single(vm.FirstWrites).Property);
        Assert.Equal([ModelProperty.ColumnSummarizeBy, ModelProperty.ColumnIsHidden, ModelProperty.ColumnDescription], vm.MoreWrites.Select(w => w.Property));
        Assert.Equal(("Mais 3 gravações nesta sessão, 1 com aviso", "Mais 3, 1 com aviso"), (vm.MoreWritesText, vm.MoreWritesShort));
        Assert.All(vm.MoreWrites.Where(w => w.Batch.Changes.Count > 0), w => Assert.True(w.CanUndo));
    }

    [Fact]
    public void Each_table_without_measures_keeps_one_column()
    {
        ColumnSnapshot[] Two(string t) => [M.Col(t, "x", "String"), M.Col(t, "y", "String")];
        var vm = Open(Model(Table("a", Two("a")), Table("b", Two("b"))));
        vm.IsAllFilter = true;
        vm.SetSelection(vm.Visible.ToList());
        vm.IsHideMarked = true;
        Assert.Equal(["a[x]", "b[x]"], vm.Visible.Where(i => i.WillHide).Select(i => i.Reference));
        Assert.Contains("2 colunas continuam visíveis", vm.Announcement);
    }

    [Fact]
    public void A_choice_that_no_longer_applies_is_dropped_and_said()
    {
        var edits = new EditSession();
        var vm = Open(Sample(), edits);
        Select(vm, "vendas[ano]");
        vm.IsStopMarked = true;

        var model = Sample();
        model = model with { Tables = [model.Tables[0] with { Columns = [model.Tables[0].Columns[0], model.Tables[0].Columns[1] with { DataType = "String" }, model.Tables[0].Columns[2]] }, model.Tables[1]] };
        vm = Open(model, edits);
        Assert.Null(edits.Draft("vendas", "ano", ModelProperty.ColumnSummarizeBy));
        Assert.Equal("vendas[ano]: a coluna mudou no Power BI, e a escolha feita aqui não vale mais.", vm.CardHint);
    }

    [Fact]
    public void A_summary_changed_in_power_bi_after_the_choice_is_not_overwritten()
    {
        var edits = new EditSession();
        var vm = Open(Sample(), edits);
        Select(vm, "vendas[ano]");
        vm.IsStopMarked = true;
        Assert.True(Item(Open(Sample(), edits), "vendas[ano]").WillStopSummarizing); // the same model keeps it

        var model = Sample();
        model = model with { Tables = [model.Tables[0] with { Columns = [model.Tables[0].Columns[0], model.Tables[0].Columns[1] with { SummarizeBy = "Count" }, model.Tables[0].Columns[2]] }, model.Tables[1]] };
        vm = Open(model, edits);
        Assert.False(vm.HasToWrite);
        Assert.Contains("vendas[ano]: a coluna mudou no Power BI", vm.CardHint);
    }

    [Fact]
    public void Screen_readers_get_the_line_without_symbols()
    {
        var vm = Open(Sample(), usage: Usage(Sample(), ["id_produto"]));
        Assert.Equal("id_produto, coluna da tabela vendas, para ocultar, aparece em 1 lugar dos relatórios", Item(vm, "vendas[id_produto]").AutomationName);
        Assert.Equal("vendas, tabela com 3 colunas", Item(vm, "vendas").AutomationName);
        Select(vm, "vendas[id_produto]");
        vm.IsHideMarked = true;
        Assert.Equal("id_produto, coluna da tabela vendas, a gravar: Ocultar, aparece em 1 lugar dos relatórios", Item(vm, "vendas[id_produto]").AutomationName);
    }

    [Fact]
    public void When_the_rules_fail_the_page_opens_and_does_not_say_that_all_is_well()
    {
        var model = Sample();
        var s = new Services();
        var vm = new StructureViewModel(model, new ModelWriteFlow(model, Pbi, s, s, s), new EditSession());
        vm.Load();
        vm.ApplyRules([], incomplete: true);
        Assert.Equal((false, true, false), (vm.IsLoading, vm.HasList, vm.NothingPending));
        Assert.Contains("Nem todas as regras puderam ser avaliadas", vm.Subtitle);
        vm.ApplyRules([]);
        Assert.True(vm.NothingPending);
    }

    [Fact]
    public async Task What_a_report_read_later_uses_comes_first_in_the_question()
    {
        var (services, model) = (new Services(), Sample(measures: true));
        var vm = Open(model, services: services, usage: Usage(model, []));
        Select(vm, "vendas[ano]", "vendas[obs]");
        vm.IsHideMarked = true;
        vm.ApplyUsage(Usage(model, ["obs"]));
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("vendas[obs]: aparece em 1 lugar dos relatórios\nvendas[ano]", services.Questions[0]);
    }

    [Fact]
    public void A_restore_of_several_pages_says_where_the_rest_is()
    {
        var edits = new EditSession();
        edits.OpenModel(Sample(), Pbi);
        edits.AddWrite(new WriteBatch("id", [new("vendas", "ano", "true", "false", ModelProperty.ColumnIsHidden), new("vendas", "Total", "a", "b", ModelProperty.Description)], [], "b.json", WriteKind.Restore));
        Assert.Contains("está em Ajustar medidas.", Open(Sample(), edits).AlsoText);

        var s = new Services();
        Assert.Contains("está em Colunas e tabelas.", new MeasureDetailsViewModel(Sample(), new ModelWriteFlow(Sample(), Pbi, s, s, s), edits).AlsoText);

        // Another write, all of it in this page: the sentence would be about the older one.
        edits.AddWrite(new WriteBatch("id", [new("vendas", "ano", "Sum", "None", ModelProperty.ColumnSummarizeBy)], [], "c.json", WriteKind.Write));
        Assert.Null(Open(Sample(), edits).AlsoText);
    }

    [Fact]
    public void Three_thousand_columns_are_filtered_selected_and_marked_in_half_a_second()
    {
        var model = Model(Enumerable.Range(0, 30).Select(t => Table($"t{t:00}", Enumerable.Range(0, 100).Select(c => M.Col($"t{t:00}", $"c{c:000}", "Int64", summarize: "Sum")).ToArray())).ToArray());
        var vm = Open(model);

        var time = Stopwatch.StartNew();
        vm.IsAllFilter = true;
        vm.SearchText = "c";
        vm.SetSelection(vm.Visible.ToList());
        vm.IsHideMarked = true;
        time.Stop();

        Assert.Equal(3000 - 30, vm.ToWriteCount); // one stays in each table
        Assert.True(time.ElapsedMilliseconds < 500, $"{time.ElapsedMilliseconds} ms");
    }
}
