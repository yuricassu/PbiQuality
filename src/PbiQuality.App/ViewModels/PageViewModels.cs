using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

public sealed partial class TablesViewModel : ObservableObject
{
    private readonly IReadOnlyList<TableItem> _all;

    public TablesViewModel(ModelSnapshot snapshot)
    {
        _all = snapshot.Tables.Select(t => new TableItem(t)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        AutoDateCount = _all.Count(t => t.KindValue == TableKind.AutoDate);
        Apply();
        SelectedTable = Tables.FirstOrDefault();
    }

    public ObservableCollection<TableItem> Tables { get; } = [];

    /// <summary>The sizes are known: the pages show them.</summary>
    [ObservableProperty] private bool _hasSizes;

    public void ApplySizes(ModelSizes sizes)
    {
        foreach (var table in _all) table.ApplySizes(sizes);
        HasSizes = true;
    }

    public int AutoDateCount { get; }
    public bool HasAutoDate => AutoDateCount > 0;
    public bool IsEmpty => Tables.Count == 0;

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _showAutoDate;
    [ObservableProperty] private TableItem? _selectedTable;

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnShowAutoDateChanged(bool value) => Apply();

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    private void Apply()
    {
        var term = SearchText.Trim();
        var selected = SelectedTable;
        Tables.Clear();
        foreach (var t in _all.Where(t => (ShowAutoDate || t.KindValue != TableKind.AutoDate) && (term.Length == 0 || t.Matches(term))))
            Tables.Add(t);
        SelectedTable = selected is not null && Tables.Contains(selected) ? selected : Tables.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
    }
}

public sealed partial class MeasuresViewModel : ObservableObject
{
    private readonly IReadOnlyList<MeasureItem> _all;
    private readonly Action<string> _copy;

