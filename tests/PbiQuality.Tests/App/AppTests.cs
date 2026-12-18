using System.IO;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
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

    [Fact]
    public async Task Last_write_survives_a_reread_of_the_same_model_but_not_another_model_or_a_manual_reload()
    {
        var models = new FakeModels(_ => Task.FromResult(Empty), Desktop);
        var vm = Vm(models);
        await vm.StartAsync(null);
        var batch = new WriteBatch("id", [new MeasureChange("t", "m", "a", "b")], [], "b.json", IsUndo: false);

        vm.LastWrite = batch;
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.Same(batch, vm.LastWrite);

        vm.LastWrite = batch with { DatabaseId = "outro" };
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.Null(vm.LastWrite);

        vm.LastWrite = batch;
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Null(vm.LastWrite);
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
        Assert.StartsWith("As medidas foram gravadas", vm.ErrorMessage);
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
        Assert.Equal("feia", Assert.Single(vm.LastWrite!.Changes).Name);
        Assert.True(vm.ModelChanged);
        Assert.NotSame(page, vm.Model!.Format);
        Assert.Same(vm.LastWrite, vm.Model.Format!.LastWrite);
    }

    private sealed class YesAndBackup : IBackupStore, IConfirmationService
    {
        public string Folder => "x";
        public Task<string> SaveAsync(MeasureBackup backup) => Task.FromResult("b.json");
        public void OpenFolder(string? selectFile = null) { }
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => Task.FromResult(true);
    }

    private sealed class FakeModels(Func<CancellationToken, Task<ModelSnapshot>> read, params PowerBiInstance[] instances) : IModelService
    {
        public int Reads { get; private set; }
        public Func<Task>? BeforeApply { get; init; }
        public Func<ToolArguments, Task<PowerBiInstance>> Describe { get; init; } = a => Task.FromResult(new PowerBiInstance(a.Port, "f", null));

        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => Task.FromResult<IReadOnlyList<PowerBiInstance>>(instances);
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => Describe(args);

        public Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken)
        {
            Reads++;
            return read(cancellationToken);
        }

        public async Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<MeasureChange> changes)
        {
            if (BeforeApply is not null) await BeforeApply();
            return new ApplyResult(changes, []);
        }
    }

    private sealed class NoStore : ISnapshotStore
    {
        public string Folder => "";
        public Task<string> SaveAsync(ModelSnapshot snapshot, string? fileName) => Task.FromResult("");
        public void OpenFolder() { }
    }

    private static readonly ModelSnapshot Empty = new() { DatabaseName = "db", DatabaseId = "id" };

    private sealed class NoReport : IReportService
    {
        public string? Locate(PowerBiInstance instance) => null;
        public Task<PbiQuality.ReportLayout.ReportUsage> ReadAsync(string path, CancellationToken ct = default) => throw new FileNotFoundException();
    }

    private sealed class NoFiles : IUserFiles
    {
        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => null;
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
