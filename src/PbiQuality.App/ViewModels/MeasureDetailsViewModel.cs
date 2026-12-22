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
    /// <summary>The measure has a format that shows wrong numbers in the visual.</summary>
    BadFormat,
    /// <summary>Not pending: only a way to find what is still loose.</summary>
    WithoutFolder,
    ToWrite,
    Blocked,
    All,
}

/// <summary>
/// "Ajustar medidas": fills in the format and the description of measures that have none, changes the ones they have and moves measures
/// between folders. The selection says who receives the format or the folder; a description is written for one measure at a time, never in bulk. They are drafts in
/// <see cref="EditSession"/> and all of them are written together, after a preview, a confirmation and a backup
/// (CLAUDE.md rule 2).
/// </summary>
public sealed partial class MeasureDetailsViewModel : WritePageViewModel
{
    private const int MaxRows = 50;

    private readonly ModelSnapshot _snapshot;
    private List<DetailsItem> _all = [];
    private HashSet<(string RuleId, string Table, string Name)> _ignored = [];
    private int _measureCount;
    private bool _refreshing;
    private DetailsFilter? _requested; // asked for while still loading

    public MeasureDetailsViewModel(ModelSnapshot snapshot, ModelWriteFlow writes, EditSession edits)
        : base(writes, edits, WritePage.Measures) => _snapshot = snapshot;

    protected override void OnCanWriteChanged() => ApplyCommand.NotifyCanExecuteChanged();

    public ObservableCollection<DetailsItem> Visible { get; } = [];
    public ObservableCollection<FormatGroup> Groups { get; } = [];

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private DetailsFilter _filter = DetailsFilter.WithoutFormat;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private IReadOnlyList<DetailsItem> _selection = [];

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
    public int BadFormatCount => _all.Count(i => i.FormatProblem is not null);
    public bool HasBadFormat => BadFormatCount > 0;
    public bool HasWithoutFormat => WithoutFormatCount > 0;
    public bool HasWithoutDescription => WithoutDescriptionCount > 0;
    public bool HasToWrite => ToWriteCount > 0;
    public bool HasBlocked => BlockedCount > 0;

    public bool NoMeasures => !IsLoading && !LoadFailed && _measureCount == 0;
    public bool NothingPending => !IsLoading && _measureCount > 0 && !HasWithoutFormat && !HasWithoutDescription && !HasBadFormat && !HasToWrite;

    public string NothingPendingText => IgnoredCount == 0 ? "Nenhuma medida precisa de formato nem de descrição."
        : $"Nenhuma medida pendente. {TableItem.Plural(IgnoredCount, "medida foi ignorada", "medidas foram ignoradas")} na página Regras.";
    public int AllCount => _all.Count;

    /// <summary>The message takes the place of the list until the user asks for every measure.</summary>
    public bool ShowsNothingPending => NothingPending && !IsAllFilter && !IsWithoutFolderFilter;
    public bool HasList => !IsLoading && (IsAllFilter || IsWithoutFolderFilter || HasWithoutFormat || HasWithoutDescription || HasBadFormat || HasBlocked || HasToWrite);
    public bool NoResults => HasList && Visible.Count == 0;

    public string WithoutFormatText => TableItem.Plural(WithoutFormatCount, "medida sem formato", "medidas sem formato");

    /// <summary>The filters already say how many are pending: here only what they leave out.</summary>
    public string Subtitle => HasList && IgnoredCount > 0 ? TableItem.Plural(IgnoredCount, "medida ignorada na página Regras", "medidas ignoradas na página Regras") : "";

