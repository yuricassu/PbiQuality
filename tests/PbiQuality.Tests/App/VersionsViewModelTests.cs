using PbiQuality.Analysis.Versions;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files.Versions;
using PbiQuality.ReportLayout;
using Wpf.Ui.Controls;

namespace PbiQuality.Tests.App;

public class VersionsViewModelTests
{
    internal const string File = @"C:\r\vendas.pbip";
    internal static readonly DateTime Saved = new(2026, 12, 28, 9, 0, 0);

    internal static ModelSnapshot Model(string dax = "1", params QueryFacts[] queries) => new()
    {
        DatabaseName = "m", DatabaseId = "1", Queries = queries,
        Tables = [new TableSnapshot { Name = "Vendas", LineageTag = "t", Measures = [new MeasureSnapshot { Table = "Vendas", Name = "Total", Expression = dax, LineageTag = "a" }] }],
    };

    internal static CopySource Copy(CopyKind kind = CopyKind.Project) => new(kind, [new CopyFile(File, "vendas.pbip", 2048, Saved)]);

    internal static VersionReading Reading(ModelSnapshot? model = null, CopyKind kind = CopyKind.Project, bool hasCopy = true, int? unsaved = 0) =>
        new(new VersionContent("k", model ?? Model(), [], new ReportSnapshot { Format = ReportFormat.PbipPbir }), hasCopy ? Copy(kind) : null)
        {
            IsProject = kind == CopyKind.Project, SavedAt = Saved, UnsavedChanges = unsaved, CopyProblem = hasCopy ? null : "As pastas estão em discos diferentes.",
        };

    internal sealed class Reader(Func<Task<VersionReading>> read) : IVersionReader
    {
        public int Reads { get; private set; }
        public Task<VersionReading> ReadAsync(PowerBiInstance instance, string file, CancellationToken cancellationToken) { Reads++; return read(); }
    }

    internal sealed class Store : IVersionStore
    {
        public Dictionary<VersionEntry, VersionContent> Kept { get; } = [];
        public CopySource? LastCopy { get; private set; }
        public Func<CancellationToken, Task>? BeforeSave { get; set; }
        public string? ExportedTo { get; private set; }
        public string Folder => "x";
        public Func<Task>? BeforeList { get; set; }
        public async Task<IReadOnlyList<VersionEntry>> ListAsync(string file)
        {
            if (BeforeList is not null) await BeforeList();
            return Kept.Keys.Reverse().ToList();
        }

        public async Task<VersionEntry> SaveAsync(VersionManifest manifest, VersionContent content, CopySource? copy, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            if (BeforeSave is not null) await BeforeSave(cancellationToken);
            LastCopy = copy;
            return Add(manifest, content);
        }

        public VersionEntry Add(VersionManifest manifest, VersionContent content)
        {
            var entry = new VersionEntry($"v{Kept.Count}", manifest, null, 1024) { CreatedAt = manifest.CreatedAt };
            Kept.Add(entry, content);
            return entry;
        }

        public Task<VersionContent> LoadAsync(VersionEntry version) => Task.FromResult(Kept[version]);
        public void Replace(VersionEntry old, VersionEntry changed)
        {
            var all = Kept.Select(k => (Key: k.Key == old ? changed : k.Key, k.Value)).ToList();
            Kept.Clear();
            foreach (var (key, value) in all) Kept.Add(key, value);
        }

        public Task DeleteAsync(VersionEntry version) { Kept.Remove(version); return Task.CompletedTask; }
        public Task<string> ExportAsync(VersionEntry version, string folder, string? project, IProgress<double>? progress, CancellationToken cancellationToken) =>
            Task.FromResult(System.IO.Path.Combine(ExportedTo = folder, "vendas.pbip"));
    }

    internal sealed class Confirm(bool answer) : IConfirmationService
    {
        public string? Asked { get; private set; }
        public Task<bool> ConfirmAsync(string title, string message, string primary, string cancel) { Asked = message; return Task.FromResult(answer); }
    }

    internal static VersionManifest Manifest(DateTime at, string? comment = null, int? score = 80, int scoreVersion = 5) => new()
    {
        File = File, CreatedAt = at, Comment = comment, ToolVersion = "2.1.0", KeyId = "k", Score = score, ScoreVersion = scoreVersion, Copy = new CopyInfo(CopyKind.Project, 3, 2048, false),
    };

    private static VersionsViewModel Page(Store store, Func<Task<VersionReading>> read, bool confirm = true, string? folder = @"C:\saida", string? file = File)
    {
        var vm = new VersionsViewModel(new VersionServices(new Reader(read), store, new Confirm(confirm), () => folder) { RetryDelay = TimeSpan.Zero }, file);
        vm.Attach(new ModelViewModel(Model(), new PowerBiInstance(1, "vendas", File), DateTime.Now, _ => { }, new PbiQuality.Files.ReportService(), new UserFiles()));
        return vm;
    }

