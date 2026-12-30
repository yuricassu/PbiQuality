using System.IO;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Files.Versions;
using PbiQuality.Core.Model;

namespace PbiQuality.Tests.App;

public class MeasuresViewModelTests
{
    [Fact]
    public void A_description_that_only_repeats_the_name_is_filtered_and_explained()
    {
        var model = Rules.M.Model([Rules.M.Measure("media_a", "1", description: "Media A"), Rules.M.Measure("media_b", "2", description: "Media B"), Rules.M.Measure("boa", "3", description: "Em reais")]);
        var vm = new MeasuresViewModel(model, _ => { }) { OnlyWithoutDescription = true };
        Assert.Equal(["media_a", "media_b"], vm.Measures.Select(m => m.Name));

        vm.ApplyFindings(PbiQuality.Analysis.Rules.RuleSummary.From(PbiQuality.Analysis.Rules.RuleEngine.Run(new PbiQuality.Analysis.Rules.RuleContext(model))));
        vm.SelectedMeasure = vm.Measures[0];

        Assert.Contains(vm.SelectedFindings, f => f.RuleId == "DOC001" && f.Detail == "A descrição só repete o nome da medida.");
    }

    private static ModelSnapshot Model(params MeasureSnapshot[] measures) => new()
    {
        DatabaseName = "db",
        DatabaseId = "id",
        Tables = [new TableSnapshot { Name = "Medidas", Kind = TableKind.Query, Measures = measures }],
    };

    private static MeasureSnapshot M(string name, string dax, string? format = null, string? error = null) =>
        new() { Table = "Medidas", Name = name, Expression = dax, FormatString = format, ErrorMessage = error };

    [Fact]
    public void Search_finds_text_inside_the_dax()
    {
        var vm = new MeasuresViewModel(Model(M("Total", "SUM ( vendas[valor] )"), M("Qtd", "COUNTROWS ( vendas )")), _ => { });

        vm.SearchText = "valor";

        Assert.Equal(["Total"], vm.Measures.Select(m => m.Name));
        Assert.Equal("1 de 2 medidas", vm.CountText);
    }

    [Fact]
    public void Filters_combine_and_clear()
    {
        var vm = new MeasuresViewModel(Model(M("A", "1", format: "0"), M("B", "2"), M("C", "x", error: "falha")), _ => { });

        vm.OnlyWithoutFormat = true;
        Assert.Equal(["B", "C"], vm.Measures.Select(m => m.Name));

        vm.OnlyErrors = true;
        Assert.Equal(["C"], vm.Measures.Select(m => m.Name));

        vm.ClearSearchCommand.Execute(null);
        Assert.Equal(3, vm.Measures.Count);
    }

    [Fact]
    public void No_results_is_reported_and_selection_follows_the_list()
    {
        var vm = new MeasuresViewModel(Model(M("A", "1"), M("B", "2")), _ => { });

        vm.SearchText = "zzz";

        Assert.True(vm.NoResults);
        Assert.Null(vm.SelectedMeasure);
    }

    [Fact]
    public void Used_by_lists_measures_that_reference_the_selected_one()
    {
        var vm = new MeasuresViewModel(Model(M("Base", "SUM ( t[v] )"), M("Dobro", "[Base] * 2"), M("Outra", "1")), _ => { });

        vm.SelectedMeasure = vm.Measures.Single(m => m.Name == "Base");

        Assert.Equal(["Dobro"], vm.SelectedUsedBy.Select(m => m.Name));
    }

    [Fact]
    public void Copy_reports_a_busy_clipboard_instead_of_crashing()
    {
        var vm = new MeasuresViewModel(Model(M("A", "1")), _ => throw new System.Runtime.InteropServices.COMException("busy"));

        vm.CopyDaxCommand.Execute(null);

        Assert.Equal("Não foi possível copiar. Tente de novo.", vm.CopiedMessage);
    }
}

public class MainViewModelTests
{
    private static readonly PowerBiInstance Desktop = new(50000, "vendas", @"C:\x\vendas.pbix");

