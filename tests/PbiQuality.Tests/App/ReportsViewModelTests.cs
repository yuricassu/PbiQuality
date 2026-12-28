using System.IO;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.App;

/// <summary>The list of reports on the "Não usados" page, always on one thread, as in the window.</summary>
public sealed class ReportsViewModelTests : IDisposable
{
    private const string ModelFile = @"C:\x\Vendas.pbix";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-reports-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static MeasureSnapshot Measure(string name) => new() { Table = "medidas", Name = name, Expression = "1" };

    private static readonly ModelSnapshot Model = new()
    {
        DatabaseName = "db", DatabaseId = "id",
        Tables = [new() { Name = "medidas", Measures = [Measure("a"), Measure("b"), Measure("c")] }],
    };

    private static ReportUsage Uses(string path, params string[] measures) => new(path, ReportFormat.PbixLegacy, new DateTime(2026, 12, 21, 9, 0, 0),
        measures.Select(m => new FieldUse(new FieldRef("medidas", m, FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Home", "card"))).ToList()) { PageCount = 1, VisualCount = 1 };

    /// <summary>Reports by path; what is not here was not found. "x.pbip" is the project whose folder is "x.Report".</summary>
    private sealed class Files : IReportService, IUserFiles
    {
        public Dictionary<string, Func<Task<ReportUsage>>> Reports { get; } = [];
        public string? Pick { get; set; }
        public int Running { get; private set; }
        public int MostAtOnce { get; private set; }

        public Files With(string path, params string[] measures)
        {
            Reports[path] = () => Task.FromResult(Uses(path, measures));
            return this;
        }

        public string? Locate(PowerBiInstance instance) => null;
        public Task<ReportTarget> ResolveAsync(string path, string? own) =>
            Task.FromResult(new ReportTarget(path.Replace(".pbip", ".Report"), path.Contains("alheio") ? "ele usa outro modelo (Outro.SemanticModel), não o que está aberto." : null));

        public async Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default)
        {
            MostAtOnce = Math.Max(MostAtOnce, ++Running);
            try { return await (Reports.TryGetValue(path, out var read) ? read() : throw new ReportFileException("o arquivo não está mais neste lugar.", isMissing: true)); }
            finally { Running--; }
        }

        public string? PickReport() => Pick;
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
    }

    private UsageViewModel Page(Files files, string? modelPath = ModelFile, ReportChoices? session = null, Action<ReportChoices?>? keep = null) =>
        new(Model, files, files, _ => { }, new ReportList(new ReportListStore(_folder), modelPath, session, keep));

    private static async Task Add(UsageViewModel vm, Files files, string path)
    {
        files.Pick = path;
        await vm.Reports.AddCommand.ExecuteAsync(null);
    }

    private static string Unused(UsageViewModel vm) => string.Concat(vm.Items.Select(i => i.Name));

    [Fact]
    public Task A_measure_used_only_in_another_report_leaves_the_list_and_comes_back() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a").With("Financeiro.pbix", "b");
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");
        Assert.Equal(("bc", "não usados neste relatório"), (Unused(vm), vm.TotalCaption));

        await Add(vm, files, "Financeiro.pbix");
        Assert.Equal(("c", "não usado nestes 2 relatórios"), (Unused(vm), vm.TotalCaption));
        Assert.Equal(("Relatórios lidos (2)", "Vendas.pbix, Financeiro.pbix"), (vm.Reports.Header, vm.Reports.Names));
        Assert.Equal("Financeiro.pbix adicionado. Agora é 1 não usado (antes, 2).", vm.Reports.Message);
        Assert.Null(vm.WarningText);

        await vm.Reports.RemoveCommand.ExecuteAsync(vm.Reports.Items[1]);
        Assert.Equal("bc", Unused(vm));
        Assert.Equal("Financeiro.pbix removido da lista. O arquivo não foi alterado. Agora são 2 não usados (antes, 1).", vm.Reports.Message);
        Assert.True(vm.Reports.CanUndoRemove);

        await vm.Reports.UndoRemoveCommand.ExecuteAsync(null);
        Assert.Equal(("c", false), (Unused(vm), vm.Reports.CanUndoRemove));
        Assert.Equal(["Financeiro.pbix"], (await new ReportListStore(_folder).LoadAsync(ModelFile)).Added);
    });

    [Fact]
    public Task Parts_that_could_not_be_read_say_of_which_report() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a");
        files.Reports["Financeiro.pbix"] = () => Task.FromResult(Uses("Financeiro.pbix", "b") with { UnreadableParts = 2 });
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");
        await Add(vm, files, "Financeiro.pbix");

        Assert.StartsWith("2 partes de Financeiro.pbix não puderam ser lidas;", vm.WarningText);
    });

    [Fact]
    public Task Two_windows_on_the_same_file_add_up() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a").With("B.pbix", "b").With("C.pbix", "c");
        var (one, other) = (Page(files), Page(files));
        await one.LoadAsync("Vendas.pbix");
        await other.LoadAsync("Vendas.pbix");

        await Add(one, files, "B.pbix");
        await Add(other, files, "C.pbix");

        Assert.Equal(["B.pbix", "C.pbix"], (await new ReportListStore(_folder).LoadAsync(ModelFile)).Added);
    });

    [Fact]
    public Task The_warning_opens_the_list_on_the_report_with_a_problem() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a");
        files.Reports["Preso.pbix"] = () => throw new ReportFileException("outro programa está usando o arquivo.");
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");
        await Add(vm, files, "Preso.pbix");
        await Add(vm, files, "Sumiu.pbix");
        Assert.Equal("Sumiu.pbix não foi encontrado. Preso.pbix não pôde ser lido. O que só eles usam aparece aqui como não usado.", vm.WarningText);
        var focus = (ReportListChange.Added, -1);
        vm.Reports.FocusRequested += (change, row) => focus = (change, row);

        vm.Reports.ShowProblemsCommand.Execute(null);

        Assert.Equal((true, (ReportListChange.Shown, 1)), (vm.Reports.IsExpanded, focus));
    });

    [Fact]
    public Task The_list_comes_back_with_the_file_and_the_own_report_can_stay_out() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a").With("Financeiro.pbix", "b");
        var first = Page(files);
        await first.LoadAsync("Vendas.pbix");
        await Add(first, files, "Financeiro.pbix");
        await first.Reports.RemoveCommand.ExecuteAsync(first.Reports.Items[0]);

        var again = Page(files);
        await again.LoadAsync("Vendas.pbix");
        Assert.Equal(["Financeiro.pbix"], again.Reports.Items.Select(i => i.Name));
        Assert.Null(again.Reports.KeptText);

        await Add(again, files, "Vendas.pbix"); // the own one goes back to the first place
        Assert.Equal([("Vendas.pbix", true), ("Financeiro.pbix", false)], again.Reports.Items.Select(i => (i.Name, i.IsOwn)));
        Assert.Equal(["Financeiro.pbix"], (await new ReportListStore(_folder).LoadAsync(ModelFile)).Added);
    });

    [Fact]
    public Task The_same_report_by_another_path_and_one_of_another_model_do_not_enter() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.Report", "a");
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbip");

        await Add(vm, files, "vendas.Report");
        Assert.Equal("Vendas já está na lista.", vm.Reports.Message);
        await Add(vm, files, "alheio.pbip");
        Assert.Equal("alheio não entrou na lista: ele usa outro modelo (Outro.SemanticModel), não o que está aberto.", vm.Reports.Message);
        Assert.Single(vm.Reports.Items);
        Assert.True(vm.IsReady);
        Assert.Empty((await new ReportListStore(_folder).LoadAsync(ModelFile)).Added);
    });

    [Fact]
    public Task One_that_cannot_be_read_stays_with_the_reason_and_can_be_tried_again() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a");
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");
        await Add(vm, files, "Financeiro.pbix");

        var item = vm.Reports.Items[1];
        Assert.Equal((ReportReadState.Missing, "Não encontrado: o arquivo não está mais neste lugar."), (item.State, item.Detail));
        Assert.Equal(("Relatórios lidos (1 de 2)", "Vendas.pbix, Financeiro.pbix (não lido)", false), (vm.Reports.Header, vm.Reports.Names, vm.Reports.IsExpanded));
        Assert.Equal("Financeiro.pbix não foi encontrado. O que só ele usa aparece aqui como não usado.", vm.WarningText);
        Assert.True(vm.IsReady);
        Assert.False(vm.Analysis!.IsComplete);

        files.With("Financeiro.pbix", "b");
        await vm.Reports.RetryCommand.ExecuteAsync(item);
        Assert.Equal((ReportReadState.Read, "c"), (item.State, Unused(vm)));
        Assert.Equal("Financeiro.pbix lido. Agora é 1 não usado (antes, 2).", vm.Reports.Message);
    });

    [Fact]
    public Task A_moved_report_is_found_in_its_new_place() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a").With(@"novo\Financeiro.pbix", "b");
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");
        await Add(vm, files, "Financeiro.pbix");

        files.Pick = @"novo\Financeiro.pbix";
        await vm.Reports.FindCommand.ExecuteAsync(vm.Reports.Items[1]);

        Assert.Equal("c", Unused(vm));
        Assert.Equal([@"novo\Financeiro.pbix"], (await new ReportListStore(_folder).LoadAsync(ModelFile)).Added);
    });

    [Fact]
    public Task Removing_the_last_one_lists_nothing() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a");
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");
        var stateAtFocus = UsageState.Loading;
        vm.Reports.FocusRequested += (_, _) => stateAtFocus = vm.State;

        await vm.Reports.RemoveCommand.ExecuteAsync(vm.Reports.Items[0]);

        Assert.Equal(UsageState.NotFound, stateAtFocus); // the button that takes the focus is already there
        Assert.True(vm.IsNotFound);
        Assert.Equal("Nenhum relatório na lista", vm.ProblemTitle);
        Assert.Empty(vm.Items);
        Assert.Null(vm.Analysis);
    });

    [Fact]
    public Task Only_the_newest_request_decides_the_list() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a").With("Rapido.pbix", "c");
        var slow = new TaskCompletionSource<ReportUsage>();
        files.Reports["Lento.pbix"] = () => slow.Task;
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");
        var analyses = 0;
        vm.AnalysisChanged += _ => analyses++;

        files.Pick = "Lento.pbix";
        var adding = vm.Reports.AddCommand.ExecuteAsync(null);
        files.Pick = "Rapido.pbix";
        var alsoAdding = vm.Reports.AddCommand.ExecuteAsync(null);
        await UiThread.Until(() => vm.Reports.Items.Count >= 3);
        Assert.True(vm.IsReady); // the page keeps what it had while another report is read
        var removing = vm.Reports.RemoveCommand.ExecuteAsync(vm.Reports.Items.Single(i => i.Path == "Lento.pbix"));
        await removing;
        await alsoAdding;
        slow.SetResult(Uses("Lento.pbix", "b"));
        await adding;

        Assert.Equal(("b", 1), (Unused(vm), analyses));
        Assert.StartsWith("Lento.pbix removido", vm.Reports.Message);
    });

    [Fact]
    public Task At_most_two_reports_are_read_at_once() => UiThread.Run(async () =>
    {
        var files = new Files();
        foreach (var name in new[] { "1.pbix", "2.pbix", "3.pbix", "4.pbix" })
            files.Reports[name] = async () => { await Task.Delay(20); return Uses(name, "a"); };
        var vm = Page(files, session: new(["2.pbix", "3.pbix", "4.pbix"]));

        await vm.LoadAsync("1.pbix");

        Assert.Equal((4, 2), (vm.Analysis!.Reports.Count, files.MostAtOnce));
    });

    [Fact]
    public Task Without_a_known_path_the_list_is_of_the_session_and_says_so() => UiThread.Run(async () =>
    {
        ReportChoices? kept = null;
        var files = new Files().With("Financeiro.pbix", "b");
        var vm = Page(files, modelPath: null, keep: c => kept = c);
        await vm.LoadAsync(null);
        Assert.Equal("Não encontramos o arquivo do relatório", vm.ProblemTitle);

        await Add(vm, files, "Financeiro.pbix");

        Assert.Equal("ac", Unused(vm));
        Assert.Equal(["Financeiro.pbix"], kept!.Added);
        Assert.Contains("vale só enquanto o PbiQuality estiver aberto", vm.Reports.KeptText);
        Assert.False(Directory.Exists(_folder));
    });

    [Fact]
    public Task A_list_that_cannot_be_used_is_said_and_never_erased_by_opening() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a").With("Financeiro.pbix", "b");
        var first = Page(files);
        await first.LoadAsync("Vendas.pbix");
        await Add(first, files, "Financeiro.pbix");
        var file = Assert.Single(Directory.GetFiles(_folder));
        await File.WriteAllTextAsync(file, """{"File":"x","Version":99,"Added":[]}""");

        ReportChoices? kept = null;
        var vm = Page(files, keep: c => kept = c);
        await vm.LoadAsync("Vendas.pbix");
        Assert.Contains("versão mais nova", vm.Reports.KeptText);
        Assert.Equal("bc", Unused(vm));

        await Add(vm, files, "Financeiro.pbix"); // counts in this session, and the newer file stays as it was
        Assert.Equal("c", Unused(vm));
        Assert.Equal(["Financeiro.pbix"], kept!.Added);
        Assert.Contains("\"Version\":99", await File.ReadAllTextAsync(file));
    });

    /// <summary>The real store, on a disk that can refuse to write.</summary>
    private sealed class Unwritable(ReportListStore store) : IReportListStore
    {
        public bool Fails { get; set; }
        public Task<ReportChoices> LoadAsync(string modelPath) => store.LoadAsync(modelPath);
        public Task<ReportChoices> ChangeAsync(string modelPath, Func<ReportChoices, ReportChoices> change) =>
            Fails ? Task.FromException<ReportChoices>(new IOException("disco cheio")) : store.ChangeAsync(modelPath, change);
    }

    [Fact]
    public async Task What_could_not_be_saved_is_neither_lost_nor_undone()
    {
        var store = new Unwritable(new ReportListStore(_folder));
        ReportChoices? session = null;
        ReportList Open() => new(store, ModelFile, session, c => session = c);
        var list = Open();
        await list.ChangeAsync(c => c.With("A").With("B"));

        store.Fails = true;
        await list.ChangeAsync(c => c.Without("A"));
        await list.ChangeAsync(c => c.With("X"));
        Assert.Contains("disco cheio", list.Warning);

        list = Open(); // the model is read again, and the disk still refuses
        await list.LoadAsync();
        Assert.Equal(["B", "X"], list.Choices.Added.Order());

        store.Fails = false;
        await list.ChangeAsync(c => c.With("Y"));
        Assert.Null(list.Warning);
        Assert.Null(session);
        Assert.Equal(["B", "X", "Y"], (await store.LoadAsync(ModelFile)).Added.Order());

        await list.ChangeAsync(c => c.Without("X")); // saved: from now on the disk is what counts
        await new ReportList(store, ModelFile).ChangeAsync(c => c.With("A")); // another window
        await list.ChangeAsync(c => c.With("Z"));
        Assert.Equal(["A", "B", "Y", "Z"], list.Choices.Added.Order());
    }

    [Fact]
    public Task A_page_that_is_gone_stops_reading_and_says_nothing() => UiThread.Run(async () =>
    {
        var slow = new TaskCompletionSource<ReportUsage>();
        var files = new Files();
        files.Reports["Vendas.pbix"] = () => slow.Task;
        var vm = Page(files);
        var load = vm.LoadAsync("Vendas.pbix");
        await UiThread.Until(() => files.Running > 0);
        var token = vm.Reports.Items[0].Cancellation.Token;

        vm.Reports.Cancel();
        slow.SetResult(Uses("Vendas.pbix", "a"));

        Assert.True(token.IsCancellationRequested);
        Assert.False(await load);
        Assert.Null(vm.Analysis);
    });

    [Fact]
    public Task A_report_that_looks_like_another_model_gets_a_warning() => UiThread.Run(async () =>
    {
        var files = new Files().With("Vendas.pbix", "a").With("Outro.pbix", "a", "v", "x", "y", "z").With("Velho.pbix", "a", "b", "z");
        var vm = Page(files);
        await vm.LoadAsync("Vendas.pbix");

        await Add(vm, files, "Outro.pbix");
        Assert.Equal("Menos da metade dos campos de Outro.pbix existe neste modelo: confira se esse relatório é dele.", vm.WarningText);

        await vm.Reports.RemoveCommand.ExecuteAsync(vm.Reports.Items[1]);
        await Add(vm, files, "Velho.pbix");
        Assert.StartsWith("1 campo de Velho.pbix não existe mais no modelo (medidas[z]).", vm.WarningText);
    });
}