    public string WithoutFormatChip => $"Sem formato {WithoutFormatCount}";
    public string WithoutDescriptionChip => $"Sem descrição {WithoutDescriptionCount}";
    public string BadFormatChip => $"Formato com problema {BadFormatCount}";
    public int WithoutFolderCount => _all.Count(i => i.HasNoFolder);
    public bool HasWithoutFolder => WithoutFolderCount > 0;
    public string WithoutFolderChip => $"Sem pasta {WithoutFolderCount}";
    public bool IsWithoutFolderFilter { get => Filter == DetailsFilter.WithoutFolder; set { if (value) Filter = DetailsFilter.WithoutFolder; } }
    public string ToWriteChip => $"A gravar {ToWriteCount}";
    public string AllChip => $"Todas as medidas {AllCount}";
    public string BlockedChip => $"Não serão gravadas {BlockedCount}";
    public bool IsWithoutFormatFilter { get => Filter == DetailsFilter.WithoutFormat; set { if (value) Filter = DetailsFilter.WithoutFormat; } }
    public bool IsWithoutDescriptionFilter { get => Filter == DetailsFilter.WithoutDescription; set { if (value) Filter = DetailsFilter.WithoutDescription; } }
    public bool IsBadFormatFilter { get => Filter == DetailsFilter.BadFormat; set { if (value) Filter = DetailsFilter.BadFormat; } }
    public bool IsToWriteFilter { get => Filter == DetailsFilter.ToWrite; set { if (value) Filter = DetailsFilter.ToWrite; } }
    public bool IsBlockedFilter { get => Filter == DetailsFilter.Blocked; set { if (value) Filter = DetailsFilter.Blocked; } }

    public bool IsAllFilter { get => Filter == DetailsFilter.All; set { if (value) Filter = DetailsFilter.All; } }

    private int ReplacedCount => _all.Count(i => i.ReplacesFormat) + _all.Count(i => i.ReplacesDescription);

    public string CardTitle => !HasToWrite ? "Nada a gravar ainda"
        : OnlySwaps is { } kind ? $"A gravar: {Swaps} de {kind}"
        : $"A gravar: {WhatText}" + (ReplacedCount == 0 ? "" : $" ({Swaps})");

    /// <summary>"formato" or "descrição" when everything to write replaces a value of that one kind, or null.</summary>
    private string? OnlySwaps
    {
        get
        {
            var writing = _all.Where(i => i.WillWrite).ToList();
            return writing.Any(i => i.WillWriteFolder) ? null : writing.All(i => i.ReplacesFormat && !i.WillWriteDescription) ? "formato"
                : writing.All(i => i.ReplacesDescription && !i.WillWriteFormat) ? "descrição"
                : null;
        }
    }

    private string Swaps => TableItem.Plural(ReplacedCount, "troca", "trocas");

    /// <summary>"6 formatos e 2 descrições".</summary>
    private string WhatText => ChangeText.Join(new[]
    {
        _all.Count(i => i.WillWriteFormat) is > 0 and var f ? TableItem.Plural(f, "formato", "formatos") : null,
        _all.Count(i => i.WillWriteDescription) is > 0 and var d ? TableItem.Plural(d, "descrição", "descrições") : null,
        _all.Count(i => i.WillWriteFolder) is > 0 and var p ? TableItem.Plural(p, "mudança de pasta", "mudanças de pasta") : null,
    }.OfType<string>().ToList());

    public string ApplyText => HasToWrite ? $"Gravar {TableItem.Plural(ToWriteCount, "medida", "medidas")}" : "Gravar";

