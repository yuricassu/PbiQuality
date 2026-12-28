using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>One affected object of a rule.</summary>
/// <param name="reopened">The decision that no longer holds, when the user had ignored it before something changed.</param>
public sealed partial class FindingRow(Finding finding, IgnoredFinding? reopened = null) : ObservableObject
{
    /// <summary>Not there in the reading it is compared with.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private bool _isNew;

    /// <summary>"Ignorado antes (É intencional). O DAX mudou desde então."</summary>
    public string? ReopenedText => reopened is null ? null
        : $"Ignorado antes ({reopened.Reason}). {(finding.Target?.ObjectType == ObjectTypes.Query ? "A consulta mudou desde então."
            : reopened.Members is null ? "O DAX mudou desde então." : "Há objetos novos ou renomeados desde então.")}";

    /// <summary>A report that was read shows it; null when not known or when it does not matter for the rule.</summary>
    public bool? IsInReport { get; init; }

    public string? InReportText => IsInReport == true ? "Usada no relatório" : null;

    public Finding Finding => finding;
    public string Name => Observations.Display(finding.Target, finding.Members);
    public string Type => finding.Target?.ObjectType switch
    {
        _ when IsGroup => TableItem.Plural(finding.Members!.Count, "medida", "medidas"),
        ObjectTypes.Measure => "Medida",
        ObjectTypes.Column => "Coluna",
        ObjectTypes.Table => "Tabela",
        ObjectTypes.Relationship => "Relacionamento",
        ObjectTypes.Model => "Modelo",
        ObjectTypes.CalculationItem => "Item de cálculo",
        ObjectTypes.Page => "Página",
        ObjectTypes.Query => "Consulta",
        _ => "",
    };
    public string Detail => finding.Detail;

    /// <summary>Measures with the same DAX: one row for all of them.</summary>
    public bool IsGroup => Observations.IsGroup(finding.Target, finding.Members);

    /// <summary>In the list: "9 medidas: [a], [b], [c] e mais 6". The number comes first because a long line is cut at the end.</summary>
    public string Title => IsGroup ? $"{Type}: {Name}" : Name;
    public string TypeText => IsGroup ? "" : Type;

    /// <summary>The measures of the group with where each one is used, to choose the one that stays.</summary>
    public IReadOnlyList<GroupMember> GroupMembers { get; init; } = [];

    /// <summary>What "Copiar referências" copies: every object the row is about.</summary>
    public IEnumerable<string> References => IsGroup ? finding.Members! : [Name];

    public string AccessibleName => ToString();

    public override string ToString() => (Type.Length == 0 ? Name : $"{Name}, {Type}") + (IsInReport == true ? ", usada no relatório" : "") + (IsNew ? ", novo" : "") + (ReopenedText is null ? "" : $". {ReopenedText}");

    public bool Matches(string term) =>
        Name.ContainsText(term) || Detail.ContainsText(term) || (IsGroup && finding.Members!.Any(m => m.ContainsText(term)));
}

/// <summary>One measure of a group with the same DAX.</summary>
/// <param name="Use">"aparece em 3 lugares dos relatórios"; null when no report was read.</param>
/// <param name="Places">How many places of the reports show it.</param>
/// <param name="Users">How many calculations use it.</param>
public sealed record GroupMember(string Name, string Table, string? Use, int Places = 0, int Users = 0)
{
    /// <summary>"vendas · aparece em 3 lugares dos relatórios".</summary>
    public string Caption => Use is null ? Table : $"{Table} · {Use}";

    public override string ToString() => $"{Name}, {Caption}";
}

