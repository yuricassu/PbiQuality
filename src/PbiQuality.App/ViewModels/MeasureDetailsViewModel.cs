using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

public enum DetailsFilter
{
    WithoutFormat,
    ToWrite,
    Blocked,
}

/// <summary>
/// "Formato e descrição": fills in the format of measures that have none. The selection says who receives the choice;
/// choices are drafts in <see cref="EditSession"/> and all of them are written together, after a preview, a
/// confirmation and a backup (CLAUDE.md rule 2).
/// </summary>
public sealed partial class MeasureDetailsViewModel : ObservableObject
{
    private const int MaxRows = 50;

    private readonly ModelSnapshot _snapshot;
    private readonly MeasureWriteFlow _writes;
    private readonly EditSession _edits;
    private List<DetailsItem> _all = [];
    private int _measureCount;
    private bool _loadFailed;
    private bool _refreshing;

    public MeasureDetailsViewModel(ModelSnapshot snapshot, MeasureWriteFlow writes, EditSession edits)
    {
        _snapshot = snapshot;
        _writes = writes;
        _edits = edits;
        LastWrite = edits.LastWrite(MeasureProperty.FormatString);

        // Same lifetime as this page. Blocks it while any page writes.
        _writes.WritingChanged += writing =>
        {
            if (writing) ErrorTitle = ErrorMessage = ErrorDetail = null;
            IsWriting = writing;
        };
        _writes.ProgressChanged += text => ProgressText = text;
    }

