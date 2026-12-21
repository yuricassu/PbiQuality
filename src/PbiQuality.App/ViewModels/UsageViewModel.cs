using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

public enum UsageState
{
    Loading,
    /// <summary>The report file is unknown: nothing is listed, to avoid false "unused" results.</summary>
    NotFound,
    Error,
    Ready,
}

public enum UnusedOrder { Table, Name, Type, Status }

/// <summary>An option of "Ordenar por".</summary>
public sealed record UnusedOrderOption(UnusedOrder Order, string Label)
{
    public override string ToString() => Label; // what a screen reader says
}

/// <summary>One unused table, column or measure in the list.</summary>
/// <param name="ignoredReason">Why the user accepted it on the rules page, or null.</param>
public sealed class UnusedItem(ObjectUsage usage, string? ignoredReason = null)
{
    public bool IsIgnored => ignoredReason is not null;

    /// <summary>"Ignorado: usado em outro relatório".</summary>
    public string? IgnoredText => IsIgnored ? $"Ignorado: {ignoredReason}" : null;

    /// <summary>What fits in the column of the list.</summary>
    public string ShortStatus => IsIgnored ? "Ignorado" : StatusText;
    public int TypeRank => usage.Object.ObjectType switch { ObjectTypes.Table => 0, ObjectTypes.Column => 1, _ => 2 };
    public int StatusRank => IsIgnored ? 2 : IsChain ? 1 : 0;

    public ObjectUsage Usage => usage;
    public string Type => usage.Object.ObjectType switch
    {
        ObjectTypes.Table => "Tabela",
        ObjectTypes.Column => "Coluna",
        _ => "Medida",
    };
    public string Name => usage.Object.Name;
    public string Table => usage.Object.Table ?? usage.Object.Name;

    /// <summary>The line under the name; empty for a table, whose name is already there.</summary>
    public string TableLine => usage.Object.Table ?? "";
    public string Reference => UsageAnalyzer.Describe(usage.Object);
    public string Reason => usage.Reason;
    public bool IsHidden => usage.IsHidden;
    public bool IsChain => usage.Status == UsageStatus.UnusedChain;
    public string StatusText => IgnoredText is not null ? IgnoredText : IsChain ? "Em cadeia" : "Sem uso";

    public override string ToString() => $"{Name}, {Type}{(TableLine.Length == 0 ? "" : $" da tabela {TableLine}")}, {StatusText}{(IsHidden ? ", oculta" : "")}";

    /// <summary>The unused objects that still refer to this one, e.g. "[Margem antiga]".</summary>
    public IReadOnlyList<string> ReferencedBy { get; } = usage.ReferencedBy.Select(r => UsageAnalyzer.Describe(r)).ToList();

    public bool Matches(string term) =>
        Name.ContainsText(term) || Table.ContainsText(term);
}

/// <summary>Reads the report's visuals and lists what the report does not use.</summary>
public sealed partial class UsageViewModel : ObservableObject
{
    private readonly ModelSnapshot _snapshot;
    private readonly IReportService _reports;
    private readonly IUserFiles _files;
    private readonly Action<string> _copy;
    private IReadOnlyList<UnusedItem> _all = [];
    private int _loadVersion;
    private Dictionary<ObjectRef, string> _ignored = [];

    public UsageViewModel(ModelSnapshot snapshot, IReportService reports, IUserFiles files, Action<string> copyToClipboard)
    {
        _snapshot = snapshot;
        _reports = reports;
        _files = files;
        _copy = copyToClipboard;
    }