    public MeasuresViewModel(ModelSnapshot snapshot, Action<string> copyToClipboard)
    {
        _copy = copyToClipboard;
        _all = snapshot.Tables.Where(t => t.Kind != TableKind.AutoDate)
            .SelectMany(t => t.Measures)
            .Select(m => new MeasureItem(m))
            .OrderBy(m => m.Table, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        TotalCount = _all.Count;
        ErrorCount = _all.Count(m => m.HasError);
        Apply();
        SelectedMeasure = Measures.FirstOrDefault();
    }

    public ObservableCollection<MeasureItem> Measures { get; } = [];
    public int TotalCount { get; }
    public int ErrorCount { get; }
    public bool HasMeasures => TotalCount > 0;
    public bool NoResults => HasMeasures && Measures.Count == 0;
    public string CountText => Measures.Count == TotalCount
        ? TableItem.Plural(TotalCount, "medida", "medidas")
        : $"{Measures.Count} de {TotalCount} medidas";

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _onlyErrors;
    [ObservableProperty] private bool _onlyHidden;
    [ObservableProperty] private bool _onlyWithoutDescription;
    [ObservableProperty] private bool _onlyWithoutFormat;
    [ObservableProperty] private MeasureItem? _selectedMeasure;
    [ObservableProperty] private string? _copiedMessage;

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnOnlyErrorsChanged(bool value) => Apply();
    partial void OnOnlyHiddenChanged(bool value) => Apply();
    partial void OnOnlyWithoutDescriptionChanged(bool value) => Apply();
    partial void OnOnlyWithoutFormatChanged(bool value) => Apply();
    partial void OnSelectedMeasureChanged(MeasureItem? value)
    {
        CopiedMessage = null;
        OnPropertyChanged(nameof(SelectedUsedBy));
        OnPropertyChanged(nameof(SelectedReportUse));
        OnPropertyChanged(nameof(SelectedUsageReason));
        OnPropertyChanged(nameof(SelectedFindings));
        OnPropertyChanged(nameof(HasSelectedFindings));
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = "";
        OnlyErrors = OnlyHidden = OnlyWithoutDescription = OnlyWithoutFormat = false;
    }

    [RelayCommand]
    private void CopyDax(MeasureItem? measure)
    {
        measure ??= SelectedMeasure;
        if (measure is null) return;
        try
        {
            _copy($"{measure.Name} =\n{measure.Expression}");
            CopiedMessage = "DAX copiado.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // The clipboard is busy (another app holds it).
            CopiedMessage = "Não foi possível copiar. Tente de novo.";
        }
    }

    /// <summary>Measures whose DAX mentions the selected one: a quick "who uses this" by text search.</summary>
    public IReadOnlyList<MeasureItem> UsedBy(MeasureItem measure) =>
        _all.Where(m => m != measure && m.Expression.Contains(measure.Reference, StringComparison.OrdinalIgnoreCase)).ToList();

    public IReadOnlyList<MeasureItem> SelectedUsedBy => SelectedMeasure is null ? [] : UsedBy(SelectedMeasure);

    private UsageAnalysis? _usage;

    /// <summary>Receives the report analysis (null while unknown) to show where each measure is used.</summary>
    public void ApplyUsage(UsageAnalysis? usage)
    {
        _usage = usage;
        OnPropertyChanged(nameof(HasReportUsage));
        OnPropertyChanged(nameof(SelectedReportUse));
        OnPropertyChanged(nameof(SelectedUsageReason));
    }

    public bool HasReportUsage => _usage is not null;

    private ObjectUsage? SelectedUsage =>
        _usage is null || SelectedMeasure is null ? null : _usage.Find(ObjectTypes.Measure, SelectedMeasure.Table, SelectedMeasure.Name);

    /// <summary>"Página › Visual" lines where the selected measure appears.</summary>
    public IReadOnlyList<string> SelectedReportUse =>
        SelectedUsage?.Locations.Select(l => l.Describe()).Distinct().ToList() ?? [];

    /// <summary>Status in words when the measure is not in any visual (e.g. "Usado por [Total].").</summary>
    public string? SelectedUsageReason =>
        SelectedUsage is { } u && u.Status != UsageStatus.InReport ? u.Reason : null;

    private Dictionary<string, List<MeasureRuleItem>> _findings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Receives the rule results to show the rules each measure breaks.</summary>
    public void ApplyFindings(IReadOnlyList<Analysis.Rules.RuleSummary> summaries)
    {
        _findings = new Dictionary<string, List<MeasureRuleItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in summaries)
        {
            // Same detail on every object ("Formato não definido.") only repeats the title: leave it out.
            // Not in DOC001 when there is a description: the detail says what is wrong with it.
            var shared = s.Findings.Count > 1 && s.Findings.Select(f => f.Detail).Distinct().Count() == 1
                && (s.Rule.Id != "DOC001" || s.Findings[0].Detail == DescriptionText.Missing);
            foreach (var f in s.Findings.Where(f => f.Target?.ObjectType == ObjectTypes.Measure))
            {
                if (!_findings.TryGetValue(f.Target!.Name, out var list)) _findings[f.Target.Name] = list = [];
                var group = RulesViewModel.GroupOf(s.Rule);
                list.Add(new MeasureRuleItem(s.Rule.Id, s.Rule.Singular, shared ? "" : f.Detail, RulesViewModel.IconOf(group), RulesViewModel.SeverityOf(group), RulesViewModel.Label(group)));
            }
        }
        OnPropertyChanged(nameof(SelectedFindings));
        OnPropertyChanged(nameof(HasSelectedFindings));
    }

    /// <summary>Rules the selected measure breaks.</summary>
    public bool HasSelectedFindings => SelectedFindings.Count > 0;

    public IReadOnlyList<MeasureRuleItem> SelectedFindings =>
        SelectedMeasure is not null && _findings.TryGetValue(SelectedMeasure.Name, out var list) ? list : [];

    private void Apply()
    {
        var term = SearchText.Trim();
        var selected = SelectedMeasure;
        Measures.Clear();
        foreach (var m in _all.Where(m =>
                     (term.Length == 0 || m.Matches(term))
                     && (!OnlyErrors || m.HasError)
                     && (!OnlyHidden || m.IsHidden)
                     && (!OnlyWithoutDescription || !m.HasDescription)
                     && (!OnlyWithoutFormat || m.Format.Length == 0)))
            Measures.Add(m);
        SelectedMeasure = selected is not null && Measures.Contains(selected) ? selected : Measures.FirstOrDefault();
        OnPropertyChanged(nameof(NoResults));
        OnPropertyChanged(nameof(CountText));
    }
}

public sealed class RelationshipsViewModel(ModelSnapshot snapshot)
{
    public IReadOnlyList<RelationshipItem> Relationships { get; } =
        Analysis.Overview.SnapshotExtensions.UserRelationships(snapshot)
            .Select(r => new RelationshipItem(r))
            .OrderBy(r => r.From, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public bool IsEmpty => Relationships.Count == 0;
}

public sealed class SecurityViewModel(ModelSnapshot snapshot)
{
    public IReadOnlyList<RoleItem> Roles { get; } = snapshot.Roles.Select(r => new RoleItem(r)).ToList();
    public bool IsEmpty => Roles.Count == 0;
}