    private static VersionsViewModel Page(Store store, VersionReading reading, bool confirm = true, string? folder = @"C:\saida") => Page(store, () => Task.FromResult(reading), confirm, folder);

    [Fact]
    public Task Keeps_a_version_and_shows_it() => UiThread.Run(async () =>
    {
        var store = new Store();
        var vm = Page(store, Reading());
        await vm.LoadAsync();
        Assert.True(vm.ShowEmpty);

        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.True(vm is { IsSaving: true, IncludesCopy: true, CopyWarning: null, SourceWarning: null, ShowEmpty: false });
        Assert.Contains("2 KB", vm.CopyLabel);
        vm.Comment = "  antes da limpeza ";
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsSaving);
        Assert.Equal(("antes da limpeza", "Versão guardada"), (vm.Selected!.Comment, vm.StatusTitle));
        Assert.NotNull(store.LastCopy);
        Assert.Null(vm.Selected.Entry!.Manifest!.Score); // the rules did not run: no score of another moment
    });

    [Fact]
    public Task An_old_data_source_is_told_before_its_files_are_copied() => UiThread.Run(async () =>
    {
        var reading = Reading();
        var vm = Page(new Store(), reading with { Content = reading.Content with { Model = reading.Content.Model with { OldDataSources = 1 } } });
        await vm.LoadAsync();
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.False(vm.IncludesCopy);
        Assert.Contains("fonte de dados antiga", vm.CopyWarning);
    });

    [Fact]
    public Task Another_page_can_keep_one_before_it_changes_the_model() => UiThread.Run(async () =>
    {
        var store = new Store();
        var vm = Page(store, Reading());
        Assert.Null(await vm.KeepAsync("Antes de excluir 1 coluna"));
        Assert.StartsWith("Antes de excluir 1 coluna", vm.Versions.Single().Comment);
        Assert.Null(store.LastCopy);

        Assert.NotNull(await Page(store, () => throw new System.IO.IOException("x")).KeepAsync("y"));
        Assert.Single(store.Kept);
    });

    /// <summary>CA8.</summary>
    [Fact]
    public Task The_copy_starts_unmarked_when_it_takes_data_or_a_password() => UiThread.Run(async () =>
    {
        var secret = new QueryFacts(QueryKind.Table, "Vendas") { Hits = [new QueryHit(QueryHitKind.Secret)] };
        var vm = Page(new Store(), Reading(Model("1", secret)));
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.False(vm.IncludesCopy);
        Assert.Contains("1 consulta tem senha", vm.CopyWarning);

        vm = Page(new Store(), Reading(kind: CopyKind.Pbix));
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.True(vm is { IncludesCopy: false, CanCopy: true });
        Assert.Contains("contém os dados", vm.CopyNote);

        vm = Page(new Store(), Reading(Model("1", secret with { Hits = [], IsReadable = false })));
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.True(vm is { IncludesCopy: false, CopyWarning: not null });

        vm = Page(new Store(), Reading(hasCopy: false));
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.True(vm is { IncludesCopy: false, CanCopy: false });
        Assert.Contains("discos diferentes", vm.CopyNote);
    });

    /// <summary>CA7.</summary>
    [Fact]
    public Task Says_how_many_changes_are_not_saved() => UiThread.Run(async () =>
    {
        var vm = Page(new Store(), Reading(unsaved: 2));
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.Contains("2 mudanças que ainda não foram salvas", vm.SourceWarning);
        vm = Page(new Store(), Reading(unsaved: null));
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.Contains("Não foi possível conferir", vm.SourceWarning);
    });

    [Fact]
    public Task A_password_that_appears_while_the_form_is_open_is_asked_about_again() => UiThread.Run(async () =>
    {
        var store = new Store();
        var reading = Reading();
        var vm = Page(store, () => Task.FromResult(reading));
        await vm.StartSavingCommand.ExecuteAsync(null);
        reading = Reading(Model("1", new QueryFacts(QueryKind.Table, "Vendas") { Hits = [new QueryHit(QueryHitKind.Secret)] }));
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Empty(store.Kept);
        Assert.True(vm is { IsSaving: true, IncludesCopy: false, CopyWarning: not null, StatusSeverity: InfoBarSeverity.Error });
        vm.IncludesCopy = true; // knowing it
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(Assert.Single(store.Kept).Key.Manifest!.Copy!.HasSecret);
    });

    [Fact]
    public Task What_stays_out_after_the_form_opened_is_said_before_keeping() => UiThread.Run(async () =>
    {
        foreach (var worse in new[] { Reading() with { ReportProblem = "o arquivo está danificado." }, Reading(unsaved: 2), Reading(unsaved: null) })
        {
            var store = new Store();
            var reading = Reading();
            var vm = Page(store, () => Task.FromResult(reading));
            await vm.StartSavingCommand.ExecuteAsync(null);
            reading = worse;
            await vm.SaveCommand.ExecuteAsync(null);
            Assert.Empty(store.Kept);
            Assert.True(vm is { IsSaving: true, SourceWarning: not null });
            await vm.SaveCommand.ExecuteAsync(null); // knowing it
            Assert.Single(store.Kept);
        }
    });

    /// <summary>The score of a version is of what was kept, never of another moment.</summary>
    [Fact]
    public void The_score_is_only_of_the_same_content()
    {
        var query = new QueryFacts(QueryKind.Table, "Vendas") { Steps = [new QueryStep(1, "Fonte")], Sources = [QuerySourceKind.Web] };
        var other = new QueryFacts(QueryKind.Parameter, "Ano");
        bool Same(ModelSnapshot shown, ModelSnapshot kept, DateTime? pages) =>
            VersionsViewModel.IsOfSameContent(shown, Saved, Reading(kept) with { PagesSavedAt = pages });

        var printed = query with { Print = "x", Steps = [new QueryStep(1, "Fonte") { Print = "y" }] };
        Assert.True(Same(Model("1", query, other), Model("1", other, printed), Saved)); // read without prints, and in another order
        Assert.False(Same(Model("1", query), Model("1", printed with { Hits = [new QueryHit(QueryHitKind.Secret)] }), Saved));
        Assert.False(Same(Model("1", query), Model("1"), Saved));
        Assert.False(Same(Model("1"), Model("2"), Saved));
        Assert.False(Same(Model("1"), Model("1"), Saved.AddSeconds(1))); // the pages were saved after the window read them
        Assert.False(Same(Model("1"), Model("1"), null));
    }

    [Fact]
    public Task Saved_in_Power_BI_meanwhile_is_read_again_up_to_three_times() => UiThread.Run(async () =>
    {
        var (store, times) = (new Store(), 0);
        store.BeforeSave = _ => ++times < 3 ? Task.FromException(new FilesChangedException()) : Task.CompletedTask;
        var vm = Page(store, Reading());
        await vm.StartSavingCommand.ExecuteAsync(null);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Single(store.Kept);

        store.BeforeSave = _ => Task.FromException(new FilesChangedException());
        await vm.StartSavingCommand.ExecuteAsync(null);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Contains("foi salvo no Power BI enquanto era guardado", vm.StatusMessage);
        Assert.True(vm.IsSaving); // to try again, with the comment still there
    });

    [Fact]
    public Task Cancelling_says_that_nothing_was_kept() => UiThread.Run(async () =>
    {
        var store = new Store { BeforeSave = token => Task.Delay(Timeout.Infinite, token) };
        var vm = Page(store, Reading());
        await vm.StartSavingCommand.ExecuteAsync(null);
        var saving = vm.SaveCommand.ExecuteAsync(null);
        await UiThread.Until(() => vm.IsWorking);
        Assert.False(vm.CancelSavingCommand.CanExecute(null));
        vm.CancelWorkCommand.Execute(null);
        await saving;
        Assert.Equal("Cancelado. Nada foi guardado.", vm.StatusTitle);
        Assert.Empty(store.Kept);
        Assert.False(vm.IsWorking);
    });

    private static async Task<(VersionsViewModel Page, Store Store)> TwoVersions()
    {
        var store = new Store();
        store.Add(Manifest(new DateTime(2026, 1, 1), "velha", 70), Reading(Model("1")).Content);
        store.Add(Manifest(new DateTime(2026, 2, 1), "nova", 90), Reading(Model("2")).Content);
        var vm = Page(store, Reading(Model("3")));
        await vm.LoadAsync();
        return (vm, store);
    }

    private static CompareChoice Choice(VersionsViewModel vm, string name) => vm.Picker.Choices.Single(c => c.Name.EndsWith(name));

    [Fact]
    public Task The_comparison_follows_the_order_of_the_user() => UiThread.Run(async () =>
    {
        var (vm, _) = await TwoVersions();
        var picker = vm.Picker;
        Assert.True(vm.ShowPicker);
        Assert.Equal([CompareChoice.Current, "01/02/2026 00:00, nova", "01/01/2026 00:00, velha"], picker.Choices.Select(c => c.Name));
        Assert.Equal(("01/02/2026 00:00, nova", CompareChoice.Current, null), (picker.Before!.Name, picker.After!.Name, picker.Note));

        (picker.Before, picker.After) = (Choice(vm, "velha"), Choice(vm, "nova"));
        await picker.CompareCommand.ExecuteAsync(null);
        Assert.False(vm.ShowPicker);
        Assert.Equal("Nota 70 → 90", vm.Comparison!.ScoreText);
        Assert.Null(vm.Comparison.OrderText);
        var change = Assert.Single(vm.Comparison.Items);
        Assert.Equal(("Pode mudar números", "Medida alterada · Vendas"), (change.Group, change.Caption));
        Assert.Equal(("1", "2"), (change.Properties[0].Before, change.Properties[0].After));
        vm.CloseComparisonCommand.Execute(null);

        picker.SwapCommand.Execute(null); // the newer one first: what going back would do
        Assert.Equal(VersionPickerViewModel.BackwardsText, picker.Note);
        Assert.Equal("Antes: 01/02/2026 00:00, nova. Depois: 01/01/2026 00:00, velha.", picker.SwappedText);
        await picker.CompareCommand.ExecuteAsync(null);
        Assert.Contains("nova", vm.Comparison!.Before.Name);
        Assert.Equal("Nota 90 → 70", vm.Comparison.ScoreText);
        Assert.StartsWith("Antes é o mais novo", vm.Comparison.OrderText);
        Assert.Equal(("2", "1"), (vm.Comparison.Items[0].Properties[0].Before, vm.Comparison.Items[0].Properties[0].After));
    });

    private sealed class Code(Func<CancellationToken, Task<CodeComparison>> compare) : ICodeReader
    {
        public List<(CodeSide Before, CodeSide After)> Asked { get; } = [];
        public Task<CodeComparison> CompareAsync(CodeSide before, CodeSide after, CancellationToken cancellationToken) { Asked.Add((before, after)); return compare(cancellationToken); }
    }

    private static async Task<(VersionsViewModel Page, Code Code)> WithCode(Func<CancellationToken, Task<CodeComparison>> compare, VersionReading reading, CopyInfo? copy)
    {
        var (store, code) = (new Store(), new Code(compare));
        store.Add(Manifest(new DateTime(2026, 1, 1)) with { Copy = copy }, new VersionContent("k", Model("1"), [], null));
        var vm = new VersionsViewModel(new VersionServices(new Reader(() => Task.FromResult(reading)), store, new Confirm(true), () => null) { Code = code }, File);
        vm.Attach(new ModelViewModel(Model(), new PowerBiInstance(1, "vendas", File), DateTime.Now, _ => { }, new PbiQuality.Files.ReportService(), new UserFiles()));
        await vm.LoadAsync();
        return (vm, code);
    }

    [Fact]
    public Task The_code_is_of_the_same_two_sides_and_stops_when_the_comparison_closes() => UiThread.Run(async () =>
    {
        var reading = Reading(Model("2"));
        var token = CancellationToken.None;
        var (vm, code) = await WithCode(async t => { token = t; await Task.Delay(Timeout.Infinite, t); return null!; }, reading, new CopyInfo(CopyKind.Project, 3, 2048, false));
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        Assert.True(vm.Comparison!.ShowsCode);
        Assert.True(vm.Comparison.Code!.IsLoading);
        var (before, after) = Assert.Single(code.Asked);
        Assert.NotNull(before.Version);
        Assert.Same(reading.Copy, after.Files); // taken before the summary was read
        vm.Comparison.ShowsSummary = true;
        Assert.False(vm.Comparison.ShowsCode);
        vm.CloseComparisonCommand.Execute(null);
        Assert.True(token.IsCancellationRequested);
    });

    [Fact]
    public Task Another_report_stops_the_reading_of_the_code() => UiThread.Run(async () =>
    {
        var token = CancellationToken.None;
        var (vm, _) = await WithCode(async t => { token = t; await Task.Delay(Timeout.Infinite, t); return null!; }, Reading(Model("2")), new CopyInfo(CopyKind.Project, 3, 2048, false));
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        vm.Stop();
        Assert.True(token.IsCancellationRequested);
    });

    [Fact]
    public Task Going_back_while_it_compares_again_does_not_open_it_once_more() => UiThread.Run(async () =>
    {
        var (vm, _) = await WithCode(_ => Task.FromException<CodeComparison>(new FilesChangedException()), Reading(Model("2")), new CopyInfo(CopyKind.Project, 3, 2048, false));
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        var code = vm.Comparison!.Code!;
        await UiThread.Until(() => code.IsOutdated);
        code.CompareAgainCommand!.Execute(null);
        Assert.True(vm.IsWorking);
        vm.CloseComparisonCommand.Execute(null);
        await UiThread.Until(() => !vm.IsWorking);
        await Task.Delay(50);
        Assert.Null(vm.Comparison);
    });

    [Fact]
    public Task A_report_saved_meanwhile_is_compared_again_from_there() => UiThread.Run(async () =>
    {
        var isSaved = true;
        var (vm, code) = await WithCode(_ => isSaved ? Task.FromException<CodeComparison>(new FilesChangedException()) : Task.FromResult(new CodeComparison([], 1, 0, 0)), Reading(Model("2")), new CopyInfo(CopyKind.Project, 3, 2048, false));
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        var first = vm.Comparison!;
        await UiThread.Until(() => first.Code!.IsOutdated);
        isSaved = false;
        first.Code!.CompareAgainCommand!.Execute(null);
        await UiThread.Until(() => vm.Comparison != first && !vm.Comparison!.Code!.IsLoading);
        Assert.Equal(2, code.Asked.Count);
        Assert.NotNull(vm.Comparison!.Code!.EmptyTitle);
    });

    [Theory]
    [InlineData(null, CopyKind.Project, "Antes foi guardada sem a cópia dos arquivos.")]
    [InlineData(CopyKind.Pbix, CopyKind.Pbix, "Antes é um arquivo .pbix, que não tem código em texto, e depois é um arquivo .pbix, que não tem código em texto.")]
    public Task Without_the_files_of_both_sides_there_is_only_the_DAX(CopyKind? kept, CopyKind now, string why) => UiThread.Run(async () =>
    {
        var (vm, code) = await WithCode(_ => throw new InvalidOperationException(), Reading(Model("2"), now), kept is { } kind ? new CopyInfo(kind, 1, 1, false) : null);
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        await UiThread.Until(() => !vm.Comparison!.Code!.IsLoading);
        Assert.Empty(code.Asked);
        Assert.Equal(why, vm.Comparison!.Code!.DaxOnlyText);
        Assert.Equal(["1", "2"], vm.Comparison.Code.Rows.Select(r => r.Text));
    });

    [Fact]
    public Task The_report_of_now_can_be_on_either_side() => UiThread.Run(async () =>
    {
        var (vm, _) = await TwoVersions();
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        Assert.StartsWith("Relatório atual", vm.Comparison!.After.Name);
        Assert.Equal("Nota 90 antes; sem nota depois", vm.Comparison.ScoreText);
        vm.CloseComparisonCommand.Execute(null);
        vm.Picker.SwapCommand.Execute(null);
        Assert.True(vm.Picker.IsBackwards);
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        Assert.StartsWith("Relatório atual", vm.Comparison!.Before.Name);
        Assert.Equal(("3", "2"), (vm.Comparison.Items[0].Properties[0].Before, vm.Comparison.Items[0].Properties[0].After));
    });

    [Fact]
    public Task The_same_one_on_both_sides_is_not_compared() => UiThread.Run(async () =>
    {
        var (vm, _) = await TwoVersions();
        vm.Picker.After = vm.Picker.Before;
        Assert.Equal("Antes e Depois são iguais. Troque um dos dois para comparar.", vm.Picker.Note);
        Assert.False(vm.Picker.CompareCommand.CanExecute(null) || vm.Picker.SwapCommand.CanExecute(null));
        vm.Picker.After = null; // what a list on the screen asks for when its items change
        Assert.NotNull(vm.Picker.After);
        vm.Picker.After = Choice(vm, "velha");
        Assert.True(vm.Picker.CompareCommand.CanExecute(null));
    });

    [Fact]
    public Task What_was_chosen_stays_when_the_list_is_read_again() => UiThread.Run(async () =>
    {
        var (vm, store) = await TwoVersions();
        store.Add(Manifest(new DateTime(2026, 3, 1), "terceira"), Reading().Content);
        await vm.LoadAsync();
        Assert.EndsWith("terceira", vm.Picker.Before!.Name); // nothing was chosen: the newest one

        (vm.Picker.Before, vm.Picker.After) = (Choice(vm, "velha"), Choice(vm, "nova"));
        store.Add(Manifest(new DateTime(2026, 4, 1), "quarta"), Reading().Content);
        await vm.LoadAsync();
        Assert.True(vm.Picker.Before!.Name.EndsWith("velha") && vm.Picker.After!.Name.EndsWith("nova"));
        Assert.Contains(vm.Picker.Before, vm.Picker.Choices);

        store.Kept.Remove(vm.Picker.Before.Row!.Entry!);
        await vm.LoadAsync();
        Assert.True(vm.Picker.Before!.Name.EndsWith("quarta") && vm.Picker.After!.Row is null); // one side is gone: as at first

        foreach (var entry in store.Kept.Keys.ToList()) store.Kept.Remove(entry);
        await vm.LoadAsync();
        Assert.False(vm.ShowPicker || vm.Picker.CompareCommand.CanExecute(null));
    });

    [Fact]
    public Task The_detail_compares_its_version_with_the_report_of_now() => UiThread.Run(async () =>
    {
        var (vm, _) = await TwoVersions();
        (vm.Picker.Before, vm.Picker.After) = (Choice(vm, "nova"), Choice(vm, "velha"));
        vm.Selected = vm.Versions.Single(v => v.Comment == "velha");
        await vm.CompareWithCurrentCommand.ExecuteAsync(null);
        Assert.Contains("velha", vm.Comparison!.Before.Name);
        Assert.StartsWith("Relatório atual", vm.Comparison.After.Name);
        Assert.True(vm.Picker.Before!.Name.EndsWith("velha") && vm.Picker.After!.Name == CompareChoice.Current);
    });

    [Fact]
    public Task Nothing_can_be_compared_in_the_middle_of_something_else() => UiThread.Run(async () =>
    {
        var (vm, _) = await TwoVersions();
        var other = vm.TryWorkAsync("Outra coisa…", token => Task.Delay(Timeout.Infinite, token));
        Assert.False(vm.Picker.CompareCommand.CanExecute(null) || vm.Picker.SwapCommand.CanExecute(null));
        vm.CancelWorkCommand.Execute(null);
        await other;
        Assert.True(vm.Picker.CompareCommand.CanExecute(null));
    });

    /// <summary>The one that is left was on the other side.</summary>
    [Fact]
    public Task Deleting_one_of_two_leaves_a_pair_to_compare() => UiThread.Run(async () =>
    {
        var (vm, _) = await TwoVersions();
        (vm.Picker.Before, vm.Picker.After) = (Choice(vm, "velha"), Choice(vm, "nova"));
        vm.Selected = vm.Versions.Single(v => v.Comment == "velha");
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.True(vm.Picker.Before!.Name.EndsWith("nova") && vm.Picker.After!.Row is null);
        Assert.True(vm.Picker.CompareCommand.CanExecute(null));

        vm.Picker.SwapCommand.Execute(null);
        await vm.DeleteCommand.ExecuteAsync(null);
        await vm.StartSavingCommand.ExecuteAsync(null);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(vm.Picker.IsBackwards); // it was of a version that is gone
        Assert.NotNull(vm.Picker.Before!.Row);
    });

    [Fact]
    public Task Comparing_from_the_detail_does_not_hold_the_choice() => UiThread.Run(async () =>
    {
        var (vm, store) = await TwoVersions();
        vm.Selected = vm.Versions.Single(v => v.Comment == "velha");
        await vm.CompareWithCurrentCommand.ExecuteAsync(null);
        vm.CloseComparisonCommand.Execute(null);
        store.Add(Manifest(new DateTime(2026, 3, 1), "terceira"), Reading().Content);
        await vm.LoadAsync();
        Assert.EndsWith("terceira", vm.Picker.Before!.Name);
    });

    [Fact]
    public Task The_keyboard_goes_back_to_where_the_comparison_began() => UiThread.Run(async () =>
    {
        var (vm, store) = await TwoVersions();
        var back = new List<string>();
        vm.ReturnedToList += () => back.Add("list");
        vm.ReturnedToPicker += () => back.Add("picker");
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        vm.CloseComparisonCommand.Execute(null);
        await vm.CompareWithCurrentCommand.ExecuteAsync(null);
        vm.CloseComparisonCommand.Execute(null);
        Assert.Equal(["picker", "list"], back);

        store.Kept.Remove(vm.Picker.Before!.Row!.Entry!); // by another window
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        Assert.Equal((false, "Não foi possível comparar", "picker"), (vm.IsComparing, vm.StatusTitle, back[^1]));
        Assert.EndsWith("velha", vm.Picker.Before!.Name); // it is not offered again
        Assert.True(vm.Picker.CompareCommand.CanExecute(null));
    });

    [Fact]
    public Task A_comparison_can_be_cancelled_while_it_reads() => UiThread.Run(async () =>
    {
        var store = new Store();
        store.Add(Manifest(Saved), Reading().Content);
        var never = new TaskCompletionSource<VersionReading>();
        var vm = Page(store, () => never.Task);
        await vm.LoadAsync();
        var comparing = vm.Picker.CompareCommand.ExecuteAsync(null);
        await UiThread.Until(() => vm.IsWorking);
        vm.CancelWorkCommand.Execute(null);
        await comparing;
        Assert.Equal((false, "Comparação cancelada."), (vm.IsComparing, vm.StatusTitle));
        Assert.True(vm.Picker.CompareCommand.CanExecute(null));
    });

    [Fact]
    public Task What_is_not_saved_is_said_also_with_the_report_of_now_first() => UiThread.Run(async () =>
    {
        var store = new Store();
        store.Add(Manifest(Saved), Reading().Content);
        var vm = Page(store, Reading(unsaved: 1));
        await vm.LoadAsync();
        vm.Picker.SwapCommand.Execute(null);
        await vm.Picker.CompareCommand.ExecuteAsync(null);
        Assert.StartsWith("1 mudança do modelo aberto", vm.Comparison!.UnsavedText);
    });

    [Fact]
    public Task Two_of_the_same_minute_can_be_told_apart() => UiThread.Run(async () =>
    {
        var store = new Store();
        var at = new DateTime(2026, 1, 1, 10, 0, 5);
        store.Add(Manifest(at), Reading().Content);
        store.Add(Manifest(at.AddSeconds(20)), Reading().Content);
        store.Add(Manifest(at.AddSeconds(30), "outra"), Reading().Content);
        var vm = Page(store, Reading());
        await vm.LoadAsync();
        Assert.Equal([CompareChoice.Current, "01/01/2026 10:00, outra", "01/01/2026 10:00:25", "01/01/2026 10:00:05"], vm.Picker.Choices.Select(c => c.Name));
    });

    /// <summary>A real list puts null in its choice while the items change.</summary>
    [Fact]
    public Task The_lists_on_the_screen_show_what_is_chosen_after_a_new_reading() => UiThread.Run(async () =>
    {
        var (vm, store) = await TwoVersions();
        System.Windows.Controls.ComboBox Box(string side)
        {
            var box = new System.Windows.Controls.ComboBox { DataContext = vm.Picker };
            box.SetBinding(System.Windows.Controls.ItemsControl.ItemsSourceProperty, nameof(vm.Picker.Choices));
            box.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, side);
            return box;
        }
        var (before, after) = (Box(nameof(vm.Picker.Before)), Box(nameof(vm.Picker.After)));
        await UiThread.Until(() => before.SelectedItem is not null && after.SelectedItem is not null);
        (before.SelectedItem, after.SelectedItem) = (Choice(vm, "velha"), Choice(vm, "nova"));
        Assert.EndsWith("velha", vm.Picker.Before!.Name);
        store.Add(Manifest(new DateTime(2026, 3, 1), "terceira"), Reading().Content);
        await vm.LoadAsync();
        Assert.True(vm.Picker.Before!.Name.EndsWith("velha") && vm.Picker.After!.Name.EndsWith("nova"));
        Assert.Equal<object?>((vm.Picker.Before, vm.Picker.After), (before.SelectedItem as CompareChoice, after.SelectedItem as CompareChoice));
    });

    [Fact]
    public void What_cannot_be_chosen_is_said()
    {
        var picker = new VersionPickerViewModel((_, _) => Task.CompletedTask);
        VersionRow Bad(string folder) => new(new VersionEntry(folder, null, "estragada", 1024) { CreatedAt = Saved });
        VersionRow There(string id) => new(FakeSharing.Remote(id, Saved));
        picker.Update([There("r1"), Bad("a")]);
        Assert.False(picker.HasChoices);
        Assert.Equal("1 versão só no GitHub: traga-a para comparar. 1 versão não pôde ser lida e não dá para comparar.", picker.LeftOutText);
        picker.Update([There("r1"), There("r2"), Bad("a"), Bad("b")]);
        Assert.Equal("2 versões só no GitHub: traga-as para comparar. 2 versões não puderam ser lidas e não dá para comparar.", picker.LeftOutText);
        picker.Update([new(new VersionEntry("n", null, "mais novo", 1024) { CreatedAt = Saved, IsNewer = true })]);
        Assert.Equal("1 versão é de um PbiQuality mais novo: atualize o deste computador para comparar.", picker.LeftOutText);
        picker.Update([]);
        Assert.Null(picker.LeftOutText);
    }

    [Fact]
    public Task Nothing_changed_is_said() => UiThread.Run(async () =>
    {
        var store = new Store();
        store.Add(Manifest(Saved), Reading().Content);
        var vm = Page(store, Reading());
        await vm.LoadAsync();
        await vm.CompareWithCurrentCommand.ExecuteAsync(null);
        Assert.False(vm.Comparison!.HasDifferences);
    });

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "1 mudança do modelo aberto ainda não foi salva e ficou de fora")]
    [InlineData(4, "4 mudanças do modelo aberto ainda não foram salvas e ficaram de fora")]
    [InlineData(null, "Não foi possível conferir se o modelo aberto tem mudanças sem salvar")]
    public Task A_comparison_says_what_is_not_saved(int? unsaved, string? expected) => UiThread.Run(async () =>
    {
        var store = new Store();
        store.Add(Manifest(Saved), Reading().Content);
        var vm = Page(store, Reading(unsaved: unsaved));
        await vm.LoadAsync();
        await vm.CompareWithCurrentCommand.ExecuteAsync(null);
        Assert.Equal(expected, vm.Comparison!.UnsavedText);
    });

    [Fact]
    public void A_version_without_a_comment_does_not_look_like_it_has_one()
    {
        VersionRow Row(string? comment, int? score) => new(new VersionEntry("x", Manifest(new DateTime(2026, 1, 2), comment, score) with { Copy = null }, null, 2048) { CreatedAt = new DateTime(2026, 1, 2) });
        Assert.Equal(("02/01/2026 00:00", false, "Sem nota · sem cópia"), (Row(null, null).Name, Row(null, null).HasComment, Row(null, null).Summary));
        Assert.Equal(("02/01/2026 00:00, antes", true, "Nota 88 · sem cópia"), (Row("antes", 88).Name, Row("antes", 88).HasComment, Row("antes", 88).Summary));
    }

    [Fact]
    public Task Deletes_only_after_the_yes_and_selects_the_next() => UiThread.Run(async () =>
    {
        var store = new Store();
        for (var month = 1; month <= 3; month++) store.Add(Manifest(new DateTime(2026, month, 1), $"{month}"), Reading().Content);
        var vm = Page(store, Reading(), confirm: false);
        await vm.LoadAsync();
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(3, store.Kept.Count);

        vm = Page(store, Reading());
        await vm.LoadAsync();
        vm.Selected = vm.Versions[1];
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(["3", "1"], vm.Versions.Select(v => v.Comment));
        Assert.Equal("1", vm.Selected!.Comment);
    });

    [Fact]
    public Task Saves_a_copy_only_when_there_is_one() => UiThread.Run(async () =>
    {
        var store = new Store();
        store.Add(Manifest(Saved) with { Copy = null }, Reading().Content);
        store.Add(Manifest(Saved.AddDays(1)), Reading().Content);
        var vm = Page(store, Reading());
        await vm.LoadAsync();
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.Equal(@"C:\saida", store.ExportedTo);
        Assert.Contains("vendas.pbip, em C:\\saida", vm.StatusMessage);
        vm.Selected = vm.Versions[1];
        Assert.False(vm.ExportCommand.CanExecute(null));
        Assert.True(vm.CompareWithCurrentCommand.CanExecute(null));
    });

    [Fact]
    public Task Without_the_path_of_the_file_there_is_nothing_to_keep() => UiThread.Run(async () =>
    {
        var vm = Page(new Store(), () => Task.FromResult(Reading()), file: null);
        await vm.LoadAsync();
        Assert.False(vm.HasFile || vm.StartSavingCommand.CanExecute(null) || vm.ShowEmpty);
    });

    [Fact]
    public Task An_unknown_error_shows_no_technical_text() => UiThread.Run(async () =>
    {
        var vm = Page(new Store(), () => Task.FromException<VersionReading>(new System.IO.IOException("C:\\segredo senha")));
        await vm.StartSavingCommand.ExecuteAsync(null);
        Assert.Equal(InfoBarSeverity.Error, vm.StatusSeverity);
        Assert.DoesNotContain("segredo", vm.StatusName);
    });

    [Fact]
    public void Filters_and_search_of_a_comparison()
    {
        Difference D(ChangeImpact impact, ChangeKind kind, string name) => new(impact, kind, ComparedObject.Measure, name, "Vendas");
        var vm = new VersionComparisonViewModel(new VersionDiff([D(ChangeImpact.Numbers, ChangeKind.Changed, "Média"), D(ChangeImpact.Structure, ChangeKind.New, "Custo"),
            D(ChangeImpact.Organization, ChangeKind.FormattingOnly, "Meta")]), new("a", default, null, 0), new("b", default, null, 0));
        Assert.Equal("3 mudanças: 1 pode mudar números", vm.Summary);
        Assert.Equal(("Alterados 2", "Novos 1", false), (vm.ChangedChip, vm.NewChip, vm.HasRemoved));
        vm.IsChanged = true;
        Assert.Equal(["Média", "Meta"], vm.Items.Select(i => i.Name));
        vm.SearchText = "media";
        Assert.Equal("Média", Assert.Single(vm.Items).Name);
        vm.SearchText = "nada";
        Assert.True(vm.IsEmpty && vm.Selected is null);
        vm.ClearFiltersCommand.Execute(null);
        Assert.Equal(3, vm.Items.Count);
        Assert.Equal("Medida nova", vm.Items[1].KindText);
    }

    [Fact]
    public void Scores_of_another_calculation_are_not_compared()
    {
        var vm = new VersionComparisonViewModel(new VersionDiff([]), new("a", default, 70, 4), new("b", default, 90, 5));
        Assert.Contains("não se comparam", vm.ScoreText);
    }
}