/// <summary>A rule with findings, as a row of the rules page.</summary>
public sealed class RuleRow : ObservableObject
{
    public RuleRow(RuleSummary summary, IReadOnlyDictionary<Finding, IgnoredFinding>? reopened = null, Func<ObjectRef, bool?>? inReport = null,
        Func<Finding, IReadOnlyList<GroupMember>>? members = null)
    {
        Summary = summary;
        IsAboutDescriptions = MetadataCoverage.IsCounted(summary.Rule.Id);
        var known = IsAboutDescriptions ? inReport : null;
        Objects = summary.Findings
            .Select(f => new FindingRow(f, reopened?.GetValueOrDefault(f)) { IsInReport = f.Target is { } target ? known?.Invoke(target) : null, GroupMembers = members?.Invoke(f) ?? [] })
            .OrderBy(o => o.IsInReport != true) // what readers of the report see comes first; the order by table stays inside each part
            .ToList();
        var details = Objects.Select(o => o.Detail).Distinct().ToList();
        SharedDetail = Objects.Count > 1 && details.Count == 1 ? details[0] : null;
    }

    /// <summary>The detail when every object has the same one ("Formato não definido."): shown once, not per row.</summary>
    public string? SharedDetail { get; }
    public bool ShowRowDetail => SharedDetail is null;

    /// <summary>Its findings are groups of measures.</summary>
    public bool HasGroups => Objects.Any(o => o.IsGroup);

    /// <summary>Its findings are pages of the reports.</summary>
    public bool HasPages => Objects.Any(o => o.Finding.Target?.ObjectType == ObjectTypes.Page);

    /// <summary>Its findings are queries: a link shows them.</summary>
    public bool HasQueries => Rule.ReadsQueries && Objects.Count > 0;

    /// <summary>It judges by the size of the tables: a link shows them.</summary>
    public bool ShowSizesLink => Rule.NeedsStorage;

    /// <summary>For a rule with a limit: the number is a reference.</summary>
    public string? Reference => Rule.Reference;

    /// <summary>Its findings are missing descriptions: the list can be exported to be written elsewhere.</summary>
    public bool IsAboutDescriptions { get; }

    public RuleSummary Summary { get; }
    public RuleInfo Rule => Summary.Rule;
    public IReadOnlyList<FindingRow> Objects { get; }

    /// <summary>How many of the objects are new since the earlier reading.</summary>
    public int NewCount { get; private set; }

    /// <summary>"2 novos", or null.</summary>
    public string? NewText => NewCount == 0 ? null : TableItem.Plural(NewCount, "novo", "novos");

    internal void MarkNew(IReadOnlySet<(string, ObjectRef)> known)
    {
        foreach (var o in Objects) o.IsNew = o.Finding.Target is { } target && known.Contains((Id, target));
        var count = Objects.Count(o => o.IsNew);
        if (count == NewCount) return;
        NewCount = count;
        foreach (var name in new[] { nameof(NewCount), nameof(NewText), nameof(AccessibleName) }) OnPropertyChanged(name);
    }

    public string AccessibleName => ToString();

    public string Id => Rule.Id;
    public string Title => Summary.Title;
    public int Count => Summary.Count;
    public string Why => Rule.Why;
    public string Fix => Rule.Fix;
    public string Example => Rule.Example ?? "";
    public bool HasExample => Rule.Example is not null;

    /// <summary>Critical findings are facts: they cannot be accepted.</summary>
    public bool CanIgnore => Objects.Count > 0 && Objects.All(o => IgnoreFilter.CanIgnore(o.Finding));

    /// <summary>Where this tool can help to fix the rule ("Ajustar medidas", already filtered), or null.</summary>
    public DetailsFilter? FixFilter => Id switch
    {
        "DOC001" => DetailsFilter.WithoutDescription,
        "DOC002" => DetailsFilter.WithoutFormat,
        "DOC003" => DetailsFilter.WithoutFolder,
        _ => null,
    };