    public ObservableCollection<DetailsItem> Visible { get; } = [];
    public ObservableCollection<FormatGroup> Groups { get; } = [];

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private DetailsFilter _filter = DetailsFilter.WithoutFormat;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private IReadOnlyList<DetailsItem> _selection = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(UndoCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _isWriting;

    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _errorDetail;

    /// <summary>What the last choice did, also for screen readers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardHint))]
    private string? _announcement;

    // ---- Counts and states ----

    public int PendingCount => _all.Count(i => i.IsPending);
    public int ToWriteCount => _all.Count(i => i.WillWrite);
    public int BlockedCount => _all.Count(i => i.BlockedReason is not null);
    public bool HasPending => PendingCount > 0;
    public bool HasToWrite => ToWriteCount > 0;
    public bool HasBlocked => BlockedCount > 0;

    public bool NoMeasures => !IsLoading && !_loadFailed && _measureCount == 0;
    public bool NothingPending => !IsLoading && _measureCount > 0 && PendingCount == 0;
    public bool HasList => !IsLoading && (HasPending || HasBlocked);
    public bool NoResults => HasList && Visible.Count == 0;
    public bool CanEdit => !IsWriting;

    public string PendingText => TableItem.Plural(PendingCount, "medida sem formato", "medidas sem formato");
    public string Subtitle => HasList ? PendingText : "";

    public string PendingChip => $"Sem formato {PendingCount}";
    public string ToWriteChip => $"A gravar {ToWriteCount}";
    public string BlockedChip => $"Não serão gravadas {BlockedCount}";
    public bool IsPendingFilter { get => Filter == DetailsFilter.WithoutFormat; set { if (value) Filter = DetailsFilter.WithoutFormat; } }
    public bool IsToWriteFilter { get => Filter == DetailsFilter.ToWrite; set { if (value) Filter = DetailsFilter.ToWrite; } }
    public bool IsBlockedFilter { get => Filter == DetailsFilter.Blocked; set { if (value) Filter = DetailsFilter.Blocked; } }

    public string CardTitle => HasToWrite ? TableItem.Plural(ToWriteCount, "medida a gravar", "medidas a gravar") : "Nenhum formato escolhido";
    public string ApplyText => HasToWrite ? $"Gravar ({ToWriteCount})" : "Gravar";

    public string CardHint
    {
        get
        {
            if (!HasToWrite) return Announcement ?? "Selecione medidas e escolha um formato.";
            var outside = ToWriteCount - Visible.Count(i => i.WillWrite);
            return string.Join(" ", new[] { Announcement, outside > 0 ? $"Inclui {outside} fora da lista atual." : null }.Where(s => s is not null));
        }
    }

    // ---- Panel ----

    public bool HasSelection => Selection.Count > 0;
    public bool NoSelection => !HasSelection;
    public DetailsItem? Single => Selection.Count == 1 ? Selection[0] : null;
    public bool IsMany => Selection.Count > 1;
    public string PanelTitle => Single?.Name ?? $"{Selection.Count} medidas selecionadas";

    /// <summary>The measures listed when several are selected. Kept, so a choice does not rebuild the list on screen.</summary>
    public IReadOnlyList<DetailsItem> Rows { get; private set; } = [];
    public string? MoreRowsText => Selection.Count > MaxRows ? $"e mais {Selection.Count - MaxRows}" : null;
    public bool CanClear => Selection.Any(i => i.WillWrite);

    private List<DetailsItem> BlockedSelection => Selection.Where(i => i.BlockedReason is not null).ToList();

    public string? BlockedTitle => BlockedSelection.Count switch
    {
        0 => null,
        1 => "Esta escolha não será gravada",
        var n => $"{n} escolhas não serão gravadas",
    };

    public string BlockedMessage =>
        BlockedSelection is [var one] ? (IsMany ? $"{one.Reference}: {one.BlockedReason}" : one.BlockedReason!) : "O motivo está em cada linha abaixo.";

    public string DiscardText => BlockedSelection.Count > 1 ? "Descartar escolhas" : "Descartar escolha";

    // ---- Last write ----

    public WriteBatch? LastWrite { get; }
    public bool HasLastWrite => LastWrite is not null;
    public bool CanUndoLastWrite => LastWrite is { IsUndo: false, Changes.Count: > 0 };

    public string LastWriteTitle => LastWrite switch
    {
        null => "",
        { IsUndo: true, Changes.Count: 0 } => "Nada foi restaurado",
        { Changes.Count: 0 } => "Nada foi gravado",
        { IsUndo: true } w => $"Formato removido de {TableItem.Plural(w.Changes.Count, "medida", "medidas")}",
        var w => $"Formato gravado em {TableItem.Plural(w.Changes.Count, "medida", "medidas")}",
    };

    public string LastWriteMessage
    {
        get
        {
            if (LastWrite is not { } w) return "";
            var parts = new List<string>();
            if (w.Changes.Count > 0)
                parts.Add((!w.IsUndo ? "" : w.Changes.Count == 1 ? "Ela voltou a ficar sem formato. " : "Elas voltaram a ficar sem formato. ")
                    + "Salve o arquivo no Power BI Desktop (Ctrl+S) para manter a alteração.");
            parts.AddRange(SkippedText(w.Skipped));
            if (w is { IsUndo: false, Changes.Count: 0 }) parts.Add("Se havia uma gravação anterior, os valores originais dela continuam na pasta do backup.");
            return string.Join(" ", parts);
        }
    }

    public InfoBarSeverity LastWriteSeverity => LastWrite is { Changes.Count: > 0, Skipped.Count: 0 } ? InfoBarSeverity.Success : InfoBarSeverity.Warning;

    private static IEnumerable<string> SkippedText(IReadOnlyList<SkippedChange> skipped)
    {
        int Count(SkipReason r) => skipped.Count(s => s.Reason == r);
        if (Count(SkipReason.DynamicFormat) is > 0 and var d)
            yield return TableItem.Plural(d, "medida foi pulada porque agora usa formato dinâmico.", "medidas foram puladas porque agora usam formato dinâmico.");
        if (Count(SkipReason.ChangedSinceRead) is > 0 and var c)
            yield return TableItem.Plural(c, "medida foi pulada porque o formato dela mudou no Power BI desde a leitura.", "medidas foram puladas porque o formato delas mudou no Power BI desde a leitura.");
        if (Count(SkipReason.NotFound) is > 0 and var n)
            yield return TableItem.Plural(n, "medida foi pulada porque não existe mais com esse nome e tabela.", "medidas foram puladas porque não existem mais com esse nome e tabela.");
    }

    // ---- Drafts whose measure is gone ----

    public bool HasLost => _edits.LostDrafts.Count > 0;
    public string LostTitle => TableItem.Plural(_edits.LostDrafts.Count, "escolha ficou sem medida", "escolhas ficaram sem medida");

    public string LostMessage =>
        string.Join("\n", Lines(_edits.LostDrafts
            .Select(l => $"[{l.Name}] ({l.Table}): {(l.Property == MeasureProperty.FormatString ? MeasureFormats.Find(l.Text)?.Name : null) ?? l.Text}").ToList(), "", max: 20)) // the only place that shows them
        + (_edits.LostDrafts.Count == 1
            ? "\nA medida pode ter sido renomeada, movida ou excluída no Power BI."
            : "\nAs medidas podem ter sido renomeadas, movidas ou excluídas no Power BI.");

    [RelayCommand]
    private void DismissLost()
    {
        _edits.DismissLostDrafts();
        OnPropertyChanged(nameof(HasLost));
    }

    // ---- Loading, filters and selection ----

    /// <summary>Finds the measures and their suggestions off the UI thread. Same measures as the rules, so the numbers match.</summary>
    public async Task LoadAsync()
    {
        // The session belongs to the UI thread: read the drafts before leaving it.
        var drafts = _snapshot.Tables.SelectMany(t => t.Measures)
            .Select(m => (m.Table, m.Name, Format: MeasureFormats.Find(_edits.Draft(m, MeasureProperty.FormatString))))
            .Where(d => d.Format is not null)
            .ToDictionary(d => (d.Table, d.Name), d => d.Format);

        try
        {
            (_measureCount, _all) = await Task.Run(() =>
            {
                var context = new RuleContext(_snapshot);
                var items = context.Measures
                    .Select(m => (Measure: m, Choice: drafts.GetValueOrDefault((m.Table, m.Name))))
                    .Where(x => x.Choice is not null || MeasureWithoutFormat.IsPending(x.Measure)) // a draft is never hidden, even when it cannot be written
                    .Select(x => new DetailsItem(x.Measure, FormatSuggester.Suggest(x.Measure, context), FormatSuggester.MultipliesBy100(context.Dax(x.Measure.Expression)), x.Choice))
                    .OrderBy(i => i.Table, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                return (context.Measures.Count(), items);
            });
        }
        catch (Exception ex) // only this page fails; the model was read
        {
            _loadFailed = true;
            ShowError("Não foi possível procurar as medidas sem formato", "O resto da análise não foi afetado.", ex);
        }

        if (!HasPending && HasBlocked) Filter = DetailsFilter.Blocked;
        IsLoading = false;
        Refresh();
    }

    partial void OnFilterChanged(DetailsFilter value) => Refresh();
    partial void OnSearchTextChanged(string value) => Refresh();

    /// <summary>The page reports what is selected in the list; what a filter hides leaves the selection, never the choices.</summary>
    public void SetSelection(IEnumerable<DetailsItem> items)
    {
        if (_refreshing) return; // the list reports every row removed; Refresh sets the final selection once
        Selection = _all.Intersect(items).ToList();
        Rows = IsMany ? Selection.Take(MaxRows).ToList() : [];
        Groups.Clear();
        var kinds = Selection.Where(i => i.IsPending).GroupBy(i => i.IsDate).OrderBy(g => g.Key).ToList();
        foreach (var g in kinds) Groups.Add(new FormatGroup(g.ToList(), kinds.Count > 1, Choose));
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Adds and removes only what changed, so the list keeps its selection and scroll position.</summary>
    private void Refresh()
    {
        var target = _all.Where(Matches).ToList();
        var keep = target.ToHashSet();
        _refreshing = true;
        try
        {
            for (var i = Visible.Count - 1; i >= 0; i--)
                if (!keep.Contains(Visible[i])) Visible.RemoveAt(i);
            for (var i = 0; i < target.Count; i++)
                if (i >= Visible.Count || Visible[i] != target[i]) Visible.Insert(i, target[i]);
        }
        finally { _refreshing = false; }

        if (Selection.Any(i => !keep.Contains(i))) SetSelection(Selection.Where(keep.Contains).ToList());
        OnPropertyChanged(string.Empty);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private bool Matches(DetailsItem i)
    {
        var inFilter = Filter switch
        {
            DetailsFilter.WithoutFormat => i.IsPending,
            DetailsFilter.ToWrite => i.WillWrite,
            _ => i.BlockedReason is not null,
        };
        var q = SearchText.Trim();
        return inFilter && (q.Length == 0
            || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || i.Table.Contains(q, StringComparison.CurrentCultureIgnoreCase));
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        Filter = HasPending ? DetailsFilter.WithoutFormat : DetailsFilter.Blocked;
    }

    // ---- Choosing (drafts) ----

    private void Choose(IReadOnlyList<DetailsItem> items, Func<DetailsItem, MeasureFormat?> format)
    {
        if (IsWriting || items.Count == 0) return;
        foreach (var i in items)
        {
            i.Choice = format(i);
            _edits.SetDraft(i.Measure, MeasureProperty.FormatString, i.Choice?.FormatString);
        }

        var n = TableItem.Plural(items.Count, "medida", "medidas");
        var names = items.Select(i => i.Choice?.Name).Distinct().ToList();
        Announcement = names is [null] ? $"Escolha removida de {n}."
            : names is [var only] ? $"{only} para {n}."
            : $"Sugestões usadas em {n}.";

        if ((Filter == DetailsFilter.ToWrite && !HasToWrite) || (Filter == DetailsFilter.Blocked && !HasBlocked)) Filter = DetailsFilter.WithoutFormat;
        Refresh();
        foreach (var g in Groups) g.Refresh(); // not rebuilt: the field keeps the keyboard focus
    }

    [RelayCommand]
    private void ClearChoice() => Choose(Selection.Where(i => i.WillWrite).ToList(), _ => null);

    [RelayCommand]
    private void Discard() => Choose(BlockedSelection, _ => null);

    // ---- Writing ----

    private bool CanApply() => !IsWriting && HasToWrite;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var items = _all.Where(i => i.WillWrite).ToList();
        if (items.Count == 0) return;

        var n = TableItem.Plural(items.Count, "medida", "medidas");
        var parts = new List<string>
        {
            string.Join("\n", Lines(items.Select(i => $"{i.Reference} ({i.Table}): sem formato → {i.Choice!.Name}. Exemplo: {i.Choice.Example}").ToList(),
                " (veja todas no filtro A gravar)")),
            "Os valores não mudam; muda como aparecem nos visuais."
                + (items.Any(i => !i.IsDate) ? " Um cartão que hoje mostra \"1,57 Mil\" pode passar a mostrar \"1.574\"." : ""),
        };
        if (items.Count(i => i.MultipliesTwice) is > 0 and var twice)
            parts.Add($"Atenção: {TableItem.Plural(twice, "medida com porcentagem já multiplica por 100 no DAX e vai aparecer 100 vezes maior", "medidas com porcentagem já multiplicam por 100 no DAX e vão aparecer 100 vezes maiores")}.");
        if (_snapshot.Tables.SelectMany(t => t.CalculationItems)
            .Any(c => c.FormatStringExpression?.Contains("SELECTEDMEASUREFORMATSTRING", StringComparison.OrdinalIgnoreCase) == true))
            parts.Add("Os grupos de cálculo deste modelo que usam o formato da medida também podem mudar de aparência.");
        parts.Add("Antes de gravar, os valores originais vão para um backup. O Ctrl+Z do Power BI não desfaz esta gravação: use Desfazer aqui. Depois, salve o arquivo no Power BI Desktop.");

        await RunAsync(items.Select(i => MeasureChange.ForFormat(i.Measure, i.Choice!.FormatString)).ToList(), isUndo: false,
            new($"Gravar o formato de {n}?", string.Join("\n\n", parts), $"Gravar {n}"));
    }

    private bool CanUndo() => !IsWriting && CanUndoLastWrite;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (LastWrite is not { IsUndo: false } last) return;
        var changes = _writes.UndoChanges(last);
        if (changes.Count == 0)
        {
            ShowError("Nada a desfazer", "O formato das medidas mudou no Power BI depois da gravação. Os valores originais continuam no backup.", null);
            return;
        }

        var n = TableItem.Plural(changes.Count, "medida", "medidas");
        var parts = new List<string>
        {
            string.Join("\n", Lines(changes.Select(c => $"[{c.Name}] ({c.Table})").ToList(), "")),
            (changes.Count == 1 ? "Ela volta" : "Elas voltam") + " a ficar sem formato, e os visuais voltam a mostrar os valores como antes. O DAX e as descrições não mudam.",
        };
        if (last.Changes.Count - changes.Count is > 0 and var kept)
            parts.Add(TableItem.Plural(kept, "medida fica como está porque mudou", "medidas ficam como estão porque mudaram") + " no Power BI depois da gravação.");
        parts.Add($"Antes, o formato atual é salvo em:\n{_writes.BackupFolder}");

        await RunAsync(changes, isUndo: true, new($"Remover o formato gravado em {n}?", string.Join("\n\n", parts), $"Remover de {n}"));
    }

    private async Task RunAsync(IReadOnlyList<MeasureChange> changes, bool isUndo, WriteConfirmation question)
    {
        var failure = await _writes.RunAsync(changes, question, isUndo);
        if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
    }

    /// <summary>The first lines and "e mais N".</summary>
    private static IEnumerable<string> Lines(IReadOnlyList<string> all, string hint, int max = 5) =>
        all.Count <= max ? all : all.Take(max).Append($"e mais {all.Count - max}{hint}");

    [RelayCommand]
    private void OpenBackupFolder()
    {
        try { _writes.OpenBackupFolder(LastWrite?.BackupPath); }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta", ex.Message, null); }
    }

    private void ShowError(string title, string message, Exception? detail)
    {
        ErrorTitle = title;
        ErrorMessage = message;
        ErrorDetail = detail is null ? null : $"{detail.GetType().Name}: {detail.Message}";
    }
}
