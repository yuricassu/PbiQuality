using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

public enum QueryFilter { All, WithWarning, Tables, Unloaded, Parameters, Functions }

/// <summary>A line of the detail. Not a plain text: equal texts of two queries would be the same item for a screen reader (see <see cref="MeasureRuleItem"/>).</summary>
public sealed class QueryLine(string text)
{
    public string Text => text;
    public override string ToString() => text;
}

/// <summary>One query of Power Query, as the page shows it: what it reads and what is wrong, never what is written in it.</summary>
public sealed partial class QueryItem(QueryFacts facts, IReadOnlyList<string> usedBy) : ObservableObject
{
    internal const string NoGroup = "Outras consultas";

    public QueryFacts Facts => facts;
    public string Name => facts.Name;

    /// <summary>Folder in the Power Query editor; folders inside folders come with "\".</summary>
    public string Group => string.IsNullOrWhiteSpace(facts.Group) ? NoGroup : facts.Group.Replace("\\", " › ", StringComparison.Ordinal);

    public string Kind => facts.Kind switch
    {
        QueryKind.Table => "Tabela",
        QueryKind.Parameter => "Parâmetro",
        QueryKind.Function => "Função",
        _ => "Sem carga",
    };

    public SymbolRegular Icon => facts.Kind switch
    {
        QueryKind.Table => SymbolRegular.Table24,
        QueryKind.Parameter => SymbolRegular.Options24,
        QueryKind.Function => SymbolRegular.MathFormula24,
        _ => SymbolRegular.Flow20,
    };

    public string Sources => facts.Sources.Count > 0 ? string.Join(", ", facts.Sources.Select(Labels.QuerySource)) : "";

    /// <summary>"Tabela · Excel · 2 avisos".</summary>
    public string Summary => string.Join(" · ", new[] { Kind, Sources, facts.IsReadable ? "" : "não foi possível ler", Findings.Count == 0 ? "" : TableItem.Plural(Findings.Count, "aviso", "avisos") }.Where(s => s.Length > 0));

    /// <summary>"Carrega uma tabela · Importação".</summary>
    public string Subtitle => facts.Kind switch
    {
        QueryKind.Table => $"Carrega a tabela de mesmo nome · {Display.StorageMode(facts.Mode ?? "Import")}",
        QueryKind.Parameter => "Parâmetro: um valor que outras consultas usam",
        QueryKind.Function => "Função: um cálculo que outras consultas chamam",
        _ => "Sem carga: não vira tabela no modelo",
    };

    public string SourcesText => !facts.IsReadable ? "Não foi possível ler esta consulta." : Sources.Length > 0 ? Sources
        : facts.Kind == QueryKind.Parameter ? "Nenhuma: um parâmetro só guarda um valor."
        : facts.Kind == QueryKind.Function && facts.Uses.Count == 0 ? "Nenhuma: a função trabalha com o que outra consulta passa para ela."
        : facts.Uses.Count > 0 ? "Nenhuma direta: os dados vêm das consultas que ela usa." : "Nenhuma origem conhecida.";

    /// <summary>A step whose name would show a folder or address has only its number.</summary>
    public IReadOnlyList<QueryLine> Steps { get; } = facts.Steps.Select(s => new QueryLine($"{s.Number}. {s.Name ?? "etapa com caminho ou endereço no nome"}")).ToList();
    public string StepsHeader => $"Etapas ({Steps.Count})";
    public bool HasSteps => Steps.Count > 0;

    public IReadOnlyList<QueryLine> Uses { get; } = facts.Uses.Select(u => new QueryLine(u)).ToList();
    public IReadOnlyList<QueryLine> UsedBy { get; } = usedBy.Select(u => new QueryLine(u)).ToList();
    public string? UsesNote => !facts.IsReadable ? "Não dá para saber: a consulta não pôde ser lida."
        : facts.MayUseAny ? "Pode usar qualquer outra: ela monta o nome da consulta na hora." : Uses.Count == 0 ? "Nenhuma outra consulta." : null;
    public string? UsedByNote => facts.IsUsedByTables ? "Tabelas do modelo (Direct Lake)." : UsedBy.Count > 0 ? null
        : facts.Kind == QueryKind.Table ? "Nenhuma outra consulta. Ela carrega a própria tabela." : "Nenhuma outra consulta.";

