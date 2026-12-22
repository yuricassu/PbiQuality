using System.ComponentModel;
using System.IO;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class QualityReportViewModelTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 14, 30, 0);

    private static readonly ModelSnapshot Model = M.Model([M.Measure("Total", "SUM ( vendas[valor] )"), M.Measure("Sem formato", "1")]);

    private sealed class FakeStore : IQualityReportStore
    {
        public TaskCompletionSource? Hold { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Func<string, bool> OnOpen { get; set; } = _ => true;
        public Exception? SaveError { get; set; }
        public string? Html { get; private set; }
        public (string FileName, DateTime At)? Saved { get; private set; }
        public int Opened { get; private set; }
        public string? FolderSelected { get; private set; }

        public string Folder => "C:\\reports";

        public Task<string> SaveAsync(string html, string fileName, DateTime at)
        {
            if (SaveError is not null) return Task.FromException<string>(SaveError);
            if (Hold is not null) return Held(html, fileName, at);
            Html = html;
            Saved = (fileName, at);
            return Task.FromResult($"C:\\reports\\{fileName}_2026-12-16_1430.html");
        }

        private async Task<string> Held(string html, string fileName, DateTime at)
        {
            Entered.TrySetResult();
            await Hold!.Task;
            Html = html;
            Saved = (fileName, at);
            return $"C:\\reports\\{fileName}.html";
        }

        public bool Open(string path)
        {
            Opened++;
            return OnOpen(path);
        }

        public void OpenFolder(string? selectFile = null) => FolderSelected = selectFile;
    }

    private sealed class NoReport : IReportService
    {
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public string? Locate(PowerBiInstance instance) => null;
        public Task<ReportUsage> ReadAsync(string path, CancellationToken ct = default) => throw new ReportFileException("sumiu", isMissing: true);
    }

    private sealed class NoFiles : IUserFiles
    {
        public string? PickReport() => null;
        public string? PickCsvDestination(string suggestedName) => null;
        public string? PickCsv() => null;
        public Task<byte[]> ReadBytesAsync(string path, int maxBytes) => throw new NotSupportedException();
        public Task WriteTextAsync(string path, string content) => Task.CompletedTask;
    }

    [Fact]
    public async Task The_card_and_the_html_say_the_same_about_ignored_findings()
    {
        var store = new FakeStore();
        var (model, report) = await Loaded(store, M.Model([M.Measure("a", "1", format: null), M.Measure("b", "1", format: null)]));
        Assert.Null(report.IgnoredText);
        var before = report.Score!.Overall;

        model.Rules.Select("DOC002");
        model.Rules.SetSelection(model.Rules.SelectedObjects);
        model.Rules.StartIgnoreCommand.Execute(null);
        model.Rules.Reason = "motivo";
        await model.Rules.ConfirmIgnoreCommand.ExecuteAsync(null);
        await report.GenerateCommand.ExecuteAsync(null);

        Assert.True(report.Score!.Overall > before);
        Assert.Contains($"seria {before}.", report.IgnoredText);
        Assert.Contains(report.IgnoredText!, store.Html);
        Assert.Contains($"A nota passou de {before} para {report.Score.Overall}.", model.Rules.IgnoreNotice);
    }

    /// <summary>A loaded model (rules done, report not found) and a report view model with a fixed clock.</summary>
    private static async Task<(ModelViewModel Model, QualityReportViewModel Report)> Loaded(FakeStore? store, ModelSnapshot? snapshot = null)
    {
        snapshot ??= Model;
        var model = new ModelViewModel(snapshot, new PowerBiInstance(1, "projeto", null), Now, _ => { }, new NoReport(), new NoFiles());
        var report = new QualityReportViewModel(snapshot, "projeto", Now, model.Rules, model.Usage, null, store, () => Now, "9.9.9");
        await model.AnalyzeAsync();
        await model.Usage.LoadAsync(null);
        return (model, report);
    }

    [Fact]
    public async Task The_card_shows_the_same_score_as_the_html()
    {
        var store = new FakeStore();
        var (model, report) = await Loaded(store);

        await report.GenerateCommand.ExecuteAsync(null);

        var expected = QualityReportBuilder.Build(Model, null, model.Rules.LastRun!, 0, new ReportMetadata("projeto", Now, "9.9.9"));
        Assert.Equal(expected.Score.Overall, report.Score!.Overall);
        Assert.True(report.HasScore);
        Assert.Contains($"Nota geral {report.ScoreText} de 100", store.Html);
        Assert.Contains("9.9.9", store.Html);
    }

    [Fact]
    public async Task The_button_waits_for_the_rules_and_the_report_reading()
    {
        var model = new ModelViewModel(Model, new PowerBiInstance(1, "projeto", null), Now, _ => { }, new NoReport(), new NoFiles());
        var report = new QualityReportViewModel(Model, "projeto", Now, model.Rules, model.Usage, null, new FakeStore(), () => Now, "1");

        Assert.False(report.GenerateCommand.CanExecute(null));
        Assert.Equal(ReportState.Waiting, report.State);
        Assert.NotNull(report.WaitingText);

        await model.AnalyzeAsync();
        Assert.False(report.CanGenerate); // the report file is still being looked for

        await model.Usage.LoadAsync(null);
        Assert.True(report.GenerateCommand.CanExecute(null));
        Assert.Equal(ReportState.Idle, report.State);
        Assert.Null(report.WaitingText);
    }

    [Fact]
    public async Task Generating_saves_opens_and_reuses_the_last_run()
    {
        var store = new FakeStore();
        var (model, report) = await Loaded(store);
        var run = model.Rules.LastRun;

        await report.GenerateCommand.ExecuteAsync(null);

        Assert.Same(run, model.Rules.LastRun); // the rules did not run again
        Assert.Equal(("projeto", Now), store.Saved);
        Assert.Equal(1, store.Opened);
        Assert.Equal(ReportState.Ready, report.State);
        Assert.True(report.ShowStatus);
        Assert.Equal("Relatório aberto no navegador", report.StatusTitle);
        Assert.StartsWith("Salvo como projeto_2026-12-16_1430.html.", report.StatusMessage);
        Assert.Contains("cuidado ao compartilhar", report.StatusMessage);
        Assert.True(report.CanGenerate);

        report.OpenFolderCommand.Execute(null);
        Assert.Equal(report.LastPath, store.FolderSelected);
    }

    [Fact]
    public async Task While_generating_the_buttons_wait()
    {
        var store = new FakeStore();
        var (model, report) = await Loaded(store);
        await report.GenerateCommand.ExecuteAsync(null);
        store.Hold = new TaskCompletionSource();

        var generating = report.GenerateCommand.ExecuteAsync(null);
        await store.Entered.Task; // the HTML was written on the thread pool; the save is held

        Assert.Equal(ReportState.Generating, report.State);
        Assert.False(report.GenerateCommand.CanExecute(null));
        Assert.False(report.OpenReportCommand.CanExecute(null));
        Assert.False(report.OpenFolderCommand.CanExecute(null));
        Assert.Null(report.WaitingText);

        store.Hold.SetResult();
        await generating;
        Assert.Equal(ReportState.Ready, report.State);
        Assert.True(report.OpenFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task An_empty_model_has_no_score_and_says_so()
    {
        var empty = new ModelSnapshot { DatabaseName = "db", DatabaseId = "id" };
        var model = new ModelViewModel(empty, new PowerBiInstance(1, "vazio", null), Now, _ => { }, new NoReport(), new NoFiles(), reportStore: new FakeStore());

        Assert.True(model.Report.IsCalculating);
        await model.AnalyzeAsync();
        await model.Usage.LoadAsync(null);

        Assert.False(model.Report.IsCalculating);
        Assert.True(model.Report.NoScore);
        Assert.False(model.Report.HasScore);
        Assert.Equal("Nenhuma categoria pôde ser avaliada neste modelo.", model.Report.NoScoreText);
        Assert.False(model.Report.ScoreFailed);
    }

    [Fact]
    public async Task A_failed_score_calculation_says_so_and_blocks_the_report()
    {
        var model = new ModelViewModel(Model, new PowerBiInstance(1, "projeto", null), Now, _ => { }, new NoReport(), new NoFiles());
        var report = new QualityReportViewModel(Model, "projeto", Now, model.Rules, model.Usage, null, new FakeStore(), () => Now, "1",
            calculate: (_, _, _) => throw new InvalidOperationException("quebrou"));
        await model.AnalyzeAsync();
        await model.Usage.LoadAsync(null);

        Assert.True(report.ScoreFailed);
        Assert.True(report.NoScore);
        Assert.Equal("Não foi possível calcular a nota", report.NoScoreTitle);
        Assert.DoesNotContain("neste modelo", report.NoScoreText);
        Assert.False(report.GenerateCommand.CanExecute(null));
        Assert.Equal("Não dá para gerar: a nota não pôde ser calculada. Use Ler de novo.", report.WaitingText);
    }

    [Fact]
    public async Task The_score_comes_back_when_a_later_calculation_works()
    {
        var calls = 0;
        var model = new ModelViewModel(Model, new PowerBiInstance(1, "projeto", null), Now, _ => { }, new NoReport(), new NoFiles());
        var report = new QualityReportViewModel(Model, "projeto", Now, model.Rules, model.Usage, null, new FakeStore(), () => Now, "1",
            calculate: (run, snapshot, usage) => ++calls == 1
                ? throw new InvalidOperationException("quebrou")
                : PbiQuality.Analysis.Scoring.ScoreCalculator.Calculate(run, snapshot, usage));
        Assert.Null(report.CoverageText); // nothing ran yet: the body says "Calculando a nota…"

        await model.AnalyzeAsync();
        await model.Usage.LoadAsync(null);
        Assert.True(report.ScoreFailed);
        Assert.Equal("InvalidOperationException: quebrou", report.ScoreError);

        var changed = new List<string?>();
        report.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await model.Rules.RunAsync(PbiQuality.Tests.Analysis.ScoreFixtures.Usage(visuals: 3)); // new input: the rules run again

        Assert.False(report.ScoreFailed);
        Assert.Null(report.ScoreError);
        Assert.True(report.HasScore);
        Assert.False(report.NoScore);
        Assert.True(report.GenerateCommand.CanExecute(null));
        Assert.Contains(nameof(QualityReportViewModel.NoScoreTitle), changed);
        Assert.Contains(nameof(QualityReportViewModel.CoverageText), changed);
    }

    [Fact]
    public async Task When_no_rule_could_run_the_model_is_not_blamed()
    {
        var rules = new RulesViewModel(Model, _ => { }, [new BrokenDaxRule()]);
        var usage = new UsageViewModel(Model, new NoReport(), new NoFiles(), _ => { });
        var report = new QualityReportViewModel(Model, "projeto", Now, rules, usage, null, new FakeStore(), () => Now, "1");

        await rules.RunAsync(null);

        Assert.True(report.NoScore);
        Assert.Equal("Sem nota", report.NoScoreTitle);
        Assert.Equal("Nenhuma regra pôde ser avaliada. Use Ler de novo.", report.NoScoreText);
        Assert.Contains("1 com erro", report.CoverageText);
    }

    [Fact]
    public async Task The_card_shows_rule_coverage_and_the_band_not_the_counters()
    {
        var (model, report) = await Loaded(new FakeStore());

        var evaluated = model.Rules.LastRun!.Evaluated.Count;
        Assert.Equal($"Regras avaliadas: {evaluated} de {RuleCatalog.All.Count} · relatório não lido", report.CoverageText);
        Assert.DoesNotContain("problema", report.CoverageText);
        Assert.Equal(PbiQuality.Analysis.Scoring.ScoreRules.BandOf(report.Score!.Overall!.Value), report.Band);
    }

    [Fact]
    public async Task Without_a_store_the_reason_is_not_waiting()
    {
        var (_, report) = await Loaded(store: null);

        Assert.Equal("Relatório indisponível nesta instalação.", report.WaitingText);
    }

    [Fact]
    public async Task Without_a_browser_the_report_is_saved_and_the_folder_offered()
    {
        var store = new FakeStore { OnOpen = _ => false };
        var (_, report) = await Loaded(store);

        await report.GenerateCommand.ExecuteAsync(null);

        Assert.Equal(ReportState.NoBrowser, report.State);
        Assert.Equal(Wpf.Ui.Controls.InfoBarSeverity.Warning, report.StatusSeverity);
        Assert.Contains("Abrir pasta", report.StatusMessage);
        Assert.True(report.CanOpenReport);
    }

    [Fact]
    public async Task A_failed_save_is_an_error_message_not_an_exception()
    {
        var store = new FakeStore { SaveError = new UnauthorizedAccessException("Acesso negado.") };
        var (_, report) = await Loaded(store);

        await report.GenerateCommand.ExecuteAsync(null);

        Assert.Equal(ReportState.Error, report.State);
        Assert.Equal("Não foi possível gerar o relatório", report.StatusTitle);
        Assert.Contains("Nada foi alterado no Power BI", report.StatusMessage);
        Assert.Null(report.LastPath);
        Assert.Equal(0, store.Opened);
        Assert.True(report.GenerateCommand.CanExecute(null)); // the user can try again
    }

    [Fact]
    public async Task Reopening_a_report_that_was_deleted_says_so()
    {
        var store = new FakeStore();
        var (_, report) = await Loaded(store);
        await report.GenerateCommand.ExecuteAsync(null);

        store.OnOpen = _ => throw new FileNotFoundException("O relatório não foi encontrado.");
        report.OpenReportCommand.Execute(null);

        Assert.Equal(ReportState.Error, report.State);
        Assert.Equal("O relatório não foi encontrado", report.StatusTitle);
        Assert.Null(report.LastPath);
        Assert.False(report.OpenReportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Without_a_store_the_button_stays_off()
    {
        var (_, report) = await Loaded(store: null);

        Assert.False(report.GenerateCommand.CanExecute(null));
        Assert.True(report.HasScore); // the score still shows
    }

    [Fact]
    public async Task Categories_not_evaluated_say_why()
    {
        var (_, report) = await Loaded(new FakeStore());

        var usage = report.Categories.Single(c => c.Label == Labels.Category(Categories.Usage));
        Assert.Equal(("não avaliada", "O arquivo do relatório não foi lido"), (usage.ValueText, usage.Note));
        Assert.False(usage.IsEvaluated);
        Assert.All(report.Categories.Where(c => c.Label != usage.Label), c => Assert.True(c.IsEvaluated));
    }

    private sealed class BrokenDaxRule : Rule
    {
        public override RuleInfo Info { get; } = RuleCatalog.All.Single(r => r.Info.Id == "DAX003").Info;
        public override IEnumerable<Finding> Evaluate(RuleContext context) => throw new InvalidOperationException("quebrou");
    }

    [Fact]
    public async Task A_category_whose_rules_failed_does_not_blame_the_model()
    {
        var rules = new RulesViewModel(Model, _ => { }, [new BrokenDaxRule()]);
        var usage = new UsageViewModel(Model, new NoReport(), new NoFiles(), _ => { });
        var report = new QualityReportViewModel(Model, "projeto", Now, rules, usage, null, new FakeStore(), () => Now, "1");

        await rules.RunAsync(null);

        var dax = report.Categories.Single(c => c.Label == Labels.Category(Categories.Dax));
        Assert.Equal("As regras desta categoria não puderam ser avaliadas", dax.Note);
    }

    [Fact]
    public async Task The_model_view_model_offers_the_report()
    {
        var model = new ModelViewModel(Model, new PowerBiInstance(1, "projeto", null), Now, _ => { }, new NoReport(), new NoFiles(),
            reportStore: new FakeStore());
        var changed = new List<string?>();
        ((INotifyPropertyChanged)model.Report).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await model.AnalyzeAsync();
        await model.Usage.LoadAsync(null);

        Assert.True(model.Report.CanGenerate);
        Assert.Contains(nameof(QualityReportViewModel.Score), changed);
        Assert.Contains("14:30", model.Report.ReadNote);
    }
}
