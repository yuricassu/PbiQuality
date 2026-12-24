using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

public enum StructureFilter
{
    Hide,
    NoSummary,
    WithoutDescription,
    ToWrite,
    All,
}

/// <summary>
/// "Colunas e tabelas": hides columns, stops the sums that mean nothing and describes columns and tables. The choices are drafts
/// in <see cref="EditSession"/>, written together after a preview, a confirmation and a backup (CLAUDE.md rule 2).
/// </summary>
public sealed partial class StructureViewModel : WritePageViewModel
{
    private const int MaxRows = 50, MaxPlaces = 5;

    private readonly ModelSnapshot _snapshot;
    private IReadOnlyList<StructureItem> _all = [];
    private ILookup<string, StructureItem> _byTable;
    private UsageAnalysis? _usage;
    private bool _refreshing;
    private StructureFilter? _requested; // asked for while still loading

    public StructureViewModel(ModelSnapshot snapshot, ModelWriteFlow writes, EditSession edits)
        : base(writes, edits, WritePage.Structure)
    {
        _snapshot = snapshot;
        _byTable = _all.ToLookup(i => i.Table);
    }

    protected override void OnCanWriteChanged()
    {
        foreach (var command in new IRelayCommand[] { ApplyCommand, MarkHideCommand, MarkNoSummaryCommand }) command.NotifyCanExecuteChanged();
    }

    public ObservableCollection<StructureItem> Visible { get; } = [];

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private StructureFilter _filter = StructureFilter.Hide;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private IReadOnlyList<StructureItem> _selection = [];

    /// <summary>What the last choice did, also for screen readers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardHint))]
    private string? _announcement;

    // ---- Loading: the objects come from the model, and what they need from the rules ----

    public void Load()
    {
        var links = _snapshot.UserRelationships()
            .SelectMany(r => new[] { (Table: r.FromTable, Column: r.FromColumn), (Table: r.ToTable, Column: r.ToColumn) }
                .Select(end => (end.Table, end.Column, Text: $"{r.FromTable}[{r.FromColumn}] → {r.ToTable}[{r.ToColumn}]{(r.IsActive ? "" : " (inativo)")}")))
            .ToLookup(l => (l.Table, l.Column), l => l.Text);

        // Automatic date tables have one per date column: they would only be noise. A draft made before is never hidden.
        _all = _snapshot.Tables
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(t => new[] { (Table: t, Column: (ColumnSnapshot?)null) }.Concat(t.Columns.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => (Table: t, Column: (ColumnSnapshot?)c))))
            .Select(x => new StructureItem(x.Table, x.Column, p => Edits.Draft(x.Table.Name, x.Column?.Name ?? "", p), OnDescriptionChanged)
                .With(x.Column is null ? [] : links[(x.Table.Name, x.Column.Name)].ToList()))
            .Where(i => i.TableSnapshot.Kind != TableKind.AutoDate || i.HasDraft)
            .ToList();
        _byTable = _all.ToLookup(i => i.Table);
        var notes = new List<string>();

        // The object changed in Power BI and the choice no longer applies: without this it would count as not written, seen nowhere.
        var gone = _snapshot.Tables.SelectMany(t => t.Columns).Where(DropInvalidChoices).ToList();
        if (gone.Count > 0)
            notes.Add($"{Names(gone.Select(c => $"{c.Table}[{c.Name}]").ToList())}: {(gone.Count == 1 ? "a coluna mudou" : "as colunas mudaram")} no Power BI, e a escolha feita aqui não vale mais.");

