using System.IO;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Assist;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Files;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;
using Model = Microsoft.AnalysisServices.Tabular.Model;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tests.App;

/// <summary>
/// CA1, CA2 and CA9 of phase 18: the whole window, with the real pipe, the real stagers and real backups, over a model in memory in the place of Power BI.
/// Claude is a client of the pipe, as pbiq-mcp.exe is.
/// </summary>
public sealed class ClaudeWindowTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-claude-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private sealed class Window : IModelService, IMeasureService, IReportService, ISnapshotStore, IUserFiles, IBackupStore, IConfirmationService
    {
        private readonly BackupStore _backups;
        private readonly string _pipe = $"pbiquality-teste-{Guid.NewGuid():N}";

        public Window(string folder)
        {
            _backups = new BackupStore(folder);
            var claude = new ClaudeServices(this, (_, _) => new Checker(this),
                (_, _) => (_, _, _, _) => Task.FromResult(new MeasureComparison(new("", "1", "2", false), [], false, null)),
                (desk, ui) => new ClaudeLink((log, mayRead) => new AssistServer(new AssistAnswers(desk, desk, desk, log) { Report = "1" }, mayRead) { PipeName = _pipe, TransferLimit = TimeSpan.FromSeconds(60) }, ui),
                new ClaudeConsentStore(Path.Combine(folder, "claude")), new ClaudeBlockStore(Path.Combine(folder, "claude-blocked")));
            Vm = new MainViewModel(this, this, _ => { }, this, this, this, this, claude: claude);
        }

        public MainViewModel Vm { get; }
        public ProposalsViewModel Page => Vm.Proposals!;
        public Model Model { get; set; } = NewModel("id");
        public MeasureCollection Measures => Model.Tables["Vendas"].Measures;
        public List<string> Shown { get; } = ["Total"];
        public DaxProblem? DaxProblem { get; set; }
        public Func<Task>? BeforeRead { get; set; }
        public Func<string, Task>? BeforeReport { get; set; }
        public string? File { get; set; } = "Vendas";
        public string? Pick { get; set; }
        public string? Report { get; set; } = "x.pbix";

        /// <summary>By file, what a visual shows besides <see cref="Shown"/>.</summary>
        public Dictionary<string, string> Others { get; } = [];
        public Func<Task>? Asking { get; set; }
        public bool Yes { get; set; } = true;
        public string LastQuestion { get; private set; } = "";
        public IReadOnlyList<ModelError> Errors { get; set; } = [];

        public static Model NewModel(string id)
        {
            var model = new Model { Name = "Model" };
            _ = new Database { Name = "db", ID = id, CompatibilityLevel = 1606, CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI, Model = model };
            var sales = new Table { Name = "Vendas" };
            sales.Partitions.Add(new Partition { Name = "p", Source = new MPartitionSource { Expression = "let a = 1 in a" } });
            sales.Columns.Add(new DataColumn { Name = "Valor", DataType = DataType.Double, SourceColumn = "Valor" });
            foreach (var (name, dax) in new[] { ("Total", "SUM ( Vendas[Valor] )"), ("Meta", "10"), ("Alvo", "20") })
                sales.Measures.Add(new Measure { Name = name, Expression = dax, LineageTag = "tag-" + name });
            model.Tables.Add(sales);
            return model;
        }

        public Task OpenAsync() => Vm.StartAsync(new ToolArguments("localhost:5000", null));

        public async Task<Window> OnAsync()
        {
            await OpenAsync();
            await AllowAsync();
            Page.IsOpen = true;
            return this;
        }

        public async Task AllowAsync()
        {
            await Vm.Claude!.TurnOnCommand.ExecuteAsync(null);
            if (Vm.Claude.IsAsking) await Vm.Claude.AllowCommand.ExecuteAsync(null);
            Assert.True(Vm.Claude.IsOn, Vm.Claude.Error);
        }

        // ---- Claude ----

        public Task<bool> HasPipeAsync() => Task.Run(() =>
        {
            using var client = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            try { client.Connect(200); return true; }
            catch (TimeoutException) { return false; }
        });

        public Task<AssistResponse> AskAsync(string tool, JsonObject? arguments = null) => Task.Run(async () =>
        {
            await using var client = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            await client.ConnectAsync(30_000);
            await AssistPipe.WriteAsync(client, new AssistRequest(AssistPipe.Version, tool, System.Text.Json.JsonSerializer.SerializeToElement(arguments ?? [])), default);
            return await AssistPipe.ReadAsync<AssistResponse>(client, default).WaitAsync(TimeSpan.FromSeconds(30));
        });

        public async Task<int> ReadingAsync() => (int)JsonNode.Parse((await AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" })).Text)!["reading"]!;

        public async Task<JsonNode> ProposeAsync(params JsonObject[] changes)
        {
            var answer = await AskAsync(AssistTools.ProposeChanges, new() { ["report"] = "1", ["reading"] = await ReadingAsync(), ["changes"] = new JsonArray([.. changes]) });
            return JsonNode.Parse(answer.Text)!;
        }

        public async Task<IReadOnlyList<string>> StatusesAsync() =>
            [.. JsonNode.Parse((await AskAsync(AssistTools.ReadProposals, new() { ["report"] = "1" })).Text)!["proposals"]!.AsArray().Select(p => (string)p!["status"]!)];

        /// <summary>The page looked at the open one, and what was read again has reached the page.</summary>
        public Task QuietAsync() => UiThread.Until(() => Vm.IsReady && !Page.IsBusy && !Page.IsLooking && !Page.Numbers.IsCalculating && !Vm.Model!.Rules.IsLoading && !Vm.Model.Usage.IsLoading && ((IReportFacts)Desk).Current is not null);

        public ProposalDesk Desk => (ProposalDesk)typeof(MainViewModel).GetField("_desk", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(Vm)!;

        public void Open(string name) => Page.Selected = Page.Rows.Single(r => r.Name == name);

        /// <summary>As the person does: opens it, waits for the page to look at it, and clicks a button that is on.</summary>
        public async Task ClickWriteAsync(string name)
        {
            Open(name);
            await QuietAsync();
            Assert.True(Page.WriteCommand.CanExecute(null), Page.Alert?.Message);
            await Page.WriteCommand.ExecuteAsync(null);
        }

        // ---- Power BI ----

        private sealed class Checker(Window window) : IDaxChecker
        {
            public Task<DaxProblem?> CheckAsync(ProposedChange change, CancellationToken cancellationToken) => Task.FromResult(window.DaxProblem);
        }

        private Model Copy() => ((Database)TomJson.DeserializeDatabase(TomJson.SerializeDatabase((Database)Model.Database), null, Microsoft.AnalysisServices.CompatibilityMode.PowerBI)).Model;
        public Task<IReadOnlyList<string>> CheckAsync(PowerBiInstance instance, string databaseId, MeasureWrite write) => Task.FromResult(MeasureStager.Check(Model, write));
        public Task<IReadOnlyList<SkippedChange>> CheckTextsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) => Task.FromResult(ModelChangeApplier.Stage(Copy(), changes).Skipped);
        public Task<MeasureWriteResult> WriteAsync(PowerBiInstance instance, string databaseId, ModelWriteFlow.ApprovedProposal approved) =>
            Task.FromResult(new MeasureWriteResult(MeasureStager.Stage(Model, approved.Measure!), Errors));
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) => Task.FromResult(ModelChangeApplier.Stage(Model, changes));
        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => Task.FromResult<IReadOnlyList<PowerBiInstance>>([]);
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => Task.FromResult(new PowerBiInstance(5000, File, null));
        public async Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken)
        {
            if (BeforeRead is not null) await BeforeRead().WaitAsync(cancellationToken);
            return TomSnapshotMapper.Map(Model);
        }

        public async Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
        {
            LastQuestion = $"{title}\n{message}";
            if (Asking is not null) await Asking();
            return Yes;
        }

        // ---- The rest of the window ----

        public string? Locate(PowerBiInstance instance) => Report;
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public async Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default)
        {
            if (BeforeReport is not null) await BeforeReport(path);
            var shown = Others.TryGetValue(path, out var other) ? ["Total", other] : Shown;
            return new ReportUsage(path, ReportFormat.PbixLegacy, DateTime.Now,
                [.. shown.Select(m => new FieldUse(new FieldRef("Vendas", m, FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Resumo", "Cartão")))]) { PageCount = 1, VisualCount = shown.Count };
        }
        string ISnapshotStore.Folder => "";
        Task<string> ISnapshotStore.SaveAsync(ModelSnapshot snapshot, string? fileName) => Task.FromResult("");
        public void OpenFolder() { }
        string IBackupStore.Folder => _backups.Folder;
        public Task<string> SaveAsync(ModelBackup backup) => _backups.SaveAsync(backup);
        public Task<BackupList> ListAsync(string? modelPath, string databaseId) => _backups.ListAsync(modelPath, databaseId);
        public void OpenFolder(string? selectFile = null) { }
        public string? PickReport() => Pick;
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
    }

    private static JsonObject Dax(string name, string dax) => new() { ["kind"] = AssistTools.MeasureDaxKind, ["table"] = "Vendas", ["name"] = name, ["value"] = dax, ["reason"] = "Porque sim." };
    private static JsonObject NewMeasure(string name, string dax) => new() { ["kind"] = AssistTools.NewMeasureKind, ["table"] = "Vendas", ["name"] = name, ["value"] = dax, ["reason"] = "Porque sim." };
    private static JsonObject Description(string name, string text) => new() { ["kind"] = "measure_description", ["table"] = "Vendas", ["name"] = name, ["value"] = text, ["reason"] = "Porque sim." };

    private int Backups => Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.json").Length : 0;

    [Fact]
    public Task Nothing_can_be_read_until_the_person_lets_it_and_after_the_window_closes() => UiThread.Run(async () =>
    {
        var window = new Window(_folder);
        await window.OpenAsync();
        Assert.False(await window.HasPipeAsync());
        Assert.Null(window.Vm.CloseQuestion);

        await window.Vm.Claude!.TurnOnCommand.ExecuteAsync(null);
        Assert.True(window.Vm.Claude.IsAsking);
        Assert.False(await window.HasPipeAsync()); // only asked
        await window.Vm.Claude.AllowCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.False((await window.AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" })).IsError);
        await UiThread.Until(() => window.Vm.Claude.HasReadings);
        Assert.StartsWith("Claude conectado a Vendas.", window.Vm.Claude.StateText);

        await window.Vm.Claude.TurnOffCommand.ExecuteAsync(null);
        Assert.False(await window.HasPipeAsync());
        await window.AllowAsync();
        Assert.True(await window.HasPipeAsync());
        window.Vm.Close();
        Assert.False(await window.HasPipeAsync());
    });

    [Fact]
    public Task A_proposal_is_seen_written_read_again_and_taken_back() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "SUM ( Vendas[Valor] ) * 2"), Description("Meta", "O que se espera vender no mês."));
        Assert.Equal((2, "SUM ( Vendas[Valor] )", 0), (window.Page.WaitingCount, window.Measures["Total"].Expression, Backups)); // it came, and nothing was written
        Assert.Contains("2 propostas", window.Vm.CloseQuestion);

        window.Open("Total");
        await window.QuietAsync();
        Assert.Equal((1, "Resumo"), (window.Page.Detail!.Shown.Impact!.Visuals, window.Page.Detail.Shown.Impact.Pages.Single()));
        window.Errors = [new("Medida [Alvo]", "x")];
        await window.Page.WriteCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("SUM ( Vendas[Valor] ) * 2", 1, 1, true), (window.Measures["Total"].Expression, Backups, window.Page.WaitingCount, window.Vm.ModelChanged));
        Assert.Contains("Passou a dar erro no modelo: Medida [Alvo].", window.Page.Notice!.Message);
        Assert.Equal(["written", "waiting"], await window.StatusesAsync());
        Assert.Equal(2, window.Page.Rows.Single().Shown.Reading); // the other one goes on, with the new reading

        await window.Page.UndoCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("SUM ( Vendas[Valor] )", 2, false), (window.Measures["Total"].Expression, Backups, window.Page.ShowUndo));
        Assert.Equal(["undone", "waiting"], await window.StatusesAsync());

        window.Open("Meta");
        await window.QuietAsync();
        await window.Page.WriteCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("O que se espera vender no mês.", 0), (window.Measures["Meta"].Description, window.Page.WaitingCount));
        window.Vm.Close();
    });

    [Fact]
    public Task Saying_no_and_refusing_change_nothing() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"));
        await window.QuietAsync();
        window.Yes = false;
        await window.ClickWriteAsync("Total");
        Assert.Equal((1, 0), (window.Page.WaitingCount, Backups));
        window.Page.RefuseCommand.Execute(null);
        Assert.Equal((0, 0, "SUM ( Vendas[Valor] )"), (window.Page.Rows.Count, Backups, window.Measures["Total"].Expression));
        Assert.Equal(["refused"], await window.StatusesAsync());
        window.Vm.Close();
    });

    [Fact]
    public Task An_undo_of_a_group_says_which_text_somebody_changed_meanwhile() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Description("Total", "A soma das vendas do período."), Description("Meta", "O que se espera vender."));
        foreach (var row in window.Page.Rows) row.IsMarked = true;
        await window.QuietAsync();
        await window.Page.WriteMarkedCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(["written", "written"], await window.StatusesAsync());

        window.Measures["Meta"].Description = "Escrita por alguém.";
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        await window.Page.UndoCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("", "Escrita por alguém."), (window.Measures["Total"].Description ?? "", window.Measures["Meta"].Description));
        Assert.Contains("menos os que alguém mudou depois: Meta.", window.Page.Notice!.Message);
        Assert.Equal(["undone", "written"], await window.StatusesAsync());
        window.Vm.Close();
    });

    [Fact]
    public Task Two_that_are_good_alone_and_circular_together_are_not_both_written() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Meta", "[Alvo] + 1"), Dax("Alvo", "[Meta] + 1"));
        Assert.Equal(2, window.Page.WaitingCount);
        window.Open("Meta");
        await window.QuietAsync();
        await window.Page.WriteCommand.ExecuteAsync(null);
        await window.QuietAsync();

        window.Open("Alvo");
        await window.QuietAsync();
        Assert.Contains("circular", window.Page.Alert!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(window.Page.WriteCommand.CanExecute(null));
        Assert.Equal(("[Alvo] + 1", "20", 1), (window.Measures["Meta"].Expression, window.Measures["Alvo"].Expression, Backups));
        window.Vm.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task What_changes_while_the_question_is_open_stops_the_write(bool isAnotherRevision) => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"));
        await window.QuietAsync();
        window.Asking = async () =>
        {
            if (isAnotherRevision) await window.ProposeAsync(Dax("Total", "2"));
            else window.DaxProblem = new(DaxProblemKind.UnknownName);
        };
        await window.ClickWriteAsync("Total");
        Assert.Equal(("SUM ( Vendas[Valor] )", 0), (window.Measures["Total"].Expression, Backups));
        Assert.Contains(isAnotherRevision ? "outra versão" : "não existe", window.Page.Notice!.Message);
        window.Vm.Close();
    });

    [Fact]
    public Task What_somebody_changed_in_Power_BI_is_outdated_and_the_rest_goes_on() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"), Dax("Meta", "11"), NewMeasure("Nova", "[Total] * 2"), NewMeasure("Outra", "[Total] * 3"), Description("Alvo", "O que se quer alcançar."));
        window.Measures["Total"].Expression = "COUNTROWS ( Vendas )";
        window.Measures.Add(new Measure { Name = "nova", Expression = "1" });
        window.Measures["Alvo"].Description = "Escrita por alguém.";
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(["Total", "Nova", "Alvo"], window.Page.Rows.Where(r => r.IsOutdated).Select(r => r.Name));
        Assert.Equal(["outdated", "waiting", "outdated", "waiting", "outdated"], await window.StatusesAsync());

        // Claude looks again and proposes over what is there now: the same row, renewed
        await window.ProposeAsync(Dax("Total", "2"));
        Assert.Equal((3, 5), (window.Page.WaitingCount, window.Page.Rows.Count));
        window.Vm.Close();
    });

    [Fact]
    public Task While_the_model_is_read_again_Claude_reads_nothing_and_a_cancel_brings_it_back() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        var reading = await window.ReadingAsync();
        window.BeforeRead = () => Task.Delay(Timeout.Infinite);
        var again = window.Vm.ReloadCommand.ExecuteAsync(null);
        Assert.True((await window.AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" })).IsError);
        window.Vm.CancelCommand.Execute(null);
        await again;
        Assert.Equal(reading, await window.ReadingAsync());

        // A proposal over a reading that is gone is not taken
        window.BeforeRead = null;
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        var late = await window.AskAsync(AssistTools.ProposeChanges, new() { ["report"] = "1", ["reading"] = reading, ["changes"] = new JsonArray(Dax("Total", "1")) });
        Assert.Contains("lido de novo", late.Text);
        Assert.Empty(window.Page.Rows);
        window.Vm.Close();
    });

    [Fact]
    public Task Another_model_turns_on_by_itself_and_leaves_the_proposals_behind() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"), Dax("Meta", "11"));
        window.Open("Total");
        await window.QuietAsync();
        await window.Page.WriteCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.True(window.Page.ShowUndo);

        window.Model = Window.NewModel("outro");
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        await UiThread.Until(() => window.Vm.Claude!.IsOn);
        Assert.DoesNotContain("Total", (await window.AskAsync(AssistTools.ReadProposals, new() { ["report"] = "1" })).Text);
        Assert.Equal((0, true, false), (window.Page.WaitingCount, window.Page.Rows.Single().IsOutdated, window.Page.ShowUndo));
        window.Vm.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the report was saved with it since
    public Task A_new_measure_is_only_deleted_when_nothing_uses_it(bool isUsed) => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(NewMeasure("Dobro", "[Total] * 2"));
        await window.QuietAsync();
        await window.ClickWriteAsync("Dobro");
        await window.QuietAsync();
        Assert.Equal("[Total] * 2", window.Measures["Dobro"].Expression);

        if (isUsed) window.Shown.Add("Dobro");
        await window.Page.UndoCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(isUsed, window.Measures.Contains("Dobro"));
        if (isUsed) Assert.Contains("Resumo", window.Page.Notice!.Message);
        window.Vm.Close();
    });

    // ---- "Restaurar de um backup" ----

    private static async Task<RestoreViewModel> RestoreAsync(Window window)
    {
        var page = window.Vm.Model!.Restore!;
        await page.LoadAsync();
        return page;
    }

    [Fact]
    public Task The_DAX_of_a_backup_comes_back_and_can_be_changed_back() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"), Dax("Meta", "11"));
        await window.ClickWriteAsync("Total");
        await window.QuietAsync();
        Assert.True(window.Page.ShowUndo);

        var page = await RestoreAsync(window);
        Assert.Null(page.RestoredName);
        Assert.Equal(("DAX de [Total]", "Antes de uma proposta do Claude", "Deste arquivo"), (page.Selected!.What, page.Selected.KindText, page.Selected.Group));
        var row = Assert.IsType<MeasureBackupRow>(Assert.Single(page.Rows));
        Assert.Equal(("[Total]", "1", "SUM ( Vendas[Valor] )", true, false), (row.Reference, row.CurrentText, row.NewText, row.IsSelected, row.IsWarning));
        Assert.Equal(("Restaurar o DAX…", "1 de 1 medida marcada", null), (page.RestoreText, page.MarkedText, page.Hint));

        window.Yes = false;
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal(("1", 1, null), (window.Measures["Total"].Expression, Backups, page.ErrorTitle));
        window.Yes = true;
        window.Errors = [new("Medida [Alvo]", "x")];
        await page.RestoreCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.StartsWith("Restaurar o DAX de Total?\nBackup de ", window.LastQuestion);
        Assert.DoesNotContain("Atenção", window.LastQuestion);
        Assert.Equal(("SUM ( Vendas[Valor] )", 2), (window.Measures["Total"].Expression, Backups));
        Assert.Equal(["undone", "waiting"], await window.StatusesAsync());
        Assert.Equal((false, null), (window.Page.ShowUndo, window.Page.Notice)); // "gravado" is not true any more

        page = await RestoreAsync(window);
        Assert.StartsWith("DAX de Total restaurado. Passou a dar erro no modelo: Medida [Alvo].", page.RestoredName);
        Assert.Equal("Feito antes de restaurar outro backup", page.Selected!.KindText);
        await page.RestoreCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("1", 3), (window.Measures["Total"].Expression, Backups));

        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        page = await RestoreAsync(window);
        Assert.Null(page.RestoredName); // told once
        page.Selected = page.Items[1]; // the one before it has the DAX that is there now
        Assert.Equal((0, "O modelo já está igual a este backup."), (page.Rows.Count, page.Hint));
        window.Vm.Close();
    });

    [Fact]
    public Task A_newer_DAX_is_not_marked_and_one_that_Power_BI_does_not_take_does_not_come_back() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"));
        await window.ClickWriteAsync("Total");
        window.Measures["Total"].Expression = "3";
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();

        var page = await RestoreAsync(window);
        var row = Assert.Single(page.Rows);
        Assert.Equal((false, true, "Marque o que quer restaurar."), (row.IsSelected, row.IsWarning, page.Hint));
        Assert.False(page.RestoreCommand.CanExecute(null));
        row.IsSelected = true;
        window.DaxProblem = new(DaxProblemKind.UnknownName);
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal(("3", 1, "Nada foi restaurado"), (window.Measures["Total"].Expression, Backups, page.ErrorTitle));
        Assert.Contains("que não existe", page.ErrorMessage);

        window.DaxProblem = null;
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Contains("Atenção: o DAX mudou depois deste backup", window.LastQuestion);
        Assert.Equal(("SUM ( Vendas[Valor] )", 2), (window.Measures["Total"].Expression, Backups));
        window.Vm.Close();
    });

    [Fact]
    public Task A_created_measure_leaves_only_as_it_was_created_and_without_use() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(NewMeasure("Nova", "[Total] * 2"));
        await window.ClickWriteAsync("Nova");
        await window.QuietAsync();

        window.Shown.Add("Nova");
        var page = await RestoreAsync(window);
        Assert.Equal(("Medida criada: [Nova]", "Excluir a medida…", "(a medida não existia)"), (page.Selected!.What, page.RestoreText, page.Rows[0].NewText));
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Contains("[Nova] é usada em", page.ErrorMessage);
        window.Shown.Remove("Nova");

        (window.Measures["Nova"].Expression, window.Measures["Nova"].DisplayFolder) = ("[Total] * 3", "Vendas");
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        page = await RestoreAsync(window);
        Assert.Contains("mudou no Power BI depois de criada (o DAX e a pasta).", page.Rows[0].StateText);
        Assert.Equal((false, "Este backup não pode ser restaurado. O motivo está na medida."), (page.RestoreCommand.CanExecute(null), page.Hint));

        (window.Measures["Nova"].Expression, window.Measures["Nova"].DisplayFolder) = ("[Total] * 2", "");
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        page = await RestoreAsync(window);
        await page.RestoreCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.StartsWith("Excluir a medida \"Nova\"?", window.LastQuestion);
        Assert.False(window.Measures.Contains("Nova"));
        Assert.Equal(["undone"], await window.StatusesAsync());

        page = await RestoreAsync(window);
        Assert.StartsWith("Medida \"Nova\" excluída.", page.RestoredName);
        Assert.Equal(("Medida excluída: [Nova]", false, "[Total] * 2"), (page.Selected!.What, page.CanMark, page.Rows[0].NewText));
        Assert.Contains("a ferramenta não a cria de novo", page.Rows[0].StateText);
        window.Vm.Close();
    });

    private static async Task RestoreOnceAsync(Window window, Func<BackupRow, bool> which)
    {
        var page = await RestoreAsync(window);
        page.Selected = page.Items.First(which);
        foreach (var row in page.Rows) row.IsSelected = true;
        Assert.True(page.RestoreCommand.CanExecute(null), page.Hint);
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Null(page.ErrorMessage);
        await window.QuietAsync();
    }

    [Fact]
    public Task What_Claude_reads_of_a_proposal_follows_what_a_backup_gave_back() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        foreach (var (name, dax) in new[] { ("Total", "1"), ("Total", "2"), ("Meta", "11") })
        {
            await window.ProposeAsync(Dax(name, dax));
            await window.ClickWriteAsync(name);
            await window.QuietAsync();
        }
        Assert.Equal(["written", "written", "written"], await window.StatusesAsync());

        await RestoreOnceAsync(window, b => b.Entry.Backup.Measure!.Edit is { Name: "Total", After: "2" }); // back to 1, and it is not the last write
        Assert.Equal("1", window.Measures["Total"].Expression);
        Assert.Equal(["written", "undone", "written"], await window.StatusesAsync());
        Assert.True(window.Page.ShowUndo); // of Meta

        await RestoreOnceAsync(window, b => b.Entry.Backup.Measure!.Edit is { Name: "Total", After: "1", Before: not "2" });
        Assert.Equal(["undone", "undone", "written"], await window.StatusesAsync());

        await window.Page.UndoCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Contains("voltou ao DAX de antes", window.Page.Notice!.Message);
        await RestoreOnceAsync(window, b => b.Entry.Backup.TakenBackBy == WriteKind.Undo); // and the undone comes back
        Assert.Equal(("11", null), (window.Measures["Meta"].Expression, window.Page.Notice));
        Assert.Equal(["undone", "undone", "written"], await window.StatusesAsync());
        window.Vm.Close();
    });

    [Fact]
    public Task A_name_in_another_case_and_a_text_are_the_same_ones() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"), Description("Meta", "O que se espera vender."));
        await window.ClickWriteAsync("Total");
        window.Measures["Total"].Name = "TOTAL";
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        await RestoreOnceAsync(window, b => b.Entry.Backup.Measure is not null);
        Assert.Equal((false, null), (window.Page.ShowUndo, window.Page.Notice));
        Assert.Equal(["undone", "waiting"], await window.StatusesAsync());

        await window.ClickWriteAsync("Meta");
        await window.QuietAsync();
        Assert.True(window.Page.ShowUndo);
        await RestoreOnceAsync(window, b => b.Entry.Backup.Measure is null);
        Assert.Equal(("", false, null), (window.Measures["Meta"].Description ?? "", window.Page.ShowUndo, window.Page.Notice));
        Assert.Equal(["undone", "undone"], await window.StatusesAsync());
        window.Vm.Close();
    });

    [Fact]
    public Task A_group_of_texts_restored_in_parts_leaves_only_the_rest_to_undo() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Description("Total", "A soma das vendas."), Description("Meta", "O que se espera vender."), Description("Alvo", "O alvo do mês."));
        foreach (var row in window.Page.Rows) row.IsMarked = true;
        await window.Page.WriteMarkedCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal("3 textos gravados", window.Page.Notice!.Title);

        var page = await RestoreAsync(window);
        foreach (var row in page.Rows) row.IsSelected = row.Reference == "[Total]";
        await page.RestoreCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("2 textos gravados", true), (window.Page.Notice!.Title, window.Page.ShowUndo));
        Assert.Equal(["undone", "written", "written"], await window.StatusesAsync());

        await window.Vm.Model!.Details!.LastWrites.First(n => n.CanUndo).UndoCommand.ExecuteAsync(null); // the restore, on the page of the measures
        await window.QuietAsync();
        Assert.Equal("A soma das vendas.", window.Measures["Total"].Description);
        Assert.Equal(["written", "written", "written"], await window.StatusesAsync());

        await window.Page.UndoCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.StartsWith("Desfazer 2 textos?", window.LastQuestion);
        Assert.DoesNotContain("alguém mudou depois:", window.Page.Notice!.Message);
        Assert.Equal(["written", "undone", "undone"], await window.StatusesAsync());
        window.Vm.Close();
    });

    [Fact]
    public Task The_DAX_of_Claude_only_laid_out_again_is_still_the_one_of_Claude() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "SUM(Vendas[Valor])*2"));
        await window.ClickWriteAsync("Total");
        window.Measures["Total"].Expression = "SUM ( Vendas[Valor] ) * 2";
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        await RestoreOnceAsync(window, _ => true);
        Assert.Equal(["undone"], await window.StatusesAsync());
        await RestoreOnceAsync(window, b => b.Entry.Backup.TakenBackBy == WriteKind.Restore);
        Assert.Equal(["written"], await window.StatusesAsync());
        window.Vm.Close();
    });

    [Theory]
    [InlineData("fails")]
    [InlineData("is cancelled")]
    [InlineData("is of another model")]
    public Task The_result_of_a_restore_waits_for_a_good_reading_of_the_same_model(string reading) => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"));
        await window.ClickWriteAsync("Total");
        await window.QuietAsync();
        var page = await RestoreAsync(window);
        window.BeforeRead = reading == "is cancelled" ? () => Task.Delay(Timeout.Infinite) : () => throw new IOException("sem resposta");
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal("SUM ( Vendas[Valor] )", window.Measures["Total"].Expression);
        if (reading == "is cancelled")
        {
            await UiThread.Until(() => window.Vm.CancelCommand.CanExecute(null));
            window.Vm.CancelCommand.Execute(null);
            await UiThread.Until(() => window.Vm.IsReady);
            Assert.Equal((false, true), (page.RestoreCommand.CanExecute(null), page.Hint!.Contains("Clique em Ler de novo.")));
        }
        else await UiThread.Until(() => window.Vm.IsError);

        window.BeforeRead = null;
        if (reading == "is of another model") window.Model = Window.NewModel("outro");
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(reading != "is of another model", (await RestoreAsync(window)).RestoredName?.StartsWith("DAX de Total restaurado.") == true);
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        Assert.Null((await RestoreAsync(window)).RestoredName);
        window.Vm.Close();
    });

    [Fact]
    public Task The_result_leaves_when_another_one_fails() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"));
        await window.ClickWriteAsync("Total");
        await window.QuietAsync();
        await RestoreOnceAsync(window, _ => true);
        var page = await RestoreAsync(window);
        Assert.NotNull(page.RestoredName);
        window.Yes = false;
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.NotNull(page.RestoredName); // only cancelled
        window.DaxProblem = new(DaxProblemKind.Syntax);
        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal((null, "Nada foi restaurado"), (page.RestoredName, page.ErrorTitle));
        window.Vm.Close();
    });

    // ---- From the reviews of T8 ----

    [Fact]
    public Task Claude_never_reads_a_blocked_report_opened_in_the_place_of_another() => UiThread.Run(async () =>
    {
        new ClaudeBlockStore(Path.Combine(_folder, "claude-blocked")).Block(@"C:\cliente\Salarios.pbix");
        var window = await new Window(_folder).OnAsync();
        (window.Model, window.File) = (Window.NewModel("outro"), "Salarios");
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal((false, false), (window.Vm.Claude!.IsOn, await window.HasPipeAsync()));
        window.Vm.Close();
    });

    /// <summary>The footer that says that Claude reads it is only there with the report.</summary>
    [Fact]
    public Task Without_a_report_on_the_screen_nothing_is_read() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.Vm.ChooseAnotherCommand.ExecuteAsync(null);
        Assert.True(window.Vm.IsNoInstance);
        Assert.Equal((false, false), (window.Vm.Claude!.IsOn, await window.HasPipeAsync()));
        await window.OpenAsync();
        await window.QuietAsync();
        await UiThread.Until(() => window.Vm.Claude.IsOn);
        Assert.False((await window.AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" })).IsError);
        window.Vm.Close();
    });

    [Fact]
    public Task Another_file_whose_name_cannot_be_read_does_not_get_the_one_of_before() => UiThread.Run(async () =>
    {
        new ClaudeBlockStore(Path.Combine(_folder, "claude-blocked")).Block(@"C:\cliente\Salarios.pbix");
        var window = await new Window(_folder).OnAsync();
        window.File = null;
        await window.Vm.ReloadCommand.ExecuteAsync(null); // the same model: the name of before is good
        await window.QuietAsync();
        Assert.Equal(("Vendas", true), (window.Vm.FileName, window.Vm.Claude!.IsOn));
        window.Model = Window.NewModel("outro");
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("(arquivo sem nome)", false, false), (window.Vm.FileName, window.Vm.Claude.IsOn, await window.HasPipeAsync()));
        window.Vm.Close();
    });

    /// <summary>With the real pipe: what is allowed is asked before each answer.</summary>
    [Fact]
    public Task Forgotten_in_another_window_this_one_does_not_answer() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        Assert.False((await window.AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" })).IsError);
        new ClaudeConsentStore(Path.Combine(_folder, "claude")).Forget();
        await Assert.ThrowsAnyAsync<IOException>(() => window.AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" }));
        await UiThread.Until(() => !window.Vm.Claude!.IsOn && !window.Vm.Claude.IsAllowed);
        Assert.False(await window.HasPipeAsync());
        window.Vm.Close();
    });

    [Fact]
    public Task The_page_opens_where_there_is_something_to_do() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        var (vm, opened) = (window.Vm, 0);
        vm.ProposalsPageRequested += () => opened++;
        vm.OnClaudePageShown(true);
        Assert.Equal((true, false), (vm.ShowsConnection, window.Page.IsOpen));
        vm.ShowsProposalsView = true;
        Assert.True(window.Page.IsOpen);
        vm.OnClaudePageShown(false);
        Assert.False(window.Page.IsOpen);

        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"));
        vm.OnClaudePageShown(true);
        Assert.Equal((false, true), (vm.ShowsConnection, window.Page.IsOpen));
        vm.OnClaudePageShown(false);
        vm.OpenConnectionCommand.Execute(null); // from the footer: what was clicked
        vm.OnClaudePageShown(true);
        Assert.Equal((true, false, 1), (vm.ShowsConnection, window.Page.IsOpen, opened));
        vm.OpenProposalsCommand.Execute(null);
        Assert.True(window.Page.IsOpen);
        window.Vm.Close();
    });

    [Fact]
    public Task A_reread_cancelled_after_a_write_does_not_give_the_old_model_back() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"), Dax("Meta", "11"));
        window.BeforeRead = () => Task.Delay(Timeout.Infinite);
        await window.ClickWriteAsync("Total");
        await UiThread.Until(() => window.Vm.CancelCommand.CanExecute(null));
        window.Vm.CancelCommand.Execute(null);
        await UiThread.Until(() => window.Vm.IsReady);
        Assert.True((await window.AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" })).IsError);

        await UiThread.Until(() => window.Page.Alert is not null);
        Assert.Contains("ainda não foi lido de novo", window.Page.Alert!.Message);
        Assert.False(window.Page.WriteCommand.CanExecute(null));
        await window.Page.UndoCommand.ExecuteAsync(null);
        Assert.Contains("ainda não foi lido de novo", window.Page.Notice!.Message);
        Assert.Equal("1", window.Measures["Total"].Expression);

        window.BeforeRead = null;
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal((null, true, true), (window.Page.Alert, window.Page.ShowUndo, window.Page.WriteCommand.CanExecute(null))); // the old notice does not hide Desfazer
        await window.Page.UndoCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal("SUM ( Vendas[Valor] )", window.Measures["Total"].Expression);
        window.Vm.Close();
    });

    [Fact]
    public Task A_report_that_comes_while_the_others_are_read_counts_too() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(NewMeasure("Dobro", "[Total] * 2"));
        await window.ClickWriteAsync("Dobro");
        await window.QuietAsync();

        (window.Pick, window.Others["b.pbix"]) = ("b.pbix", "Dobro");
        var reads = 0;
        window.BeforeReport = path => path == "x.pbix" && ++reads == 2 ? window.Vm.Model!.Usage.Reports.AddCommand.ExecuteAsync(null) : Task.CompletedTask; // after the question
        await window.Page.UndoCommand.ExecuteAsync(null);
        Assert.Equal((2, true), (reads, window.Measures.Contains("Dobro")));
        Assert.Contains("Resumo", window.Page.Notice!.Message);

        // One that leaves the list does not count any more
        window.BeforeReport = path =>
        {
            var list = window.Vm.Model!.Usage.Reports;
            return path == "b.pbix" && list.Items.FirstOrDefault(i => i.Path == path) is { } item ? list.RemoveCommand.ExecuteAsync(item) : Task.CompletedTask;
        };
        await window.Page.UndoCommand.ExecuteAsync(null);
        Assert.False(window.Measures.Contains("Dobro"));
        window.Vm.Close();
    });

    [Fact]
    public Task A_report_that_is_still_being_read_counts_before_a_measure_is_deleted() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(NewMeasure("Dobro", "[Total] * 2"));
        await window.ClickWriteAsync("Dobro");
        await window.QuietAsync();

        var (reads, first) = (0, new TaskCompletionSource());
        (window.Pick, window.Others["b.pbix"]) = ("b.pbix", "Dobro");
        window.BeforeReport = path => path == "b.pbix" && reads++ == 0 ? first.Task : Task.CompletedTask;
        var adding = window.Vm.Model!.Usage.Reports.AddCommand.ExecuteAsync(null);
        await UiThread.Until(() => window.Vm.Model.Usage.Reports.IsReading);
        await window.Page.UndoCommand.ExecuteAsync(null);
        Assert.True(window.Measures.Contains("Dobro"));
        Assert.Contains("Resumo", window.Page.Notice!.Message);
        first.SetResult();
        await adding;
        window.Vm.Close();
    });

    [Fact]
    public Task The_same_proposal_again_is_not_another_version() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        JsonObject[] Again() => [Dax("Total", "1"), NewMeasure("Nova", "[Total] * 2"), Description("Meta", "O que se espera vender.")];
        await window.ProposeAsync(Again());
        window.Page.Rows.Single(r => r.Name == "Meta").IsMarked = true;
        window.Open("Total");
        await window.QuietAsync();
        window.Asking = async () => Assert.Equal([1, 1, 1], (await window.ProposeAsync(Again()))["changes"]!.AsArray().Select(c => (int)c!["revision"]!));
        await window.Page.WriteCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Equal(("1", 1), (window.Measures["Total"].Expression, window.Page.MarkedCount));

        await window.ProposeAsync(NewMeasure("Nova", "[Total] * 3"));
        Assert.Equal(2, window.Page.Rows.Count);
        Assert.Contains((await window.AskAsync(AssistTools.ReadProposals, new() { ["report"] = "1" })).Text, t => t == '2');
        window.Vm.Close();
    });

    [Fact]
    public Task Of_another_model_neither_the_notice_nor_the_proposals_stay() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Total", "1"), Dax("Meta", "11"));
        await window.ClickWriteAsync("Total");
        await window.QuietAsync();
        Assert.NotNull(window.Page.Notice);
        window.Model = Window.NewModel("outro");
        await window.Vm.ReloadCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.Null(window.Page.Notice);

        await window.AllowAsync();
        var none = await window.AskAsync(AssistTools.ReadProposals, new() { ["report"] = "1" });
        Assert.False(none.IsError, none.Text);
        Assert.DoesNotContain("Meta", none.Text);
        Assert.DoesNotContain("Total", none.Text);
        window.Vm.Close();
    });

    [Fact]
    public Task A_measure_created_without_a_report_is_said_to_stay() => UiThread.Run(async () =>
    {
        var window = new Window(_folder) { Report = null };
        await window.OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(NewMeasure("Nova", "[Total] * 2"));
        await window.ClickWriteAsync("Nova");
        await window.QuietAsync();
        Assert.Contains("sem um relatório lido, não dá", window.LastQuestion);
        await window.Page.UndoCommand.ExecuteAsync(null);
        Assert.True(window.Measures.Contains("Nova"));
        Assert.Contains("Adicione o relatório em Não usados", window.Page.Notice!.Message);
        window.Vm.Close();
    });

    [Fact]
    public Task Other_reports_and_an_ignored_finding_change_what_Claude_reads() => UiThread.Run(async () =>
    {
        var window = await new Window(_folder).OnAsync();
        await window.QuietAsync();
        await window.ProposeAsync(Dax("Meta", "11"));
        var reading = await window.ReadingAsync();
        Assert.Equal(0, window.Page.Rows.Single().Shown.Impact!.Visuals);

        (window.Pick, window.Others["b.pbix"]) = ("b.pbix", "Meta");
        await window.Vm.Model!.Usage.Reports.AddCommand.ExecuteAsync(null);
        await UiThread.Until(() => window.Page.Rows.Single().Shown.Impact!.Visuals == 1);
        await window.QuietAsync();
        Assert.NotEqual(reading, await window.ReadingAsync()); // what it was sending came from the other list

        var facts = ((IReportFacts)window.Desk).Current!;
        var rules = window.Vm.Model.Rules;
        var rule = facts.Findings![0].RuleId;
        rules.Select(rule);
        rules.SetSelection(rules.SelectedObjects);
        rules.StartIgnoreCommand.Execute(null);
        rules.Reason = "motivo secreto";
        await rules.ConfirmIgnoreCommand.ExecuteAsync(null);
        await UiThread.Until(() => ((IReportFacts)window.Desk).Current!.Findings!.All(f => f.RuleId != rule));
        Assert.DoesNotContain("motivo secreto", (await window.AskAsync(AssistTools.ReadFindings, new() { ["report"] = "1", ["reading"] = await window.ReadingAsync() })).Text);
        window.Vm.Close();
    });

    [Fact]
    public async Task What_the_window_did_not_take_in_time_is_never_added()
    {
        var late = new LateContext();
        var desk = new ProposalDesk(new(null!, (_, _) => null!, (_, _) => null!, (_, _) => null!, null!, null!), late) { Patience = TimeSpan.FromMilliseconds(50) };
        var added = 0;
        desk.Changed += () => added++;
        await Task.Run(() => Assert.Throws<TimeoutException>(() => ((IProposalInbox)desk).Add(new ProposedChange.Dax(new("t", "m", "", "1", "2")), 0, "x", null, [])));
        late.Run!();
        Assert.Equal((0, 0), (added, desk.Pending.Count));
    }

    private sealed class LateContext : SynchronizationContext
    {
        public Action? Run { get; private set; }
        public override void Post(SendOrPostCallback d, object? state) => Run = () => d(state);
    }
}