    /// <summary>The same, in "Colunas e tabelas".</summary>
    public StructureFilter? StructureFilter => Id switch
    {
        "MOD007" or "MOD010" => ViewModels.StructureFilter.Hide,
        "MOD004" => ViewModels.StructureFilter.NoSummary,
        "DOC005" or "DOC006" => ViewModels.StructureFilter.WithoutDescription,
        _ => null,
    };
    public bool CanFixHere => FixFilter is not null || StructureFilter is not null;
    public string FixHereText => (FixFilter, StructureFilter) switch
    {
        (DetailsFilter.WithoutFormat, _) => "Definir formatos",
        (DetailsFilter.WithoutFolder, _) => "Organizar em pastas",
        (_, ViewModels.StructureFilter.Hide) => "Ocultar colunas",
        (_, ViewModels.StructureFilter.NoSummary) => "Mudar para Não resumir",
        _ => "Escrever descrições",
    };
    public SymbolRegular FixIcon => StructureFilter is null ? SymbolRegular.TextNumberFormat24 : SymbolRegular.TableEdit24;
    public string FixNote => CanFixHere
        ? "Nada é gravado no modelo sem prévia, confirmação e backup."
        : "Faça a correção no Power BI Desktop: esta página só mostra o que encontrou.";
    public bool IsModelWide => Objects.Count == 1 && Objects[0].Finding.Target?.ObjectType == ObjectTypes.Model;
    public RuleGroup Group => RulesViewModel.GroupOf(Rule);
    public string GroupLabel => RulesViewModel.Label(Group);
    public SymbolRegular Icon => RulesViewModel.IconOf(Group);
    public Severity Severity => RulesViewModel.SeverityOf(Group);
    public string CategoryLabel => RulesViewModel.CategoryLabel(Rule.Category);

    /// <summary>"DAX003 · DAX" in the list, where the group header already says the severity.</summary>
    public string Caption => $"{Id} · {CategoryLabel}";

    /// <summary>"DAX003 · DAX · Atenção" in the detail.</summary>
    public string DetailCaption => $"{Caption} · {GroupLabel}";

    public override string ToString() => $"{Title}, {DetailCaption}" + (NewText is null ? "" : $", {NewText}");

    public bool Matches(string term) =>
        Title.ContainsText(term)
        || Id.ContainsText(term)
        || Objects.Any(o => o.Matches(term));
}

public enum RuleGroup
{
    Critical,
    Attention,
    /// <summary>Info problem: takes a little off the score ("Leve").</summary>
    Light,
    /// <summary>Improvement: never takes anything off the score ("Melhoria").</summary>
    Improvement,
}

/// <summary>Runs the rules (off the UI thread) and shows them grouped by severity.</summary>
public sealed partial class RulesViewModel : ObservableObject
{
    private RuleContext _baseContext; // gets the sizes when they arrive
    private readonly Action<string> _copy;
    private readonly IReadOnlyList<IRule>? _rules;
    private readonly IUserFiles? _files;
    private IReadOnlyList<RuleRow> _all = [];
    private int _version;

    /// <param name="rules">Rules to run; null for the whole catalog (tests pass their own).</param>
    /// <param name="ignores">The findings the user accepted; null keeps them only in memory.</param>
    public RulesViewModel(ModelSnapshot snapshot, Action<string> copyToClipboard, IReadOnlyList<IRule>? rules = null, IgnoreList? ignores = null, IUserFiles? files = null, string? fileName = null)
    {
        _files = files;
        _fileName = fileName;
        _ignores = ignores ?? new IgnoreList();
        _baseContext = new RuleContext(snapshot);
        _copy = copyToClipboard;
        _rules = rules;
    }

    /// <summary>Raised after each run, on the UI thread, with the grouped results.</summary>
    public event Action<IReadOnlyList<RuleSummary>>? Completed;

    /// <summary>Raised instead when a result could not be shown, so that no page waits for it forever.</summary>
    public event Action? ShowFailed;

    /// <summary>The user wants to fix the selected rule in "Ajustar medidas", opened on this filter.</summary>
    public event Action<DetailsFilter>? FixRequested;

    /// <summary>The same, in "Colunas e tabelas".</summary>
    public event Action<StructureFilter>? AdjustRequested;

