using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tom;

namespace PbiQuality.App.ViewModels;

/// <summary>One backup of the list.</summary>
/// <param name="matches">How many of its objects are in the open model.</param>
/// <param name="isPathKnown">Of the open file: without it, nobody looked for the one of the backup.</param>
public sealed class BackupRow(BackupEntry entry, int matches, int objects, bool isPathKnown = true)
{
    public BackupEntry Entry { get; } = entry;
    public int Matches { get; } = matches;
    public int Objects { get; } = objects;

    /// <summary>It does not say which file it is of: the user has to confirm it.</summary>
    public bool IsUnknown => Entry.Origin == BackupOrigin.Unknown;

    public string Group => IsUnknown ? "Origem não confirmada" : "Deste arquivo";
    public string When { get; } = entry.Backup.CreatedAt.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"Formato de 3 medidas", "Formato de 3 e descrição de 2 medidas" or, for one value, "Formato de [Total]".</summary>
    public string What { get; } = entry.Backup.Measure is { } measure
        ? $"{(measure.Edit is not null ? "DAX de" : measure.Created is not null ? "Medida criada:" : "Medida excluída:")} [{ValueRow.OneLine(measure.Name, 200)}]"
        : entry.Backup.Removals is { } removals
        ? removals is [var only] ? $"Coluna excluída: {only.Reference}"
            : $"{removals.Count} colunas excluídas{(removals.Select(c => c.Table).Distinct().ToList() is [var table] ? $" de {table}" : "")}"
        : ChangeText.Summarize(entry.Backup.Changes);

    /// <summary>These hold the values the other way around: what an undo or a restore replaced.</summary>
    public string? KindText => (Entry.Backup.TakenBackBy ?? Entry.Backup.Kind) switch
    {
        WriteKind.Proposal => "Antes de uma proposta do Claude",
        WriteKind.Undo => "Feito antes de um Desfazer",
        WriteKind.Restore => "Feito antes de restaurar outro backup",
        _ => null,
    };

    /// <summary>Why it is not known to be of this file.</summary>
    public string? OriginText => !IsUnknown ? null
        : Entry.Backup.FilePath is null ? $"Guarda só o nome {Entry.Backup.File}, sem o caminho do arquivo."
        : isPathKnown ? $"Veio de {Entry.Backup.File}, que não existe mais no mesmo lugar."
        : $"Veio de {Entry.Backup.File}. Não deu para saber onde está o arquivo aberto, para comparar.";

    /// <summary>What helps the user to answer whether it is of this model.</summary>
    public string? OriginHelp => IsUnknown ? $"{char.ToUpperInvariant(MatchText[0])}{MatchText[1..]}. {OriginText}" : null;

    public string MatchText
    {
        get
        {
            if (Entry.Backup.Measure is { Deleted: null }) return $"a medida {(Matches == 1 ? "existe" : "não existe")} neste modelo";
            if (Entry.Backup.IsRemoval || Entry.Backup.IsProposal)
                return Objects == 1 ? $"a tabela dela {(Matches == 1 ? "existe" : "não existe")} neste modelo" : $"{Matches} de {Objects} estão em tabelas que existem neste modelo";
            var kinds = Entry.Backup.Changes.Select(c => ModelChange.KindOf(c.Property)).Distinct().ToList();
            var (all, one, many) = kinds is [var kind] ? ("as", $"a {ChangeText.Noun(kind).One}", ChangeText.Noun(kind).Many) : ("os", "o item", "itens");
            return Matches != Objects ? $"{Matches} de {Objects} {many} {(Matches == 1 ? "existe" : "existem")} neste modelo"
                : Objects == 1 ? $"{one} existe neste modelo" : $"{all} {Objects} {many} existem neste modelo";
        }
    }

    public string AccessibleName => string.Join(", ", new[] { When, What, KindText, OriginText }.Where(t => t is not null));
    public override string ToString() => AccessibleName;
}

