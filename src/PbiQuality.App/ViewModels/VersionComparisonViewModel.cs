using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Versions;

namespace PbiQuality.App.ViewModels;

/// <summary>One of the two sides of a comparison.</summary>
/// <param name="Name">"28/12/2026 14:30, antes da limpeza" or "Relatório atual, …".</param>
public sealed record ComparedSide(string Name, DateTime At, int? Score, int ScoreVersion);

/// <summary>What changed between two versions: the older one is always "Antes".</summary>
public sealed partial class VersionComparisonViewModel : ObservableObject
{
    private readonly List<DifferenceItem> _all;

    /// <param name="unsaved">Changes of the open model that are not in the files; null when it could not be checked.</param>
    public VersionComparisonViewModel(VersionDiff diff, ComparedSide before, ComparedSide after, int? unsaved = 0)
    {
        ArgumentNullException.ThrowIfNull(diff);
        (Before, After) = (before, after);
        _all = diff.Differences.Select(d => new DifferenceItem(d)).ToList();
        _items = _all;
        _selected = _all.FirstOrDefault();
        NotComparedText = diff.NotCompared.Count == 0 ? null : string.Join("\n", diff.NotCompared);
        UnsavedText = unsaved == 0 ? null
            : unsaved is not { } count ? "Não foi possível conferir se o modelo aberto tem mudanças sem salvar"
            : TableItem.Plural(count, "mudança do modelo aberto ainda não foi salva e ficou de fora", "mudanças do modelo aberto ainda não foram salvas e ficaram de fora");
        UpdatedText = diff.UpdatedByRename == 0 ? null
            : $"{TableItem.Plural(diff.UpdatedByRename, "fórmula só trocou", "fórmulas só trocaram")} o nome de um objeto renomeado. O resultado é o mesmo, e por isso não {(diff.UpdatedByRename == 1 ? "aparece" : "aparecem")} na lista.";
    }

    public ComparedSide Before { get; }
    public ComparedSide After { get; }
    public string? NotComparedText { get; }
    public string? UpdatedText { get; }
    /// <summary>What is open in Power BI and not in the files that were compared.</summary>
    public string? UnsavedText { get; }

    public string ScoreText => (Before.Score, After.Score) switch
    {
        (int b, int a) when Before.ScoreVersion == After.ScoreVersion => b == a ? $"Nota {a} nas duas" : $"Nota {b} → {a}",
        (int, int) => "As notas não se comparam: o cálculo mudou entre as versões do PbiQuality.",
        (int b, null) => $"Nota {b} antes; sem nota depois",
        (null, int a) => $"Sem nota antes; nota {a} depois",
        _ => "Nenhuma das duas tem nota",
    };

    public bool HasDifferences => _all.Count > 0;
    public string SameTitle => "Nada mudou entre as duas versões";
    public string SameText => NotComparedText is null ? "O modelo, as consultas e as páginas estão iguais no que a ferramenta lê."
        : "No que pôde ser comparado, está tudo igual. Veja acima o que ficou de fora.";

    /// <summary>"12 mudanças: 3 podem mudar números, 1 pode quebrar visuais".</summary>
    public string Summary
    {
        get
        {
            var (numbers, visuals) = (_all.Count(i => i.Impact == ChangeImpact.Numbers), _all.Count(i => i.Impact == ChangeImpact.Visuals));
            var parts = new List<string>();
            if (numbers > 0) parts.Add(TableItem.Plural(numbers, "pode mudar números", "podem mudar números"));
            if (visuals > 0) parts.Add(TableItem.Plural(visuals, "pode quebrar visuais", "podem quebrar visuais"));
            return TableItem.Plural(_all.Count, "mudança", "mudanças") + (parts.Count == 0 ? "" : ": " + string.Join(", ", parts));
        }
    }

    // ---- Filters ----

    [ObservableProperty] private string _searchText = "";
    partial void OnSearchTextChanged(string value) => Apply();

    /// <summary>Null is everything. "Só formatação" counts as changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAll), nameof(IsNew), nameof(IsChanged), nameof(IsRemoved), nameof(IsRenamed))]
    private ChangeKind? _filter;
    partial void OnFilterChanged(ChangeKind? value) => Apply();

    public bool IsAll { get => Filter is null; set { if (value) Filter = null; } }
    public bool IsNew { get => Filter == ChangeKind.New; set { if (value) Filter = ChangeKind.New; } }
    public bool IsChanged { get => Filter == ChangeKind.Changed; set { if (value) Filter = ChangeKind.Changed; } }
    public bool IsRemoved { get => Filter == ChangeKind.Removed; set { if (value) Filter = ChangeKind.Removed; } }
    public bool IsRenamed { get => Filter == ChangeKind.Renamed; set { if (value) Filter = ChangeKind.Renamed; } }

    public string AllChip => $"Tudo {_all.Count}";
    public string NewChip => $"Novos {Count(ChangeKind.New)}";
    public string ChangedChip => $"Alterados {Count(ChangeKind.Changed)}";
    public string RemovedChip => $"Removidos {Count(ChangeKind.Removed)}";
    public string RenamedChip => $"Renomeados {Count(ChangeKind.Renamed)}";
    public bool HasNew => Count(ChangeKind.New) > 0;
    public bool HasChanged => Count(ChangeKind.Changed) > 0;
    public bool HasRemoved => Count(ChangeKind.Removed) > 0;
    public bool HasRenamed => Count(ChangeKind.Renamed) > 0;

    private int Count(ChangeKind kind) => _all.Count(i => Is(i, kind));
    private static bool Is(DifferenceItem item, ChangeKind kind) => item.Kind == kind || (kind == ChangeKind.Changed && item.Kind == ChangeKind.FormattingOnly);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private IReadOnlyList<DifferenceItem> _items;

    [ObservableProperty] private DifferenceItem? _selected;
    public bool IsEmpty => HasDifferences && Items.Count == 0;

    private void Apply()
    {
        var kept = Selected;
        var term = SearchText.Trim();
        Items = _all.Where(i => (Filter is not { } kind || Is(i, kind)) && (term.Length == 0 || i.Matches(term))).ToList();
        Selected = kept is not null && Items.Contains(kept) ? kept : Items.FirstOrDefault();
    }

    [RelayCommand]
    private void ClearFilters() => (SearchText, Filter) = ("", null);
}
