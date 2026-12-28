using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>Findings that open: a group of measures (the DAX they share and where each one is used) and a page (its visuals).</summary>
public sealed partial class RulesViewModel
{
    /// <summary>The group on display: the one selected, or the only one there is.</summary>
    public FindingRow? OpenGroup => SelectedRule?.HasGroups == true ? OpenRow : null;

    /// <summary>The page whose visuals are on display.</summary>
    public FindingRow? OpenPage => SelectedRule?.HasPages == true ? OpenRow : null;

    private FindingRow? OpenRow => _selection.Count == 1 ? _selection[0]
        : _selection.Count == 0 && SelectedObjects.Count == 1 ? SelectedObjects[0] : null;

    /// <summary>The query that "Ver em Power Query" opens.</summary>
    public string? QueryToShow => SelectedRule?.HasQueries == true ? (_selection.Count > 0 ? _selection[0] : SelectedObjects.FirstOrDefault() ?? SelectedRule.Objects[0]).Finding.Target?.Name : null;

    /// <summary>What a row of the list opens, while none is on display.</summary>
    public string? OpenHint => OpenRow is not null || SelectedObjects.Count == 0 ? null
        : SelectedRule?.HasGroups == true ? "Selecione um grupo para ver o DAX e onde cada medida aparece."
        : SelectedRule?.HasPages == true ? "Selecione uma página para ver os visuais dela." : null;

    [RelayCommand]
    private void CopyGroupDax()
    {
        if (OpenGroup?.Finding.Dax is { } dax) Copy(dax, "DAX copiado.");
    }

    /// <summary>The measures in use first, then by name.</summary>
    private IReadOnlyList<GroupMember> MembersOf(Finding finding, UsageAnalysis? usage)
    {
        if (finding.Dax is null) return [];
        return (finding.Members ?? []).Select(member =>
        {
            var measure = _baseContext.Index.FindMeasure(member[1..^1]);
            var use = measure is null ? null : usage?.Find(ObjectTypes.Measure, measure.Table, measure.Name);
            return new GroupMember(member, measure?.Table ?? "", use is null ? null : UseText(use, usage!.IsComplete), use?.Locations.Count ?? 0, use?.ReferencedBy.Count ?? 0);
        }).OrderByDescending(m => m.Places).ThenByDescending(m => m.Users).ToList(); // the one to keep comes first
    }

    private static string UseText(ObjectUsage use, bool isComplete)
    {
        var places = use.Locations.Count;
        var users = use.ReferencedBy.Count;
        return (places, users) switch
        {
            (0, 0) => isComplete ? "não aparece nos relatórios lidos" : "não aparece nos relatórios que puderam ser lidos",
            (0, _) => $"usada por {TableItem.Plural(users, "outro cálculo", "outros cálculos")}",
            (_, 0) => $"aparece em {TableItem.Plural(places, "lugar dos relatórios", "lugares dos relatórios")}",
            _ => $"aparece em {TableItem.Plural(places, "lugar dos relatórios", "lugares dos relatórios")} e é usada por {TableItem.Plural(users, "outro cálculo", "outros cálculos")}",
        };
    }
}
