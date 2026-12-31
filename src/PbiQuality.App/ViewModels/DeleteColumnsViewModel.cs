using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.ReportLayout;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// "Excluir colunas", under "Não usados": mark, check against the open model and the reports, delete (CLAUDE.md rule 2) and see the
/// result, with its Desfazer. Nothing comes marked, and a mark is only good for the check made with it.
/// </summary>
public sealed partial class DeleteColumnsViewModel : ObservableObject
{
    private readonly ModelSnapshot _snapshot;
    private readonly ModelWriteFlow _writes;
    private readonly EditSession _edits;
    private readonly UsageViewModel _usage;
    private readonly IReportService _reports;
    private readonly Action<string> _copy;
    private readonly Func<string, Task<string?>>? _keepVersion;
    private IReadOnlyList<ColumnRow> _all = [];
    private int _checkVersion;

    /// <param name="keepVersion">Keeps a version of the report with this comment; gives why it could not, or null. Null when the file is not known.</param>
    public DeleteColumnsViewModel(ModelSnapshot snapshot, ModelWriteFlow writes, EditSession edits, UsageViewModel usage, IReportService reports,
        Action<string> copyToClipboard, Func<string, Task<string?>>? keepVersion = null)
    {
        (_snapshot, _writes, _edits, _usage, _reports, _copy, _keepVersion) = (snapshot, writes, edits, usage, reports, copyToClipboard, keepVersion);
        Last = edits.LastColumns;
        KeepsVersion = CanKeepVersion;
        // Same lifetime as this page.
        writes.WritingChanged += writing => { if (writing) ClearError(); IsWriting = writing; };
        writes.ProgressChanged += text => ProgressText = text;
        usage.ListChanged += Rebuild;
        Rebuild();
    }

