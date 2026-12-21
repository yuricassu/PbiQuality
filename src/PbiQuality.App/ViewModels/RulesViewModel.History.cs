using CommunityToolkit.Mvvm.ComponentModel;
using PbiQuality.Analysis.History;
using PbiQuality.Analysis.Rules;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>A finding of the earlier reading that is no longer there.</summary>
public sealed class ResolvedRow(FindingKey key, bool wasRemoved)
{
    public string Name => PbiQuality.Analysis.Overview.Observations.Display(key.Target);
    public string RuleTitle => $"{key.RuleId} · {RuleCatalog.All.FirstOrDefault(r => r.Info.Id == key.RuleId)?.Info.Singular ?? "regra que não existe mais"}";
    public string StateText => wasRemoved ? "Objeto removido do modelo" : "Resolvido";
    public string AccessibleName => $"{Name}, {RuleTitle}. {StateText}";
    public override string ToString() => AccessibleName;
}

/// <summary>What is new and what was resolved since the earlier reading of the file.</summary>
public sealed partial class RulesViewModel
{
    private const int NotComparedNames = 3;
    private HashSet<(string Rule, ObjectRef Target)> _new = [];

    /// <summary>The comparison with the earlier reading; null while there is none.</summary>
    public ReadingComparison? Comparison { get; private set; }

    [ObservableProperty] private bool _onlyNew;
    [ObservableProperty] private bool _isResolvedExpanded;
    [ObservableProperty] private IReadOnlyList<ResolvedRow> _resolvedRows = [];

    /// <summary>"3 achados resolvidos e 1 de objeto removido desde 12/12/2026".</summary>
    [ObservableProperty] private string _resolvedHeader = "";

    /// <summary>"2 regras não foram comparadas com a leitura de 12/12/2026: DAX001 e DOC002."; null when all of them were.</summary>
    [ObservableProperty] private string? _notComparedText;

    public bool HasComparison => Comparison is not null;
    public bool HasResolved => ResolvedRows.Count > 0;
    public int NewCount => _all.Sum(r => r.NewCount);
    public bool HasNew => NewCount > 0;
    public string NewChip => $"Novos ({NewCount})";
    public string NewChipName => HasNew ? $"Filtrar: {TableItem.Plural(NewCount, "achado novo", "achados novos")} desde {_since}" : $"Nenhum achado novo desde {_since}";

    private string _since = "";

    /// <summary>"Objetos afetados (6)", or "Objetos novos (2 de 6)" with the filter on.</summary>
    public string ObjectsHeader => SelectedRule is not { } rule ? ""
        : OnlyNew ? $"Objetos novos ({rule.NewCount} de {rule.Count})" : $"Objetos afetados ({rule.Count})";

    /// <summary>What a screen reader calls the list of objects.</summary>
    public string ObjectListName => OnlyNew ? "Objetos novos" : "Objetos afetados";

    /// <summary>The page should show the list of what was resolved; true until it does, because the page may not be open yet.</summary>
    public bool IsResolvedRequested { get; private set; }

    /// <inheritdoc cref="IsResolvedRequested"/>
    public event Action? ResolvedListRequested;

    /// <summary>The page answered <see cref="ResolvedListRequested"/>.</summary>
    public void ResolvedListShown() => IsResolvedRequested = false;

    /// <summary>"Ver o que mudou": the new findings when there are any, otherwise what was resolved.</summary>
    public void ShowChanges()
    {
        ClearFilters();
        OnlyNew = HasNew;
        IsResolvedExpanded = HasResolved;
        if (HasNew || !HasResolved) return;
        IsResolvedRequested = true;
        ResolvedListRequested?.Invoke();
    }

    /// <summary>Marks what is new in the results on screen. Null takes the marks away.</summary>
    public void ApplyComparison(ReadingComparison? comparison, DateTime now)
    {
        Comparison = comparison;
        _new = comparison?.New.Select(k => (k.RuleId, k.Target)).ToHashSet() ?? [];
        _since = comparison is null ? "" : HistoryLine.DateText(comparison.Previous.ReadAt, now);
        ResolvedRows = comparison is null ? []
            : [.. comparison.Resolved.Select(k => new ResolvedRow(k, false)), .. comparison.Removed.Select(k => new ResolvedRow(k, true))];
        ResolvedHeader = comparison is null ? "" : (comparison.Resolved.Count, comparison.Removed.Count) switch
        {
            (0, 0) => "",
            (0, var removed) => TableItem.Plural(removed, "achado de objeto removido", "achados de objetos removidos"),
            (var resolved, 0) => TableItem.Plural(resolved, "achado resolvido", "achados resolvidos"),
            var (resolved, removed) => $"{TableItem.Plural(resolved, "achado resolvido", "achados resolvidos")} e {TableItem.Plural(removed, "de objeto removido", "de objetos removidos")}",
        };
        if (HasResolved) ResolvedHeader += $" desde {_since}";
        NotComparedText = comparison is not { NotCompared: { Count: > 0 } rules } ? null
            : $"{TableItem.Plural(rules.Count, "regra não foi comparada", "regras não foram comparadas")} com a leitura de {_since}: "
              + string.Join(", ", rules.Take(NotComparedNames)) + (rules.Count > NotComparedNames ? $" e mais {rules.Count - NotComparedNames}" : "") + ".";
        MarkNew();
        OnPropertyChanged(nameof(HasComparison));
        OnPropertyChanged(nameof(HasResolved));

        if (!OnlyNew) return;
        KeepSelection(() =>
        {
            if (HasNew) Apply();
            else OnlyNew = false;
            ApplyObjectSearch(); // other objects may be the new ones
        });
    }

    private void MarkNew()
    {
        foreach (var rule in _all) rule.MarkNew(_new);
        foreach (var name in new[] { nameof(NewCount), nameof(HasNew), nameof(NewChip), nameof(NewChipName), nameof(ObjectsHeader) }) OnPropertyChanged(name);
    }

    partial void OnOnlyNewChanged(bool value)
    {
        Apply();
        ApplyObjectSearch(); // the rule may stay selected with fewer objects
        OnPropertyChanged(nameof(ObjectsHeader));
        OnPropertyChanged(nameof(ObjectListName));
    }
}
