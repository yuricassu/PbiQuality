using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core.Model;
using PbiQuality.Html;

namespace PbiQuality.App.ViewModels;

public enum ReportState
{
    /// <summary>Rules, report reading or formatting still running.</summary>
    Waiting,
    Idle,
    Generating,
    Ready,
    /// <summary>Saved, but Windows has no program for .html files.</summary>
    NoBrowser,
    Error,
}

/// <summary>One category line on the quality card: "DAX 90" or "Uso no relatório: não avaliada".</summary>
public sealed record CategoryLine(string Label, int? Score, string ValueText, string? Note)
{
    /// <summary>Documentation only: "Com descrição: 7 de 8 medidas · …".</summary>
    public string? Coverage { get; init; }

    /// <summary>Something still waits for a description: there is a list to open.</summary>
    public bool HasMissingDescriptions { get; init; }

    public bool IsEvaluated => Score is not null;
    public double Value => Score ?? 0;
    public ScoreBand? Band => Score is int s ? ScoreRules.BandOf(s) : null;

    public override string ToString() => $"{Label}: {ValueText}";
}

/// <summary>
/// The quality score on the overview and the "Gerar relatório" button. Reuses the last rule run (never runs the rules
/// again), so the card and the HTML always show the same score for the same model.
/// </summary>
public sealed partial class QualityReportViewModel : ObservableObject
{
    private readonly ModelSnapshot _snapshot;
    private readonly string _fileName;
    private readonly DateTime _readAt;
    private readonly RulesViewModel _rules;
    private readonly UsageViewModel _usage;
    private readonly FormatViewModel? _format;
    private readonly IQualityReportStore? _store;
    private readonly Func<DateTime> _clock;
    private readonly string _toolVersion;
    private readonly Func<RuleRun, ModelSnapshot, UsageAnalysis?, QualityScore> _calculate;