    [Theory]
    [InlineData(false, "Conectar ao GitHub…")]
    [InlineData(true, "Desconectar do GitHub…")]
    public Task Settings_shows_the_connection_and_changes_it_in_the_page_of_versions(bool linked, string button) => UiThread.Run(async () =>
    {
        var store = new VersionsViewModelTests.Store();
        var sharing = new FakeSharing(store) { Link = linked ? FakeSharing.LinkTo() : null };
        var confirm = new VersionsViewModelTests.Confirm(true);
        var services = new VersionServices(new VersionsViewModelTests.Reader(() => throw new InvalidOperationException()), store, confirm, () => null) { Sharing = sharing };
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(Empty), Desktop), new NoStore(), _ => { }, new NoReport(), new NoFiles(), versions: services);
        var opened = 0;
        vm.VersionsPageRequested += then => { opened++; then(); };
        vm.ChangeSharingCommand.Execute(null); // nothing is open yet
        Assert.Equal(0, opened);

        await vm.StartAsync(null);
        var card = vm.Versions!.Sharing!;
        vm.ChangeSharingCommand.Execute(null); // not known yet: saying "not connected" could be wrong
        Assert.Equal((0, true), (opened, card.SettingsText.StartsWith("Vendo", StringComparison.Ordinal)));
        await vm.Versions.LoadAsync(); // as the page Configurações does
        Assert.Equal((button, linked), (card.SettingsButton, card.SettingsText.Contains("ana/vendas")));
        Assert.Empty(sharing.Calls.Except(FakeSharing.WithoutClick));