    public string CardHint
    {
        get
        {
            if (!HasToWrite) return Announcement ?? (IsAllFilter ? "Selecione medidas para trocar o formato ou a pasta, ou uma só para mudar a descrição." : "Selecione medidas e escolha o formato ou a pasta, ou escreva a descrição.");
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
    public bool CanClear => Selection.Any(i => i.WillWriteFormat || i.IsChangingFormat);
    public string ClearText => !CanStartFormat && Selection.Any(i => i.IsChangingFormat) ? "Cancelar troca" : "Limpar escolha";

    // Measures that have a format: the field stays closed until asked for.
    private List<DetailsItem> Startable => Selection.Where(i => i.CanStartFormat).ToList();
    public bool CanStartFormat => Startable.Count > 0;
    public string StartFormatTitle => IsMany ? "Formatos atuais" : "Formato";
    public string StartFormatText => !IsMany ? "Trocar formato" : $"Trocar o formato de {TableItem.Plural(Startable.Count, "medida", "medidas")}";

    /// <summary>What the selected measures have now: "3 com Moeda (R$) · 1 com #,0.0 · 2 sem formato".</summary>
    public string? CurrentFormatsText
    {
        get
        {
            var measures = Selection.Where(i => i.AcceptsFormat).ToList();
            if (!IsMany || measures.All(i => i.NeedsFormat)) return null;
            var groups = measures.GroupBy(i => i.BeforeText).OrderByDescending(g => g.Count()).ToList();
            return string.Join(" · ", groups.Take(3).Select(g => $"{g.Count()} {(g.First().HasFormat ? $"com {g.Key}" : g.Key.ToLowerInvariant())}"))
                + (groups.Count > 3 ? $" · e mais {TableItem.Plural(groups.Count - 3, "formato", "formatos")}" : "");
        }
    }

    /// <summary>Several formats at once, but a description only with its text on screen.</summary>
    public bool CanKeepMine => BlockedSelection.Any(i => i.IsFormatStale || i.IsDescriptionStale || i.IsFolderStale) && !(IsMany && BlockedSelection.Any(i => i.IsDescriptionStale));

    private List<DetailsItem> BlockedSelection => Selection.Where(i => i.BlockedReason is not null).ToList();

    public string? BlockedTitle => BlockedSelection.Count switch
    {
        0 => null,
        1 => BlockedText(BlockedSelection[0]),
        var n => $"{n} medidas não serão gravadas como você preencheu",
    };

    private static string BlockedText(DetailsItem i)
    {
        var parts = new[] { i.FormatBlockedReason is null ? null : "o formato", i.DescriptionBlockedReason is null ? null : "a descrição", i.FolderBlockedReason is null ? null : "a pasta" }.OfType<string>().ToList();
        var text = $"{ChangeText.Join(parts)} {(parts.Count == 1 ? "não será gravad" : "não serão gravad")}{(i.FormatBlockedReason is null ? "a" : "o")}{(parts.Count == 1 ? "" : "s")}";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    public string BlockedMessage =>
        BlockedSelection is [var one] ? (IsMany ? $"{one.Reference}: {one.BlockedReason}" : one.BlockedReason!) : "O motivo está em cada linha abaixo.";

    public string DiscardText => BlockedSelection.Count > 1 ? "Descartar o que não será gravado"
        : BlockedSelection is [{ FormatBlockedReason: null, FolderBlockedReason: null }] ? "Descartar descrição" : "Descartar escolha";

    // ---- Loading, filters and selection ----

    /// <summary>Finds the measures and their suggestions off the UI thread. Same measures as the rules, so the numbers match.</summary>
    public async Task LoadAsync()
    {
        // The session belongs to the UI thread: read the drafts before leaving it.
        var drafts = _snapshot.Tables.SelectMany(t => t.Measures)
            .Select(m => (m.Table, m.Name, Format: Edits.Draft(m, ModelProperty.FormatString), Text: Edits.Draft(m, ModelProperty.Description), Folder: Edits.Draft(m, ModelProperty.MeasureDisplayFolder)))
            .Where(d => d.Format is not null || d.Text is not null || d.Folder is not null)
            .ToDictionary(d => (d.Table, d.Name), d => (d.Format, d.Text, d.Folder));

        try
        {
            (_measureCount, _all) = await Task.Run(() =>
            {
                var context = new RuleContext(_snapshot);
                var items = context.Measures
                    .Select(m => (Measure: m, Draft: drafts.GetValueOrDefault((m.Table, m.Name))))
                    .Where(x => x.Draft != default || !x.Measure.IsHidden) // a draft is never hidden, even when it cannot be written
                    .Select(x => new DetailsItem(x.Measure, FormatSuggester.Suggest(x.Measure, context), FormatSuggester.MultipliesBy100(context.Dax(x.Measure.Expression)),
                        x.Draft.Format, x.Draft.Text, OnDescriptionChanged, x.Draft.Folder))
                    .OrderBy(i => i.Table, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                return (context.Measures.Count(), items);
            });
        }
        catch (Exception ex) // only this page fails; the model was read
        {
            LoadFailed = true;
            ShowError("Não foi possível procurar as medidas sem formato ou descrição", "O resto da análise não foi afetado.", ex);
        }

        MarkIgnored();
        IsLoading = false;
        Filter = Edits.DetailsFilter is { } last && (last != DetailsFilter.WithoutFolder || HasWithoutFolder) ? last : DefaultFilter;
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
        if ((Filter == DetailsFilter.ToWrite && !HasToWrite) || (Filter == DetailsFilter.Blocked && !HasBlocked) || (Filter == DetailsFilter.WithoutFolder && !HasWithoutFolder)) Filter = DefaultFilter;
    }

    private DetailsFilter DefaultFilter =>
        HasWithoutFormat ? DetailsFilter.WithoutFormat
        : HasWithoutDescription ? DetailsFilter.WithoutDescription
        : HasBadFormat ? DetailsFilter.BadFormat
        : HasBlocked ? DetailsFilter.Blocked
        : HasToWrite ? DetailsFilter.ToWrite
        : DetailsFilter.WithoutFormat;

    partial void OnFilterChanged(DetailsFilter value)
    {
        if (!IsLoading) Edits.DetailsFilter = value is DetailsFilter.All or DetailsFilter.WithoutFolder ? value : null;
        Refresh();
    }
    partial void OnSearchTextChanged(string value) => Refresh();

    /// <summary>The page reports what is selected in the list; what a filter hides leaves the selection, never the choices.</summary>
    public void SetSelection(IEnumerable<DetailsItem> items)
    {
        if (_refreshing) return; // the list reports every row removed; Refresh sets the final selection once
        var before = Selection;
        if (Groups.Any(g => g.HasRefusedText)) Announcement = "O formato próprio digitado não era válido e não foi guardado.";
        Selection = _all.Intersect(items).ToList();
        foreach (var left in before.Except(Selection)) CloseUnused(left);
        Rows = IsMany ? Selection.Take(MaxRows).ToList() : [];
        BuildGroups();
        PrepareFolders();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>A field opened and left without a change closes, so coming back shows the current value again.</summary>
    private static void CloseUnused(DetailsItem item)
    {
        if (item.IsChangingFormat && item.Choice is null) item.IsChangingFormat = false;
        if (item.IsEditingDescription && !item.HasDescription) item.CancelDescription();
    }

    private void BuildGroups()
    {
        Groups.Clear();
        var kinds = Selection.Where(i => i.ShowsFormatField).GroupBy(i => i.IsDate).OrderBy(g => g.Key).ToList();
        foreach (var g in kinds) Groups.Add(new FormatGroup(g.ToList(), kinds.Count > 1,
            (items, format) => Choose(items.Cast<DetailsItem>().ToList(), format), (items, format) => TypeFormat(items.Cast<DetailsItem>().ToList(), format)));
    }

    private void Refresh()
    {
        var target = _all.Where(Matches).ToList();
        var keep = target.ToHashSet();
        _refreshing = true;
        try { ListUpdate.Apply(Visible, target); }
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
            DetailsFilter.BadFormat => i.FormatProblem is not null,
            DetailsFilter.WithoutFolder => i.HasNoFolder,
            DetailsFilter.ToWrite => i.WillWrite,
            DetailsFilter.All => true,
            _ => i.BlockedReason is not null,
        };
        var q = SearchText.Trim();
        return inFilter && (q.Length == 0
            || i.Name.ContainsText(q)
            || i.Table.ContainsText(q)
            || i.NextFolder.ContainsText(q)
            || (i.HasFormat && (i.BeforeText.ContainsText(q) || i.Measure.FormatString!.ContainsText(q))));
    }

    [RelayCommand]
    private void ShowAll() => Filter = DetailsFilter.All;

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        if (!NothingPending) Filter = DefaultFilter;
    }

    // ---- Choosing (drafts) ----

    private void Choose(IReadOnlyList<DetailsItem> items, Func<DetailsItem, MeasureFormat?> format)
    {
        if (IsWriting || items.Count == 0) return;
        SetChoices(items, format);

        var n = TableItem.Plural(items.Count, "medida", "medidas");
        var names = items.Select(i => (i.Choice ?? (i.IsChangingFormat ? i.CurrentFormat : null))?.Name).Distinct().ToList();
        Announcement = names is [null] ? $"Escolha removida de {n}."
            : names is [var only] ? $"{only} para {n}."
            : $"Sugestões usadas em {n}.";

        ShowChoices();
    }

    /// <summary>One key typed in the box of the format. Like the description, it does not filter the list again.</summary>
    private void TypeFormat(IReadOnlyList<DetailsItem> items, MeasureFormat? format)
    {
        if (IsWriting) return;
        SetChoices(items, _ => format);
        Announcement = null;
        foreach (var name in TypingProperties) OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void SetChoices(IReadOnlyList<DetailsItem> items, Func<DetailsItem, MeasureFormat?> format)
    {
        foreach (var i in items)
        {
            var choice = format(i);
            i.Choice = choice?.FormatString == i.Measure.FormatString ? null : choice; // what it already has is no change
            Edits.SetDraft(i.Measure, ModelProperty.FormatString, i.Choice?.FormatString);
        }
    }

    private void ShowChoices()
    {
        LeaveEmptyFilter();
        Refresh();
        foreach (var g in Groups) g.Refresh(); // not rebuilt: the field keeps the keyboard focus
    }

    [RelayCommand]
    private void ClearChoice()
    {
        if (IsWriting) return;
        var items = Selection.Where(i => i.WillWriteFormat || i.IsChangingFormat).ToList();
        foreach (var i in items) i.IsChangingFormat = false;
        Choose(items, _ => null);
        BuildGroups();
    }

    [RelayCommand]
    private void StartFormat()
    {
        if (IsWriting) return;
        foreach (var i in Startable) i.IsChangingFormat = true;
        BuildGroups();
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void StartDescription()
    {
        if (!IsWriting) Single?.StartDescription();
    }

    [RelayCommand]
    private void CancelDescription()
    {
        if (IsWriting || Single is not { } item) return;
        item.CancelDescription();
        ShowChoices();
    }

    [RelayCommand]
    private void KeepMine()
    {
        if (IsWriting || !CanKeepMine) return;
        foreach (var i in BlockedSelection)
        {
            Edits.KeepDrafts(i.Measure);
            i.KeepMine();
        }
        BuildGroups();
        Announcement = "O que você escolheu será gravado sobre o valor atual.";
        ShowChoices();
    }

    [RelayCommand]
    private void Discard()
    {
        if (IsWriting) return;
        var blocked = BlockedSelection;
        foreach (var i in blocked.Where(i => i.DescriptionBlockedReason is not null)) i.CancelDescription();
        var formats = blocked.Where(i => i.FormatBlockedReason is not null).ToList();
        foreach (var i in formats) i.IsChangingFormat = false;
        SetFolders(blocked.Where(i => i.FolderBlockedReason is not null).ToList(), _ => null);
        SetChoices(formats, _ => null); // what can still be written stays
        BuildGroups();
        Announcement = $"Descartado em {TableItem.Plural(blocked.Count, "medida", "medidas")} o que não seria gravado.";
        ShowChoices();
    }

    /// <summary>
    /// One key typed: keeps the draft and updates the counts. The list is not filtered again, so the measure does not
    /// leave it in the middle of the text.
    /// </summary>
    private void OnDescriptionChanged(DetailsItem item)
    {
        Edits.SetDraft(item.Measure, ModelProperty.Description, item.DescriptionToWrite);
        Announcement = null;
        foreach (var name in TypingProperties) OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private static readonly string[] TypingProperties =
    [
        nameof(ToWriteCount), nameof(HasToWrite), nameof(ToWriteChip), nameof(CardTitle), nameof(CardHint), nameof(ApplyText),
        nameof(BlockedCount), nameof(HasBlocked), nameof(BlockedChip), nameof(BlockedTitle), nameof(BlockedMessage), nameof(DiscardText),
        nameof(CanKeepMine), nameof(CanClear), nameof(ClearText),
    ];
}