    public QualityReportViewModel(
        ModelSnapshot snapshot, string fileName, DateTime readAt, RulesViewModel rules, UsageViewModel usage,
        FormatViewModel? format, IQualityReportStore? store, Func<DateTime>? clock = null, string? toolVersion = null,
        Func<RuleRun, ModelSnapshot, UsageAnalysis?, QualityScore>? calculate = null)
    {
        _snapshot = snapshot;
        _fileName = fileName;
        _readAt = readAt;
        _rules = rules;
        _usage = usage;
        _format = format;
        _store = store;
        _clock = clock ?? (() => DateTime.Now);
        _toolVersion = toolVersion ?? ToolVersion();
        _calculate = calculate ?? ScoreCalculator.Calculate;

        _rules.Completed += _ => Recalculate();
        _rules.PropertyChanged += OnBusyChanged;
        _usage.PropertyChanged += OnBusyChanged;
        if (_format is not null) _format.PropertyChanged += OnBusyChanged;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScore), nameof(ScoreText), nameof(BandText), nameof(CappedText), nameof(PartialText), nameof(ScoreName), nameof(Band))]
    private QualityScore? _score;

    /// <summary>"3 achados ignorados não entram na nota. Com eles, ela seria 71."; null when nothing was ignored.</summary>
    [ObservableProperty] private string? _ignoredText;

    [ObservableProperty] private IReadOnlyList<CategoryLine> _categories = [];

    /// <summary>The score calculation itself threw: no score, and no report with a score nobody saw.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoScoreTitle), nameof(NoScoreText), nameof(CanGenerate), nameof(WaitingText))]
    private bool _scoreFailed;

    /// <summary>The technical message of the failed calculation, for the tooltip: lets a bug be reported.</summary>
    [ObservableProperty] private string? _scoreError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGenerating), nameof(ShowStatus), nameof(StatusSeverity), nameof(CanOpenReport), nameof(ShowOpenReport))]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand), nameof(OpenReportCommand), nameof(OpenFolderCommand))]
    private ReportState _state = ReportState.Waiting;

    [ObservableProperty] private string? _statusTitle;
    [ObservableProperty] private string? _statusMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenReport), nameof(ShowOpenReport))]
    [NotifyCanExecuteChangedFor(nameof(OpenReportCommand), nameof(OpenFolderCommand))]
    private string? _lastPath;

    public bool HasScore => Score?.Overall is not null;
    public string ScoreText => Score?.Overall?.ToString(CultureInfo.CurrentCulture) ?? "—";
    public string BandText => Score?.Band is { } band ? Labels.Band(band) : "Sem nota";
    public ScoreBand? Band => Score?.Band;

    /// <summary>For screen readers: "Nota 96 de 100, Excelente".</summary>
    public string ScoreName => HasScore ? $"Nota {ScoreText} de 100, {BandText}" : "Sem nota";

    public string? CappedText => Score?.CappedByError == true ? $"A nota foi limitada a {ScoreRules.ErrorCap} porque há problemas críticos." : null;

    public string? PartialText => Score?.Categories.Any(c => c.Status == CategoryStatus.Partial) == true
        ? "Algumas regras não puderam ser avaliadas; a nota considera só as que rodaram."
        : null;

    /// <summary>The rules are running for the first time: the card shows "Calculando a nota…" instead of jumping later.</summary>
    public bool IsCalculating => _rules.LastRun is null && _rules.IsLoading;

    /// <summary>Nothing is running and there is no score: see <see cref="NoScoreTitle"/> and <see cref="NoScoreText"/>.</summary>
    public bool NoScore => !HasScore && !IsCalculating;

    public string NoScoreTitle => ScoreFailed ? "Não foi possível calcular a nota" : "Sem nota";

    /// <summary>Why there is no score; only an empty model is blamed on the model ("neste modelo").</summary>
    public string NoScoreText =>
        ScoreFailed ? "Ocorreu um erro inesperado no cálculo. As regras e os não usados continuam valendo; use Ler de novo."
        : _rules.LastRun is null ? "As regras não rodaram. Use Ler de novo."
        : NothingInTheModel() ? "Nenhuma categoria pôde ser avaliada neste modelo."
        : "Nenhuma regra pôde ser avaliada. Use Ler de novo.";

    private static readonly string[] ScoredCategories =
        [Analysis.Rules.Categories.Dax, Analysis.Rules.Categories.Model, Analysis.Rules.Categories.Documentation, Analysis.Rules.Categories.Usage];

    /// <summary>No category has anything to evaluate: the model, not a failure, explains the missing score.</summary>
    private bool NothingInTheModel() =>
        !ScoredCategories.Any(c => ScoreCalculator.CanEvaluate(c, _snapshot, _rules.LastRunUsage));

    /// <summary>
    /// "Regras avaliadas: 23 de 25 · relatório não lido": how much of the catalog the score stands on. Null before the
    /// first run, when the card body already says it is calculating or that the rules did not run.
    /// </summary>
    public string? CoverageText
    {
        get
        {
            if (_rules.LastRun is not { } run) return null;
            var text = $"Regras avaliadas: {run.Evaluated.Count} de {RuleCatalog.All.Count}";
            if (_rules.IsRefreshing) return text + " · atualizando…";
            if (_rules.LastRunUsage is null) text += " · relatório não lido";
            if (run.Failures.Any(f => f.RuleId == RulesViewModel.EngineFailure)) return text + " · não foi possível avaliar as regras";
            if (run.Failures.Count > 0) text += $" · {run.Failures.Count} com erro";
            return text;
        }
    }

    public bool IsGenerating => State == ReportState.Generating;
    /// <summary>The result of the last action (ready, no browser, error); the progress line covers "generating".</summary>
    public bool ShowStatus => State is ReportState.Ready or ReportState.NoBrowser or ReportState.Error;
    public bool CanOpenReport => LastPath is not null && State != ReportState.Generating;

    /// <summary>"Abrir relatório" is pointless without a program for .html: only the folder helps then.</summary>
    public bool ShowOpenReport => CanOpenReport && State != ReportState.NoBrowser;

    public Wpf.Ui.Controls.InfoBarSeverity StatusSeverity => State switch
    {
        ReportState.Ready => Wpf.Ui.Controls.InfoBarSeverity.Success,
        ReportState.NoBrowser => Wpf.Ui.Controls.InfoBarSeverity.Warning,
        ReportState.Error => Wpf.Ui.Controls.InfoBarSeverity.Error,
        _ => Wpf.Ui.Controls.InfoBarSeverity.Informational,
    };

    /// <summary>When the model was read, and that the file stays local and holds model names and DAX.</summary>
    public string ReadNote =>
        $"Usa o modelo lido às {_readAt.ToString("HH:mm", CultureInfo.CurrentCulture)}. O arquivo fica só neste computador e contém nomes e trechos de DAX.";

    public const string ReadNoteTip = "O relatório não vê mudanças feitas no Power BI depois da leitura. Se você mudou algo, use Ler de novo antes de gerar.";

    /// <summary>Rules, report reading and formatting are done, and nothing is being generated.</summary>
    public bool CanGenerate =>
        _store is not null && _rules.LastRun is not null && !ScoreFailed
        && !_rules.IsLoading && !_rules.IsRefreshing && !_usage.IsLoading && _format?.IsLoading != true
        && State != ReportState.Generating;

    /// <summary>Why the button is disabled, or null when it is enabled.</summary>
    public string? WaitingText =>
        CanGenerate || State == ReportState.Generating ? null
        : _store is null ? "Relatório indisponível nesta instalação."
        : ScoreFailed ? "Não dá para gerar: a nota não pôde ser calculada. Use Ler de novo."
        : _rules.LastRun is null && !_rules.IsLoading ? "Não dá para gerar: as regras não rodaram. Use Ler de novo."
        : "Aguardando a análise terminar…";

    private void OnBusyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RulesViewModel.IsLoading) or nameof(RulesViewModel.IsRefreshing)
            or nameof(UsageViewModel.State) or nameof(FormatViewModel.IsLoading))
            RefreshAvailability();
    }

    private void RefreshAvailability()
    {
        if (State == ReportState.Waiting && CanGenerate) State = ReportState.Idle;
        OnPropertyChanged(nameof(CanGenerate));
        OnPropertyChanged(nameof(WaitingText));
        OnPropertyChanged(nameof(IsCalculating));
        OnPropertyChanged(nameof(NoScore));
        OnPropertyChanged(nameof(NoScoreTitle));
        OnPropertyChanged(nameof(NoScoreText));
        OnPropertyChanged(nameof(CoverageText));
        GenerateCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The same calculation the HTML uses (<see cref="QualityReportBuilder"/>), on the last run.</summary>
    private void Recalculate()
    {
        if (_rules.LastRun is not { } run) return;
        try
        {
            var score = _calculate(run, _snapshot, _rules.LastRunUsage);
            var ignored = QualityReportBuilder.IgnoredPart(run, _snapshot, _rules.LastRunUsage);
            IgnoredText = Labels.IgnoredNote(ignored.Hits.Count, score.Overall, ignored.Score?.Overall);
            var coverage = MetadataCoverage.From(run);
            Categories = score.Categories.Select(c => c.Category != Analysis.Rules.Categories.Documentation ? Line(c)
                : Line(c) with { Coverage = coverage?.Text, HasMissingDescriptions = coverage?.HasPending == true }).ToList();
            Score = score;
            ScoreError = null;
            ScoreFailed = false;
        }
        catch (Exception ex)
        {
            // Other subscribers of Rules.Completed (overview, measures) must still run; the card says the score failed.
            Score = null;
            IgnoredText = null;
            Categories = [];
            ScoreError = $"{ex.GetType().Name}: {ex.Message}";
            ScoreFailed = true;
        }
        RefreshAvailability();
    }

    private CategoryLine Line(CategoryScore c)
    {
        var label = Labels.Category(c.Category);
        if (c.Score is not { } value) return new CategoryLine(label, null, "não avaliada", NotEvaluatedReason(c.Category));
        var note = c.Status == CategoryStatus.Partial ? "Parcial: alguma regra não pôde ser avaliada" : null;
        return new CategoryLine(label, value, value.ToString(CultureInfo.CurrentCulture), note);
    }

    private string NotEvaluatedReason(string category) =>
        ScoreCalculator.CanEvaluate(category, _snapshot, _rules.LastRunUsage)
            ? "As regras desta categoria não puderam ser avaliadas" // every rule of it failed
            : NothingToEvaluate(category);

    private string NothingToEvaluate(string category) => category switch
    {
        Analysis.Rules.Categories.Usage when _rules.LastRunUsage is null => "O arquivo do relatório não foi lido",
        Analysis.Rules.Categories.Usage when _rules.LastRunUsage is { Failed.Count: > 0 and var failed } =>
            failed == 1 ? "1 relatório da lista não pôde ser lido" : $"{failed} relatórios da lista não puderam ser lidos",
        Analysis.Rules.Categories.Usage => "O relatório não tem visuais com campos",
        Analysis.Rules.Categories.Dax => "O modelo não tem medidas nem cálculos",
        _ => "Nada para avaliar neste modelo",
    };

    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private async Task GenerateAsync()
    {
        if (_store is null || _rules.LastRun is not { } run) return;

        State = ReportState.Generating;
        StatusTitle = null;
        StatusMessage = null;
        RefreshAvailability();

        var usage = _rules.LastRunUsage;
        var toFormat = _format is { IsLoading: false } f ? f.ToFormatCount : 0;
        var at = _clock();
        try
        {
            var meta = new ReportMetadata(_fileName, at, _toolVersion);
            var html = await Task.Run(() => HtmlReportWriter.Write(QualityReportBuilder.Build(_snapshot, usage, run, toFormat, meta)));
            LastPath = await _store.SaveAsync(html, _fileName, at);
        }
        catch (Exception ex)
        {
            Show(ReportState.Error, "Não foi possível gerar o relatório", $"{Friendly(ex)} Nada foi alterado no Power BI.");
            return;
        }

        OpenSaved(LastPath);
    }

    [RelayCommand(CanExecute = nameof(CanOpenReport))]
    private void OpenReport()
    {
        if (LastPath is not null) OpenSaved(LastPath);
    }

    private void OpenSaved(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            if (_store!.Open(path))
                Show(ReportState.Ready, "Relatório aberto no navegador", $"Salvo como {name}. Ele contém nomes e DAX do modelo: cuidado ao compartilhar.");
            else
                Show(ReportState.NoBrowser, "Relatório salvo, mas não foi aberto",
                    $"O Windows não tem um programa para abrir arquivos .html. Use Abrir pasta e abra {name} com um navegador.");
        }
        catch (FileNotFoundException)
        {
            LastPath = null;
            Show(ReportState.Error, "O relatório não foi encontrado", "O arquivo foi movido ou apagado. Gere o relatório de novo.");
        }
        catch (Exception)
        {
            Show(ReportState.Error, "Não foi possível abrir o relatório", $"O Windows não conseguiu abrir o arquivo. Ele continua salvo como {name}; use Abrir pasta.");
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenReport))]
    private void OpenFolder()
    {
        try
        {
            _store?.OpenFolder(LastPath);
        }
        catch (Exception)
        {
            Show(ReportState.Error, "Não foi possível abrir a pasta", $"O Explorador de Arquivos não abriu a pasta de relatórios ({_store?.Folder}).");
        }
    }

    private void Show(ReportState state, string title, string message)
    {
        State = state;
        StatusTitle = title;
        StatusMessage = message;
        RefreshAvailability();
    }

    /// <summary>A sentence for the user; .NET messages are technical and often in English.</summary>
    private static string Friendly(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "Sem permissão para gravar na pasta de relatórios.",
        IOException => "Não foi possível gravar o arquivo na pasta de relatórios. Verifique o espaço em disco e se o arquivo não está aberto.",
        _ => $"Ocorreu um erro inesperado ({ex.GetType().Name}).",
    };

    private static string ToolVersion()
    {
        var version = typeof(QualityReportViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? version : version[..plus];
    }
}