    [RelayCommand]
    private void FixHere()
    {
        if (SelectedRule?.FixFilter is { } filter) FixRequested?.Invoke(filter);
        else if (SelectedRule?.StructureFilter is { } structure) AdjustRequested?.Invoke(structure);
    }

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private bool _isRefreshing;
    [ObservableProperty] private IReadOnlyList<RuleRow> _items = [];
    [ObservableProperty] private IReadOnlyList<string> _okRules = [];
    [ObservableProperty] private RuleRow? _selectedRule;
    [ObservableProperty] private IReadOnlyList<FindingRow> _selectedObjects = [];
    [ObservableProperty] private string _objectSearch = "";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _onlyCritical;
    [ObservableProperty] private bool _onlyAttention;
    [ObservableProperty] private bool _onlyLight;
    [ObservableProperty] private bool _onlyImprovement;
    [ObservableProperty] private bool _onlyDax;
    [ObservableProperty] private bool _onlyModel;
    [ObservableProperty] private bool _onlyDoc;
    [ObservableProperty] private bool _onlyUsage;
    [ObservableProperty] private string? _failuresText;

    /// <summary>Title of the warning: "não avaliadas" only when a rule really failed to run.</summary>
    [ObservableProperty] private string _failuresTitle = NotEvaluatedTitle;

    /// <summary>Warning when a rule failed; information when only a rule's population could not be counted.</summary>
    [ObservableProperty] private InfoBarSeverity _failuresSeverity = InfoBarSeverity.Warning;

    private const string NotEvaluatedTitle = "Algumas regras não foram avaliadas";
    private const string PartialTitle = "Resultado parcial de algumas regras";
    [ObservableProperty] private string? _actionMessage;
    [ObservableProperty] private bool _reportRulesPending = true;

    public int CriticalCount => _all.Count(r => r.Group == RuleGroup.Critical);
    public int AttentionCount => _all.Count(r => r.Group == RuleGroup.Attention);
    public int LightCount => _all.Count(r => r.Group == RuleGroup.Light);
    public int ImprovementCount => _all.Count(r => r.Group == RuleGroup.Improvement);
    public int OkCount => OkRules.Count;
    public int EvaluatedCount => _all.Count + OkRules.Count + NotApplicableCount + _onlyIgnoredCount;

    /// <summary>Rules whose findings were all ignored: in no other group.</summary>
    private int _onlyIgnoredCount;

    /// <summary>Rules with a problem (critical + attention): the number on the menu badge.</summary>
    public int ProblemCount => CriticalCount + AttentionCount;
    public bool HasProblems => ProblemCount > 0;

    public IReadOnlyList<RuleRow> All => _all;
    public bool HasFindings => _all.Count > 0;
    public bool NoFindings => !IsLoading && _all.Count == 0;
    public bool NoResults => HasFindings && Items.Count == 0;
    public bool HasOk => OkRules.Count > 0;

    /// <summary>Rules that found nothing because the model has nothing they examine: no good point, no problem.</summary>
    public int NotApplicableCount
    {
        get => _notApplicableCount;
        private set
        {
            if (!SetProperty(ref _notApplicableCount, value)) return;
            foreach (var name in new[] { nameof(HasNotApplicable), nameof(NotApplicableText), nameof(ShowNotApplicableOnly), nameof(OkGroupAccessibleName) })
                OnPropertyChanged(name);
        }
    }

    private int _notApplicableCount;

    public bool HasNotApplicable => NotApplicableCount > 0;

    public string NotApplicableText => Labels.NotApplicable(NotApplicableCount);

    /// <summary>No finding: says what was checked, without praising a model where no rule applies.</summary>
    public string NoFindingsText => IgnoredCount > 0
        ? $"Nenhum problema pendente. {TableItem.Plural(IgnoredCount, "achado foi ignorado", "achados foram ignorados")}."
        : HasOk
        ? $"Nenhum problema encontrado nas {EvaluatedCount} regras."
        : "Nenhuma regra se aplica a este modelo.";

