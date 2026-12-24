using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>What just happened, for the page to put the keyboard focus somewhere: the button used may be gone.</summary>
public enum IgnoreOutcome
{
    Ignored,
    /// <summary>Undone, copied from another file or declined.</summary>
    Changed,
    /// <summary>One row left the list of ignored findings.</summary>
    Restored,
    Failed,
}

/// <summary>Accepting findings ("Ignorar") and taking it back. Nothing here touches the model.</summary>
public sealed partial class RulesViewModel
{
    private readonly IgnoreList _ignores;
    private RuleRun? _raw;
    private IReadOnlyList<FindingRow> _selection = [];

    /// <summary>The objects selected in the list, for the page to show them again.</summary>
    public IReadOnlyList<FindingRow> Selection => _selection;

    private Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>>? _undo;
    private bool _isRestoring;
    private string? _filterError;

    /// <summary>What the reason field offers; the user may write anything.</summary>
    public IReadOnlyList<string> ReasonSuggestions { get; } = ["É intencional", "Usado em outro relatório"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIgnoreButton), nameof(TopError), nameof(PanelError))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmIgnoreCommand))]
    private bool _isAskingReason;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReasonHint))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmIgnoreCommand))]
    private string _reason = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmIgnoreCommand), nameof(RestoreCommand), nameof(UndoIgnoreCommand), nameof(AdoptMovedCommand), nameof(StartIgnoreCommand))]
    private bool _isSavingIgnores;

    /// <summary>"2 achados ignorados. A nota passou de 71 para 78."</summary>
    [ObservableProperty] private string? _ignoreNotice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TopError), nameof(PanelError))]
    private string? _ignoreError;

    /// <summary>The error is shown next to the button used: in the question when it is open, otherwise at the top.</summary>
    public string? PanelError => IsAskingReason ? IgnoreError : null;
    public string? TopError => IsAskingReason ? null : IgnoreError;

    [ObservableProperty] private IReadOnlyList<IgnoredRow> _ignoredRows = [];
    [ObservableProperty] private bool _isIgnoredExpanded;

    /// <summary>The page should show the list of ignored findings.</summary>
    public event Action? IgnoredListRequested;

    /// <summary>A change ended. The number is the row that left the list, for <see cref="IgnoreOutcome.Restored"/>.</summary>
    public event Action<IgnoreOutcome, int>? IgnoreEnded;

    /// <summary>The rules were shown again: these rows were selected and still are.</summary>
    public event Action<IReadOnlyList<FindingRow>>? SelectionRestored;

    public bool CanUndoIgnore => _undo is not null;

    /// <summary>The findings the button acts on: the selected objects, or the only finding of a rule about the whole model.</summary>
    private IReadOnlyList<Finding> ToIgnore => SelectedRule is not { CanIgnore: true } rule ? []
        : rule.IsModelWide ? [rule.Objects[0].Finding]
        : _selection.Select(r => r.Finding).ToList();

    /// <summary>Called by the page: a list with several rows selected cannot be bound.</summary>
    public void SetSelection(IEnumerable<FindingRow> rows)
    {
        _selection = rows.ToList();
        if (!_isRestoring && _selection.Count == 0 && SelectedRule?.IsModelWide != true) IsAskingReason = false;
        NotifySelection();
    }

    /// <summary>New results for the same rule must not take away what is selected nor the reason being typed.</summary>
    private void KeepSelection(Action show)
    {
        var (rule, search) = (SelectedRule?.Id, ObjectSearch);
        var targets = _selection.Select(r => r.Finding.Target).ToHashSet();
        _isRestoring = true;
        try
        {
            show();
            if (rule is null || SelectedRule?.Id != rule) targets.Clear();
            else ObjectSearch = search;
            var rows = SelectedObjects.Where(o => targets.Contains(o.Finding.Target)).ToList();
            SetSelection(rows);
            SelectionRestored?.Invoke(rows);
        }
        finally
        {
            _isRestoring = false;
        }
        if (SelectedRule?.Id != rule || ToIgnore.Count == 0) IsAskingReason = false;
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(IgnoreScopeText));
        OnPropertyChanged(nameof(OpenGroup));
        OnPropertyChanged(nameof(OpenPage));
        OnPropertyChanged(nameof(OpenHint));
        OnPropertyChanged(nameof(AskText));
        OnPropertyChanged(nameof(IgnoreButtonText));
        OnPropertyChanged(nameof(ShowIgnoreButton));
        OnPropertyChanged(nameof(CanIgnoreRule));
        OnPropertyChanged(nameof(IgnoreHint));
        StartIgnoreCommand.NotifyCanExecuteChanged();
        ConfirmIgnoreCommand.NotifyCanExecuteChanged();
    }

    public bool CanIgnoreRule => SelectedRule?.CanIgnore == true;
    public bool ShowIgnoreButton => CanIgnoreRule && !IsAskingReason;

    public string IgnoreButtonText => SelectedRule?.IsModelWide == true ? "Ignorar neste modelo…"
        : _selection.Count == 0 ? "Ignorar selecionados…"
        : $"Ignorar {TableItem.Plural(_selection.Count, "selecionado", "selecionados")}…";

    /// <summary>Under the button: how to enable it, or why the rule has none.</summary>
    public string? IgnoreHint => SelectedRule switch
    {
        null => null,
        { CanIgnore: false } => "Achados críticos não podem ser ignorados: algo está quebrado.",
        { IsModelWide: false } when _selection.Count == 0 => "Para ignorar, selecione os objetos na lista. Ctrl+Espaço marca um a um; Ctrl+A, todos.",
        _ => null,
    };

    public string AskText => SelectedRule?.IsModelWide == true ? "Por que ignorar?"
        : _selection.Count == 1 ? $"Por que ignorar {_selection[0].Name}?" : $"Por que ignorar os {_selection.Count} selecionados?";

    public string ReasonHint => string.IsNullOrWhiteSpace(Reason) ? "Escreva o motivo para continuar." : "";

    public string IgnoreScopeText => (SelectedRule switch
    {
        { HasGroups: true } => "Vale para o grupo: se outra medida passar a ter o mesmo DAX, ele volta. ",
        { HasPages: true } => "Vale para esta página deste relatório, mesmo que ela ganhe visuais. ",
        _ => "",
    }) + KeptWhereText;

    /// <summary>Said once for every decision, in the list of ignored findings.</summary>
    public string KeptWhereText => _ignores.IsKept
        ? "Fica guardado só neste computador. Nada muda no modelo."
        : "O caminho deste arquivo não é conhecido, então vale só até fechar o PbiQuality. Para guardar, abra o arquivo do Power BI com duplo clique. Nada muda no modelo.";

    public string? IgnoreWarning => _ignores.Warning ?? _filterError;
    public string? MovedText => _ignores.Moved is { } m
        ? $"Há {TableItem.Plural(m.Entries.Count, "achado ignorado guardado", "achados ignorados guardados")} para {m.File}, que não está mais lá. Se é este arquivo, movido ou renomeado, use a mesma lista."
        : null;

    public int IgnoredCount => LastRun?.Ignored.Count ?? 0;
    public bool HasIgnored => IgnoredRows.Count > 0;

    /// <summary>"3 achados ignorados · não entram na nota".</summary>
    public string IgnoredHeader
    {
        get
        {
            var others = IgnoredRows.Count - IgnoredCount;
            var rest = others == 0 ? "" : TableItem.Plural(others, "decisão sem efeito agora", "decisões sem efeito agora");
            if (IgnoredCount == 0) return rest;
            return $"{TableItem.Plural(IgnoredCount, "achado ignorado · não entra na nota", "achados ignorados · não entram na nota")}{(rest.Length == 0 ? "" : $" · {rest}")}";
        }
    }

    /// <summary>"Ver 2 ignorados nesta regra", in the detail of the rule.</summary>
    public string? IgnoredInRuleText => SelectedRule is { } rule && LastRun?.Ignored.Count(i => i.Finding.RuleId == rule.Id) is > 0 and var n
        ? $"Ver {TableItem.Plural(n, "ignorado nesta regra", "ignorados nesta regra")}" : null;

    private bool NotSaving() => !IsSavingIgnores;
    private bool CanStartIgnore() => !IsSavingIgnores && ToIgnore.Count > 0;

    [RelayCommand(CanExecute = nameof(CanStartIgnore))]
    private void StartIgnore()
    {
        Reason = "";
        IgnoreError = null;
        IsAskingReason = true;
    }

    [RelayCommand]
    private void CancelIgnore()
    {
        IsAskingReason = false;
        IgnoreError = null;
    }

    [RelayCommand]
    private void UseReason(string? reason) => Reason = reason ?? "";

    private bool CanConfirmIgnore() => IsAskingReason && !IsSavingIgnores && !string.IsNullOrWhiteSpace(Reason) && ToIgnore.Count > 0;

    [RelayCommand(CanExecute = nameof(CanConfirmIgnore))]
    private async Task ConfirmIgnoreAsync()
    {
        var findings = ToIgnore;
        var reason = Reason;
        var context = _baseContext;
        IReadOnlyList<IgnoredFinding> added = [];
        IReadOnlyList<IgnoredFinding> replaced = [];
        var before = OverallScore();

        var saved = await ChangeIgnoresAsync(list =>
        {
            // Off the UI thread: there may be thousands of objects.
            added = IgnoreFilter.Create(findings, context, reason, DateTime.Now);
            var kept = IgnoreFilter.Without(list, added);
            replaced = list.Except(kept).ToList();
            return [.. kept, .. added];
        });
        if (!saved) return;

        IsAskingReason = false;
        var isRefreshing = IsRefreshing; // the score on screen is about to change anyway
        SetUndo(list => [.. IgnoreFilter.Without(list, added), .. replaced]);
        var after = OverallScore();
        IgnoreNotice = $"{TableItem.Plural(findings.Count, "achado ignorado", "achados ignorados")}."
            + (isRefreshing || before is null || after is null ? "" : before == after ? " A nota não mudou." : $" A nota passou de {before} para {after}.");
        IgnoreEnded?.Invoke(IgnoreOutcome.Ignored, 0);
    }

    [RelayCommand(CanExecute = nameof(NotSaving))]
    private async Task UndoIgnoreAsync()
    {
        if (_undo is not { } undo || !await ChangeIgnoresAsync(undo)) return;
        SetUndo(null);
        IgnoreNotice = "Desfeito: os achados voltaram para a lista.";
        IgnoreEnded?.Invoke(IgnoreOutcome.Changed, 0);
    }

    /// <summary>"Voltar a avaliar" or "Remover da lista" of one row.</summary>
    [RelayCommand(CanExecute = nameof(NotSaving))]
    private async Task RestoreAsync(IgnoredRow? row)
    {
        var index = row is null ? -1 : IgnoredRows.ToList().IndexOf(row);
        if (row is null || !await ChangeIgnoresAsync(list => IgnoreFilter.Without(list, [row.Entry]))) return;
        SetUndo(null);
        IgnoreNotice = row.State == IgnoredState.Gone ? $"{row.Name} saiu da lista de ignorados." : $"{row.Name} voltou a ser avaliado.";
        IgnoreEnded?.Invoke(IgnoreOutcome.Restored, index);
    }

    [RelayCommand(CanExecute = nameof(NotSaving))]
    private async Task AdoptMovedAsync()
    {
        if (!await SaveAsync(_ignores.AdoptMovedAsync)) return;
        SetUndo(null);
        IgnoreNotice = "A lista de ignorados do arquivo antigo foi copiada para este.";
        IgnoreEnded?.Invoke(IgnoreOutcome.Changed, 0);
    }

    [RelayCommand]
    private void DeclineMoved()
    {
        _ignores.DeclineMoved();
        OnPropertyChanged(nameof(MovedText));
        IgnoreEnded?.Invoke(IgnoreOutcome.Changed, 0);
    }

    [RelayCommand]
    private void ShowIgnored()
    {
        IsIgnoredExpanded = true;
        IgnoredListRequested?.Invoke();
    }

    private Task<bool> ChangeIgnoresAsync(Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>> change) =>
        SaveAsync(() => _ignores.ChangeAsync(change));

    /// <summary>Saves and shows the result. False, with the error on screen, when either fails.</summary>
    private async Task<bool> SaveAsync(Func<Task> save)
    {
        IgnoreError = null;
        var notice = IgnoreNotice;
        IgnoreNotice = null; // the same text twice in a row must be announced twice
        IsSavingIgnores = true;
        var isSaved = false;
        try
        {
            await save();
            isSaved = true;
            await ReapplyAsync();
            return true;
        }
        catch (Exception ex)
        {
            IgnoreError = isSaved ? $"A decisão foi guardada, mas a tela não pôde ser atualizada ({ex.Message.TrimEnd('.')}). Use Ler de novo." : SaveError(ex);
            if (!isSaved) IgnoreNotice = notice; // its Desfazer still holds
            IgnoreEnded?.Invoke(IgnoreOutcome.Failed, 0);
            return false;
        }
        finally
        {
            IsSavingIgnores = false;
        }
    }

    private static string SaveError(Exception ex) => $"Não foi possível guardar ({ex.Message.TrimEnd('.')}). Nada mudou: tente de novo.";

    private void SetUndo(Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>>? undo)
    {
        _undo = undo;
        OnPropertyChanged(nameof(CanUndoIgnore));
    }

    private int? OverallScore() => LastRun is { } run ? ScoreCalculator.Calculate(run, _baseContext.Model, LastRunUsage).Overall : null;

    /// <summary>Filters the last run again with the newest decisions, without running the rules.</summary>
    private async Task ReapplyAsync()
    {
        if (_raw is not { } raw || IsRefreshing) return; // a run in progress picks the newest decisions by itself
        var version = _version;
        var usage = LastRunUsage;
        var run = await FilterAsync(raw, _baseContext.WithUsage(usage));
        // A run without a sign on screen (the sizes arrived) may have ended meanwhile: it already has the newest decisions.
        if (version != _version || !ReferenceEquals(raw, _raw)) return;
        _filterError = null;
        Show(run, usage);
    }

    /// <summary>Until the decisions are the ones in force: they may change while the filter runs.</summary>
    private async Task<RuleRun> FilterAsync(RuleRun raw, RuleContext context)
    {
        while (true)
        {
            var entries = _ignores.Entries;
            var run = await Task.Run(() => IgnoreFilter.Apply(raw, context, entries));
            if (ReferenceEquals(entries, _ignores.Entries)) return run;
        }
    }

    private void ShowIgnores(RuleRun run)
    {
        var known = run.Ignored.Concat(run.Reopened).Select(h => h.Entry).Concat(run.NoLongerFound).ToHashSet(ReferenceEqualityComparer.Instance);
        IgnoredRows =
        [
            .. run.Ignored.Select(h => new IgnoredRow(h.Entry, IgnoredState.Active)),
            .. run.NoLongerFound.Select(e => new IgnoredRow(e, IgnoredState.Gone)),
            .. _ignores.Entries.Where(e => !known.Contains(e)).Select(e => new IgnoredRow(e, IgnoredState.NotEvaluated)),
        ];
        foreach (var name in new[] { nameof(IgnoredCount), nameof(HasIgnored), nameof(IgnoredHeader), nameof(IgnoredInRuleText),
                     nameof(IgnoreWarning), nameof(MovedText), nameof(IgnoreScopeText), nameof(KeptWhereText) })
            OnPropertyChanged(name);
    }
}
