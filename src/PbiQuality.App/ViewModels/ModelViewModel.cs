using System.Collections.ObjectModel;
using System.Globalization;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>Everything shown about one loaded model. Reloading creates a new instance.</summary>
public sealed class ModelViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    /// <summary>How many rules the overview shows; the rest are on the rules page.</summary>
    private const int OverviewRules = 3;

    private IReadOnlyList<RuleSummary> _summaries = [];

    public ModelViewModel(
        ModelSnapshot snapshot, PowerBiInstance instance, DateTime readAt, Action<string> copyToClipboard,
        IReportService reports, IUserFiles files, FormatViewModel? format = null, IQualityReportStore? reportStore = null,
        MeasureDetailsViewModel? details = null, IgnoreList? ignores = null, HistoryTracker? history = null,
        ReportList? reportList = null, StructureViewModel? structure = null)
    {
        Snapshot = snapshot;
        Ignores = ignores ?? new IgnoreList();
        History = history ?? new HistoryTracker(null, null, new HistorySession(), readAt);
        Format = format;
        Details = details;
        Structure = structure;
        Instance = instance;
        ReadAt = readAt;
        Overview = ModelOverview.From(snapshot);
        Observations = [];
        Tables = new TablesViewModel(snapshot);
        Measures = new MeasuresViewModel(snapshot, copyToClipboard);
        Relationships = new RelationshipsViewModel(snapshot);
        Security = new SecurityViewModel(snapshot);
        Queries = new QueriesViewModel(snapshot);
        Usage = new UsageViewModel(snapshot, reports, files, copyToClipboard, reportList);
        Rules = new RulesViewModel(snapshot, copyToClipboard, ignores: Ignores, files: files, fileName: instance.FileName);
        Report = new QualityReportViewModel(snapshot, instance.DisplayName, readAt, Rules, Usage, format, reportStore);

        Usage.AnalysisChanged += Measures.ApplyUsage;
        if (structure is not null) Usage.AnalysisChanged += structure.ApplyUsage;
        // The report changes the usage rules: run again (the newest run wins).
        Usage.AnalysisChanged += usage => _ = Rules.RunAsync(usage);
        Usage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UsageViewModel.State)) RebuildObservations();
        };
        Rules.Completed += summaries =>
        {
            _summaries = summaries;
            Measures.ApplyFindings(summaries);
            Queries.ApplyFindings(summaries);
            var ignored = Rules.LastRun?.Ignored ?? [];
            Usage.ApplyIgnored(ignored);
            Details?.ApplyIgnored(ignored);
            Structure?.ApplyRules(summaries.SelectMany(s => s.Findings),
                incomplete: Rules.LastRun?.Failures.Any(f => f.RuleId == RulesViewModel.EngineFailure || StructureViewModel.Uses(f.RuleId)) == true);
            RebuildObservations();
            _ = TrackAsync();
        };
        Rules.ShowFailed += () => Structure?.ApplyRules([], incomplete: true);
        Usage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UsageViewModel.State)) _ = TrackAsync();
        };
        History.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HistoryTracker.Status)) Rules.ApplyComparison(History.Status.Comparison, readAt);
        };
        Rules.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(RulesViewModel.IsLoading)) return;
            OnPropertyChanged(nameof(ShowNoProblems));
            OnPropertyChanged(nameof(MoreRulesText));
        };
    }

    /// <summary>Runs the model rules; the report rules run again when the report usage arrives.</summary>
    public Task AnalyzeAsync() => Rules.RunAsync(Usage.Analysis);

    /// <summary>How much memory each table and column takes: arrives later, or never. The rules that look at it run then.</summary>
    public Task ApplySizesAsync(StorageSnapshot storage)
    {
        var sizes = new ModelSizes(Snapshot, storage);
        Tables.ApplySizes(sizes);
        Usage.ApplySizes(sizes);
        return Rules.ApplyStorageAsync(storage);
    }

    private bool _isTracking;
    private RuleRun? _tracked;

    /// <summary>The reading ended: from now on the history follows every result (another report, findings ignored).</summary>
    public Task StartTrackingAsync()
    {
        _isTracking = true;
        return TrackAsync();
    }

    /// <summary>Another model took the place of this one.</summary>
    public void StopTracking()
    {
        _isTracking = false;
        History.Stop();
    }

    /// <summary>Only results with the final usage count: a run made before the report was read has fewer rules.</summary>
    private async Task TrackAsync()
    {
        if (!_isTracking || Usage.IsLoading) return;
        await Rules.RunAsync(Usage.Analysis);
        if (!_isTracking || Usage.IsLoading || Rules.LastRun is not { } run || ReferenceEquals(run, _tracked)
            || !ReferenceEquals(Rules.LastRunUsage, Usage.Analysis)) return;
        _tracked = run;
        if (Rules.IgnoreWarning is not null) History.SkipWithoutIgnores();
        else await History.UpdateAsync(run, Rules.LastRunContext);
    }

    /// <summary>The most serious rules, plus a note when the report could not be read.</summary>
    private void RebuildObservations()
    {
        Observations.Clear();
        var problems = _summaries.Where(s => s.Rule.Kind == FindingKind.Problem).ToList();
        _hasProblems = problems.Count > 0;
        // Right above the list, the card already says how many descriptions are missing.
        if (Report.Categories.Any(c => c.Coverage is not null)) problems.RemoveAll(s => MetadataCoverage.IsCounted(s.Rule.Id));
        foreach (var o in Analysis.Overview.Observations.From(problems.Take(OverviewRules)))
            Observations.Add(new ObservationItem(o));

        if (Usage.State is UsageState.NotFound or UsageState.Error)
            Observations.Add(new ObservationItem(new Observation(
                Severity.Info,
                "Uso nos visuais não verificado",
                "Nenhum relatório foi lido. Veja o motivo ou escolha um arquivo na página Não usados.",
                ObservationArea.Usage)));

        OnPropertyChanged(nameof(HasObservations));
        OnPropertyChanged(nameof(ShowNoProblems));
        OnPropertyChanged(nameof(MoreRulesText));
    }

    /// <summary>"Ver as 5 regras com achados": the link promises what the rules page opens with.</summary>
    public string MoreRulesText => Rules.IsLoading ? "Ver as regras" : Rules.All.Count switch
    {
        0 => $"Ver as {Rules.EvaluatedCount} regras",
        1 => "Ver a regra com achados",
        var n => $"Ver as {n} regras com achados",
    };

    public ModelSnapshot Snapshot { get; }
    public PowerBiInstance Instance { get; }
    public DateTime ReadAt { get; }
    public ModelOverview Overview { get; }
    public ObservableCollection<ObservationItem> Observations { get; }
    public TablesViewModel Tables { get; }
    public MeasuresViewModel Measures { get; }
    public RelationshipsViewModel Relationships { get; }
    public SecurityViewModel Security { get; }
    public QueriesViewModel Queries { get; }
    public UsageViewModel Usage { get; }
    public RulesViewModel Rules { get; }

    /// <summary>The findings the user accepted in this file.</summary>
    public IgnoreList Ignores { get; }

    /// <summary>What changed since the earlier readings of this file.</summary>
    public HistoryTracker History { get; }

    /// <summary>The quality score and the "Gerar relatório" button.</summary>
    public QualityReportViewModel Report { get; }

    /// <summary>The format page; null when the window was built without backup and confirmation services (tests).</summary>
    public FormatViewModel? Format { get; }

    /// <summary>The format and description page; null as above.</summary>
    public MeasureDetailsViewModel? Details { get; }

    /// <summary>The page of columns and tables; null as above.</summary>
    public StructureViewModel? Structure { get; }

    /// <summary>The page that restores a backup; null as above.</summary>
    public RestoreViewModel? Restore { get; init; }

    /// <summary>"Excluir colunas", or null when nothing can be written.</summary>
    public DeleteColumnsViewModel? Deletion { get; set; }

    /// <summary>"Descrever por planilha", or null when nothing can be written.</summary>
    public SheetViewModel? Sheet { get; set; }

    public string FileName => Instance.DisplayName;
    public string Server => Instance.Server;
    public bool HasObservations => Observations.Count > 0;

    /// <summary>Only once the rules ran: before that, nothing found means nothing.</summary>
    public bool ShowNoProblems => !HasObservations && !_hasProblems && !Rules.IsLoading;
    private bool _hasProblems;

    /// <summary>"Lido às 14:32 · compatibilidade 1606 · pt-BR".</summary>
    public string ReadInfo
    {
        get
        {
            var parts = new List<string>
            {
                $"Lido às {ReadAt.ToString("HH:mm", CultureInfo.CurrentCulture)}",
                $"compatibilidade {Snapshot.CompatibilityLevel}",
            };
            if (!string.IsNullOrEmpty(Snapshot.Culture)) parts.Add(Snapshot.Culture);
            return string.Join(" · ", parts);
        }
    }

    /// <summary>"5 de consulta · 1 parâmetro de campo" (only non-zero kinds).</summary>
    public string Composition
    {
        get
        {
            var o = Overview;
            var parts = new List<string>();
            if (o.QueryTables > 0) parts.Add($"{o.QueryTables} de consulta");
            if (o.CalculatedTables > 0) parts.Add(TableItem.Plural(o.CalculatedTables, "calculada", "calculadas"));
            if (o.CalculationGroups > 0) parts.Add(TableItem.Plural(o.CalculationGroups, "grupo de cálculo", "grupos de cálculo"));
            if (o.FieldParameters > 0) parts.Add(TableItem.Plural(o.FieldParameters, "parâmetro de campo", "parâmetros de campo"));
            return string.Join(" · ", parts);
        }
    }

    public string TablesDetail => Overview.CalculatedTables > 0
        ? TableItem.Plural(Overview.CalculatedTables, "calculada", "calculadas")
        : "nenhuma calculada";

    public string ColumnsDetail =>Overview.CalculatedColumns > 0
        ? TableItem.Plural(Overview.CalculatedColumns, "calculada", "calculadas")
        : "nenhuma calculada";

    public string MeasuresDetail => Measures.ErrorCount > 0
        ? TableItem.Plural(Measures.ErrorCount, "com erro", "com erro")
        : "nenhuma com erro";

    public string RelationshipsDetail
    {
        get
        {
            var inactive = Relationships.Relationships.Count(r => !r.IsActive);
            return inactive > 0 ? TableItem.Plural(inactive, "inativo", "inativos") : "todos ativos";
        }
    }

    public string AutoDateText => Snapshot.AutoDateTimeEnabled
        ? $"Ligada ({TableItem.Plural(Overview.AutoDateTables, "tabela oculta", "tabelas ocultas")})"
        : "Desligada";

    public string RolesText => Overview.Roles == 0 ? "Nenhuma" : Overview.Roles.ToString(CultureInfo.CurrentCulture);
}