    /// <summary>Raised when an analysis is ready (or cleared), so other pages can show where objects are used.</summary>
    public event Action<UsageAnalysis?>? AnalysisChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(IsNotFound), nameof(IsError), nameof(IsReady), nameof(ProblemTitle))]
    private UsageState _state = UsageState.Loading;

    [ObservableProperty] private UsageAnalysis? _analysis;
    [ObservableProperty] private string _errorMessage = "";
    [ObservableProperty] private IReadOnlyList<UnusedItem> _items = [];
    [ObservableProperty] private UnusedItem? _selectedItem;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _onlyTables;
    [ObservableProperty] private bool _onlyColumns;
    [ObservableProperty] private bool _onlyMeasures;
    [ObservableProperty] private bool _onlyChain;
    [ObservableProperty] private bool _includeHidden = true;
    [ObservableProperty] private bool _includeIgnored = true;
    [ObservableProperty] private string? _actionMessage;

    public IReadOnlyList<UnusedOrderOption> Orders { get; } =
        [new(UnusedOrder.Table, "Tabela"), new(UnusedOrder.Name, "Nome"), new(UnusedOrder.Type, "Tipo"), new(UnusedOrder.Status, "Situação")];

    /// <summary>The list, the copy and the CSV follow this order.</summary>
    [ObservableProperty] private UnusedOrder _order;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DirectionText))]
    private bool _isDescending;

    /// <summary>What the list does now; the button changes it.</summary>
    public string DirectionText => IsDescending ? "Ordem decrescente" : "Ordem crescente";

    [RelayCommand]
    private void ReverseOrder() => IsDescending = !IsDescending;

    /// <summary>A click on a column header: the same column again reverses it.</summary>
    public void OrderBy(UnusedOrder order)
    {
        if (Order == order) IsDescending = !IsDescending;
        else (IsDescending, Order) = (false, order);
    }

    /// <summary>Called after each run of the rules: the objects stay in the list, marked and counted apart.</summary>
    public void ApplyIgnored(IEnumerable<IgnoredHit> ignored)
    {
        var now = ignored.Where(i => i.Finding is { Category: Categories.Usage, Target: not null })
            .GroupBy(i => i.Finding.Target!).ToDictionary(g => g.Key, g => g.First().Entry.Reason);
        if (now.Count == _ignored.Count && now.All(i => _ignored.GetValueOrDefault(i.Key) == i.Value)) return; // keeps the scroll
        _ignored = now;
        Rebuild();
    }

    public bool IsLoading => State == UsageState.Loading;
    public bool IsNotFound => State == UsageState.NotFound;
    public bool IsError => State == UsageState.Error;
    public bool IsReady => State == UsageState.Ready;

    public string ProblemTitle => IsError ? "Não foi possível ler o relatório" : "Não encontramos o arquivo do relatório";

    public int UnusedTables => Count(ObjectTypes.Table);
    public int UnusedColumns => Count(ObjectTypes.Column);
    public int UnusedMeasures => Count(ObjectTypes.Measure);
    public int ChainCount => _all.Count(i => i.IsChain && !i.IsIgnored);
    public int IgnoredCount => _all.Count(i => i.IsIgnored);
    public bool HasIgnored => IgnoredCount > 0;
    public int TotalUnused => _all.Count - IgnoredCount;
    public bool HasUnused => _all.Count > 0;
    public string TotalCaption => (TotalUnused == 1 ? "não usado neste relatório" : "não usados neste relatório")
        + (HasIgnored ? $" · {TableItem.Plural(IgnoredCount, "ignorado", "ignorados")}" : "");
    public bool NoUnused => IsReady && _all.Count == 0;
    public bool NoResults => HasUnused && Items.Count == 0;

    /// <summary>"Lido de projeto.pbix · salvo em 15/12/2026 21:40 · 2 páginas, 9 visuais".</summary>
    public string ReportInfo => Analysis is not { } a ? "" : string.Join(" · ",
        $"Lido de {Path.GetFileName(a.Report.Path.TrimEnd('\\', '/'))}",
        $"salvo em {a.Report.SavedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture)}",
        $"{TableItem.Plural(a.Report.PageCount, "página", "páginas")}, {TableItem.Plural(a.Report.VisualCount, "visual", "visuais")}");

    /// <summary>
    /// Why the list may be incomplete: fields the model no longer has (file older than the model)
    /// or parts of the report that could not be read. Null when there is nothing to warn about.
    /// </summary>
    public string? WarningText
    {
        get
        {
            if (Analysis is not { } a) return null;
            var parts = new List<string>();
            if (a.MissingFields.Count > 0)
                parts.Add($"{TableItem.Plural(a.MissingFields.Select(f => f.Field).Distinct().Count(), "campo do relatório não existe", "campos do relatório não existem")} mais no modelo "
                          + $"({string.Join(", ", a.MissingFields.Select(f => $"{f.Field.Table}[{f.Field.Name}]").Distinct().Take(3))}). O arquivo pode estar desatualizado: salve no Power BI Desktop e leia de novo.");
            if (a.Report.UnreadableParts > 0)
                parts.Add($"{TableItem.Plural(a.Report.UnreadableParts, "parte do relatório não pôde ser lida", "partes do relatório não puderam ser lidas")}; campos usados nelas podem aparecer como não usados.");
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }
    }

    /// <summary>Summary for the overview: "4 colunas e 2 medidas".</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (UnusedTables > 0) parts.Add(TableItem.Plural(UnusedTables, "tabela", "tabelas"));
            if (UnusedColumns > 0) parts.Add(TableItem.Plural(UnusedColumns, "coluna", "colunas"));
            if (UnusedMeasures > 0) parts.Add(TableItem.Plural(UnusedMeasures, "medida", "medidas"));
            return parts.Count switch
            {
                0 => "",
                1 => parts[0],
                _ => string.Join(", ", parts[..^1]) + " e " + parts[^1],
            };
        }
    }

    /// <summary>The filters count only what is not ignored; this says what is in the list.</summary>
    public string CountText
    {
        get
        {
            var ignored = Items.Count(i => i.IsIgnored);
            var all = Items.Count == _all.Count ? TableItem.Plural(_all.Count, "objeto", "objetos") : $"{Items.Count} de {_all.Count} objetos";
            return ignored == 0 ? all : $"{all}, {TableItem.Plural(ignored, "ignorado", "ignorados")}";
        }
    }

    /// <summary>Reads the report at path; null means the file could not be found. A newer call wins over an older one.</summary>
    /// <returns>True when this call read the report now on the page.</returns>
    public async Task<bool> LoadAsync(string? path)
    {
        var version = ++_loadVersion;
        ActionMessage = null;
        if (path is null)
        {
            SetAnalysis(null);
            State = UsageState.NotFound;
            return false;
        }

        State = UsageState.Loading;
        try
        {
            var report = await _reports.ReadAsync(path);
            if (report.Uses.Count == 0 && report.UnreadableParts > 0)
                throw new InvalidDataException("nenhum visual pôde ser lido. O formato do arquivo pode ser novo para esta versão.");

            var analysis = await Task.Run(() => UsageAnalyzer.Analyze(_snapshot, report));
            if (version != _loadVersion) return false; // a newer load owns the page
            SetAnalysis(analysis);
            State = UsageState.Ready;
            return true;
        }
        catch (Exception ex) when (version == _loadVersion)
        {
            // Any failure here (file, format or a bug) must not take down the rest of the window.
            SetAnalysis(null);
            ErrorMessage = ex is IOException or UnauthorizedAccessException or FormatException or InvalidDataException
                ? $"Não foi possível ler o relatório: {ex.Message}"
                : $"Erro inesperado ao ler o relatório ({ex.GetType().Name}: {ex.Message}).";
            State = UsageState.Error;
            return false;
        }
        catch (Exception)
        {
            // An older load failed after a newer one started: ignore it.
            return false;
        }
    }

    [RelayCommand]
    private void CopyReference()
    {
        if (SelectedItem is null) return;
        try
        {
            _copy(SelectedItem.Reference);
            ActionMessage = $"{SelectedItem.Reference} copiado.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ActionMessage = "Não foi possível copiar. Tente de novo.";
        }
    }

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        if (_files.PickReport() is not { } path) return;
        if (await LoadAsync(path)) ReportChosen?.Invoke(path);
    }

    /// <summary>The user picked this report by hand and it could be read: it stays when the model is read again.</summary>
    public event Action<string>? ReportChosen;

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = "";
        OnlyTables = OnlyColumns = OnlyMeasures = OnlyChain = false;
        IncludeHidden = IncludeIgnored = true;
    }

    [RelayCommand]
    private void CopyList()
    {
        var text = string.Join(Environment.NewLine, Items.Select(i => i.Reference));
        try
        {
            _copy(text);
            ActionMessage = $"Lista copiada ({TableItem.Plural(Items.Count, "item", "itens")}).";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ActionMessage = "Não foi possível copiar. Tente de novo.";
        }
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        if (_files.PickCsvDestination("nao-usados.csv") is not { } path) return;
        try
        {
            await _files.WriteTextAsync(path, ToCsv(Items));
            ActionMessage = $"Exportado para {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ActionMessage = $"Não foi possível salvar: {ex.Message}";
        }
    }

    /// <summary>Semicolon-separated, the default list separator for Excel in pt-BR.</summary>
    public static string ToCsv(IEnumerable<UnusedItem> items)
    {
        var sb = new StringBuilder("Tipo;Tabela;Nome;Oculto;Situação;Motivo;Usado por").AppendLine();
        foreach (var i in items)
        {
            sb.AppendJoin(';', new[]
            {
                i.Type, i.Table, i.Name, i.IsHidden ? "Sim" : "Não", i.StatusText, i.Reason, string.Join(", ", i.ReferencedBy),
            }.Select(Csv)).AppendLine();
        }
        return sb.ToString();
    }

    private static string Csv(string value)
    {
        // A cell starting with = + - @ (or tab/CR) is a formula for Excel: prefix it so it stays text.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnOnlyTablesChanged(bool value) => Apply();
    partial void OnOnlyColumnsChanged(bool value) => Apply();
    partial void OnOnlyMeasuresChanged(bool value) => Apply();
    partial void OnOnlyChainChanged(bool value) => Apply();
    partial void OnIncludeHiddenChanged(bool value) => Apply();
    partial void OnIncludeIgnoredChanged(bool value) => Apply();
    partial void OnOrderChanged(UnusedOrder value) => Apply();
    partial void OnIsDescendingChanged(bool value) => Apply();
    partial void OnStateChanged(UsageState value) => OnPropertyChanged(nameof(NoUnused));

    private void SetAnalysis(UsageAnalysis? analysis)
    {
        Analysis = analysis;
        Rebuild();
        AnalysisChanged?.Invoke(analysis);
    }

    private void Rebuild()
    {
        _all = Analysis?.Unused.Select(u => new UnusedItem(u, _ignored.GetValueOrDefault(u.Object))).ToList() ?? [];
        Apply();
        foreach (var name in new[] { nameof(UnusedTables), nameof(UnusedColumns), nameof(UnusedMeasures), nameof(ChainCount),
                     nameof(IgnoredCount), nameof(HasIgnored), nameof(TotalUnused), nameof(TotalCaption), nameof(HasUnused), nameof(NoUnused), nameof(ReportInfo), nameof(WarningText), nameof(Summary) })
            OnPropertyChanged(name);
    }

    private void Apply()
    {
        var term = SearchText.Trim();
        var anyType = OnlyTables || OnlyColumns || OnlyMeasures;
        var selected = SelectedItem?.Usage.Object; // the list clears the selection when its items change
        Items = Sorted(_all.Where(i =>
                (term.Length == 0 || i.Matches(term))
                && (!anyType
                    || (OnlyTables && i.Usage.Object.ObjectType == ObjectTypes.Table)
                    || (OnlyColumns && i.Usage.Object.ObjectType == ObjectTypes.Column)
                    || (OnlyMeasures && i.Usage.Object.ObjectType == ObjectTypes.Measure))
                && (!OnlyChain || i.IsChain)
                && (IncludeHidden || !i.IsHidden)
                && (IncludeIgnored || !i.IsIgnored)));

        SelectedItem = Items.FirstOrDefault(i => i.Usage.Object == selected) ?? Items.FirstOrDefault();
        OnPropertyChanged(nameof(NoResults));
        OnPropertyChanged(nameof(CountText));
    }

    /// <summary>Only the chosen field is reversed; ties always go by table, with the table itself first, and name.</summary>
    private List<UnusedItem> Sorted(IEnumerable<UnusedItem> items)
    {
        IOrderedEnumerable<UnusedItem> By<T>(Func<UnusedItem, T> key, IComparer<T>? comparer = null) =>
            IsDescending ? items.OrderByDescending(key, comparer) : items.OrderBy(key, comparer);
        var text = StringComparer.CurrentCultureIgnoreCase;
        return (Order switch
            {
                UnusedOrder.Name => By(i => i.Name, text),
                UnusedOrder.Type => By(i => i.TypeRank),
                UnusedOrder.Status => By(i => i.StatusRank),
                _ => By(i => i.Table, text),
            })
            .ThenBy(i => i.Table, text).ThenBy(i => i.TypeRank).ThenBy(i => i.Name, text).ToList();
    }

    private int Count(string type) => _all.Count(i => i.Usage.Object.ObjectType == type && !i.IsIgnored);
}
