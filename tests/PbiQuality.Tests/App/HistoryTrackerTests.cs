using System.Diagnostics;
using System.IO;
using PbiQuality.Analysis.History;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

/// <summary>The whole way of a reading, from the window to the file of the history.</summary>
public sealed class HistoryTrackerTests : IDisposable
{
    private const string File1 = @"C:\x\Vendas.pbix";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-tracker-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        for (var i = 0; i < 20 && Directory.Exists(_folder); i++)
        {
            try { Directory.Delete(_folder, recursive: true); }
            catch (IOException) { Thread.Sleep(50); } // a reading may still be on its way to the file
        }
    }

    /// <summary>Measures a, b, c, d: those named here have no format.</summary>
    private static ModelSnapshot Model(params string[] bad) => M.Model(
        new[] { "a", "b", "c", "d" }.Select(n => M.Measure(n, "1", format: bad.Contains(n) ? null : "0") with { LineageTag = n }).ToList());

    /// <summary>One PbiQuality window over a model and a report that the test changes.</summary>
    private sealed class Window : IModelService, IReportService, ISnapshotStore, IUserFiles, IBackupStore, IConfirmationService
    {
        public Window(HistoryTrackerTests test, ModelSnapshot model, IHistoryStore? store = null, IIgnoreStore? ignores = null)
        {
            Model = model;
            Store = store ?? new HistoryStore(test._folder);
            Vm = new MainViewModel(this, this, _ => { }, this, this, this, this, ignoreStore: ignores, historyStore: Store);
        }

        public ModelSnapshot Model { get; set; }
        public IHistoryStore Store { get; }
        public MainViewModel Vm { get; }
        public string? Path { get; set; } = File1;
        public string? Report { get; set; } = "x.pbix";
        public Func<Task> BeforeReport { get; set; } = () => Task.CompletedTask;
        public Func<CancellationToken, Task> BeforeModel { get; set; } = _ => Task.CompletedTask;

        public HistoryStatus Status => Vm.Model!.History.Status;
        public Task Open() => Vm.StartAsync(new ToolArguments("localhost:5000", null));
        public Task Reload() => Vm.ReloadCommand.ExecuteAsync(null);
        public async Task<IReadOnlyList<Reading>> Kept() => await Store.LoadAsync(File1);

        public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() => Task.FromResult<IReadOnlyList<PowerBiInstance>>([]);
        public Task<PowerBiInstance> DescribeAsync(ToolArguments args) => Task.FromResult(new PowerBiInstance(5000, "Vendas", Path));
        public async Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken ct)
        {
            await BeforeModel(ct);
            return Model;
        }
        public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) => Task.FromResult(new ApplyResult(changes, []));

        public string? Locate(PowerBiInstance instance) => Report;
        public async Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default)
        {
            await BeforeReport();
            return new ReportUsage(path, ReportFormat.PbixLegacy, DateTime.Now,
                [new FieldUse(new FieldRef("medidas", "a", FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Home", "card"))]) { PageCount = 1, VisualCount = 1 };
        }

        string ISnapshotStore.Folder => "";
        Task<string> ISnapshotStore.SaveAsync(ModelSnapshot snapshot, string? fileName) => Task.FromResult("");
        public void OpenFolder() { }
        string IBackupStore.Folder => "";
        Task<string> IBackupStore.SaveAsync(ModelBackup backup) => Task.FromResult("b.json");
        Task<BackupList> IBackupStore.ListAsync(string? modelPath, string databaseId) => Task.FromResult(new BackupList([], 0));
        void IBackupStore.OpenFolder(string? selectFile) { }
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) => Task.FromResult(true);
        public string Pick { get; set; } = "x.pbix";
        public string? PickReport() => Pick;
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
    }

    private async Task<Window> Opened(ModelSnapshot model, string? report = "x.pbix")
    {
        var window = new Window(this, model) { Report = report };
        await window.Open();
        return window;
    }

    private static async Task Until(Func<bool> done)
    {
        for (var time = Stopwatch.StartNew(); !done(); await Task.Delay(5)) Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), "Timed out.");
    }

    [Fact]
    public Task First_reading_then_what_changed_when_opened_again() => UiThread.Run(async () =>
    {
        var first = await Opened(Model("a", "b"));
        Assert.Equal(HistoryState.First, first.Status.State);

        var second = await Opened(Model("b", "c"));
        Assert.Equal(HistoryState.Compared, second.Status.State);
        Assert.Equal(("a", "c"), (Assert.Single(second.Status.Comparison!.Resolved).Target.Name, Assert.Single(second.Status.Comparison.New).Target.Name));
        Assert.Equal(2, (await second.Kept()).Count);
    });

    [Fact]
    public Task Rules_that_run_again_with_the_sizes_do_not_compare_a_reading_with_itself() => UiThread.Run(async () =>
    {
        var window = await Opened(Model("a", "b"));
        var completed = false;
        window.Vm.Model!.Rules.Completed += _ => completed = true;
        await window.Vm.Model.ApplySizesAsync(new StorageSnapshot([new TableSize("vendas", 2_000_000, 1)], []));
        Assert.True(completed);
        await window.Vm.Model.StartTrackingAsync(); // waits for the one in progress
        Assert.Equal(HistoryState.First, window.Status.State);
        Assert.Single(await window.Kept());
    });

    [Fact]
    public Task What_is_fixed_right_after_the_first_reading_shows_then_and_the_next_time() => UiThread.Run(async () =>
    {
        var window = await Opened(Model("a", "b", "c"));
        window.Model = Model("a", "b");
        await window.Reload();
        window.Model = Model("a");
        await window.Reload();
        Assert.Equal(2, window.Status.Comparison!.Resolved.Count);
        Assert.Equal(2, (await window.Kept()).Count);

        var next = await Opened(Model("a"));
        Assert.Equal(2, next.Status.Comparison!.Resolved.Count);
    });

    [Fact]
    public Task A_first_reading_without_the_report_is_completed_not_compared() => UiThread.Run(async () =>
    {
        var window = await Opened(Model("a"), report: null);
        await window.Vm.Model!.Usage.Reports.AddCommand.ExecuteAsync(null);
        for (var i = 0; i < 500 && (await window.Kept()).Single().ReportPath is null; i++) await Task.Delay(5);
        Assert.NotNull(Assert.Single(await window.Kept()).ReportPath);
        Assert.Equal(HistoryState.First, window.Status.State);
    });

    [Fact]
    public Task Opening_again_without_changes_keeps_nothing_and_the_same_comparison() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var changed = await Opened(Model("a"));
        var again = await Opened(Model("a"));

        Assert.Equal(2, (await again.Kept()).Count);
        Assert.Equal(changed.Status.Comparison!.Previous.Session, again.Status.Comparison!.Previous.Session);
        Assert.Equal(changed.Status.Comparison.ScoreChange, again.Status.Comparison.ScoreChange);
    });

    [Fact]
    public Task Several_changes_in_a_window_add_up_and_undoing_them_leaves_no_trace() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b", "c"));
        var window = await Opened(Model("a", "b", "c"));
        Assert.True(window.Status.Comparison!.IsSame);

        window.Model = Model("a", "b");
        await window.Reload();
        window.Model = Model("a");
        await window.Reload();
        Assert.Equal(2, window.Status.Comparison!.Resolved.Count);
        Assert.Equal(2, (await window.Kept()).Count); // one record per window

        window.Model = Model("a", "b", "c");
        await window.Reload();
        Assert.True(window.Status.Comparison!.IsSame);
        Assert.Single(await window.Kept());
    });

    [Fact]
    public Task Nothing_is_kept_before_the_report_is_read() => UiThread.Run(async () =>
    {
        var gate = new TaskCompletionSource();
        var window = new Window(this, Model("a")) { BeforeReport = () => gate.Task };
        var opening = window.Open();
        await Until(() => window.Vm.Model?.Rules.LastRun is not null);
        await Task.Delay(50);
        Assert.Equal(HistoryState.Pending, window.Status.State);
        Assert.Empty(await window.Kept());

        gate.SetResult();
        await opening;
        Assert.Contains(Assert.Single(await window.Kept()).Rules, r => r.Id == "USO002");
    });

    [Fact]
    public Task A_cancelled_reading_keeps_nothing() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = await Opened(Model("a", "b"));
        window.Model = Model();
        window.BeforeModel = ct => Task.Delay(Timeout.Infinite, ct);
        var reload = window.Reload();
        await Until(() => window.Vm.IsLoading);
        window.Vm.CancelCommand.Execute(null);
        await reload;

        Assert.True(window.Status.Comparison!.IsSame);
        Assert.Single(await window.Kept());
    });

    [Fact]
    public Task A_model_that_left_the_screen_keeps_nothing() => UiThread.Run(async () =>
    {
        var gate = new TaskCompletionSource();
        var window = new Window(this, Model("a", "b")) { BeforeReport = () => gate.Task };
        var old = window.Open();
        await Until(() => window.Vm.Model?.Rules.LastRun is not null);

        window.Model = Model("a");
        window.BeforeReport = () => Task.CompletedTask;
        await window.Reload();
        gate.SetResult();
        await old;

        Assert.Single(Assert.Single(await window.Kept()).Findings, f => f.RuleId == "DOC002");
    });

    [Fact]
    public Task Ignoring_updates_the_comparison_without_reading_again() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = await Opened(Model("a", "b"));
        var rules = window.Vm.Model!.Rules;
        rules.Select("DOC002");
        rules.SetSelection(rules.SelectedObjects);
        rules.StartIgnoreCommand.Execute(null);
        rules.Reason = "é intencional";
        await rules.ConfirmIgnoreCommand.ExecuteAsync(null);
        await Until(() => window.Status.Comparison!.Ignored.Count == 2);

        Assert.Empty(window.Status.Comparison!.Resolved);
        Assert.True(window.Status.Comparison.ScoreChange > 0);
    });

    [Fact]
    public Task A_report_found_later_brings_back_the_comparison_of_the_scores() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = await Opened(Model("a"), report: null);
        Assert.Equal(ScoreGap.ReportNotReadNow, window.Status.Comparison!.Gap);

        await window.Vm.Model!.Usage.Reports.AddCommand.ExecuteAsync(null);
        await Until(() => window.Status.Comparison!.Gap == ScoreGap.None);
        Assert.Single(window.Status.Comparison.Resolved);

        // The incomplete reading was replaced: the next window compares with the first one too.
        Assert.Equal(2, (await window.Kept()).Count);
    });

    [Fact]
    public Task A_file_without_a_known_path_is_said_and_not_kept() => UiThread.Run(async () =>
    {
        var window = new Window(this, Model("a")) { Path = null };
        await window.Open();
        Assert.Equal(HistoryState.UnknownPath, window.Status.State);
        Assert.False(Directory.Exists(_folder));
    });

    [Fact]
    public Task A_damaged_history_is_said_and_starts_again() => UiThread.Run(async () =>
    {
        await Opened(Model("a"));
        var saved = Assert.Single(Directory.GetFiles(_folder, "*.json"));
        await File.WriteAllTextAsync(saved, "{ quebrado");

        var window = await Opened(Model("a"));
        Assert.Equal((HistoryState.Unreadable, true), (window.Status.State, window.Status.StartsAgain));
        Assert.True(window.Vm.Model!.Report.HasScore);
        await window.Reload();
        Assert.True(window.Status.Comparison!.IsSame); // with the reading that started it again

        Assert.Equal(HistoryState.Compared, (await Opened(Model("a"))).Status.State);
    });

    [Fact]
    public Task A_newer_history_is_left_alone_and_the_analysis_goes_on() => UiThread.Run(async () =>
    {
        await Opened(Model("a"));
        var saved = Assert.Single(Directory.GetFiles(_folder, "*.json"));
        await File.WriteAllTextAsync(saved, "{\"Version\":99}");

        var window = await Opened(Model("a"));
        Assert.Equal((HistoryState.Unreadable, false), (window.Status.State, window.Status.StartsAgain));
        Assert.Contains("versão mais nova", window.Status.Problem);
        Assert.Equal("{\"Version\":99}", await File.ReadAllTextAsync(saved));
        Assert.True(window.Vm.Model!.Report.HasScore);
    });

    private sealed class CannotSave(IHistoryStore inner) : IHistoryStore
    {
        public Task<IReadOnlyList<Reading>> LoadAsync(string modelPath) => inner.LoadAsync(modelPath);
        public Task SaveAsync(string modelPath, Reading reading) => throw new IOException("Disco cheio.");
    }

    private sealed class BusyOnce(IHistoryStore inner) : IHistoryStore
    {
        private bool _failed;
        public Task<IReadOnlyList<Reading>> LoadAsync(string modelPath)
        {
            if (_failed) return inner.LoadAsync(modelPath);
            _failed = true;
            throw new IOException("em uso");
        }
        public Task SaveAsync(string modelPath, Reading reading) => inner.SaveAsync(modelPath, reading);
    }

    [Fact]
    public Task A_history_that_was_only_busy_is_read_by_the_next_result() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = new Window(this, Model("a"), new BusyOnce(new HistoryStore(_folder)));
        await window.Open();
        Assert.Equal((HistoryState.Unreadable, false), (window.Status.State, window.Status.StartsAgain));

        await window.Reload();
        Assert.Equal(HistoryState.Compared, window.Status.State);
        Assert.Single(window.Status.Comparison!.Resolved);
    });

    [Fact]
    public Task The_first_reading_counts_even_when_the_history_was_busy() => UiThread.Run(async () =>
    {
        var window = new Window(this, Model("a", "b"), new BusyOnce(new HistoryStore(_folder)));
        await window.Open();
        window.Model = Model("a");
        await window.Reload();
        Assert.Equal("b", Assert.Single(window.Status.Comparison!.Resolved).Target.Name);
        Assert.Equal(2, (await window.Kept()).Count);
    });

    private sealed class SlowSave(IHistoryStore inner, Task gate) : IHistoryStore
    {
        public bool IsSaving { get; private set; }
        public bool IsSaved { get; private set; }
        public Task<IReadOnlyList<Reading>> LoadAsync(string modelPath) => inner.LoadAsync(modelPath);
        public async Task SaveAsync(string modelPath, Reading reading)
        {
            IsSaving = true;
            await gate;
            await inner.SaveAsync(modelPath, reading);
            IsSaved = true;
        }
    }

    [Fact]
    public Task An_older_request_does_not_write_over_the_newest_status() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var gate = new TaskCompletionSource();
        var slow = new SlowSave(new HistoryStore(_folder), gate.Task);
        var window = new Window(this, Model("a"), slow);
        var opening = window.Open();
        await Until(() => slow.IsSaving);
        window.Vm.Model!.History.SkipWithoutIgnores();
        gate.SetResult();
        await opening;
        await Until(() => slow.IsSaved);
        await Task.Delay(50);
        Assert.Equal(HistoryState.IgnoresNotApplied, window.Status.State);
    });

    [Fact]
    public Task Another_comparison_updates_the_filtered_list_and_keeps_what_the_user_is_writing() => UiThread.Run(async () =>
    {
        var window = await Opened(Model("a", "b", "c"));
        var rules = window.Vm.Model!.Rules;
        rules.Select("DOC002");
        var keys = rules.SelectedObjects.Select(o => new FindingKey("DOC002", o.Finding.Target!)).ToList();
        var reading = Assert.Single(await window.Kept());
        ReadingComparison New(int count) => new(reading, reading) { New = keys.Take(count).ToList(), Resolved = [], Ignored = [], Removed = [], Restored = [], NotCompared = [], Gap = ScoreGap.None };

        rules.ApplyComparison(New(1), DateTime.Now);
        rules.OnlyNew = true;
        Assert.Single(rules.SelectedObjects);
        rules.ApplyComparison(New(2), DateTime.Now);
        Assert.Equal((2, "Objetos novos (2 de 3)"), (rules.SelectedObjects.Count, rules.ObjectsHeader));

        rules.SetSelection([rules.SelectedObjects[0]]);
        rules.StartIgnoreCommand.Execute(null);
        rules.Reason = "é intencional";
        rules.ApplyComparison(New(0), DateTime.Now);
        Assert.Equal((false, 3, true, "é intencional"), (rules.OnlyNew, rules.SelectedObjects.Count, rules.IsAskingReason, rules.Reason));
    });

    [Theory]
    [InlineData(1, 0, "1 achado resolvido desde ")]
    [InlineData(0, 1, "1 achado de objeto removido desde ")]
    [InlineData(2, 1, "2 achados resolvidos e 1 de objeto removido desde ")]
    [InlineData(1, 2, "1 achado resolvido e 2 de objetos removidos desde ")]
    [InlineData(0, 0, "")]
    public Task The_list_of_what_is_gone_says_what_went_away(int resolved, int removed, string title) => UiThread.Run(async () =>
    {
        var window = await Opened(Model("a", "b", "c"));
        var rules = window.Vm.Model!.Rules;
        var reading = Assert.Single(await window.Kept());
        var keys = reading.Findings.Where(f => f.RuleId == "DOC002").ToList();
        rules.ApplyComparison(new(reading, reading)
        {
            New = [], Resolved = keys.Take(resolved).ToList(), Ignored = [], Removed = keys.Take(removed).ToList(), Restored = [], NotCompared = [], Gap = ScoreGap.None,
        }, reading.ReadAt.AddDays(1));
        Assert.Equal(title.Length == 0 ? "" : title + reading.ReadAt.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture), rules.ResolvedHeader);
    });

    private sealed class DamagedIgnores : IIgnoreStore
    {
        public Task<IReadOnlyList<IgnoredFinding>> LoadAsync(string modelPath) => throw new UnreadableModelFileException("a lista guardada está danificada");
        public Task<IReadOnlyList<IgnoredFinding>> ChangeAsync(string modelPath, Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>> change) => throw new IOException();
        public Task<IgnoredFile?> FindMovedAsync(string modelPath) => Task.FromResult<IgnoredFile?>(null);
    }

    [Fact]
    public Task Without_the_list_of_ignored_findings_nothing_is_kept_nor_compared() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = new Window(this, Model("a"), ignores: new DamagedIgnores());
        await window.Open();
        Assert.Equal(HistoryState.IgnoresNotApplied, window.Status.State);
        Assert.Single(await window.Kept());
    });

    [Fact]
    public Task An_error_while_showing_does_not_stop_the_next_readings() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = await Opened(Model("a", "b"));
        window.Vm.Model!.History.PropertyChanged += (_, _) => throw new InvalidOperationException();
        window.Pick = "y.pbix";
        window.Vm.Model.Usage.Reports.AddCommand.Execute(null);
        await Task.Delay(100);

        window.Model = Model("a");
        await window.Reload();
        Assert.Equal(ShellState.Ready, window.Vm.State);
        Assert.Single(window.Status.Comparison!.Resolved, k => k.RuleId == "DOC002");
    });

    [Fact]
    public Task Two_windows_on_the_same_file_keep_one_reading_each() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b", "c"));
        var one = await Opened(Model("a", "b"));
        var two = await Opened(Model("a"));
        one.Model = Model();
        await one.Reload();
        await two.Reload();
        Assert.Equal(3, (await one.Kept()).Select(r => r.Session).Distinct().Count());
        Assert.Equal(3, one.Status.Comparison!.Resolved.Count(k => k.RuleId == "DOC002"));
        Assert.Equal(1, two.Status.Comparison!.Resolved.Count(k => k.RuleId == "DOC002"));
    });

    [Fact]
    public Task Saved_with_another_name_it_is_another_file() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = await Opened(Model("a"));
        window.Path = @"C:\x\Outro\Vendas.pbix";
        await window.Reload();
        Assert.Equal(HistoryState.First, window.Status.State);
    });

    [Fact]
    public Task The_rules_page_marks_lists_and_filters_what_changed() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = await Opened(M.Model([
            M.Measure("a", "1", format: null) with { LineageTag = "a" }, M.Measure("c", "1", format: null) with { LineageTag = "c" },
            M.Measure("d", "1") with { LineageTag = "d" }]));
        var rules = window.Vm.Model!.Rules;
        var line = window.Vm.Model.History.Line!;

        Assert.Equal("1 novo · 2 de objetos removidos", line.Detail);
        Assert.Equal("Novos (1)", rules.NewChip);
        Assert.Equal("[c], Medida, novo", rules.All.Single(r => r.Id == "DOC002").Objects.Single(o => o.IsNew).AccessibleName);
        Assert.Equal("1 novo", rules.All.Single(r => r.Id == "DOC002").NewText);
        Assert.Equal(("[b]", "Objeto removido do modelo"), (rules.ResolvedRows.Single(r => r.RuleTitle.StartsWith("DOC002")).Name, rules.ResolvedRows[0].StateText));
        Assert.StartsWith("2 achados de objetos removidos desde hoje às ", rules.ResolvedHeader);

        var pages = 0;
        window.Vm.NavigateRequested += _ => pages++;
        rules.SearchText = "nada";
        window.Vm.ShowChangesCommand.Execute(null);
        Assert.Equal((1, true, ""), (pages, rules.OnlyNew, rules.SearchText));
        Assert.Equal("DOC002", Assert.Single(rules.Items).Id);
        Assert.Equal("[c]", Assert.Single(rules.SelectedObjects).Name);
        Assert.Equal(("Objetos novos (1 de 2)", "Objetos novos"), (rules.ObjectsHeader, rules.ObjectListName));

        rules.ClearFiltersCommand.Execute(null);
        Assert.Equal((2, "Objetos afetados (2)", "Objetos afetados"), (rules.SelectedObjects.Count, rules.ObjectsHeader, rules.ObjectListName));
    });

    [Fact]
    public Task Only_resolved_findings_open_their_list() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = await Opened(Model("a"));
        window.Vm.ShowChangesCommand.Execute(null);
        var rules = window.Vm.Model!.Rules;
        Assert.Equal((false, true, true), (rules.OnlyNew, rules.IsResolvedExpanded, rules.IsResolvedRequested));
        Assert.Equal((true, false), (rules.HasComparison, rules.HasNew));
    });

    [Fact]
    public Task The_new_filter_turns_off_when_nothing_is_new_any_more() => UiThread.Run(async () =>
    {
        await Opened(Model("a"));
        var window = await Opened(Model("a", "b"));
        var rules = window.Vm.Model!.Rules;
        rules.OnlyNew = true;
        rules.Select("DOC002");
        rules.SetSelection(rules.SelectedObjects);
        rules.StartIgnoreCommand.Execute(null);
        rules.Reason = "é intencional";
        await rules.ConfirmIgnoreCommand.ExecuteAsync(null);
        await Until(() => !rules.OnlyNew);
        Assert.False(rules.HasNew);
        Assert.NotEmpty(rules.Items);
    });

    [Fact]
    public Task While_the_rules_run_the_overview_does_not_say_that_none_applies() => UiThread.Run(async () =>
    {
        var gate = new TaskCompletionSource();
        var usageGate = new Window(this, Model()) { BeforeReport = () => gate.Task };
        var seen = new List<(bool Loading, bool NoProblems, string Link)>();
        usageGate.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Model) && usageGate.Vm.Model is { } m) seen.Add((m.Rules.IsLoading, m.ShowNoProblems, m.MoreRulesText));
        };
        var opening = usageGate.Open();
        gate.SetResult();
        await opening;
        Assert.Equal((true, false, "Ver as regras"), Assert.Single(seen));
    });

    [Fact]
    public Task A_reading_that_cannot_be_kept_is_still_compared() => UiThread.Run(async () =>
    {
        await Opened(Model("a", "b"));
        var window = new Window(this, Model("a"), new CannotSave(new HistoryStore(_folder)));
        await window.Open();
        Assert.Equal((HistoryState.Compared, "o Windows não deixou usar o arquivo do histórico"), (window.Status.State, window.Status.SaveProblem));
        Assert.Single(window.Status.Comparison!.Resolved);
    });

    [Fact]
    public Task A_model_without_anything_to_score_keeps_nothing() => UiThread.Run(async () =>
    {
        var window = await Opened(new ModelSnapshot { DatabaseName = "db", DatabaseId = "id" }, report: null);
        Assert.Equal(HistoryState.Pending, window.Status.State);
        Assert.Empty(await window.Kept());
    });
}
