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
                (desk, ui) => new ClaudeLink(log => new AssistServer(new AssistAnswers(desk, desk, desk, log) { Report = "1" }) { PipeName = _pipe, TransferLimit = TimeSpan.FromSeconds(60) }, ui));
            Vm = new MainViewModel(this, this, _ => { }, this, this, this, this, claude: claude);
        }

        public MainViewModel Vm { get; }
        public ProposalsViewModel Page => Vm.Proposals!;
        public Model Model { get; set; } = NewModel("id");
        public MeasureCollection Measures => Model.Tables["Vendas"].Measures;
        public List<string> Shown { get; } = ["Total"];
        public DaxProblem? DaxProblem { get; set; }
        public Func<Task>? BeforeRead { get; set; }
        public Func<Task>? Asking { get; set; }
        public bool Yes { get; set; } = true;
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
            Vm.Claude!.AskCommand.Execute(null);
            await Vm.Claude.AllowCommand.ExecuteAsync(null);
            Assert.True(Vm.Claude.IsOn, Vm.Claude.Error);
            Page.IsOpen = true;
            return this;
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
        public Task QuietAsync() => UiThread.Until(() => Vm.IsReady && !Page.IsBusy && !Page.IsLooking && !Page.Numbers.IsCalculating && !Vm.Model!.Rules.IsLoading && !Vm.Model.Usage.IsLoading && ((IReportFacts?)Desk)?.Current is not null);

        private ProposalDesk Desk => (ProposalDesk)typeof(MainViewModel).GetField("_desk", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(Vm)!;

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
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => Task.FromResult(new PowerBiInstance(5000, "Vendas", null));
        public async Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken)
        {
            if (BeforeRead is not null) await BeforeRead().WaitAsync(cancellationToken);
            return TomSnapshotMapper.Map(Model);
        }

        public async Task<bool> ConfirmAsync(string title, string message, string primary, string cancel)
        {
            if (Asking is not null) await Asking();
            return Yes;
        }

        // ---- The rest of the window ----

        public string? Locate(PowerBiInstance instance) => "x.pbix";
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) => Task.FromResult(new ReportUsage(path, ReportFormat.PbixLegacy, DateTime.Now,
            [.. Shown.Select(m => new FieldUse(new FieldRef("Vendas", m, FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Resumo", "Cartão")))]) { PageCount = 1, VisualCount = Shown.Count });
        string ISnapshotStore.Folder => "";
        Task<string> ISnapshotStore.SaveAsync(ModelSnapshot snapshot, string? fileName) => Task.FromResult("");
        public void OpenFolder() { }
        string IBackupStore.Folder => _backups.Folder;
        public Task<string> SaveAsync(ModelBackup backup) => _backups.SaveAsync(backup);
        public Task<BackupList> ListAsync(string? modelPath, string databaseId) => _backups.ListAsync(modelPath, databaseId);
        public void OpenFolder(string? selectFile = null) { }
        public string? PickReport() => null;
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
        Assert.Equal((false, null), (window.Vm.ShowsProposals, window.Vm.CloseQuestion));

        window.Vm.Claude!.AskCommand.Execute(null);
        Assert.Contains("Vendas", window.Vm.Claude.Question);
        Assert.False(await window.HasPipeAsync()); // only asked
        await window.Vm.Claude.AllowCommand.ExecuteAsync(null);
        await window.QuietAsync();
        Assert.True(window.Vm.ShowsProposals);
        Assert.False((await window.AskAsync(AssistTools.ReadModel, new() { ["report"] = "1" })).IsError);
        await UiThread.Until(() => window.Vm.Claude.HasReadings);
        Assert.StartsWith("Claude conectado.", window.Vm.Claude.StateText);

        await window.Vm.Claude.TurnOffCommand.ExecuteAsync(null);
        Assert.False(await window.HasPipeAsync());
        window.Vm.Claude.AskCommand.Execute(null);
        await window.Vm.Claude.AllowCommand.ExecuteAsync(null);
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
    public Task Another_model_turns_Claude_off_and_leaves_its_proposals_behind() => UiThread.Run(async () =>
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
        Assert.False(window.Vm.Claude!.IsOn);
        Assert.False(await window.HasPipeAsync());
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

    [Fact]
    public async Task What_the_window_did_not_take_in_time_is_never_added()
    {
        var late = new LateContext();
        var desk = new ProposalDesk(new(null!, (_, _) => null!, (_, _) => null!, (_, _) => null!), late) { Patience = TimeSpan.FromMilliseconds(50) };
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