        vm.ChangeSharingCommand.Execute(null);
        await UiThread.Until(() => linked ? !card.IsLinked && !vm.Versions.IsWorking : card.IsConnecting);
        Assert.Equal(1, opened);
        Assert.Equal(linked, sharing.Calls.Contains(nameof(IVersionSharing.UnlinkAsync)));
    });

    [Fact]
    public Task Settings_does_not_say_disconnected_when_the_connection_could_not_be_read() => UiThread.Run(async () =>
    {
        var store = new VersionsViewModelTests.Store();
        var sharing = new FakeSharing(store);
        sharing.Before[nameof(IVersionSharing.LinkOfAsync)] = _ => throw new VersionException("Danificado.");
        var page = new VersionsViewModel(new VersionServices(new VersionsViewModelTests.Reader(() => throw new InvalidOperationException()), store, new VersionsViewModelTests.Confirm(true), () => null) { Sharing = sharing }, @"C:\x\vendas.pbip");
        await page.LoadAsync();
        Assert.Contains("Não foi possível abrir", page.Sharing!.SettingsText);
        Assert.Equal("Ver o motivo em Versões", page.Sharing.SettingsButton);
        page.Sharing.Change();
        Assert.False(page.Sharing.HasCard);
        Assert.Equal("Não foi possível abrir a ligação com o GitHub", page.StatusTitle); // still there
        sharing.Before.Clear();
        await page.LoadAsync();
        Assert.Equal("O relatório aberto não está conectado.", page.Sharing.SettingsText);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Settings_does_not_close_what_is_open_in_the_page_of_versions(bool linked) => UiThread.Run(async () =>
    {
        var store = new VersionsViewModelTests.Store();
        var sharing = new FakeSharing(store) { Link = linked ? FakeSharing.LinkTo() : null };
        var services = new VersionServices(new VersionsViewModelTests.Reader(() => Task.FromResult(VersionsViewModelTests.Reading())), store, new VersionsViewModelTests.Confirm(true), () => null) { Sharing = sharing };
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(Empty), Desktop), new NoStore(), _ => { }, new NoReport(), new NoFiles(), versions: services);
        vm.VersionsPageRequested += then => then();
        await vm.StartAsync(null);
        await vm.Versions!.LoadAsync();
        await vm.Versions.StartSavingCommand.ExecuteAsync(null);
        Assert.True(vm.Versions.IsSaving);

        var focus = new List<SharingFocus>();
        vm.Versions.Sharing!.FocusRequested += focus.Add;
        vm.ChangeSharingCommand.Execute(null);
        Assert.True(vm.Versions.IsSaving);
        Assert.Equal([SharingFocus.WhatIsOpen], focus);
        Assert.StartsWith("Termine ou feche", vm.Versions.StatusTitle);
        Assert.Empty(sharing.Calls.Except(FakeSharing.WithoutClick));
    });

    [Fact]
    public async Task Last_write_survives_a_reread_of_the_same_model_but_not_another_model_or_a_manual_reload()
    {
        var models = new FakeModels(_ => Task.FromResult(Empty), Desktop);
        var vm = Vm(models);
        await vm.StartAsync(null);
        var batch = new WriteBatch("id", [new ModelChange("t", "m", "a", "b")], [], "b.json", Kind: WriteKind.Write);

        vm.Edits.AddWrite(batch);
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.Equal(batch.Changes, vm.Edits.LastWrite(ModelProperty.Expression)?.Changes);

        vm.Edits.AddWrite(batch with { DatabaseId = "outro" });
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.Null(vm.Edits.LastWrite(ModelProperty.Expression));

        vm.Edits.AddWrite(batch);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Null(vm.Edits.LastWrite(ModelProperty.Expression));
    }

    [Fact]
    public async Task Reload_is_blocked_while_writing_and_errors_after_a_write_say_it_was_written()
    {
        var fail = false;
        var models = new FakeModels(_ => fail ? throw new InvalidOperationException("caiu") : Task.FromResult(Empty), Desktop);
        var vm = Vm(models);
        await vm.StartAsync(null);

        vm.IsWriting = true;
        Assert.False(vm.ReloadCommand.CanExecute(null));
        vm.IsWriting = false;

        vm.ErrorAfterWrite = true;
        fail = true;
        await vm.RetryCommand.ExecuteAsync(null);

        Assert.Equal(ShellState.Error, vm.State);
        Assert.StartsWith("A gravação foi feita", vm.ErrorMessage);
    }

    [Fact]
    public async Task From_a_query_to_its_rule_and_back_is_the_same_query()
    {
        const string Secret = "let Fonte = Odbc.DataSource(\"pwd=S3gredo\") in Fonte";
        var model = Rules.M.Model([Rules.M.Measure("a", "1", format: null)]) with { Queries = global::PbiQuality.PowerQuery.QuerySetReader.Read([new("a", Secret) { IsLoaded = true }, new("b", Secret) { IsLoaded = true }, new("limpa", "1") { IsLoaded = true }]) };
        var services = new YesAndBackup();
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(model), Desktop), new NoStore(), _ => { }, new NoReport(), new NoFiles(), services, services);
        var pages = new List<global::PbiQuality.Analysis.Overview.ObservationArea>();
        vm.NavigateRequested += pages.Add;
        await vm.StartAsync(null);

        vm.Model!.Queries.Show("b");
        vm.OpenRuleCommand.Execute("PQ001");
        Assert.Equal(("PQ001", "b"), (vm.Model.Rules.SelectedRule!.Id, Assert.Single(vm.Model.Rules.Selection).Name));
        vm.Model.Queries.Show("a");
        vm.ShowQueryCommand.Execute(null);

        Assert.Equal("b", vm.Model.Queries.SelectedQuery!.Name);
        Assert.Equal([global::PbiQuality.Analysis.Overview.ObservationArea.Rules, global::PbiQuality.Analysis.Overview.ObservationArea.Queries], pages);
        vm.Model.Rules.Select(vm.Model.Rules.All.First(r => !r.HasQueries).Id); // not about queries: the button does nothing
        vm.ShowQueryCommand.Execute(null);
        Assert.Equal(2, pages.Count);
    }

    [Fact]
    public async Task A_rule_opens_the_format_and_description_page_on_its_filter()
    {
        var model = Rules.M.Model([Rules.M.Measure("a", "SUM ( vendas[valor] )", format: null, description: null)]);
        var services = new YesAndBackup();
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(model), Desktop), new NoStore(), _ => { }, new NoReport(), new NoFiles(), services, services);
        var opened = 0;
        vm.DetailsPageRequested += () => opened++;
        await vm.StartAsync(null);

        vm.Model!.Rules.Select("DOC001");
        vm.Model.Rules.FixHereCommand.Execute(null);

        Assert.Equal(1, opened);
        Assert.True(vm.Model.Details!.IsWithoutDescriptionFilter);

        await vm.ReloadCommand.ExecuteAsync(null); // the new model answers, and only once
        vm.Model!.Rules.Select("DOC001");
        vm.Model.Rules.FixHereCommand.Execute(null);
        Assert.Equal(2, opened);
        Assert.True(vm.Model.Details!.IsWithoutDescriptionFilter);
    }

    [Theory]
    [InlineData("DOC005", StructureFilter.WithoutDescription, "Escrever descrições")]
    [InlineData("MOD004", StructureFilter.NoSummary, "Mudar para Não resumir")]
    [InlineData("MOD010", StructureFilter.Hide, "Ocultar colunas")]
    public async Task A_rule_of_columns_and_tables_opens_their_page(string rule, StructureFilter filter, string text)
    {
        var model = Rules.M.Model(relationships: [Rules.M.Rel()], extraVendas: [Rules.M.Col("vendas", "ano", "Int64", summarize: "Sum")]);
        model = model with { Tables = [.. model.Tables.Select(t => t with { Description = null, Columns = [.. t.Columns.Select(c => c with { IsHidden = false })] })] };
        var services = new YesAndBackup();
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(model), Desktop), new NoStore(), _ => { }, new NoReport(), new NoFiles(), services, services);
        var opened = 0;
        vm.StructurePageRequested += () => opened++;
        await vm.StartAsync(null);

        vm.Model!.Rules.Select(rule);
        Assert.Equal(text, vm.Model.Rules.SelectedRule!.FixHereText);
        vm.Model.Rules.FixHereCommand.Execute(null);

        Assert.Equal((1, filter), (opened, vm.Model.Structure!.Filter));
        vm.OpenRestoreFromStructureCommand.Execute(null);
        Assert.Equal("Voltar para Colunas e tabelas", vm.CloseRestoreText);
    }

    [Theory]
    [InlineData(ModelProperty.ColumnIsHidden, null, "structure")]
    [InlineData(ModelProperty.TableDescription, null, "structure")]
    [InlineData(ModelProperty.ColumnIsHidden, ModelProperty.Expression, "structure")]
    [InlineData(ModelProperty.ColumnIsHidden, ModelProperty.FormatString, "details")]
    [InlineData(ModelProperty.Expression, null, "dax")]
    public async Task After_restoring_the_page_that_shows_the_result_opens(ModelProperty first, ModelProperty? second, string expected)
    {
        var model = Rules.M.Model([Rules.M.Measure("a", "SUM ( vendas[valor] )", format: "0")], extraVendas: [Rules.M.Col("vendas", "ano", hidden: true)]);
        model = model with { Tables = [.. model.Tables.Select(t => t.Name == "vendas" ? t with { Description = "nova" } : t)] };
        ModelChange Change(ModelProperty p) => p switch
        {
            ModelProperty.ColumnIsHidden => new("vendas", "ano", "false", "true", p),
            ModelProperty.TableDescription => new("vendas", "", "antes", "nova", p),
            ModelProperty.FormatString => new("medidas", "a", "#,0", "0", p),
            _ => new("medidas", "a", "SUM(vendas[valor])", "SUM ( vendas[valor] )", p),
        };
        var changes = new[] { first, second }.OfType<ModelProperty>().Select(Change).ToList();
        var services = new YesAndBackup { List = new([new("b.json", new ModelBackup("f", "s", "d", DateTime.Now, "1.6.0", changes), BackupOrigin.ThisFile)], 0) };
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(model), Desktop), new NoStore(), _ => { }, new NoReport(), new NoFiles(), services, services);
        var pages = new List<string>();
        vm.DetailsPageRequested += () => pages.Add("details");
        vm.FormatPageRequested += () => pages.Add("dax");
        vm.StructurePageRequested += () => pages.Add("structure");
        await vm.StartAsync(null);
        await vm.Model!.Restore!.LoadAsync();

        await vm.Model.Restore.RestoreCommand.ExecuteAsync(null);

        Assert.Equal([expected], pages);
        if (expected == "structure") Assert.NotEmpty(vm.Model!.Structure!.LastWrites);
    }

    [Fact]
    public async Task Restoring_goes_back_to_the_page_that_shows_the_result_and_its_undo()
    {
        var model = Rules.M.Model([Rules.M.Measure("a", "SUM ( vendas[valor] )", format: "#,0")]);
        var change = new ModelChange("medidas", "a", "", "#,0", ModelProperty.FormatString);
        var services = new YesAndBackup
        {
            List = new([new("b.json", new ModelBackup("f", "s", "d", DateTime.Now, "1.4.0", [change]), BackupOrigin.ThisFile)], 0),
        };
        var models = new FakeModels(_ => Task.FromResult(model), Desktop);
        var vm = new MainViewModel(models, new NoStore(), _ => { }, new NoReport(), new NoFiles(), services, services);
        var pages = new List<string>();
        vm.RestorePageRequested += () => pages.Add("restore");
        vm.DetailsPageRequested += () => pages.Add("details");
        vm.FormatPageRequested += () => pages.Add("dax");
        vm.OpenRestoreFromDaxCommand.Execute(null); // no model yet: nothing to open
        await vm.StartAsync(null);

        vm.OpenRestoreFromDaxCommand.Execute(null);
        Assert.Equal("Voltar para Formatar DAX", vm.CloseRestoreText);
        vm.CloseRestoreCommand.Execute(null);
        vm.OpenRestoreFromDetailsCommand.Execute(null);
        Assert.Equal(["restore", "dax", "restore"], pages);

        await vm.Model!.Restore!.LoadAsync();
        var before = models.Reads;
        await vm.Model.Restore.RestoreCommand.ExecuteAsync(null);

        Assert.Equal("details", pages[^1]);
        Assert.Equal(before + 1, models.Reads); // the restored value is on screen
        Assert.NotNull(vm.Edits.LastWrite(ModelProperty.FormatString)); // Desfazer
    }

    [Fact]
    public async Task Writing_from_the_format_page_blocks_the_window_then_reads_the_model_again()
    {
        var model = Rules.M.Model([Rules.M.Measure("feia", "sum(vendas[valor])")]);
        var hold = new TaskCompletionSource();
        var models = new FakeModels(_ => Task.FromResult(model), Desktop) { BeforeApply = () => hold.Task };
        var services = new YesAndBackup();
        var vm = new MainViewModel(models, new NoStore(), _ => { }, new NoReport(), new NoFiles(), services, services);
        await vm.StartAsync(null);
        var page = vm.Model!.Format!;
        await page.LoadAsync();

        var write = page.ApplyCommand.ExecuteAsync(null);

        Assert.True(vm.IsWriting);
        Assert.Equal("Gravando no modelo…", page.ProgressText);
        Assert.False(vm.ReloadCommand.CanExecute(null));
        Assert.False(page.ApplyCommand.CanExecute(null));
        Assert.Equal(1, models.Reads);

        hold.SetResult();
        await write;

        Assert.False(vm.IsWriting);
        Assert.True(vm.ReloadCommand.CanExecute(null));
        Assert.Equal(2, models.Reads);
        Assert.Equal("feia", Assert.Single(vm.Edits.LastWrite(ModelProperty.Expression)!.Changes).Name);
        Assert.True(vm.ModelChanged);
        Assert.NotSame(page, vm.Model!.Format);
        Assert.Same(vm.Edits.LastWrite(ModelProperty.Expression), vm.Model.Format!.LastWrite);
    }

    [Fact]
    public async Task Saving_with_another_name_is_noticed_on_reload_and_the_ignored_findings_stay()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pbiq-app-" + Guid.NewGuid().ToString("N"));
        try
        {
            var model = Rules.M.Model([Rules.M.Measure("a", "IFERROR ( 1, 0 )")]);
            var title = "vendas";
            var desktop = new PowerBiInstance(50000, title, @"C:\x\vendas.pbix");
            var models = new FakeModels(_ => Task.FromResult(model), desktop) { Describe = _ => Task.FromResult(desktop with { FileName = title }) };
            var store = new IgnoreStore(folder);
            var vm = new MainViewModel(models, new NoStore(), _ => { }, new NoReport(), new NoFiles(), ignoreStore: store);
            await vm.StartAsync(null);
            await IgnoreFirst(vm, "DAX003");
            Assert.Single(await store.LoadAsync(desktop.FilePath!));

            title = "vendas 2026"; // the path is still the one the Desktop was started with
            await vm.ReloadCommand.ExecuteAsync(null);
            await vm.Model!.Rules.RunAsync(null);

            Assert.Equal("vendas 2026", vm.FileName);
            Assert.False(vm.Model.Ignores.IsKept);
            Assert.Equal(1, vm.Model.Rules.IgnoredCount);
            await vm.Model.Rules.RestoreCommand.ExecuteAsync(vm.Model.Rules.IgnoredRows[0]);
            Assert.Single(await store.LoadAsync(desktop.FilePath!)); // the list of the old file is not touched
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        static async Task IgnoreFirst(MainViewModel vm, string rule)
        {
            var rules = vm.Model!.Rules;
            await rules.RunAsync(null);
            rules.Select(rule);
            rules.SetSelection(rules.SelectedObjects.Take(1));
            rules.StartIgnoreCommand.Execute(null);
            rules.Reason = "motivo";
            await rules.ConfirmIgnoreCommand.ExecuteAsync(null);
        }
    }

    [Fact]
    public async Task The_report_added_is_read_again_and_stays_when_it_cannot_be_read()
    {
        var reports = new LoggingReports();
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(Empty), Desktop), new NoStore(), _ => { }, reports, new PicksReport());
        await vm.StartAsync(null);
        Assert.Equal(["auto.pbix"], reports.Read);

        await vm.Model!.Usage.Reports.AddCommand.ExecuteAsync(null);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(["auto.pbix", "escolhido.pbix", "auto.pbix", "escolhido.pbix"], reports.Read);

        reports.Fails = true; // deleted meanwhile: said, and still in the list for the next reading
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.True(vm.Model!.Usage.IsError);
        Assert.Equal(2, vm.Model.Usage.Reports.FailedCount);
        reports.Fails = false;
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(["auto", "escolhido"], vm.Model!.Usage.Analysis!.Reports.Select(r => Path.GetFileNameWithoutExtension(r.Path)));
    }

    [Fact]
    public async Task After_saving_with_another_name_the_list_stays_for_the_session()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pbiq-lists-" + Guid.NewGuid().ToString("N"));
        try
        {
            var title = "vendas";
            var desktop = new PowerBiInstance(50000, title, @"C:\x\vendas.pbix");
            var models = new FakeModels(_ => Task.FromResult(Empty), desktop) { Describe = _ => Task.FromResult(desktop with { FileName = title }) };
            var store = new ReportListStore(folder);
            var vm = new MainViewModel(models, new NoStore(), _ => { }, new LoggingReports(), new PicksReport(), reportLists: store);
            await vm.StartAsync(null);
            await vm.Model!.Usage.Reports.AddCommand.ExecuteAsync(null);
            Assert.Null(vm.Edits.SessionReports); // it is in the file

            title = "vendas 2026";
            await vm.ReloadCommand.ExecuteAsync(null);
            var reports = vm.Model!.Usage.Reports;
            Assert.Equal(2, reports.Items.Count);
            Assert.Contains("vale só enquanto", reports.KeptText);

            await reports.RemoveCommand.ExecuteAsync(reports.Items[1]);
            Assert.Equal(["escolhido.pbix"], (await store.LoadAsync(desktop.FilePath!)).Added); // the list of the old file is not touched
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Drafts_and_undo_survive_a_failed_or_cancelled_read()
    {
        var m = Rules.M.Measure("m", "1", format: null);
        var model = Rules.M.Model([m]);
        Func<CancellationToken, Task<ModelSnapshot>> read = _ => Task.FromResult(model);
        var vm = Vm(new FakeModels(ct => read(ct), Desktop));
        await vm.StartAsync(null);
        vm.Edits.SetDraft(m, ModelProperty.FormatString, "#,0");
        vm.Edits.AddWrite(new WriteBatch("id", [new ModelChange("medidas", "m", "a", "b")], [], "b.json", Kind: WriteKind.Write));

        read = _ => throw new InvalidOperationException("caiu");
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(ShellState.Error, vm.State);
        read = _ => Task.FromResult(model);
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.Equal("#,0", vm.Edits.Draft(m, ModelProperty.FormatString)?.Value);
        Assert.NotNull(vm.Edits.LastWrite(ModelProperty.Expression));

        read = async ct => { await Task.Delay(Timeout.Infinite, ct); return model; };
        var reload = vm.ReloadCommand.ExecuteAsync(null);
        vm.CancelCommand.Execute(null);
        await reload;
        Assert.Equal(ShellState.Ready, vm.State);
        Assert.Equal("#,0", vm.Edits.Draft(m, ModelProperty.FormatString)?.Value);
        Assert.NotNull(vm.Edits.LastWrite(ModelProperty.Expression));

        read = _ => Task.FromResult(model);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal("#,0", vm.Edits.Draft(m, ModelProperty.FormatString)?.Value); // a manual reload keeps the drafts
        Assert.Null(vm.Edits.LastWrite(ModelProperty.Expression));
    }

    [Fact]
    public async Task Cancelling_the_switch_to_another_model_goes_back_to_the_one_on_screen()
    {
        var other = new PowerBiInstance(50001, "outro", @"C:\x\outro.pbix");
        Func<CancellationToken, Task<ModelSnapshot>> read = _ => Task.FromResult(Empty);
        var vm = Vm(new FakeModels(ct => read(ct), Desktop, other));
        await vm.StartAsync(null);
        await vm.ChooseCommand.ExecuteAsync(Desktop);

        read = async ct => { await Task.Delay(Timeout.Infinite, ct); return Empty; };
        var switching = vm.ChooseCommand.ExecuteAsync(other);
        Assert.Equal("outro", vm.FileName);
        vm.CancelCommand.Execute(null);
        await switching;

        Assert.Equal((ShellState.Ready, Desktop, "vendas"), (vm.State, vm.CurrentInstance, vm.FileName));
    }

    private sealed class LoggingReports : IReportService
    {
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public List<string> Read { get; } = [];
        public bool Fails { get; set; }
        public string? Locate(PowerBiInstance instance) => "auto.pbix";
        public Task<PbiQuality.ReportLayout.ReportUsage> ReadAsync(string path, CancellationToken ct = default)
        {
            Read.Add(path);
            return Fails
                ? throw new ReportFileException("sumiu", isMissing: true)
                : Task.FromResult(new PbiQuality.ReportLayout.ReportUsage(path, PbiQuality.ReportLayout.ReportFormat.PbixLegacy, DateTime.Now, []));
        }
    }

    private sealed class PicksReport : IUserFiles
    {
        public string? PickReport() => "escolhido.pbix";
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
    }

    private sealed class YesAndBackup : IBackupStore, IConfirmationService
    {
        public string Folder => "x";
        public PbiQuality.App.Services.BackupList List { get; init; } = new([], 0);
        public Task<string> SaveAsync(ModelBackup backup) => Task.FromResult("b.json");
        public Task<PbiQuality.App.Services.BackupList> ListAsync(string? modelPath, string databaseId) => Task.FromResult(List);
        public void OpenFolder(string? selectFile = null) { }
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => Task.FromResult(true);
    }

    private sealed class FakeModels(Func<CancellationToken, Task<ModelSnapshot>> read, params PowerBiInstance[] instances) : IModelService
    {
        public int Reads { get; private set; }
        public Func<Task>? BeforeApply { get; init; }
        public Func<ToolArguments, Task<PowerBiInstance>> Describe { get; init; } =
            a => Task.FromResult(instances.FirstOrDefault(i => i.Port == a.Port) ?? new PowerBiInstance(a.Port, "f", null));

        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => Task.FromResult<IReadOnlyList<PowerBiInstance>>(instances);
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => Describe(args);

        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken)
        {
            Reads++;
            return read(cancellationToken);
        }

        public async Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes)
        {
            if (BeforeApply is not null) await BeforeApply();
            return new ApplyResult(changes, []);
        }
    }

    private sealed class Sizes : IStorageService
    {
        public List<TaskCompletionSource<StorageSnapshot?>> Reads { get; } = [];
        public Task<StorageSnapshot?> ReadAsync(PowerBiInstance instance, string databaseId, CancellationToken cancellationToken)
        {
            Reads.Add(new TaskCompletionSource<StorageSnapshot?>());
            return Reads[^1].Task;
        }
    }

    [Fact]
    public Task Nothing_waits_for_the_sizes_and_only_one_query_runs_at_a_time() => UiThread.Run(async () =>
    {
        var model = Empty with { Tables = [new() { Name = "t", Columns = [new() { Table = "t", Name = "c", DataType = "String" }] }] };
        var found = new StorageSnapshot([new("t", 1, 5 * 1024 * 1024)], []);
        var sizes = new Sizes();
        var vm = new MainViewModel(new FakeModels(_ => Task.FromResult(model), Desktop), new NoStore(), _ => { }, new NoReport(), new NoFiles(), storage: sizes);

        await vm.StartAsync(null);
        var first = vm.Model!;
        Assert.Equal((ShellState.Ready, false, 1), (vm.State, first.Tables.HasSizes, sizes.Reads.Count));

        await vm.ReloadCommand.ExecuteAsync(null);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Single(sizes.Reads); // the first query is still running

        sizes.Reads[0].SetResult(found);
        await UiThread.Until(() => sizes.Reads.Count >= 2);
        Assert.False(first.Tables.HasSizes); // its page is gone
        sizes.Reads[1].SetResult(found);
        await UiThread.Until(() => vm.Model is { Tables.HasSizes: true });
        Assert.Equal((2, "1 coluna · 5,0 MB"), (sizes.Reads.Count, vm.Model!.Tables.Tables[0].Summary));

        await vm.ReloadCommand.ExecuteAsync(null);
        await UiThread.Until(() => sizes.Reads.Count >= 3); // it waits for the rules that ran with the sizes before
        sizes.Reads[2].SetException(new InvalidOperationException("caiu"));
        await Task.Yield();
        Assert.Equal((ShellState.Ready, false), (vm.State, vm.Model.Tables.HasSizes));
    });

    private sealed class NoStore : ISnapshotStore
    {
        public string Folder => "";
        public Task<string> SaveAsync(ModelSnapshot snapshot, string? fileName) => Task.FromResult("");
        public void OpenFolder() { }
    }

    private static readonly ModelSnapshot Empty = new() { DatabaseName = "db", DatabaseId = "id" };

    private sealed class NoReport : IReportService
    {
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public string? Locate(PowerBiInstance instance) => null;
        public Task<PbiQuality.ReportLayout.ReportUsage> ReadAsync(string path, CancellationToken ct = default) => throw new ReportFileException("sumiu", isMissing: true);
    }

    private sealed class NoFiles : IUserFiles
    {
        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
    }

    private static MainViewModel Vm(IModelService models) => new(models, new NoStore(), _ => { }, new NoReport(), new NoFiles());

    [Fact]
    public async Task Single_desktop_is_loaded_automatically()
    {
        var models = new FakeModels(_ => Task.FromResult(Empty), Desktop);
        var vm = Vm(models);

        await vm.StartAsync(null);

        Assert.Equal(ShellState.Ready, vm.State);
        Assert.Equal("vendas", vm.FileName);
    }

    [Fact]
    public async Task Cancel_on_first_load_shows_the_list_and_does_not_read_again()
    {
        var models = new FakeModels(async ct => { await Task.Delay(Timeout.Infinite, ct); return Empty; }, Desktop);
        var vm = Vm(models);

        var start = vm.StartAsync(null);
        Assert.Equal(ShellState.Loading, vm.State);
        vm.CancelCommand.Execute(null);
        await start;

        Assert.Equal(ShellState.Choosing, vm.State);
        Assert.Equal(1, models.Reads);
    }

    [Fact]
    public async Task Failure_to_describe_the_file_still_connects_by_port()
    {
        var models = new FakeModels(_ => Task.FromResult(Empty))
        {
            Describe = _ => Task.FromException<PowerBiInstance>(new InvalidOperationException("wmi")),
        };
        var vm = Vm(models);

        await vm.StartAsync(new ToolArguments("localhost:51000", null));

        Assert.Equal(ShellState.Ready, vm.State);
        Assert.Equal(51000, vm.CurrentInstance!.Port);
    }
}