/// <summary>One value of the chosen backup next to the one in the model.</summary>
public sealed class RestoreRow(RestoreItem item, Action changed) : ValueRow(item.State == RestoreState.AsWritten, changed)
{
    public RestoreItem Item { get; } = item;
    public override bool CanSelect => Item.CanRestore;
    public override string Reference => ChangeText.Reference(Item.Table, Item.Name, Item.Property);
    private ModelObjectKind Kind => ModelChange.KindOf(Item.Property);
    public string Table => Item.Table;
    public bool IsDax => Item.Property == ModelProperty.Expression;
    public string PropertyText => ChangeText.Property(Item.Property);
    public override string Caption => Kind switch
    {
        ModelObjectKind.Measure => $"Tabela {Table} · {PropertyText}",
        ModelObjectKind.Column => $"Coluna · {PropertyText}",
        _ => $"Tabela · {PropertyText}",
    };

    public override bool HasCurrent => Item.State != RestoreState.Missing;
    public override bool IsCurrentEmpty => Item.Current.Length == 0;
    public override bool IsNewEmpty => Item.Saved.Length == 0;
    public override string CurrentText => Text(Item.Current);
    public override string NewText => Text(Item.Saved);

    /// <summary>Restoring would discard newer work.</summary>
    public override bool IsWarning => Item.State == RestoreState.Changed;

    public override string? StateText => Item.State switch
    {
        RestoreState.Changed when LosesComments => "Mudou depois deste backup. Restaurar apaga comentários do DAX atual que não estão nele.",
        RestoreState.Changed => "Mudou depois deste backup. Restaurar descarta essa mudança.",
        RestoreState.AsWritten => "Ainda está como a ferramenta gravou.",
        RestoreState.OtherFormula => "A fórmula mudou, e a ferramenta não troca fórmulas. Se precisar da antiga, copie o texto.",
        RestoreState.DynamicFormat => "A medida agora usa formato dinâmico, que a ferramenta não troca.",
        RestoreState.Protected when Kind == ModelObjectKind.Table => "Agora o próprio Power BI mantém esta tabela, e a ferramenta não a altera.",
        RestoreState.Protected => "Agora é de uma tabela que o próprio Power BI mantém, e a ferramenta não a altera.",
        RestoreState.Missing => "Não existe neste modelo: foi renomeada, movida ou apagada.",
        _ => null,
    };

    /// <summary>Worked out for the rows on screen and the ones to write: a backup may have a thousand.</summary>
    public bool LosesComments => _losesComments ??= IsDax && Item.CanRestore && DaxFormatter.LosesComments(Item.Current, Item.Saved);
    private bool? _losesComments;

    public override bool CanCompare => IsDax || base.CanCompare;
    public override string NewLabel => "No backup";
    public override string CompareText => HasCurrent ? base.CompareText : "Ver o texto do backup";
    public override string SelectName => $"Restaurar {Reference}";

    private string Text(string value) => ChangeText.Value(Item.Property, value);

    public override string AccessibleName => $"{Reference}, {Kind switch { ModelObjectKind.Measure => Table, ModelObjectKind.Column => "coluna", _ => "tabela" }}, {PropertyText}, {(HasCurrent ? $"atual {CurrentLine}, " : "")}no backup {NewLine}. {StateText}" + MarkText;
}

/// <summary>Gives back the measure of a backup, after asking. Null when it did, or when the user cancelled.</summary>
public delegate Task<WriteFailure?> RestoreMeasureBackup(BackupEntry from, WriteConfirmation question);

/// <summary>
/// "Restaurar de um backup": choose a backup, compare it with the model and write back what the user marked, through the
/// same confirmation, backup and Desfazer as any other write.
/// </summary>
public sealed partial class RestoreViewModel : ObservableObject
{
    private readonly ModelSnapshot _snapshot;
    private readonly PowerBiInstance _instance;
    private readonly ModelWriteFlow _writes;
    private readonly IBackupStore _backups;
    private readonly RestoreMeasureBackup? _restoreMeasure;
    private Task? _load;