        // Something was hidden in Power BI after the choice: the table would now disappear.
        var back = new List<StructureItem>();
        foreach (var table in _byTable)
            if (NeedsVisibleColumn(table.Key) && VisibleColumns(table.Key) == 0 && table.LastOrDefault(i => i.WillHide) is { } last)
            {
                SetHide(last, false);
                back.Add(last);
            }
        if (back.Count > 0)
            notes.Add($"{Names(back.Select(i => i.Reference).ToList())} não {(back.Count == 1 ? "está mais marcada" : "estão mais marcadas")} para ocultar: a tabela sumiria do painel de campos.");
        if (notes.Count > 0) Announcement = string.Join(" ", notes);
    }

    private static string Names(IReadOnlyList<string> names) => names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} e mais {names.Count - 3}";

    /// <summary>Choices with no text of the user: when they no longer fit, they are dropped and said.</summary>
    private static readonly ModelProperty[] Marks = [ModelProperty.ColumnIsHidden, ModelProperty.ColumnSummarizeBy, ModelProperty.ColumnFormatString];

    /// <returns>True when a choice was dropped.</returns>
    private bool DropInvalidChoices(ColumnSnapshot c)
    {
        if (Marks.All(p => Edits.Draft(c.Table, c.Name, p) is null)) return false;
        var item = _byTable[c.Table].FirstOrDefault(i => ReferenceEquals(i.Column, c));
        var dropped = false;
        foreach (var (property, valid) in new[] { (ModelProperty.ColumnIsHidden, item?.CanHide), (ModelProperty.ColumnSummarizeBy, item?.CanStopSummarizing), (ModelProperty.ColumnFormatString, item?.WillWriteFormat) })
        {
            if (Edits.Draft(c.Table, c.Name, property) is not { } draft) continue;
            if (valid == true && ModelWriteFlow.SameValue(property, draft.Before, ModelChange.ValueOf(c, property))) continue;
            Edits.SetDraft(c.Table, c.Name, property, null, "");
            if (item is not null && property == ModelProperty.ColumnIsHidden) item.WillHide = false;
            if (item is not null && property == ModelProperty.ColumnSummarizeBy) item.WillStopSummarizing = false;
            if (item is not null && property == ModelProperty.ColumnFormatString) (item.Choice, item.IsChangingFormat) = (null, false);
            dropped = true;
        }
        return dropped;
    }

    /// <summary>A rule of this page could not be evaluated: the lists may lack something, and "nothing to adjust" cannot be said.</summary>
    public bool IsIncomplete { get; private set; }

    /// <summary>The rules the lists come from.</summary>
    public static bool Uses(string ruleId) => ruleId is "MOD004" or "MOD007" or "MOD010" or "DOC005" or "DOC006";

    /// <summary>Called after each run of the rules.</summary>
    public void ApplyRules(IEnumerable<Finding> findings, bool incomplete = false)
    {
        IsIncomplete = incomplete;
        var needs = findings.Where(f => f.Target is not null).Select(f => (Target: f.Target!, Need: f.RuleId switch
            {
                "MOD007" or "MOD010" => StructureNeeds.Hide,
                "MOD004" => StructureNeeds.NoSummary,
                "DOC005" or "DOC006" => StructureNeeds.Description,
                _ => StructureNeeds.None,
            }))
            .Where(f => f.Need != StructureNeeds.None)
            .GroupBy(f => f.Target.ObjectType == ObjectTypes.Table ? (f.Target.Name, "") : (f.Target.Table ?? "", f.Target.Name))
            .ToDictionary(g => g.Key, g => g.Aggregate(StructureNeeds.None, (all, f) => all | f.Need));
        foreach (var i in _all) i.SetNeeds(needs.GetValueOrDefault((i.Table, i.Name)));

        if (IsLoading)
        {
            IsLoading = false;
            Filter = Edits.StructureFilter is { } last && Has(last) ? last : DefaultFilter;
        }
        else if (!_all.Any(InFilter)) Filter = DefaultFilter;
        Refresh();
        if (_requested is { } requested) Show(requested);
    }

    /// <summary>Called when the reports were read, or when none is known any more.</summary>
    public void ApplyUsage(UsageAnalysis? usage)
    {
        _usage = usage;
        foreach (var i in _all.Where(i => !i.IsTable))
            i.SetPlaces(usage?.Find(ObjectTypes.Column, i.Table, i.Name)?.Locations.Select(l => l.Describe()).ToList() ?? []);
        OnPropertyChanged(string.Empty);
        MarkHideCommand.NotifyCanExecuteChanged();
    }

    public ReportsKnown Reports => _usage is null || _usage.Reports.Count == 0 ? ReportsKnown.None : _usage.IsComplete ? ReportsKnown.All : ReportsKnown.Some;

    /// <summary>Opens the page on one filter (from a rule); falls back to the usual one when it has nothing.</summary>
    public void Show(StructureFilter filter)
    {
        _requested = IsLoading ? filter : null;
        if (IsLoading) return;
        SearchText = "";
        Filter = Has(filter) ? filter : DefaultFilter;
    }

    // ---- Counts and texts ----

    public int HideCount => _all.Count(i => i.ShouldHide);
    public int NoSummaryCount => _all.Count(i => i.ShouldStopSummarizing);
    public int WithoutDescriptionCount => _all.Count(i => i.NeedsDescription);
    public int DraftCount => _all.Count(i => i.HasDraft);
    public int ToWriteCount => _all.Count(i => i.WillWrite);
    public bool HasHide => HideCount > 0;
    public bool HasNoSummary => NoSummaryCount > 0;
    public bool HasWithoutDescription => WithoutDescriptionCount > 0;
    public bool HasDrafts => DraftCount > 0;
    public bool HasToWrite => ToWriteCount > 0;

    public string HideChip => $"Para ocultar {HideCount}";
    public string NoSummaryChip => $"Soma sem sentido {NoSummaryCount}";
    public string WithoutDescriptionChip => $"Sem descrição {WithoutDescriptionCount}";
    public string ToWriteChip => $"Com alteração {DraftCount}"; // also the refused ones, so it may differ from the button;
    public string AllChip => $"Todas {_all.Count}";
    public bool IsHideFilter { get => Filter == StructureFilter.Hide; set { if (value) Filter = StructureFilter.Hide; } }
    public bool IsNoSummaryFilter { get => Filter == StructureFilter.NoSummary; set { if (value) Filter = StructureFilter.NoSummary; } }
    public bool IsWithoutDescriptionFilter { get => Filter == StructureFilter.WithoutDescription; set { if (value) Filter = StructureFilter.WithoutDescription; } }
    public bool IsToWriteFilter { get => Filter == StructureFilter.ToWrite; set { if (value) Filter = StructureFilter.ToWrite; } }
    public bool IsAllFilter { get => Filter == StructureFilter.All; set { if (value) Filter = StructureFilter.All; } }

    public bool NoTables => !IsLoading && _all.Count == 0;
    public bool HasList => !IsLoading && _all.Count > 0;
    public bool NothingPending => HasList && !IsIncomplete && !HasHide && !HasNoSummary && !HasWithoutDescription && !HasDrafts;
    public bool NoResults => HasList && Visible.Count == 0;
    public string Subtitle => !HasList || NothingPending ? "" : IsIncomplete ? "Nem todas as regras puderam ser avaliadas: pode faltar algo nas listas." : "";

    /// <summary>What the badge of the menu says.</summary>
    public int PendingCount => _all.Count(i => i.ShouldHide || i.ShouldStopSummarizing);
    public bool HasPending => PendingCount > 0;
    public string PendingText => TableItem.Plural(PendingCount, "coluna para ajustar", "colunas para ajustar");

    public string CardTitle => HasToWrite ? $"A gravar: {WhatText}" : "Nada a gravar ainda";

    /// <summary>"3 colunas a ocultar, 1 sem resumo e 2 descrições": what is about to be written, by kind.</summary>
    private string WhatText
    {
        get
        {
            var parts = new[]
            {
                _all.Count(i => i.WillHide) is > 0 and var h ? $"{h} para ocultar" : null,
                _all.Count(i => i.WillStopSummarizing) is > 0 and var s ? $"{s} para não resumir" : null,
                _all.Count(i => i.WillWriteFormat) is > 0 and var f ? TableItem.Plural(f, "formato", "formatos") : null,
                _all.Count(i => i.WillDescribe) is > 0 and var d ? TableItem.Plural(d, "descrição", "descrições") : null,
            }.OfType<string>().ToList();
            return parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts[..^1])} e {parts[^1]}";
        }
    }

    public string ApplyText => HasToWrite ? $"Gravar {TableItem.Plural(_all.Sum(i => i.Changes().Count()), "alteração", "alterações")}" : "Gravar";

    public string CardHint
    {
        get
        {
            if (!HasToWrite) return Announcement ?? ""; // the empty panel beside it says what to do
            var outside = ToWriteCount - Visible.Count(i => i.WillWrite);
            return string.Join(" ", new[] { Announcement, outside > 0 ? $"Inclui {outside} fora da lista atual." : null }.Where(t => t is not null));
        }
    }

    // ---- Panel ----

    public bool HasSelection => Selection.Count > 0;
    public bool NoSelection => !HasSelection;
    public StructureItem? Single => Selection.Count == 1 ? Selection[0] : null;
    public bool IsMany => Selection.Count > 1;
    public string PanelTitle => Single?.Title ?? $"{Selection.Count} itens selecionados";
    public string PanelCaption => Single is { } one ? (one.IsTable ? $"Tabela · {one.Facts}" : $"{one.Table} · {one.Facts}") : "Os ajustes valem para as colunas selecionadas; o formato, só para as de número ou data.";

    /// <summary>The objects listed when several are selected. Kept, so a choice does not rebuild the list on screen.</summary>
    public IReadOnlyList<StructureItem> Rows { get; private set; } = [];
    public string? MoreRowsText => Selection.Count > MaxRows ? $"e mais {Selection.Count - MaxRows}" : null;

    private IEnumerable<StructureItem> Hideable => Selection.Where(i => i.CanHide);
    private IEnumerable<StructureItem> Summarized => Selection.Where(i => i.CanStopSummarizing);
    public bool CanHideAny => Hideable.Any();
    public bool CanStopAny => Summarized.Any();
    public bool HasColumns => Selection.Any(i => !i.IsTable && !i.IsProtected);
    public bool NothingToAdjust => HasColumns && !CanHideAny && !CanStopAny;
    public string NothingToAdjustText => IsMany ? "Estas colunas já estão ocultas e não são resumidas." : Single?.Column is { IsHidden: true } ? "Esta coluna já está oculta e não é resumida." : "";

    public string HideText => IsMany ? $"Ocultar {TableItem.Plural(Hideable.Count(), "coluna", "colunas")}" : "Ocultar a coluna";
    public string StopText => IsMany ? $"Não resumir {TableItem.Plural(Summarized.Count(), "coluna", "colunas")}" : $"Não resumir (hoje: {Single?.SummaryName})";

    /// <summary>Checked, unchecked or, when only some of the selected are marked, neither.</summary>
    public bool? IsHideMarked
    {
        get => Mark(Hideable, i => i.WillHide);
        set => Choose(Hideable.ToList(), value == true, hide: true);
    }

    public bool? IsStopMarked
    {
        get => Mark(Summarized, i => i.WillStopSummarizing);
        set => Choose(Summarized.ToList(), value == true, hide: false);
    }

    private static bool? Mark(IEnumerable<StructureItem> items, Func<StructureItem, bool> marked) =>
        items.Select(marked).Distinct().ToList() switch { [] => false, [var all] => all, _ => null };

    /// <summary>What hiding the selected columns means, next to the choice.</summary>
    public string? HideNote
    {
        get
        {
            if (!CanHideAny) return null;
            if (Reports == ReportsKnown.None) return "Nenhum relatório foi lido: não dá para dizer onde ela é usada. Veja a página Não usados.";
            var used = Hideable.Count(i => i.IsInReports);
            var partly = Reports == ReportsKnown.Some ? " Um relatório da lista não pôde ser lido." : "";
            return (used == 0 ? "Não aparece nos relatórios lidos."
                : IsMany ? $"{TableItem.Plural(used, "delas aparece", "delas aparecem")} nos relatórios. Os visuais continuam iguais, mas elas somem do painel de campos."
                : "Os visuais que já a usam continuam iguais, mas ela some do painel de campos.") + partly;
        }
    }

    public bool HasPlaces => Single?.IsInReports == true;
    public string PlacesTitle => $"Onde aparece ({Single?.Places.Count ?? 0})";
    public string PlacesText => Single is not { } one ? "" : string.Join("\n", one.Places.Take(MaxPlaces)) + (one.Places.Count > MaxPlaces ? $"\ne mais {one.Places.Count - MaxPlaces}" : "");
    public bool HasLinks => Single?.Relationships.Count > 0;
    public string LinksText => string.Join("\n", Single?.Relationships ?? []);

    // ---- The shortcuts: they only mark ----

    private List<StructureItem> Unmarked(bool hide) => _all.Where(i => hide ? i is { ShouldHide: true, CanHide: true, WillHide: false } : i is { ShouldStopSummarizing: true, CanStopSummarizing: true, WillStopSummarizing: false }).ToList();

    public bool ShowsMarkHide => IsHideFilter && Reports == ReportsKnown.All && MarkHideCount > 0; // before that, the number would be wrong
    public bool ShowsMarkNoSummary => IsNoSummaryFilter && Unmarked(hide: false).Count > 0;
    public bool ShowsShortcut => ShowsMarkNoSummary || IsHideFilter && Unmarked(hide: true).Count > 0;
    private int MarkHideCount => Unmarked(hide: true).Count(i => !i.IsInReports);
    public string MarkHideText => $"Marcar {MarkHideCount} para ocultar";
    public string MarkNoSummaryText => $"Marcar {Unmarked(hide: false).Count} para não resumir";

    private const string OnlyMarks = "Só marca. Nada é gravado até você confirmar.";

    /// <summary>What only repeats the button goes in its tooltip: in a low window the list needs the line.</summary>
    public bool ShowsShortcutNote => ShowsShortcut && ShortcutNote != OnlyMarks;

    public string ShortcutNote => ShowsMarkNoSummary ? OnlyMarks
        : Reports == ReportsKnown.None ? "Para marcar várias de uma vez, é preciso ler o relatório na página Não usados. Uma a uma, você pode marcar agora."
        : Reports == ReportsKnown.Some ? "Para marcar várias de uma vez, todos os relatórios da lista precisam ser lidos. Veja a página Não usados."
        : Unmarked(hide: true).Count(i => i.IsInReports) is > 0 and var used
            ? MarkHideCount == 0 ? used == 1 ? "1 aparece em relatório: veja onde antes de decidir." : $"As {used} aparecem em relatório: decida uma a uma."
            : $"Só marca. {TableItem.Plural(used, "aparece em relatório e fica de fora", "aparecem em relatório e ficam de fora")}: decida uma a uma."
        : OnlyMarks;

    private bool CanMarkHide() => CanEdit && Reports == ReportsKnown.All && MarkHideCount > 0;

    [RelayCommand(CanExecute = nameof(CanMarkHide))]
    private void MarkHide() => Choose(Unmarked(hide: true).Where(i => !i.IsInReports).ToList(), true, hide: true);

    private bool CanMarkNoSummary() => CanEdit && Unmarked(hide: false).Count > 0;

    [RelayCommand(CanExecute = nameof(CanMarkNoSummary))]
    private void MarkNoSummary() => Choose(Unmarked(hide: false), true, hide: false);

    // ---- Choosing (drafts) ----

    private void Choose(IReadOnlyList<StructureItem> items, bool mark, bool hide)
    {
        if (IsWriting || items.Count == 0) return;
        var kept = new List<StructureItem>();
        var left = new Dictionary<string, int>(); // visible columns of each table that needs one
        var changed = 0;
        foreach (var i in items)
        {
            if ((hide ? i.WillHide : i.WillStopSummarizing) == mark) continue;
            if (!hide) SetStop(i, mark);
            else
            {
                if (mark && NeedsVisibleColumn(i.Table))
                {
                    if (!left.ContainsKey(i.Table)) left[i.Table] = VisibleColumns(i.Table);
                    if (left[i.Table] <= 1)
                    {
                        kept.Add(i);
                        continue;
                    }
                    left[i.Table]--;
                }
                SetHide(i, mark);
            }
            changed++;
        }

        var n = TableItem.Plural(changed, "coluna", "colunas");
        var what = hide ? "ocultar" : "não resumir";
        var parts = new List<string>();
        if (changed > 0) parts.Add(mark ? $"{n} para {what}." : $"{n} {(changed == 1 ? "desmarcada" : "desmarcadas")}.");
        if (kept is [var one]) parts.Add($"{one.Reference} continua visível: sem ela e sem medidas visíveis, a tabela sumiria do painel de campos.");
        else if (kept.Count > 1) parts.Add($"{kept.Count} colunas continuam visíveis, uma em cada tabela sem medidas visíveis, para as tabelas não sumirem do painel de campos.");
        Announcement = parts.Count == 0 ? null : string.Join(" ", parts);
        LeaveEmptyFilter();
        Refresh();
    }

    /// <summary>A visible table without visible measures: with no visible column either, it disappears from the field list.</summary>
    private bool NeedsVisibleColumn(string table) =>
        _byTable[table].FirstOrDefault()?.TableSnapshot is { IsHidden: false } t && !t.Measures.Any(m => !m.IsHidden);

    /// <summary>Those that stay visible after writing what is marked.</summary>
    private int VisibleColumns(string table) => _byTable[table].Count(i => i is { Column.IsHidden: false, WillHide: false });

    private void SetHide(StructureItem item, bool mark)
    {
        item.WillHide = mark;
        Edits.SetDraft(item.Table, item.Name, ModelProperty.ColumnIsHidden, item.WillHide ? ModelChange.True : null, ModelChange.False);
    }

    private void SetStop(StructureItem item, bool mark)
    {
        item.WillStopSummarizing = mark;
        Edits.SetDraft(item.Table, item.Name, ModelProperty.ColumnSummarizeBy, item.WillStopSummarizing ? ModelChange.NoSummary : null, item.Column!.SummarizeBy);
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
        LeaveEmptyFilter();
        Refresh();
    }

    [RelayCommand]
    private void KeepMine()
    {
        if (IsWriting || Single is not { IsDescriptionStale: true } item) return;
        item.KeepMine();
        // Made again over the text that is there now.
        Edits.SetDraft(item.Table, item.Name, item.DescriptionProperty, null, "");
        SaveDescription(item);
        Announcement = "O que você escreveu será gravado sobre o texto atual.";
        Refresh();
    }

    /// <summary>One key typed: keeps the draft and updates the counts. The list is not filtered again in the middle of the text.</summary>
    private void OnDescriptionChanged(StructureItem item)
    {
        SaveDescription(item);
        Announcement = null;
        foreach (var name in TypingProperties) OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void SaveDescription(StructureItem item) =>
        Edits.SetDraft(item.Table, item.Name, item.DescriptionProperty, item.DescriptionToWrite, item.CurrentDescription ?? "");

    private static readonly string[] TypingProperties =
        [nameof(DraftCount), nameof(HasDrafts), nameof(ToWriteCount), nameof(HasToWrite), nameof(ToWriteChip), nameof(CardTitle), nameof(CardHint), nameof(ApplyText)];

    // ---- Filters and selection ----

    private bool Has(StructureFilter filter) => filter switch
    {
        StructureFilter.Hide => HasHide,
        StructureFilter.NoSummary => HasNoSummary,
        StructureFilter.WithoutDescription => HasWithoutDescription,
        StructureFilter.ToWrite => HasDrafts,
        _ => true,
    };

    private StructureFilter DefaultFilter =>
        HasHide ? StructureFilter.Hide : HasNoSummary ? StructureFilter.NoSummary : HasWithoutDescription ? StructureFilter.WithoutDescription : HasDrafts ? StructureFilter.ToWrite : StructureFilter.All;

    private bool InFilter(StructureItem i) => Filter switch
    {
        StructureFilter.Hide => i.ShouldHide,
        StructureFilter.NoSummary => i.ShouldStopSummarizing,
        StructureFilter.WithoutDescription => i.NeedsDescription,
        StructureFilter.ToWrite => i.HasDraft,
        _ => true,
    };

    private bool Matches(StructureItem i, string term) => InFilter(i) && (term.Length == 0 || i.Title.ContainsText(term) || i.Table.ContainsText(term));

    partial void OnFilterChanged(StructureFilter value)
    {
        if (!IsLoading) Edits.StructureFilter = value;
        Refresh();
    }

    partial void OnSearchTextChanged(string value) => Refresh();

    private void LeaveEmptyFilter()
    {
        if (Filter == StructureFilter.ToWrite && !HasDrafts) Filter = DefaultFilter;
    }

    /// <summary>Once the user moves to another object, the ones that left the filter go.</summary>
    public void DropStaleRows()
    {
        if (Visible.All(InFilter)) return;
        LeaveEmptyFilter();
        Refresh();
    }

    /// <summary>The page reports what is selected in the list; what a filter hides leaves the selection, never the choices.</summary>
    public void SetSelection(IEnumerable<StructureItem> items)
    {
        if (_refreshing) return; // the list reports every row removed; Refresh sets the final selection once
        var before = Selection;
        Selection = _all.Intersect(items).ToList();
        foreach (var left in before.Except(Selection))
        {
            if (left is { IsEditingDescription: true, HasDescription: false }) left.CancelDescription();
            if (left is { IsChangingFormat: true, WillWriteFormat: false }) left.IsChangingFormat = false;
        }
        BuildGroups();
        Rows = IsMany ? Selection.Take(MaxRows).ToList() : [];
        OnPropertyChanged(string.Empty);
    }

    private void Refresh()
    {
        var term = SearchText.Trim();
        var target = _all.Where(i => Matches(i, term)).ToList();
        _refreshing = true;
        try { ListUpdate.Apply(Visible, target); }
        finally { _refreshing = false; }

        var keep = target.ToHashSet();
        if (Selection.Any(i => !keep.Contains(i))) SetSelection(Selection.Where(keep.Contains).ToList());
        OnPropertyChanged(string.Empty);
        OnCanWriteChanged();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        Filter = DefaultFilter;
    }

    // ---- Writing ----

    private bool CanApply() => !IsWriting && HasToWrite;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task ApplyAsync() => HasToWrite
        ? RunAsync(_all.SelectMany(i => i.Changes()).ToList(), WriteKind.Write, StructureConfirmation.ForWrite(_all, Reports))
        : Task.CompletedTask;
}
