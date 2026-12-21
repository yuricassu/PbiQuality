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
    WithoutDescription,
    ToWrite,
    Blocked,
}

/// <summary>
/// "Formato e descrição": fills in the format and the description of measures that have none. The selection says who
/// receives the format; a description is written for one measure at a time, never in bulk. Both are drafts in
/// <see cref="EditSession"/> and all of them are written together, after a preview, a confirmation and a backup
/// (CLAUDE.md rule 2).
/// </summary>
public sealed partial class MeasureDetailsViewModel : ObservableObject
{
    private const int MaxRows = 50;

    private readonly ModelSnapshot _snapshot;
    private readonly MeasureWriteFlow _writes;
    private readonly EditSession _edits;
    private List<DetailsItem> _all = [];
    private HashSet<(string RuleId, string Table, string Name)> _ignored = [];
    private int _measureCount;
    private bool _loadFailed;
    private bool _refreshing;
    private DetailsFilter? _requested; // asked for while still loading

    public MeasureDetailsViewModel(ModelSnapshot snapshot, MeasureWriteFlow writes, EditSession edits)
    {
        _snapshot = snapshot;
        _writes = writes;
        _edits = edits;
        LastWrites = new[] { MeasureProperty.FormatString, MeasureProperty.Description }
            .Where(p => edits.LastWrite(p) is not null)
            .Select(p => new WriteNotice(edits.LastWrite(p)!, p, () => !IsWriting, UndoAsync)).ToList();

        // Same lifetime as this page. Blocks it while any page writes.
        _writes.WritingChanged += writing =>
        {
            if (writing && !_loadFailed) ErrorTitle = ErrorMessage = ErrorDetail = null; // without its error, a page that failed would be blank
            IsWriting = writing;
            foreach (var w in LastWrites) w.UndoCommand.NotifyCanExecuteChanged();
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
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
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

    public int WithoutFormatCount => _all.Count(i => i.IsFormatPending);
    public int WithoutDescriptionCount => _all.Count(i => i.IsDescriptionPending);

    /// <summary>Measures ignored on the rules page that would be in one of the two lists.</summary>
    public int IgnoredCount => _all.Count(i => (i.NeedsFormat && i.IsFormatIgnored) || (i.NeedsDescription && i.IsDescriptionIgnored));
    public int ToWriteCount => _all.Count(i => i.WillWrite);
    public int BlockedCount => _all.Count(i => i.BlockedReason is not null);
    public bool HasWithoutFormat => WithoutFormatCount > 0;
    public bool HasWithoutDescription => WithoutDescriptionCount > 0;
    public bool HasToWrite => ToWriteCount > 0;
    public bool HasBlocked => BlockedCount > 0;

    public bool NoMeasures => !IsLoading && !_loadFailed && _measureCount == 0;
    public bool NothingPending => !IsLoading && _measureCount > 0 && !HasWithoutFormat && !HasWithoutDescription && !HasToWrite;

    public string NothingPendingText => IgnoredCount == 0 ? "Nenhuma medida precisa de formato nem de descrição."
        : $"Nenhuma medida pendente. {TableItem.Plural(IgnoredCount, "medida foi ignorada", "medidas foram ignoradas")} na página Regras.";
    public bool HasList => !IsLoading && (HasWithoutFormat || HasWithoutDescription || HasBlocked || HasToWrite);
    public bool NoResults => HasList && Visible.Count == 0;
    public bool CanEdit => !IsWriting;

    public string WithoutFormatText => TableItem.Plural(WithoutFormatCount, "medida sem formato", "medidas sem formato");
    public string Subtitle => HasList ? $"{WithoutFormatText} · {WithoutDescriptionCount} sem descrição útil{(IgnoredCount == 0 ? "" : $" · {TableItem.Plural(IgnoredCount, "ignorada em Regras", "ignoradas em Regras")}")}" : "";

    public string WithoutFormatChip => $"Sem formato {WithoutFormatCount}";
    public string WithoutDescriptionChip => $"Sem descrição {WithoutDescriptionCount}";
    public string ToWriteChip => $"A gravar {ToWriteCount}";
    public string BlockedChip => $"Não serão gravadas {BlockedCount}";
    public bool IsWithoutFormatFilter { get => Filter == DetailsFilter.WithoutFormat; set { if (value) Filter = DetailsFilter.WithoutFormat; } }
    public bool IsWithoutDescriptionFilter { get => Filter == DetailsFilter.WithoutDescription; set { if (value) Filter = DetailsFilter.WithoutDescription; } }
    public bool IsToWriteFilter { get => Filter == DetailsFilter.ToWrite; set { if (value) Filter = DetailsFilter.ToWrite; } }
    public bool IsBlockedFilter { get => Filter == DetailsFilter.Blocked; set { if (value) Filter = DetailsFilter.Blocked; } }

    public string CardTitle => HasToWrite ? $"{WhatText} a gravar" : "Nada a gravar ainda";

    /// <summary>"6 formatos e 2 descrições".</summary>
    private string WhatText => string.Join(" e ", new[]
    {
        _all.Count(i => i.WillWriteFormat) is > 0 and var f ? TableItem.Plural(f, "formato", "formatos") : null,
        _all.Count(i => i.WillWriteDescription) is > 0 and var d ? TableItem.Plural(d, "descrição", "descrições") : null,
    }.Where(s => s is not null));

    public string ApplyText => HasToWrite ? $"Gravar {TableItem.Plural(ToWriteCount, "medida", "medidas")}" : "Gravar";

    public string CardHint
    {
        get
        {
            if (!HasToWrite) return Announcement ?? "Selecione medidas e escolha um formato ou escreva a descrição.";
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
    public bool CanClear => Selection.Any(i => i.WillWriteFormat);

    private List<DetailsItem> BlockedSelection => Selection.Where(i => i.BlockedReason is not null).ToList();

    public string? BlockedTitle => BlockedSelection.Count switch
    {
        0 => null,
        1 => (BlockedSelection[0].FormatBlockedReason, BlockedSelection[0].DescriptionBlockedReason) switch
        {
            (not null, not null) => "O formato e a descrição não serão gravados",
            (not null, _) => "O formato não será gravado",
            _ => "A descrição não será gravada",
        },
        var n => $"{n} medidas não serão gravadas como você preencheu",
    };

    public string BlockedMessage =>
        BlockedSelection is [var one] ? (IsMany ? $"{one.Reference}: {one.BlockedReason}" : one.BlockedReason!) : "O motivo está em cada linha abaixo.";

    public string DiscardText => BlockedSelection.Count > 1 ? "Descartar o que não será gravado"
        : BlockedSelection is [{ FormatBlockedReason: null }] ? "Descartar descrição" : "Descartar escolha";

    // ---- Last writes: formats and descriptions are undone apart ----

    public IReadOnlyList<WriteNotice> LastWrites { get; }
    public bool HasLastWrite => LastWrites.Count > 0;

    // ---- Drafts whose measure is gone ----

    public bool HasLost => _edits.LostDrafts.Count > 0;
    public string LostTitle => TableItem.Plural(_edits.LostDrafts.Count, "rascunho ficou sem medida", "rascunhos ficaram sem medida");

    public string LostMessage =>
        string.Join("\n", _edits.LostDrafts // all of them: no other place shows them
            .Select(l => $"[{l.Name}] ({l.Table}): {(l.Property == MeasureProperty.FormatString ? MeasureFormats.Find(l.Text)?.Name : null) ?? l.Text}"))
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
            .Select(m => (m.Table, m.Name, Format: MeasureFormats.Find(_edits.Draft(m, MeasureProperty.FormatString)), Text: _edits.Draft(m, MeasureProperty.Description)))
            .Where(d => d.Format is not null || d.Text is not null)
            .ToDictionary(d => (d.Table, d.Name), d => (d.Format, d.Text));

        try
        {
            (_measureCount, _all) = await Task.Run(() =>
            {
                var context = new RuleContext(_snapshot);
                var items = context.Measures
                    .Select(m => (Measure: m, Draft: drafts.GetValueOrDefault((m.Table, m.Name))))
                    .Where(x => x.Draft != default || MeasureWithoutFormat.IsPending(x.Measure) || MeasureWithoutDescription.PendingReason(x.Measure) is not null) // a draft is never hidden, even when it cannot be written
                    .Select(x => new DetailsItem(x.Measure, FormatSuggester.Suggest(x.Measure, context), FormatSuggester.MultipliesBy100(context.Dax(x.Measure.Expression)),
                        x.Draft.Format, x.Draft.Text, OnDescriptionChanged))
                    .OrderBy(i => i.Table, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                return (context.Measures.Count(), items);
            });
        }
        catch (Exception ex) // only this page fails; the model was read
        {
            _loadFailed = true;
            ShowError("Não foi possível procurar as medidas sem formato ou descrição", "O resto da análise não foi afetado.", ex);
        }

        MarkIgnored();
        IsLoading = false;
        Filter = DefaultFilter;
        Refresh();
        if (_requested is { } requested) Show(requested);
    }

    /// <summary>Called after each run of the rules, so the numbers here match the rules page.</summary>
    public void ApplyIgnored(IEnumerable<IgnoredHit> ignored)
    {
        _ignored = ignored.Where(i => i.Finding.RuleId is "DOC001" or "DOC002" && i.Finding.Target is not null)
            .Select(i => (i.Finding.RuleId, i.Finding.Target!.Table ?? "", i.Finding.Target.Name)).ToHashSet();
        if (IsLoading || !MarkIgnored()) return;
        if (!_all.Any(Matches)) Filter = DefaultFilter;
        Refresh();
    }

    private bool MarkIgnored()
    {
        var changed = false;
        foreach (var i in _all)
            changed |= i.SetIgnored(_ignored.Contains(("DOC002", i.Table, i.Name)), _ignored.Contains(("DOC001", i.Table, i.Name)));
        return changed;
    }

    /// <summary>Opens the page on one filter (from a rule); falls back to the usual one when it has nothing.</summary>
    public void Show(DetailsFilter filter)
    {
        _requested = IsLoading ? filter : null;
        if (IsLoading) return;
        SearchText = "";
        Filter = filter;
        if (Visible.Count == 0) Filter = DefaultFilter;
    }

    /// <summary>
    /// Typing never removes a row; once the user moves to another measure, the ones that left the filter go.
    /// The page calls this after the list has finished changing its selection.
    /// </summary>
    public void DropStaleRows()
    {
        if (Visible.All(Matches)) return;
        LeaveEmptyFilter();
        Refresh();
    }

    private void LeaveEmptyFilter()
    {
        if ((Filter == DetailsFilter.ToWrite && !HasToWrite) || (Filter == DetailsFilter.Blocked && !HasBlocked)) Filter = DefaultFilter;
    }

    private DetailsFilter DefaultFilter =>
        HasWithoutFormat ? DetailsFilter.WithoutFormat
        : HasWithoutDescription ? DetailsFilter.WithoutDescription
        : HasBlocked ? DetailsFilter.Blocked
        : HasToWrite ? DetailsFilter.ToWrite
        : DetailsFilter.WithoutFormat;

    partial void OnFilterChanged(DetailsFilter value) => Refresh();
    partial void OnSearchTextChanged(string value) => Refresh();

    /// <summary>The page reports what is selected in the list; what a filter hides leaves the selection, never the choices.</summary>
    public void SetSelection(IEnumerable<DetailsItem> items)
    {
        if (_refreshing) return; // the list reports every row removed; Refresh sets the final selection once
        Selection = _all.Intersect(items).ToList();
        Rows = IsMany ? Selection.Take(MaxRows).ToList() : [];
        Groups.Clear();
        var kinds = Selection.Where(i => i.NeedsFormat).GroupBy(i => i.IsDate).OrderBy(g => g.Key).ToList();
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
            DetailsFilter.WithoutFormat => i.IsFormatPending,
            DetailsFilter.WithoutDescription => i.IsDescriptionPending,
            DetailsFilter.ToWrite => i.WillWrite,
            _ => i.BlockedReason is not null,
        };
        var q = SearchText.Trim();
        return inFilter && (q.Length == 0
            || i.Name.ContainsText(q)
            || i.Table.ContainsText(q));
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        Filter = DefaultFilter;
    }

    // ---- Choosing (drafts) ----

    private void Choose(IReadOnlyList<DetailsItem> items, Func<DetailsItem, MeasureFormat?> format)
    {
        if (IsWriting || items.Count == 0) return;
        SetChoices(items, format);

        var n = TableItem.Plural(items.Count, "medida", "medidas");
        var names = items.Select(i => i.Choice?.Name).Distinct().ToList();
        Announcement = names is [null] ? $"Escolha removida de {n}."
            : names is [var only] ? $"{only} para {n}."
            : $"Sugestões usadas em {n}.";

        ShowChoices();
    }

    private void SetChoices(IReadOnlyList<DetailsItem> items, Func<DetailsItem, MeasureFormat?> format)
    {
        foreach (var i in items)
        {
            i.Choice = format(i);
            _edits.SetDraft(i.Measure, MeasureProperty.FormatString, i.Choice?.FormatString);
        }
    }

    private void ShowChoices()
    {
        LeaveEmptyFilter();
        Refresh();
        foreach (var g in Groups) g.Refresh(); // not rebuilt: the field keeps the keyboard focus
    }

    [RelayCommand]
    private void ClearChoice() => Choose(Selection.Where(i => i.WillWriteFormat).ToList(), _ => null);

    [RelayCommand]
    private void Discard()
    {
        if (IsWriting) return;
        var blocked = BlockedSelection;
        foreach (var i in blocked.Where(i => i.DescriptionBlockedReason is not null)) i.Description = "";
        SetChoices(blocked.Where(i => i.FormatBlockedReason is not null).ToList(), _ => null); // what can still be written stays
        Announcement = $"Descartado em {TableItem.Plural(blocked.Count, "medida", "medidas")} o que não seria gravado.";
        ShowChoices();
    }

    /// <summary>
    /// One key typed: keeps the draft and updates the counts. The list is not filtered again, so the measure does not
    /// leave it in the middle of the text.
    /// </summary>
    private void OnDescriptionChanged(DetailsItem item)
    {
        _edits.SetDraft(item.Measure, MeasureProperty.Description, item.DescriptionToWrite);
        Announcement = null;
        foreach (var name in TypingProperties) OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private static readonly string[] TypingProperties =
    [
        nameof(ToWriteCount), nameof(HasToWrite), nameof(ToWriteChip), nameof(CardTitle), nameof(CardHint), nameof(ApplyText),
        nameof(BlockedCount), nameof(HasBlocked), nameof(BlockedChip), nameof(BlockedTitle), nameof(BlockedMessage), nameof(DiscardText),
    ];

    // ---- Writing ----

    private bool CanApply() => !IsWriting && HasToWrite;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var formats = _all.Where(i => i.WillWriteFormat).ToList();
        var descriptions = _all.Where(i => i.WillWriteDescription).ToList();
        if (formats.Count + descriptions.Count == 0) return;

        var hint = " (veja todas no filtro A gravar)";
        var parts = new List<string>();
        if (formats.Count > 0)
        {
            parts.Add(string.Join("\n", Lines(formats.Select(i => $"{i.Reference} ({i.Table}): sem formato → {i.Choice!.Name}. Exemplo: {i.Choice.Example}").ToList(), hint)));
            parts.Add("Os valores não mudam; muda como aparecem nos visuais."
                + (formats.Any(i => !i.IsDate) ? " Um cartão que hoje mostra \"1,57 Mil\" pode passar a mostrar \"1.574\"." : ""));
        }
        if (formats.Count(i => i.MultipliesTwice) is > 0 and var twice)
            parts.Add($"Atenção: {TableItem.Plural(twice, "medida com porcentagem já multiplica por 100 no DAX e vai aparecer 100 vezes maior", "medidas com porcentagem já multiplicam por 100 no DAX e vão aparecer 100 vezes maiores")}.");
        if (formats.Count > 0 && _snapshot.Tables.SelectMany(t => t.CalculationItems)
            .Any(c => c.FormatStringExpression?.Contains("SELECTEDMEASUREFORMATSTRING", StringComparison.OrdinalIgnoreCase) == true))
            parts.Add("Os grupos de cálculo deste modelo que usam o formato da medida também podem mudar de aparência.");
        if (descriptions.Count > 0)
            parts.Add(string.Join("\n", Lines(descriptions.Select(i =>
                $"{i.Reference} ({i.Table}): {(i.CurrentDescription is { } now ? $"\"{Short(now)}\"" : "sem descrição")} → \"{Short(i.DescriptionToWrite)}\"").ToList(), hint)));
        if (_all.Count(i => i.DescriptionProblem is not null) is > 0 and var refused)
            parts.Add(TableItem.Plural(refused, "descrição recusada não será gravada. O motivo está na medida.", "descrições recusadas não serão gravadas. O motivo está em cada medida."));
        parts.Add("Antes de gravar, os valores originais vão para um backup. O Ctrl+Z do Power BI não desfaz esta gravação: use Desfazer aqui. Depois, salve o arquivo no Power BI Desktop.");

        string N(int count) => TableItem.Plural(count, "medida", "medidas");
        var (title, primary) =
            descriptions.Count == 0 ? ($"Gravar o formato de {N(formats.Count)}?", $"Gravar {N(formats.Count)}")
            : formats.Count == 0 ? ($"Gravar a descrição de {N(descriptions.Count)}?", $"Gravar {N(descriptions.Count)}")
            : ($"Gravar {WhatText}?", "Gravar tudo");
        await RunAsync(
            formats.Select(i => MeasureChange.ForFormat(i.Measure, i.Choice!.FormatString))
                .Concat(descriptions.Select(i => MeasureChange.ForDescription(i.Measure, i.DescriptionToWrite))).ToList(),
            WriteKind.Write, new(title, string.Join("\n\n", parts), primary));
    }

    private async Task UndoAsync(WriteNotice notice)
    {
        var isFormat = notice.Property == MeasureProperty.FormatString;
        var changes = _writes.UndoChanges(notice.Batch);
        if (changes.Count == 0)
        {
            ShowError("Nada a desfazer", $"{(isFormat ? "O formato" : "A descrição")} das medidas mudou no Power BI depois da gravação. Os valores originais continuam no backup.", null);
            return;
        }

        var one = changes.Count == 1;
        var removes = isFormat && changes.All(c => c.After.Length == 0);
        var n = TableItem.Plural(changes.Count, "medida", "medidas");
        var parts = new List<string>
        {
            string.Join("\n", Lines(changes.Select(c => $"[{c.Name}] ({c.Table})" + (removes ? "" : c.After.Length == 0 ? $": volta a ficar sem {(isFormat ? "formato" : "descrição")}" : $": volta a {(isFormat ? FormatName(c.After) : $"\"{Short(c.After)}\"")}")).ToList(), "")),
            isFormat && !removes ? "Os visuais voltam a mostrar os valores como antes. O DAX e as descrições não mudam."
                : isFormat ? (one ? "Ela volta" : "Elas voltam") + " a ficar sem formato, e os visuais voltam a mostrar os valores como antes. O DAX e as descrições não mudam."
                : "O DAX e os formatos não mudam.",
        };
        if (notice.Batch.Changes.Count - changes.Count is > 0 and var kept)
            parts.Add(TableItem.Plural(kept, "medida fica como está porque mudou", "medidas ficam como estão porque mudaram") + " no Power BI depois da gravação.");
        parts.Add($"Antes, {(isFormat ? "o formato atual é salvo" : "a descrição atual é salva")} em:\n{_writes.BackupFolder}");

        await RunAsync(changes, WriteKind.Undo, removes
            ? new($"Remover o formato gravado em {n}?", string.Join("\n\n", parts), $"Remover de {n}")
            : new($"Desfazer {(isFormat ? "o formato gravado" : "a descrição gravada")} em {n}?", string.Join("\n\n", parts), $"Desfazer em {n}"));
    }

    private async Task RunAsync(IReadOnlyList<MeasureChange> changes, WriteKind kind, WriteConfirmation question)
    {
        var failure = await _writes.RunAsync(changes, question, kind);
        if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
    }

    /// <summary>The name in the list of formats, or the text itself.</summary>
    internal static string FormatName(string formatString) => MeasureFormats.Find(formatString)?.Name ?? $"\"{formatString}\"";

    /// <summary>The first lines and "e mais N".</summary>
    private static IEnumerable<string> Lines(IReadOnlyList<string> all, string hint) =>
        all.Count <= 5 ? all : all.Take(5).Append($"e mais {all.Count - 5}{hint}");

    /// <summary>One line of a description, for the confirmation; the whole text is on the page.</summary>
    private static string Short(string text)
    {
        var line = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 100 ? line : line[..(char.IsHighSurrogate(line[98]) ? 98 : 99)] + "…";
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        try { _writes.OpenBackupFolder(_edits.LastBackupPath); }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta", ex.Message, null); }
    }

    private void ShowError(string title, string message, Exception? detail)
    {
        ErrorTitle = title;
        ErrorMessage = message;
        ErrorDetail = detail is null ? null : $"{detail.GetType().Name}: {detail.Message}";
    }
}