    public bool IsUnreadable => !facts.IsReadable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(AccessibleName), nameof(HasFindings), nameof(NoFindingsText))]
    private IReadOnlyList<MeasureRuleItem> _findings = [];

    public bool HasFindings => Findings.Count > 0;
    public string? NoFindingsText => HasFindings ? null
        : facts.IsReadable ? "Nenhum aviso nesta consulta." : "Os problemas desta consulta não foram verificados: o texto dela não pôde ser entendido.";

    /// <summary>With the folder: Narrator does not read the header of the group on the way through the rows.</summary>
    public string AccessibleName => $"{Name}, {Summary.Replace(" · ", ", ", StringComparison.Ordinal)}, {(Group == NoGroup ? "sem pasta" : $"pasta {Group}")}";

    public bool Matches(string term) => Name.ContainsText(term) || Sources.ContainsText(term) || Group.ContainsText(term)
        || facts.Steps.Any(s => s.Name?.ContainsText(term) == true);

    public override string ToString() => AccessibleName;
}

/// <summary>The page "Power Query": every query, where it gets its data from, what depends on what and its warnings.</summary>
public sealed partial class QueriesViewModel : ObservableObject
{
    private readonly IReadOnlyList<QueryItem> _all;

    public QueriesViewModel(ModelSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var queries = snapshot.Queries ?? [];
        var usedBy = queries.SelectMany(q => q.Uses.Select(u => (Used: u, By: q.Name)))
            .GroupBy(u => u.Used, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(u => u.By).ToList(), StringComparer.Ordinal);
        _all = queries.Select(q => new QueryItem(q, usedBy.GetValueOrDefault(q.Name, [])))
            .OrderBy(q => q.Group == QueryItem.NoGroup).ThenBy(q => q.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(q => q.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        EmptyTitle = snapshot.Queries is null ? "Não foi possível ler as consultas" : "Nenhuma consulta do Power Query";
        EmptyText = snapshot.Queries is null ? "As regras do Power Query não foram avaliadas. Use Ler de novo para tentar outra vez."
            : snapshot.Tables.Any(t => t.Kind != TableKind.AutoDate) ? "As tabelas deste modelo não vêm do Power Query: foram criadas em DAX ou pelo próprio Power BI."
            : "Este modelo não tem tabelas.";
        Summary = QuerySummary.From(snapshot);
        Apply();
        SelectedQuery = Queries.FirstOrDefault();
    }

    private QuerySummary? Summary { get; }
    public string? UnreadableText => Summary?.UnreadableText;

    public bool HasQueries => _all.Count > 0;
    public string EmptyTitle { get; }
    public string EmptyText { get; }

    /// <summary>What the filters let through, in the order of the groups.</summary>
    public ObservableCollection<QueryItem> Queries { get; } = [];
    public bool IsEmpty => HasQueries && Queries.Count == 0;

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private QueryFilter _filter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private QueryItem? _selectedQuery;

    public bool HasSelection => SelectedQuery is not null;

    private int Count(QueryFilter filter) => _all.Count(q => Passes(q, filter));
    private static bool Passes(QueryItem q, QueryFilter filter) => filter switch
    {
        QueryFilter.WithWarning => q.HasFindings,
        QueryFilter.Tables => q.Facts.Kind == QueryKind.Table,
        QueryFilter.Unloaded => q.Facts.Kind == QueryKind.Unloaded,
        QueryFilter.Parameters => q.Facts.Kind == QueryKind.Parameter,
        QueryFilter.Functions => q.Facts.Kind == QueryKind.Function,
        _ => true,
    };

    public string AllChip => $"Todas {_all.Count}";
    public string WarningChip => $"Com aviso {Count(QueryFilter.WithWarning)}";
    public string TablesChip => $"Tabelas {Count(QueryFilter.Tables)}";
    public string UnloadedChip => $"Sem carga {Count(QueryFilter.Unloaded)}";
    public string ParametersChip => $"Parâmetros {Count(QueryFilter.Parameters)}";
    public string FunctionsChip => $"Funções {Count(QueryFilter.Functions)}";
    public bool HasWarnings => Count(QueryFilter.WithWarning) > 0;
    public bool HasTables => Count(QueryFilter.Tables) > 0;
    public bool HasUnloaded => Count(QueryFilter.Unloaded) > 0;
    public bool HasParameters => Count(QueryFilter.Parameters) > 0;
    public bool HasFunctions => Count(QueryFilter.Functions) > 0;

    public bool IsAllFilter { get => Filter == QueryFilter.All; set => Choose(value, QueryFilter.All); }
    public bool IsWarningFilter { get => Filter == QueryFilter.WithWarning; set => Choose(value, QueryFilter.WithWarning); }
    public bool IsTablesFilter { get => Filter == QueryFilter.Tables; set => Choose(value, QueryFilter.Tables); }
    public bool IsUnloadedFilter { get => Filter == QueryFilter.Unloaded; set => Choose(value, QueryFilter.Unloaded); }
    public bool IsParametersFilter { get => Filter == QueryFilter.Parameters; set => Choose(value, QueryFilter.Parameters); }
    public bool IsFunctionsFilter { get => Filter == QueryFilter.Functions; set => Choose(value, QueryFilter.Functions); }

    /// <summary>Of a group of chips, only the one turned on says so; the others only turn off.</summary>
    private void Choose(bool on, QueryFilter filter)
    {
        if (on) Filter = filter;
    }

    partial void OnSearchTextChanged(string value) => Apply();

    partial void OnFilterChanged(QueryFilter value)
    {
        foreach (var name in new[] { nameof(IsAllFilter), nameof(IsWarningFilter), nameof(IsTablesFilter), nameof(IsUnloadedFilter), nameof(IsParametersFilter), nameof(IsFunctionsFilter) })
            OnPropertyChanged(name);
        Apply();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        Filter = QueryFilter.All;
    }

    /// <summary>Opens a query by name: a link of "Usa" and "Usada por", or a finding of the rules page.</summary>
    [RelayCommand]
    public void Show(string? name)
    {
        if (_all.FirstOrDefault(q => q.Name == name) is not { } query) return;
        if (!Queries.Contains(query)) ClearFilters();
        SelectedQuery = query;
        _isFocusPending = true;
        Shown?.Invoke();
    }

    private bool _isFocusPending;

    /// <summary>A link chose the query: it left the screen, and the keyboard goes to the query it opened.</summary>
    public event Action? Shown;

    /// <summary>Whether a link chose the query and the focus did not go there yet. Says so once.</summary>
    public bool TakeFocus() => _isFocusPending && !(_isFocusPending = false);

    /// <summary>The warnings of each query, without what the user ignored.</summary>
    public void ApplyFindings(IReadOnlyList<RuleSummary> summaries)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        var byQuery = summaries.SelectMany(s => s.Findings.Where(f => f.Target?.ObjectType == ObjectTypes.Query).Select(f => (Rule: s.Rule, Finding: f)))
            .ToLookup(f => f.Finding.Target!.Name, StringComparer.Ordinal);
        foreach (var query in _all)
            query.Findings = byQuery[query.Name].Select(f =>
            {
                var group = RulesViewModel.GroupOf(f.Rule);
                return new MeasureRuleItem(f.Rule.Id, f.Rule.Singular, f.Rule.Id == "PQ005" ? "" : Sentence(f.Finding.Detail), RulesViewModel.IconOf(group), RulesViewModel.SeverityOf(group), RulesViewModel.Label(group));
            }).ToList();
        OnPropertyChanged(nameof(WarningChip));
        OnPropertyChanged(nameof(HasWarnings));
        if (Filter != QueryFilter.WithWarning) return;
        // The last warning is gone (ignored, for example): a filter that is off would leave the list empty for no reason.
        if (HasWarnings) Apply();
        else Filter = QueryFilter.All;
    }

    private static string Sentence(string detail) => detail.Length == 0 ? detail : char.ToUpper(detail[0], System.Globalization.CultureInfo.CurrentCulture) + detail[1..];

    private void Apply()
    {
        var term = SearchText.Trim();
        var selected = SelectedQuery;
        ListUpdate.Apply(Queries, _all.Where(q => Passes(q, Filter) && (term.Length == 0 || q.Matches(term))).ToList());
        SelectedQuery = selected is not null && Queries.Contains(selected) ? selected : Queries.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
    }
}