    /// <summary>No rule without problem: the line about the rules that do not apply stands alone, without an empty group.</summary>
    public bool ShowNotApplicableOnly => !HasOk && HasNotApplicable;

    /// <summary>Both lines of the group header, for screen readers (the header is not plain text).</summary>
    public string OkGroupAccessibleName => HasNotApplicable ? $"{OkHeader}. {NotApplicableText}" : OkHeader;
    public bool ShowObjectSearch => SelectedRule is { Objects.Count: > 20 };

    public bool HasCritical => CriticalCount > 0;
    public bool HasAttention => AttentionCount > 0;
    public bool HasLight => LightCount > 0;
    public bool HasImprovement => ImprovementCount > 0;
    public string CriticalChip => TableItem.Plural(CriticalCount, "crítico", "críticos");
    public string AttentionChip => $"{AttentionCount} atenção";
    public string LightChip => TableItem.Plural(LightCount, "leve", "leves");
    public string ImprovementChip => TableItem.Plural(ImprovementCount, "melhoria", "melhorias");

    /// <summary>Menu badge color: red with a critical rule, yellow otherwise.</summary>
    public InfoBadgeSeverity BadgeSeverity => HasCritical ? InfoBadgeSeverity.Critical : InfoBadgeSeverity.Caution;

    /// <summary>"19 regras avaliadas · 2 problemas, 1 ajuste leve e 2 melhorias" (the numbers add up with the OK group).</summary>
    public string Subtitle => IsLoading ? "Avaliando as regras…" : IsRefreshing ? "Atualizando as regras…"
        : $"{TableItem.Plural(EvaluatedCount, "regra avaliada", "regras avaliadas")} · "
          + $"{TableItem.Plural(ProblemCount, "problema", "problemas")}, {TableItem.Plural(LightCount, "ajuste leve", "ajustes leves")} e {ImprovementChip}"
          + (IgnoredCount == 0 ? "" : $" · {TableItem.Plural(IgnoredCount, "achado ignorado", "achados ignorados")}")
          + (ReportRulesPending ? " · regras do relatório não avaliadas" : "");

    public string OkHeader => TableItem.Plural(OkCount, "regra sem problema", "regras sem problema");

    /// <summary>Runs every rule; with usage, also the report rules. A newer call wins over an older one.</summary>
    public Task RunAsync(UsageAnalysis? usage)
    {
        // Same input as the last run (e.g. report not found right after the first run): reuse it.
        if (_current is not null && ReferenceEquals(usage, _lastUsage)) return _current;
        _lastUsage = usage;
        return _current = RunCoreAsync(usage);
    }

    /// <summary>The sizes arrived: the rules run again with them, without a sign of it on screen but what they find.</summary>
    public Task ApplyStorageAsync(StorageSnapshot storage)
    {
        _baseContext = _baseContext.WithStorage(storage);
        // Nothing ran yet: the first run already has the sizes.
        return _current is null ? Task.CompletedTask : _current = RunCoreAsync(_lastUsage, isQuiet: true);
    }

    /// <summary>Rule id of the single failure recorded when the whole rule engine threw.</summary>
    internal const string EngineFailure = "*";

    private Task? _current;
    private UsageAnalysis? _lastUsage;