    // ---- The list ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoResults), nameof(MarkFoundText), nameof(CanMarkFound))]
    private IReadOnlyList<ColumnRow> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QueryStep), nameof(QueryStepNote))]
    private ColumnRow? _selectedItem;

    [ObservableProperty] private string _searchText = "";
    partial void OnSearchTextChanged(string value) => Filter();

    /// <summary>Why nothing can be deleted now, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(ShowList), nameof(ShowEmpty), nameof(CanEdit))]
    private string? _problem;

    public bool HasProblem => Problem is not null;
    public bool IsLoading => _usage.IsLoading;
    public bool ShowList => !IsLoading && _all.Count > 0;
    public bool ShowEmpty => !IsLoading && !HasProblem && _all.Count == 0;
    public bool NoResults => ShowList && Items.Count == 0;
    public string CountText => ChangeText.Join(new[]
    {
        Part(r => r.IsCandidate && r.IsCalculated, "coluna calculada", "colunas calculadas"), Part(r => r.IsCandidate && r.IsFromQuery, "do Power Query", "do Power Query"),
        Part(r => !r.IsCandidate, "que não sai por aqui", "que não saem por aqui"),
    }.OfType<string>().ToList());
    private string? Part(Func<ColumnRow, bool> which, string one, string many) => _all.Count(which) is > 0 and var n ? TableItem.Plural(n, one, many) : null;

    /// <summary>The reports, the ignored findings or the sizes changed. The marks stay; what was checked does not count any more.</summary>
    private void Rebuild()
    {
        var marked = Marked.Select(r => r.Wanted).ToHashSet();
        var sizes = _usage.All.Where(i => i.Usage.Object.ObjectType == ObjectTypes.Column).ToLookup(i => (i.Table, i.Name));
        Problem = _usage.IsLoading ? null : RemovalCandidates.ProblemOf(_usage.Analysis);
        _all = _usage.Analysis is not { } analysis ? [] : RemovalCandidates.Of(_snapshot, analysis, c => sizes[(c.Table, c.Name)].FirstOrDefault()?.IgnoredReason)
            .Select(c => new ColumnRow(c, sizes[(c.Column.Table, c.Column.Name)].FirstOrDefault()?.Size ?? ObjectSize.None, OnMarked))
            .OrderBy(r => r.Rank).ThenByDescending(r => r.Size.Bytes ?? -1).ThenBy(r => r.Table, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var row in _all.Where(r => r.CanSelect && marked.Contains(r.Wanted))) row.IsSelected = true;
        Filter();
        OnMarked();
        foreach (var name in new[] { nameof(IsLoading), nameof(ShowList), nameof(ShowEmpty), nameof(CountText), nameof(CheckedWhat) }) OnPropertyChanged(name);
    }

    private void Filter()
    {
        var term = SearchText.Trim();
        var keep = SelectedItem?.Reference;
        Items = _all.Where(r => term.Length == 0 || r.Matches(term)).ToList();
        SelectedItem = Items.FirstOrDefault(r => r.Reference == keep) ?? Items.FirstOrDefault();
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    /// <summary>Only what a search found, so that nobody marks hundreds by accident.</summary>
    public bool CanMarkFound => SearchText.Trim().Length > 0 && Found.Count > 0;
    private List<ColumnRow> Found => Items.Where(r => r.CanSelect && !r.IsSelected).ToList();
    public string MarkFoundText => Found.Count == 1 ? "Marcar a encontrada" : $"Marcar as {Found.Count} encontradas";

    [RelayCommand]
    private void MarkFound()
    {
        if (CanEdit) foreach (var row in Found) row.IsSelected = true;
    }

    [RelayCommand]
    private void ToggleSelected()
    {
        if (CanEdit && SelectedItem is { CanSelect: true } row) row.IsSelected = !row.IsSelected;
    }

    private List<ColumnRow> Marked => _all.Where(r => r is { IsSelected: true, CanSelect: true }).ToList();

    private void OnMarked()
    {
        _checkVersion++; // an answer on its way is about other marks
        IsUnderstood = false;
        if (!Marked.All(r => r.IsFree)) CheckedAt = null;
        foreach (var name in new[] { nameof(MarkedText), nameof(CheckText), nameof(DeleteText), nameof(IsChecked), nameof(Hint), nameof(MarkFoundText), nameof(CanMarkFound) }) OnPropertyChanged(name);
        CheckCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private static long BytesOf(IEnumerable<ColumnRow> rows) => rows.Where(r => r.Size.IsMeasured).Sum(r => r.Size.Bytes ?? 0);

    private static string Count(int n) => TableItem.Plural(n, "coluna", "colunas");

    public string MarkedText
    {
        get
        {
            var marked = Marked;
            if (marked.Count == 0) return "Nenhuma coluna marcada";
            var bytes = BytesOf(marked);
            var queries = marked.Where(r => r.IsFromQuery).ToList();
            var kinds = queries.Count == 0 ? "" : queries.Count == marked.Count ? $" {FromQueries(queries)}"
                : $": {TableItem.Plural(marked.Count - queries.Count, "calculada", "calculadas")} e {queries.Count} {FromQueries(queries)}";
            return TableItem.Plural(marked.Count, "coluna marcada", "colunas marcadas") + kinds + (bytes > 0 ? $" · {ModelSizes.Format(bytes)}" : "");
        }
    }

    private static string FromQueries(IReadOnlyList<ColumnRow> rows) => rows.Select(r => r.Table).Distinct().ToList() is [var one] ? $"da consulta {one}" : "do Power Query";

    // ---- What the user has to take out of a query ----

    /// <summary>For the table of the selected column: all its unused columns go in one step.</summary>
    public string? QueryStep => SelectedItem is { IsByHand: true } row ? RemovalCandidates.QueryStep(LastStep(row), SameQuery(row)) : null;
    public string? QueryStepNote => SelectedItem is not { IsByHand: true } row ? null
        : (SameQuery(row).Count == 1 ? "" : $"Tira as {SameQuery(row).Count} colunas não usadas de {row.Table}. ")
            + (LastStep(row) is null ? $"Troque \"{RemovalCandidates.UnknownStep}\" pelo nome da última etapa da consulta." : "Cole como a última etapa da consulta, em Transformar dados.");
    private string? LastStep(ColumnRow row) => _snapshot.Queries?.FirstOrDefault(q => q.Kind == QueryKind.Table && q.Name == row.Table)?.ResultStep;
    private List<string> SameQuery(ColumnRow row) => _all.Where(r => r.IsByHand && r.Table == row.Table).Select(r => r.Column.SourceColumn ?? r.Name).ToList();

    [ObservableProperty] private string? _copyMessage;

    [RelayCommand]
    private void CopyQueryStep()
    {
        if (QueryStep is not { } step) return;
        try
        {
            _copy(step);
            CopyMessage = "Etapa copiada.";
        }
        catch (System.Runtime.InteropServices.ExternalException) { CopyMessage = "Não foi possível copiar. Tente de novo."; }
    }

    partial void OnSelectedItemChanged(ColumnRow? value) => CopyMessage = null;

    // ---- The check ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(IsBusy), nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(DeleteCommand))]
    private bool _isChecking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(IsBusy), nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(DeleteCommand), nameof(UndoCommand))]
    private bool _isWriting;

    public bool IsBusy => IsChecking || IsWriting;
    public bool CanEdit => !IsBusy && !HasProblem;
    [ObservableProperty] private string _progressText = "";

    /// <summary>When everything marked was checked; null when something was not.</summary>
    [ObservableProperty] private DateTime? _checkedAt;
    public bool IsChecked => CheckedAt is not null && Marked is { Count: > 0 } marked && marked.All(r => r.IsFree);

    /// <summary>"Conferência pronta: 2 sem uso encontrado, 1 bloqueada."</summary>
    [ObservableProperty] private string? _checkResult;

    public string CheckText => Marked.Count == 0 ? "Conferir" : $"Conferir {Count(Marked.Count)}";
    private bool CanCheck() => CanEdit && Marked.Count > 0 && !IsChecked;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        ClearError();
        CheckResult = null;
        var marked = Marked;
        var version = _checkVersion;
        ProgressText = $"Conferindo {Count(marked.Count)} nos relatórios e no modelo…";
        IsChecking = true;
        try
        {
            var (problem, uses) = await LookAtReportsAsync(marked);
            if (problem is not null) { ShowError("Não dá para conferir", problem, null); return; }
            var answers = await _writes.CheckColumnsAsync(marked.Select(r => r.Wanted).ToList());
            var pending = marked.Any(r => r.IsFromQuery) ? await _writes.ProblemOfQueriesAsync() : null;
            if (version != _checkVersion)
            {
                CheckResult = "A lista mudou durante a conferência. Confira de novo.";
                return;
            }
            for (var i = 0; i < marked.Count; i++)
            {
                var blocks = uses[marked[i]].Concat(answers[i].Blocks).ToList();
                if (pending is not null && marked[i].IsFromQuery) blocks.Add(pending);
                marked[i].Check = blocks.Count > 0 ? answers[i] with { Definition = null, Blocks = blocks } : answers[i];
            }
            var free = marked.Count(r => r.IsFree);
            foreach (var row in marked.Where(r => !r.IsFree)) row.IsSelected = false;
            if (free > 0) CheckedAt = DateTime.Now;
            OnMarkedChecked();
            CheckResult = free == marked.Count ? $"Conferência pronta: nenhum uso encontrado {(free == 1 ? "da coluna marcada" : $"das {free} colunas marcadas")}."
                : free == 0 ? $"{(marked.Count == 1 ? "A coluna marcada não pode ser excluída" : "Nenhuma das colunas marcadas pode ser excluída")}. Veja o motivo na lista."
                : $"Conferência pronta: {free} sem uso encontrado, {TableItem.Plural(marked.Count - free, "bloqueada", "bloqueadas")}.";
        }
        catch (Exception ex) { ShowError("Não foi possível conferir", ex is Tom.ModelConnectionException ? ex.Message : "O modelo continua como estava.", ex); }
        finally { IsChecking = false; }
    }

    private void OnMarkedChecked()
    {
        foreach (var name in new[] { nameof(IsChecked), nameof(Hint), nameof(DeleteText), nameof(MarkedText), nameof(CheckText), nameof(CheckedWhat), nameof(CheckedShort) }) OnPropertyChanged(name);
        CheckCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The files may have been saved since the page read them: reads every report of the list again.</summary>
    /// <returns>Why the check cannot be made, or the uses found for each column.</returns>
    private async Task<(string? Problem, IReadOnlyDictionary<ColumnRow, IReadOnlyList<string>> Uses)> LookAtReportsAsync(IReadOnlyList<ColumnRow> rows)
    {
        var none = new Dictionary<ColumnRow, IReadOnlyList<string>>();
        if (_usage.Analysis is null || Problem is not null) return (Problem ?? "Os relatórios ainda não foram lidos.", none);
        var now = await _usage.Reports.ReadAgainAsync(_snapshot);
        if (RemovalCandidates.ProblemOf(now) is { } problem) return (problem, none);
        ReadReports = now!.Reports;
        return (null, rows.ToDictionary(r => r, r => now.Find(ObjectTypes.Column, r.Table, r.Name) is { IsUnused: false } use ? Where(use) : (IReadOnlyList<string>)[]));
    }

    private static IReadOnlyList<string> Where(ObjectUsage use) =>
        use.Locations.Count == 0 ? [use.Reason] : [$"Usada em {ChangeText.Join(use.Locations.Take(3).Select(l => l.Describe()).ToList())}{(use.Locations.Count > 3 ? $" e mais {use.Locations.Count - 3}" : "")}."];

    private IReadOnlyList<ReportUsage>? ReadReports { get; set; }

    /// <summary>The same words on the page and in the confirmation.</summary>
    public string CheckedShort => $"Conferidos: o modelo aberto e {TableItem.Plural((ReadReports ?? []).Count, "relatório", "relatórios")} da lista, como {((ReadReports ?? []).Count == 1 ? "está salvo" : "estão salvos")}.";
    public string NotChecked => "Não conferidos: relatórios publicados, relatórios fora da lista, Analisar no Excel e outros modelos.";

    /// <summary>What was looked at, in full: nothing here says that a column is safe to delete.</summary>
    public string CheckedWhat
    {
        get
        {
            var reports = ReadReports ?? _usage.Analysis?.Reports ?? [];
            var name = _usage.Analysis is { } a ? (Func<string, string>)a.NameOf : ReportNames.Of;
            return string.Join("\n", new[]
            {
                $"Visuais, filtros e indicadores de {ChangeText.Join(reports.Select(r => $"{name(r.Path)} (salvo em {r.SavedAt:dd/MM/yyyy 'às' HH:mm})").ToList())}.",
                $"DAX de {TableItem.Plural(_snapshot.AllMeasures.Count(), "medida", "medidas")}, das colunas e tabelas calculadas, dos itens de cálculo e dos filtros de segurança.",
                "Relacionamentos, hierarquias, ordenação, agrupamentos, agregações, perspectivas, traduções e permissões de coluna.",
                Marked.Any(r => r.IsFromQuery) ? "Consultas do Power Query: nenhuma outra usa as consultas das colunas marcadas." : null,
            }.OfType<string>());
        }
    }

    // ---- Deleting ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private bool _isUnderstood;

    public bool CanKeepVersion => _keepVersion is not null;
    [ObservableProperty] private bool _keepsVersion;

    public string DeleteText => Marked.Count == 0 ? "Excluir…" : $"Excluir {Count(Marked.Count)}…";
    public string? Hint => HasProblem || IsBusy ? null : Marked.Count == 0 ? "Marque o que quer excluir. Nada vem marcado."
        : !IsChecked ? "Antes de excluir, a ferramenta confere o modelo aberto e os relatórios da lista."
        : !IsUnderstood ? "Marque que entendeu o que foi conferido." : null;

    private bool CanDelete() => CanEdit && IsChecked && IsUnderstood;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        var marked = Marked;
        var definitions = marked.Select(r => r.Check!.Definition!).ToList();
        var n = Count(marked.Count);
        var calculated = marked.Where(r => !r.IsFromQuery).Select(r => r.Reference).ToList();
        var queries = marked.Where(r => r.IsFromQuery).GroupBy(r => r.Table).ToList();
        static string Some(IReadOnlyList<string> names, string between) => string.Join(between, names.Take(8)) + (names.Count > 8 ? $"{between}e mais {names.Count - 8}" : "");
        var question = new WriteConfirmation($"Excluir {n} do modelo?", string.Join("\n\n", new[]
        {
            calculated.Count == 0 ? null : (queries.Count == 0 ? "" : calculated.Count == 1 ? "Coluna calculada:\n" : "Colunas calculadas:\n") + Some(calculated, "\n"),
            queries.Count == 0 ? null : $"{(queries.Count == 1 ? "Do Power Query. A consulta ganha" : "Do Power Query. Cada consulta ganha")} uma etapa no fim, \"{AddedStep.BaseName}\", e o resto dela não muda:\n"
                + Some(queries.Select(q => $"{q.Key}: {Some(q.Select(r => r.Name).ToList(), ", ")}").ToList(), "\n"),
            BytesOf(marked) is > 0 and var bytes ? $"Ao todo, {ModelSizes.Format(bytes)} na memória." : null,
            queries.Count == 0 ? null : "Feche antes o editor do Power Query e aplique ou descarte o que estiver pendente nele: senão, a etapa se perde e a coluna volta.",
            $"{CheckedShort} {NotChecked}",
            $"Antes, a definição de cada coluna vai para um backup{(queries.Count > 0 ? ", sem o texto da consulta" : "")}. O Ctrl+Z do Power BI não desfaz: use Desfazer aqui.",
        }.OfType<string>()),
            $"Excluir {n}");
        var failure = await _writes.DeleteColumnsAsync(definitions, question, say => BeforeDeletingAsync(marked, say), BytesOf(marked));
        if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
    }

    /// <summary>The reports once more, since a visual may have been saved after the check; then the version, when it was asked for.</summary>
    private async Task<WriteFailure?> BeforeDeletingAsync(IReadOnlyList<ColumnRow> marked, Action<string> say)
    {
        const string nothing = "Nada foi excluído";
        async Task<WriteFailure?> LookAsync()
        {
            say("Conferindo os relatórios mais uma vez…");
            var (problem, uses) = await LookAtReportsAsync(marked);
            if (problem is not null) return new(nothing, problem, null);
            return uses.Where(u => u.Value.Count > 0).ToList() is { Count: > 0 } used
                ? new(nothing, "O relatório mudou depois da conferência:\n" + string.Join("\n", used.Select(u => $"{u.Key.Reference}: {string.Join(" ", u.Value)}")), null) : null;
        }
        List<string> Listed() => _usage.Reports.Items.Select(i => i.Path).ToList();

        if (await LookAsync() is { } found) return found;
        if (!KeepsVersion || _keepVersion is null) return null;
        var looked = Listed();
        say("Guardando uma versão do relatório…");
        if (await _keepVersion($"Antes de excluir {Count(marked.Count)}") is { } why)
            return new(nothing, $"Não foi possível guardar a versão antes: {why} Desmarque a versão para excluir sem ela.", null);
        return Listed().SequenceEqual(looked) ? null : await LookAsync(); // it takes a while, and a report may have come to the list
    }

    // ---- The result ----

    /// <summary>The last time columns were deleted or came back, in this session.</summary>
    public ColumnBatch? Last { get; }
    public bool HasLast => Last is not null;
    public bool CanUndoLast => Last is { Kind: WriteKind.Remove, Columns.Count: > 0 };
    public InfoBarSeverity LastSeverity => Last is null ? InfoBarSeverity.Informational : Last.NewErrors.Count > 0 ? InfoBarSeverity.Error
        : Last.Skipped.Count > 0 || Last.Notes.Count > 0 || Last.Columns.Count == 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success;

    public string LastTitle => Last switch
    {
        null => "",
        { NewErrors.Count: > 0 and var n } => $"Depois de {(Last.Kind == WriteKind.Remove ? "excluir" : "recriar")}, {TableItem.Plural(n, "item passou a ter erro", "itens passaram a ter erro")}",
        { Kind: WriteKind.Remove } l => TableItem.Plural(l.Columns.Count, "coluna excluída", "colunas excluídas"),
        { Columns.Count: 0 } => "Nenhuma coluna voltou",
        var l => TableItem.Plural(l.Columns.Count, "coluna voltou", "colunas voltaram"),
    };

    public string LastMessage
    {
        get
        {
            if (Last is not { } last) return "";
            var parts = new List<string>();
            if (last.NewErrors.Count > 0)
            {
                parts.AddRange(last.NewErrors.Take(5).Select(e => $"{char.ToUpperInvariant(e.Where[0])}{e.Where[1..]}: {e.Message}"));
                if (last.NewErrors.Count > 5) parts.Add($"e mais {last.NewErrors.Count - 5}");
                parts.Add(last.Kind == WriteKind.Remove ? "Use Desfazer para trazer de volta o que foi excluído."
                    : $"{TableItem.Plural(last.Columns.Count, "coluna voltou", "colunas voltaram")}. Veja se falta outra coluna que ela usa.");
            }
            else if (last.Kind == WriteKind.Remove)
                parts.Add($"{ChangeText.Join(last.Columns.Take(5).Select(c => c.Reference).ToList())}{(last.Columns.Count > 5 ? $" e mais {last.Columns.Count - 5}" : "")}. {(last.Bytes > 0 ? $"{(last.Columns.Count == 1 ? "Ocupava" : "Ocupavam")} {ModelSizes.Format(last.Bytes)}. " : "")}Nada passou a ter erro no modelo. {(last.Steps.Count == 0 ? "Salve no Power BI Desktop para manter; fechar sem salvar descarta a exclusão."
                    : $"{(last.Steps.Count == 1 ? $"A consulta {last.Steps[0].Table} ganhou" : $"{last.Steps.Count} consultas ganharam")} uma etapa no fim. Agora salve no Power BI Desktop (Ctrl+S) e só depois use Atualizar; fechar sem salvar descarta a exclusão.")}");
            else if (last.Columns.Count > 0)
                parts.Add((last.Steps.Count == 0 ? "" : last.Steps.Count == 1 ? $"A etapa saiu da consulta {last.Steps[0].Table}. " : "As etapas saíram das consultas. ")
                    + "Agora salve no Power BI Desktop (Ctrl+S) e só depois use Atualizar, para os valores voltarem; fechar sem salvar descarta a mudança.");
            parts.AddRange(last.Skipped.Select(s => $"{s.Column.Reference}: {s.Problem}"));
            parts.AddRange(last.Notes);
            return string.Join("\n", parts);
        }
    }

    public string? LastName => HasLast ? $"{LastTitle}. {LastMessage}" : null;

    private bool CanUndo() => !IsBusy && CanUndoLast;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (Last is not { } last) return;
        var n = Count(last.Columns.Count);
        var failure = await _writes.UndoDeletionAsync(last, RecreationQuestion(last.Columns, $"Trazer de volta {n}?", null));
        if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
    }

    /// <summary>The same words here and in "Restaurar de um backup".</summary>
    internal static WriteConfirmation RecreationQuestion(IReadOnlyList<RemovedColumn> columns, string title, string? first) => new(title, string.Join("\n\n", new[]
    {
        first,
        // The DAX too: a backup is a file that anyone may have changed.
        string.Join("\n", columns.Take(8).Select(c => c.IsFromQuery ? $"{c.Reference}, da consulta {c.Table}" : $"{c.Reference} = {ChangeText.Short(ChangeText.Clean(c.Expression))}")) + (columns.Count > 8 ? $"\ne mais {columns.Count - 8}" : ""),
        columns.Any(c => c.IsFromQuery) ? "A etapa que a ferramenta pôs no fim da consulta sai dela, se ninguém a mudou. Feche antes o editor do Power Query, sem nada pendente." : null,
        "As propriedades voltam iguais, mas sem valores: eles só voltam depois de Atualizar no Power BI Desktop. Nada do modelo é substituído.",
    }.OfType<string>()), $"Recriar {Count(columns.Count)}");

    [RelayCommand]
    private void OpenBackup()
    {
        try { _writes.OpenBackupFolder(_edits.LastColumns?.BackupPath); }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta", _writes.BackupFolder, ex); }
    }

    // ---- Errors ----

    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorName))]
    private string? _errorMessage;
    [ObservableProperty] private string? _errorDetail;

    public string? ErrorName => ErrorTitle is null ? null : $"{ErrorTitle}. {ErrorMessage}";

    private void ClearError() => ErrorTitle = ErrorMessage = ErrorDetail = null;
    private void ShowError(string title, string message, Exception? detail) =>
        (ErrorTitle, ErrorMessage, ErrorDetail) = (title, message, detail is null ? null : $"{detail.GetType().Name}: {detail.Message}");
}