    /// <param name="restoreMeasure">Null: the backups of a measure are not shown.</param>
    /// <param name="restored">What was just given back to a measure, for its result; null when the model was read for something else.</param>
    public RestoreViewModel(ModelSnapshot snapshot, PowerBiInstance instance, ModelWriteFlow writes, IBackupStore backups, RestoreMeasureBackup? restoreMeasure = null, ProposalBatch? restored = null)
    {
        (_snapshot, _instance, _writes, _backups, _restoreMeasure) = (snapshot, instance, writes, backups, restoreMeasure);
        if (restored?.Measure is not null) Restored = ProposalText.Restored(restored);
        _writes.WritingChanged += writing => IsWriting = writing; // same lifetime as this page
        _writes.ProgressChanged += text => ProgressText = text;
    }

    /// <summary>The result of restoring a measure. The other backups have theirs on the page of what they changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestoredName))]
    private ProposalNotice? _restored;
    public string? RestoredName => Restored?.ToString();

    /// <summary>The model was written and the reading after it was cancelled: what is compared here is from before.</summary>
    public void OnModelStale()
    {
        _isStale = true;
        OnPropertyChanged(nameof(Hint));
        RestoreCommand.NotifyCanExecuteChanged();
    }

    private bool _isStale;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasList), nameof(IsEmpty))]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand))]
    private bool _isLoading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(ReloadCommand))]
    private bool _isWriting;

    [ObservableProperty] private string _progressText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasList), nameof(IsEmpty))]
    private IReadOnlyList<BackupRow> _items = [];
    [ObservableProperty] private BackupRow? _selected;
    /// <summary><see cref="RestoreRow"/>, or <see cref="RemovedColumnRow"/> when the backup is of deleted columns.</summary>
    [ObservableProperty] private IReadOnlyList<ValueRow> _rows = [];
    [ObservableProperty] private ValueRow? _selectedRow;
    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _errorDetail;
    [ObservableProperty] private string? _leftOutText;

    /// <summary>The user says that a backup without its file is of this model.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private bool _isOriginConfirmed;

    public bool CanEdit => !IsWriting;
    public bool HasList => !IsLoading && Items.Count > 0;
    public bool IsEmpty => !IsLoading && Items.Count == 0 && ErrorTitle is null;

    // ---- The list of backups ----

    /// <summary>The page was opened. Reads the backups once and never throws; <see cref="ReloadCommand"/> reads them again.</summary>
    public Task LoadAsync() => _load ??= ReadAsync();

    [RelayCommand(CanExecute = nameof(CanReload))]
    private Task ReloadAsync() => _load = ReadAsync();
    private bool CanReload() => CanEdit && !IsLoading;

    private async Task ReadAsync()
    {
        IsLoading = true;
        ErrorTitle = ErrorMessage = ErrorDetail = null;
        var keep = Selected?.Entry.Path;
        try
        {
            var list = await _backups.ListAsync(ModelIdentity.PathOf(_instance), _snapshot.DatabaseId);
            var (rows, foreign) = await Task.Run(() => RowsOf(list));
            Items = rows;
            LeftOutText = LeftOut(list.OfOtherFiles + foreign, list.Unreadable);
            Selected = rows.FirstOrDefault(r => r.Entry.Path == keep) ?? rows.FirstOrDefault();
        }
        catch (Exception ex) // the page does not wait for this: whatever it is, it is shown, never "no backups"
        {
            Items = [];
            Selected = null;
            LeftOutText = null;
            (ErrorTitle, ErrorMessage, ErrorDetail) = ("Não foi possível ler a pasta de backups", "O modelo continua como estava.", $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>The ones of this file first. One without a file and without any object of this model is of another one.</summary>
    private (IReadOnlyList<BackupRow> Rows, int Foreign) RowsOf(BackupList list)
    {
        var values = new ModelValues(_snapshot);
        var isPathKnown = ModelIdentity.PathOf(_instance) is not null;
        var all = _restoreMeasure is null || list.Measures.Count == 0 ? list.Backups
            : list.Backups.Concat(list.Measures).OrderByDescending(b => b.Backup.CreatedAt).ThenByDescending(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var rows = all.Select(b =>
        {
            if (b.Backup.Measure is { } measure)
                return new BackupRow(b, RestorePlanner.Plan(measure, _snapshot).Current is not null || measure.Deleted is not null && _snapshot.FindTable(measure.Table) is not null ? 1 : 0, 1, isPathKnown);
            if (b.Backup.Removals is { } columns) return new BackupRow(b, columns.Count(c => _snapshot.FindTable(c.Table) is not null), columns.Count, isPathKnown);
            var objects = b.Backup.Changes.DistinctBy(c => (ModelChange.KindOf(c.Property), c.Table.ToUpperInvariant(), c.Name.ToUpperInvariant())).ToList();
            return new BackupRow(b, objects.Count(c => values.Find(c.Table, c.Name, c.Property) is not null), objects.Count, isPathKnown);
        }).ToList();
        var shown = rows.Where(r => !r.IsUnknown || r.Matches > 0).OrderBy(r => r.IsUnknown).ToList();
        return (shown, rows.Count - shown.Count);
    }

    private static string? LeftOut(int others, int unreadable)
    {
        var parts = new List<string>();
        if (others > 0) parts.Add(TableItem.Plural(others, "backup é de outro arquivo", "backups são de outros arquivos"));
        if (unreadable > 0) parts.Add(TableItem.Plural(unreadable, "arquivo da pasta está danificado ou não é um backup", "arquivos da pasta estão danificados ou não são backups"));
        return parts.Count == 0 ? null : $"Não aparecem aqui: {string.Join("; ", parts)}.";
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try { _backups.OpenFolder(Selected?.Entry.Path); }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta", _backups.Folder, ex); }
    }

    // ---- The chosen backup ----

    partial void OnSelectedChanged(BackupRow? value)
    {
        IsOriginConfirmed = false;
        _markedTogether = null;
        // What can be restored first; the order of the backup inside each part.
        if (value?.Entry.Backup.Measure is { } measure)
        {
            var plan = RestorePlanner.Plan(measure, _snapshot);
            AlreadyThere = plan.State == RestoreState.AlreadyThere ? 1 : 0;
            Rows = AlreadyThere > 0 ? [] : [new MeasureBackupRow(plan, value.Entry.IsTrusted, OnMarked)];
        }
        else if (value?.Entry.Backup.Removals is { } removals)
        {
            var columns = new List<RemovedColumnRow>();
            foreach (var removed in removals)
            {
                RemovedColumnRow? row = null;
                row = new(removed, _snapshot, () => OnColumnMarked(row!), value.Entry.IsTrusted, value.Entry.Backup.Steps?.FirstOrDefault(s => s.Table == removed.Table),
                    removals.Where(c => c != removed && removed.IsFromQuery && c.IsFromQuery && c.Table == removed.Table).ToList());
                columns.Add(row);
            }
            AlreadyThere = columns.Count(c => c.IsThere);
            Rows = columns.Where(c => !c.IsThere).OrderBy(c => !c.CanSelect).ToList();
        }
        else
        {
            var plan = value is null ? [] : RestorePlanner.Plan(value.Entry.Backup, _snapshot);
            AlreadyThere = plan.Count(i => i.State == RestoreState.AlreadyThere);
            Rows = plan.Where(i => i.State != RestoreState.AlreadyThere)
                .OrderBy(i => !i.CanRestore)
                .Select(i => new RestoreRow(i, OnMarked)).ToList();
        }
        SelectedRow = Rows.FirstOrDefault();
        OnMarked();
        foreach (var name in new[] { nameof(AlreadyThere), nameof(AlreadyThereText), nameof(NeedsConfirmation), nameof(ConfirmText), nameof(HasRows), nameof(NothingText), nameof(CanMark), nameof(HasChanged) })
            OnPropertyChanged(name);
    }

    public int AlreadyThere { get; private set; }
    private bool IsMeasure => Selected?.Entry.Backup.Measure is not null;
    private bool DeletesMeasure => Selected?.Entry.Backup.Measure?.Created is not null;
    private bool IsRemoval => Selected?.Entry.Backup.IsRemoval == true;
    public string? AlreadyThereText => AlreadyThere == 0 || Rows.Count == 0 ? null
        : IsRemoval ? TableItem.Plural(AlreadyThere, "coluna já está no modelo.", "colunas já estão no modelo.") : AlreadyThere == 1 ? "1 valor já é igual ao do backup." : $"{AlreadyThere} valores já são iguais aos do backup.";
    public bool HasRows => Rows.Count > 0;

    /// <summary>Why nothing of this backup can be restored, or null.</summary>
    public string? NothingText => Selected is null || CanMark ? null
        : IsRemoval ? Rows.Count == 0 ? "As colunas deste backup já estão no modelo." : "Nenhuma coluna deste backup pode voltar. O motivo está em cada uma."
        : Rows.Count == 0 ? "O modelo já está igual a este backup."
        : IsMeasure ? "Este backup não pode ser restaurado. O motivo está na medida." : "Nenhum valor deste backup pode ser restaurado. O motivo está em cada um.";

    public bool HasChanged => Rows.Any(r => r.IsWarning);
    public bool CanMark => Rows.Any(r => r.CanSelect);

    public bool NeedsConfirmation => Selected?.IsUnknown == true && CanMark;
    public string ConfirmText => Selected is { } b ? "Confirmo que este backup é deste modelo" : "";

    private List<ValueRow> Marked => Rows.Where(r => r is { IsSelected: true, CanSelect: true }).ToList();
    public int MarkedCount => Marked.Count;
    public string RestoreText => MarkedCount == 0 ? "Restaurar…" : IsMeasure ? DeletesMeasure ? "Excluir a medida…" : "Restaurar o DAX…" : IsRemoval ? $"Recriar {TableItem.Plural(MarkedCount, "coluna", "colunas")}…" : $"Restaurar {TableItem.Plural(MarkedCount, "valor", "valores")}…";
    public string MarkedText => IsMeasure ? $"{MarkedCount} de 1 medida marcada" : IsRemoval ? $"{MarkedCount} de {TableItem.Plural(Rows.Count(r => r.CanSelect), "coluna marcada", "colunas marcadas")}" : $"{MarkedCount} de {TableItem.Plural(Rows.Count(r => r.CanSelect), "valor marcado", "valores marcados")}";

    /// <summary>Why the button is off, or null.</summary>
    public string? Hint => _isStale ? "O modelo foi gravado e ainda não foi lido de novo. Clique em Ler de novo." : !CanMark ? NothingText
        : NeedsConfirmation && !IsOriginConfirmed ? "Confirme que o backup é deste modelo."
        : _markedTogether is not null ? _markedTogether
        : MarkedCount == 0 ? "Marque o que quer restaurar."
        : HasChanged && !IsMeasure ? "O que mudou depois do backup vem desmarcado." : null;

    private bool _isMarkingTogether;
    private string? _markedTogether;

    /// <summary>The columns that left by the same step of a query only come back together.</summary>
    private void OnColumnMarked(RemovedColumnRow row)
    {
        if (_isMarkingTogether || row is null) return;
        _isMarkingTogether = true;
        try
        {
            var others = Rows.OfType<RemovedColumnRow>().Where(r => r != row && r.CanSelect && row.Column.IsFromQuery && r.Column.IsFromQuery && r.Column.Table == row.Column.Table).ToList();
            foreach (var other in others) other.IsSelected = row.IsSelected;
            _markedTogether = others.Count == 0 ? null
                : $"{others.Count + 1} colunas de {row.Column.Table} {(row.IsSelected ? "marcadas" : "desmarcadas")} juntas: saíram pela mesma etapa.";
        }
        finally { _isMarkingTogether = false; }
        OnMarked();
    }

    private void OnMarked()
    {
        foreach (var name in new[] { nameof(MarkedCount), nameof(RestoreText), nameof(MarkedText), nameof(Hint) }) OnPropertyChanged(name);
        RestoreCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ToggleRow()
    {
        if (SelectedRow is { CanSelect: true } row && CanEdit) row.IsSelected = !row.IsSelected;
    }

    // ---- Writing ----

    private bool CanRestore() => !IsWriting && !_isStale && MarkedCount > 0 && (!NeedsConfirmation || IsOriginConfirmed);

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        if (Selected is not { } backup) return;
        ErrorTitle = ErrorMessage = ErrorDetail = null;
        if (Marked is [MeasureBackupRow measure])
        {
            if (await _restoreMeasure!(backup.Entry, ProposalText.ForRestore(measure.Plan, backup.When, backup.IsUnknown)) is { } why) ShowError(why.Title, why.Message, why.Detail);
            return;
        }
        if (backup.Entry.Backup.IsRemoval)
        {
            var columns = Marked.OfType<RemovedColumnRow>().Select(r => r.Column).ToList();
            var from = $"Backup de {backup.When}." + (backup.IsUnknown ? $" Não deu para saber de que arquivo ele é. Você confirmou que é deste modelo: {backup.MatchText}." : "");
            var problem = await _writes.RestoreColumnsAsync(backup.Entry, columns,
                DeleteColumnsViewModel.RecreationQuestion(columns, $"Recriar {TableItem.Plural(columns.Count, "coluna", "colunas")}?", from));
            if (problem is not null) ShowError(problem.Title, problem.Message, problem.Detail);
            return;
        }
        var marked = Marked.OfType<RestoreRow>().ToList();

        var lines = marked.Take(5).Select(r => $"{r.Reference}{ChangeText.Where(r.Table, r.Item.Property)}: " + (r.IsDax ? "a organização do DAX de antes" : $"{Short(r.CurrentText)} → {Short(r.NewText)}")).ToList();
        if (marked.Count > 5) lines.Add($"e mais {marked.Count - 5} (veja todos na lista)");
        var parts = new List<string> { $"Backup de {backup.When}.", string.Join("\n", lines) };
        if (marked.Count(r => r.Item.State == RestoreState.Changed) is > 0 and var newer)
            parts.Add($"Atenção: {TableItem.Plural(newer, "valor mudou depois deste backup e será substituído", "valores mudaram depois deste backup e serão substituídos")}.");
        if (marked.Where(r => r.LosesComments).Select(r => r.Reference).ToList() is { Count: > 0 } lost)
            parts.Add($"Comentários do DAX atual que não estão no backup vão se perder: {string.Join(", ", lost.Take(5))}{(lost.Count > 5 ? $" e mais {lost.Count - 5}" : "")}.");
        if (backup.IsUnknown) parts.Add($"Não deu para saber de que arquivo é o backup. Você confirmou que é deste modelo: {backup.MatchText}.");
        parts.Add("Antes, os valores atuais vão para um backup novo. O Ctrl+Z do Power BI não desfaz: use Desfazer aqui. Depois, salve o arquivo no Power BI Desktop.");

        var n = TableItem.Plural(marked.Count, "valor", "valores");
        var failure = await _writes.RunAsync(marked.Select(r => r.Item.ToChange()).ToList(),
            new($"Restaurar {n}?", string.Join("\n\n", parts), $"Restaurar {n}"), WriteKind.Restore);
        if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
    }

    private static string Short(string text) => ValueRow.OneLine(text, 60);

    private void ShowError(string title, string message, Exception? detail) =>
        (Restored, ErrorTitle, ErrorMessage, ErrorDetail) = (null, title, message, detail is null ? null : $"{detail.GetType().Name}: {detail.Message}");
}