public class SnapshotStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "PbiQualityTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Keeps_only_the_20_most_recent_snapshots()
    {
        Directory.CreateDirectory(_folder);
        for (var i = 0; i < 25; i++)
        {
            var old = Path.Combine(_folder, $"old{i:D2}.json");
            File.WriteAllText(old, "{}");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30 + i));
        }

        var saved = await new SnapshotStore(_folder).SaveAsync(new ModelSnapshot { DatabaseName = "db", DatabaseId = "id" }, "vendas");

        var left = Directory.GetFiles(_folder, "*.json");
        Assert.Equal(20, left.Length);
        Assert.Contains(saved, left);
        Assert.DoesNotContain(Path.Combine(_folder, "old00.json"), left);
    }

    [Theory]
    [InlineData("vendas", "vendas")]
    [InlineData("a/b:c", "a_b_c")]
    [InlineData("   ", "modelo")]
    public void Safe_file_name(string input, string expected) =>
        Assert.Equal(expected, SnapshotStore.SafeFileName(input));
}

public class ToolArgumentsPortTests
{
    [Fact]
    public void Port_is_read_from_the_server() => Assert.Equal(51234, new ToolArguments("localhost:51234", null).Port);

    [Fact]
    public void Port_is_zero_for_a_non_local_server() => Assert.Equal(0, new ToolArguments("server:1", null).Port);
}