    private async Task RunCoreAsync(UsageAnalysis? usage, bool isQuiet = false)
    {
        var version = ++_version;
        if (!IsLoading && !isQuiet) IsRefreshing = true;
        var context = _baseContext.WithUsage(usage);
        RuleRun raw, run;
        string? filterError = null;
        try
        {
            await _ignores.EnsureLoadedAsync();
            raw = await Task.Run(() => RuleEngine.Run(context, _rules));
        }
        catch (Exception ex)
        {
            raw = new RuleRun([], [new RuleFailure(EngineFailure, ex.Message)], []);
        }
        try
        {
            run = await FilterAsync(raw, context);
        }
        catch (Exception ex) // better everything with a warning than nothing
        {
            run = raw;
            filterError = $"Não foi possível separar os achados ignorados ({ex.Message}). Todos os achados aparecem.";
        }
        if (version != _version) return;
        _raw = raw;
        _filterError = filterError;

        try
        {
            Show(run, usage);
        }
        catch (Exception ex)
        {
            // Never leave the page loading forever, nor block the report reading that follows.
            FailuresTitle = NotEvaluatedTitle;
            FailuresSeverity = InfoBarSeverity.Warning;
            FailuresText = $"Não foi possível mostrar o resultado das regras ({ex.Message}).";
            IsLoading = false;
            ShowFailed?.Invoke();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>The last run shown, without what the user ignored, and the report usage it ran with: the quality report reuses them instead of running the rules again.</summary>
    public RuleRun? LastRun { get; private set; }

    /// <inheritdoc cref="LastRun"/>
    public UsageAnalysis? LastRunUsage { get; private set; }

    /// <summary>The model and the usage of <see cref="LastRun"/>, to look at its findings again.</summary>
    public RuleContext LastRunContext => _baseContext.WithUsage(LastRunUsage);

    private void Show(RuleRun run, UsageAnalysis? usage)
    {
        LastRun = run;
        LastRunUsage = usage;
        var summaries = RuleSummary.From(run);
        var reopened = run.Reopened.ToDictionary(h => h.Finding, h => h.Entry, (IEqualityComparer<Finding>)ReferenceEqualityComparer.Instance);
        // Same order as the HTML report: most serious group first, then what takes more off the score.
        var inReport = InReport(usage);
        _all = QualityReportBuilder.InDisplayOrder(summaries).Select(s => new RuleRow(s, reopened, inReport, f => MembersOf(f, usage))).ToList();
        // Same split as the HTML report: a rule with nothing to examine in this model is not a good point.
        var ok = QualityReportBuilder.SplitOk(run, _baseContext.Model, usage);
        OkRules = ok.Good.Select(r => r.Ok).ToList();
        NotApplicableCount = ok.NothingToEvaluate.Count;
        _onlyIgnoredCount = ok.OnlyIgnored.Count;
        ShowIgnores(run);
        FailuresText = run.Failures.Count == 0 ? null
            : run.Failures.Any(f => f.RuleId == EngineFailure) ? "Não foi possível avaliar as regras. Use Ler de novo para tentar outra vez."
            : "Não foi possível avaliar: " + string.Join(", ", run.Failures.Select(f => f.RuleId)) + ". As demais regras aparecem normalmente.";
        var onlyPartial = run.Failures.Count == 0 && run.Uncounted.Count > 0;
        FailuresTitle = onlyPartial ? PartialTitle : NotEvaluatedTitle;
        FailuresSeverity = onlyPartial ? InfoBarSeverity.Informational : InfoBarSeverity.Warning;
        if (run.Uncounted.Count > 0)
        {
            var partial = UncountedText(run.Uncounted);
            FailuresText = FailuresText is null ? partial : FailuresText + Environment.NewLine + partial;
        }

        ReportRulesPending = usage is null;
        IsLoading = false;
        MarkNew(); // what is known until the new comparison arrives

        KeepSelection(() =>
        {
            var keep = SelectedRule?.Id;
            Apply();
            if (keep is not null) Select(keep);
        });
        foreach (var name in new[] { nameof(CriticalCount), nameof(AttentionCount), nameof(LightCount), nameof(ImprovementCount), nameof(OkCount), nameof(EvaluatedCount),
                     nameof(ProblemCount), nameof(HasProblems), nameof(All), nameof(HasFindings), nameof(NoFindings), nameof(HasOk), nameof(Subtitle), nameof(OkHeader), nameof(OkGroupAccessibleName), nameof(NoFindingsText),
                     nameof(HasCritical), nameof(HasAttention), nameof(HasLight), nameof(HasImprovement), nameof(CriticalChip), nameof(AttentionChip), nameof(LightChip), nameof(ImprovementChip), nameof(BadgeSeverity) })
            OnPropertyChanged(name);

        Completed?.Invoke(QualityReportBuilder.InDisplayOrder(summaries).ToList()); // the overview card lists them in the same order
    }

    /// <summary>Selects a rule by id (e.g. from the overview), clearing filters that would hide it.</summary>
    public void Select(string ruleId)
    {
        var row = _all.FirstOrDefault(r => r.Id == ruleId);
        if (row is null) return;
        if (!Items.Contains(row)) ClearFilters();
        SelectedRule = row;
    }

    /// <summary>Selects a rule and, among its objects, this one: going back leads to the same place.</summary>
    public void Select(string ruleId, ObjectRef target)
    {
        Select(ruleId);
        if (SelectedRule?.Id != ruleId) return;
        ObjectSearch = "";
        var rows = SelectedObjects.Where(o => o.Finding.Target == target).ToList();
        SetSelection(rows);
        SelectionRestored?.Invoke(rows);
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        OnlyNew = false;
        OnlyCritical = OnlyAttention = OnlyLight = OnlyImprovement = OnlyDax = OnlyModel = OnlyDoc = OnlyUsage = false;
    }

    [RelayCommand]
    private void CopyReferences()
    {
        var names = (_selection.Count > 0 ? _selection : SelectedObjects).SelectMany(o => o.References).ToList();
        Copy(string.Join(Environment.NewLine, names), $"{TableItem.Plural(names.Count, "referência copiada", "referências copiadas")}.");
    }

    [RelayCommand]
    private void CopyExample()
    {
        if (SelectedRule?.HasExample == true) Copy(SelectedRule.Example, "Exemplo copiado.");
    }

    [RelayCommand]
    private void CopyList() =>
        Copy(string.Join(Environment.NewLine, Items.Select(r => $"{r.Id}\t{r.GroupLabel}\t{r.Title}")), $"Lista copiada ({TableItem.Plural(Items.Count, "regra", "regras")}).");

    private void Copy(string text, string done)
    {
        try
        {
            _copy(text);
            ActionMessage = done;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ActionMessage = "Não foi possível copiar. Tente de novo.";
        }
    }

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnOnlyCriticalChanged(bool value) => Apply();
    partial void OnOnlyAttentionChanged(bool value) => Apply();
    partial void OnOnlyLightChanged(bool value) => Apply();
    partial void OnOnlyImprovementChanged(bool value) => Apply();
    partial void OnOnlyDaxChanged(bool value) => Apply();
    partial void OnOnlyModelChanged(bool value) => Apply();
    partial void OnOnlyDocChanged(bool value) => Apply();
    partial void OnOnlyUsageChanged(bool value) => Apply();
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(NoFindings));
    partial void OnReportRulesPendingChanged(bool value) => OnPropertyChanged(nameof(Subtitle));
    partial void OnIsRefreshingChanged(bool value) => OnPropertyChanged(nameof(Subtitle));
    partial void OnOkRulesChanged(IReadOnlyList<string> value)
    {
        OnPropertyChanged(nameof(HasOk));
        OnPropertyChanged(nameof(ShowNotApplicableOnly));
        OnPropertyChanged(nameof(NoFindingsText));
    }

    partial void OnSelectedRuleChanged(RuleRow? value)
    {
        if (!_isRestoring)
        {
            IsAskingReason = false;
            IgnoreError = null;
        }
        ObjectSearch = "";
        ActionMessage = null;
        ApplyObjectSearch();
        OnPropertyChanged(nameof(ShowObjectSearch));
        OnPropertyChanged(nameof(ObjectsHeader));
        OnPropertyChanged(nameof(IgnoredInRuleText));
    }

    partial void OnObjectSearchChanged(string value) => ApplyObjectSearch();

    private void ApplyObjectSearch()
    {
        var term = ObjectSearch.Trim();
        SelectedObjects = SelectedRule is null ? []
            : term.Length == 0 && !OnlyNew ? SelectedRule.Objects
            : SelectedRule.Objects.Where(o => (!OnlyNew || o.IsNew) && (term.Length == 0 || o.Matches(term))).ToList();
        SetSelection([]); // a new list starts with nothing selected
    }

    private void Apply()
    {
        var term = SearchText.Trim();
        var anyGroup = OnlyCritical || OnlyAttention || OnlyLight || OnlyImprovement;
        var anyCategory = OnlyDax || OnlyModel || OnlyDoc || OnlyUsage;
        Items = _all.Where(r =>
                (term.Length == 0 || r.Matches(term))
                && (!OnlyNew || r.NewCount > 0)
                && (!anyGroup || (OnlyCritical && r.Group == RuleGroup.Critical) || (OnlyAttention && r.Group == RuleGroup.Attention)
                    || (OnlyLight && r.Group == RuleGroup.Light) || (OnlyImprovement && r.Group == RuleGroup.Improvement))
                && (!anyCategory || (OnlyDax && r.Rule.Category == Categories.Dax) || (OnlyModel && r.Rule.Category == Categories.Model)
                    || (OnlyDoc && r.Rule.Category == Categories.Documentation) || (OnlyUsage && r.Rule.Category == Categories.Usage)))
            .ToList();

        if (SelectedRule is null || !Items.Contains(SelectedRule)) SelectedRule = Items.FirstOrDefault();
        OnPropertyChanged(nameof(NoResults));
    }

    internal static RuleGroup GroupOf(RuleInfo rule) => rule.Kind != FindingKind.Problem ? RuleGroup.Improvement : rule.Severity switch
    {
        Severity.Error => RuleGroup.Critical,
        Severity.Warning => RuleGroup.Attention,
        _ => RuleGroup.Light,
    };

    internal static Severity SeverityOf(RuleGroup group) => group switch
    {
        RuleGroup.Critical => Severity.Error,
        RuleGroup.Attention => Severity.Warning,
        _ => Severity.Info,
    };

    /// <summary>"DAX001 (medidas sem formato) não encontrou nada, mas…": the rules that cannot be listed as without problems.</summary>
    internal static string UncountedText(IReadOnlyList<RuleFailure> uncounted)
    {
        var names = string.Join(", ", uncounted.Select(f =>
            RuleCatalog.All.FirstOrDefault(r => r.Info.Id == f.RuleId)?.Info is { } info ? $"{f.RuleId} ({info.Plural})" : f.RuleId));
        return uncounted.Count == 1
            ? $"{names} não encontrou nada, mas não foi possível saber se havia o que examinar neste modelo. Por isso ela não aparece entre as regras sem problema."
            : $"{names} não encontraram nada, mas não foi possível saber se havia o que examinar neste modelo. Por isso elas não aparecem entre as regras sem problema.";
    }

    /// <summary>Same word as the HTML report (<see cref="Labels.Group"/>).</summary>
    internal static string Label(RuleGroup group) =>
        Labels.Group(group == RuleGroup.Improvement ? FindingKind.Improvement : FindingKind.Problem, SeverityOf(group));

    internal static SymbolRegular IconOf(RuleGroup group) => group switch
    {
        RuleGroup.Critical => SymbolRegular.ErrorCircle24,
        RuleGroup.Attention => SymbolRegular.Warning24,
        RuleGroup.Light => SymbolRegular.Wrench24,
        _ => SymbolRegular.Lightbulb24,
    };

    internal static string CategoryLabel(string category) => category switch
    {
        Categories.Dax => "DAX",
        Categories.Model => "Modelo",
        Categories.Documentation => "Documentação",
        Categories.Usage => "Uso no relatório",
        _ => category,
    };
}
