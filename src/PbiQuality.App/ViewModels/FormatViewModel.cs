using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tom;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

public enum FormatFilter
{
    ToFormat,
    Unchanged,
    Rejected,
}

/// <summary>
/// What was written in this session. Lives in MainViewModel so it survives the reload that follows a write,
/// and drives the success message, Desfazer and the footer.
/// </summary>
/// <param name="Changes">What was applied, in the direction it was applied.</param>
/// <param name="IsUndo">True when this write restored the originals (then there is nothing more to undo).</param>
public sealed record WriteBatch(
    string DatabaseId, IReadOnlyList<MeasureChange> Changes, IReadOnlyList<SkippedChange> Skipped, string BackupPath, bool IsUndo);

/// <summary>One measure in the format page: its expression now, formatted, and whether it can be written.</summary>
public sealed partial class FormatItem : ObservableObject
{
    public FormatItem(MeasureSnapshot measure, DaxFormatResult result)
    {
        Table = measure.Table;
        Name = measure.Name;
        Before = measure.Expression;
        After = result.Text;

        // A measure with an engine error is left alone: the error may come from DAX the formatter misreads.
        (Status, Reason) = measure.ErrorMessage is not null && result.Status == DaxFormatStatus.Formatted
            ? (DaxFormatStatus.Rejected, "a medida tem erro no Power BI")
            : (result.Status, result.Status == DaxFormatStatus.Rejected ? ShortReason(result.Reason) : null);
        _isSelected = Status == DaxFormatStatus.Formatted;
    }

    public string Table { get; }
    public string Name { get; }
    public string Before { get; }
    public string After { get; }
    public DaxFormatStatus Status { get; }
    public string? Reason { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    private bool _isSelected;

    public bool CanSelect => Status == DaxFormatStatus.Formatted;
    public bool IsFormatted => Status == DaxFormatStatus.Formatted;
    public bool IsRejected => Status == DaxFormatStatus.Rejected;
    public string Reference => $"[{Name}]";

    public string StateText => Status switch
    {
        DaxFormatStatus.Formatted => "Será formatada",
        DaxFormatStatus.Unchanged => "Já formatada",
        _ => $"Não formatável: {Reason}",
    };

    public SymbolRegular Icon => Status switch
    {
        DaxFormatStatus.Formatted => SymbolRegular.Edit16,
        DaxFormatStatus.Unchanged => SymbolRegular.Checkmark16,
        _ => SymbolRegular.Info16,
    };

    /// <summary>What the preview shows: the formatted text, or the original when nothing will change.</summary>
    public string Preview => (Status == DaxFormatStatus.Formatted ? After : Before).Trim('\r', '\n');

    public string AutomationName => $"{Name}, {Table}, {StateText}{(CanSelect ? IsSelected ? ", marcada" : ", desmarcada" : "")}";

    public MeasureChange ToChange() => new(Table, Name, Before, After);

    private static string ShortReason(string? reason) =>
        reason == DaxFormatter.InvalidReason ? "erro de sintaxe" : "a verificação de segurança falhou";
}

/// <summary>
/// "Formatar DAX": formats every measure locally, shows before/after and writes the selected ones after
/// confirmation and a backup (CLAUDE.md rule 2). The only page that changes the model.
/// </summary>
public sealed partial class FormatViewModel : ObservableObject
{
    private readonly ModelSnapshot _snapshot;
    private readonly PowerBiInstance _instance;
    private readonly IModelService _models;
    private readonly IBackupStore _backups;
    private readonly IConfirmationService _confirm;
    private List<FormatItem> _all = [];

    public FormatViewModel(
        ModelSnapshot snapshot, PowerBiInstance instance, IModelService models, IBackupStore backups,
        IConfirmationService confirm, WriteBatch? lastWrite = null)
    {
        _snapshot = snapshot;
        _instance = instance;
        _models = models;
        _backups = backups;
        _confirm = confirm;
        LastWrite = lastWrite?.DatabaseId == snapshot.DatabaseId ? lastWrite : null;
    }

    /// <summary>Raised after a write (even a partial one); the window then reads the model again.</summary>
    public event Action<WriteBatch>? Written;

    /// <summary>Raised when writing starts and ends, so the window can block reloading and closing meanwhile.</summary>
    public event Action<bool>? WritingChanged;

    public ObservableCollection<FormatItem> Visible { get; } = [];

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private int _toFormatCount;
    [ObservableProperty] private int _unchangedCount;
    [ObservableProperty] private int _rejectedCount;
    [ObservableProperty] private FormatItem? _selectedItem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyText), nameof(NothingSelected))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private int _selectedCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(UndoCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _isWriting;

    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _errorDetail;
    [ObservableProperty] private FormatFilter _filter = FormatFilter.ToFormat;
    [ObservableProperty] private string _searchText = "";

    public WriteBatch? LastWrite { get; }
    public bool HasLastWrite => LastWrite is not null;
    public bool CanUndoLastWrite => LastWrite is { IsUndo: false, Changes.Count: > 0 };

    public string LastWriteTitle => LastWrite switch
    {
        null => "",
        { IsUndo: true } w => $"{TableItem.Plural(w.Changes.Count, "medida restaurada", "medidas restauradas")}",
        { Changes.Count: 0 } => "Nenhuma medida foi gravada",
        var w => $"{TableItem.Plural(w.Changes.Count, "medida formatada", "medidas formatadas")}",
    };

    public string LastWriteMessage
    {
        get
        {
            if (LastWrite is null) return "";
            var skipped = LastWrite.Skipped.Count == 0 ? "" :
                $" {TableItem.Plural(LastWrite.Skipped.Count, "medida foi pulada porque mudou", "medidas foram puladas porque mudaram")} no Power BI desde a leitura.";
            return LastWrite.Changes.Count == 0
                ? $"{TableItem.Plural(LastWrite.Skipped.Count, "medida foi pulada porque mudou", "medidas foram puladas porque mudaram")} no Power BI desde a leitura. Revise a prévia e grave de novo."
                : $"Salve o arquivo no Power BI Desktop (Ctrl+S) para manter a alteração.{skipped}";
        }
    }

    public Wpf.Ui.Controls.InfoBarSeverity LastWriteSeverity =>
        LastWrite is { Changes.Count: > 0, Skipped.Count: 0 } ? Wpf.Ui.Controls.InfoBarSeverity.Success : Wpf.Ui.Controls.InfoBarSeverity.Warning;

    public int TotalCount => _all.Count;

    public string Subtitle => IsLoading || TotalCount == 0 ? "" :
        $"{TableItem.Plural(TotalCount, "medida", "medidas")} · {ToFormatCount} a formatar · {TableItem.Plural(UnchangedCount, "já formatada", "já formatadas")} · {TableItem.Plural(RejectedCount, "não formatável", "não formatáveis")}";

    public string ToFormatChip => $"A formatar {ToFormatCount}";
    public string UnchangedChip => $"Já formatadas {UnchangedCount}";
    public string RejectedChip => $"Não formatáveis {RejectedCount}";
    public bool HasUnchanged => UnchangedCount > 0;
    public bool HasRejected => RejectedCount > 0;

    public bool NoMeasures => !IsLoading && TotalCount == 0;
    public bool AllFormatted => !IsLoading && TotalCount > 0 && ToFormatCount == 0 && RejectedCount == 0;
    public bool NoneFormattable => !IsLoading && TotalCount > 0 && ToFormatCount == 0 && RejectedCount > 0;
    public bool HasList => !IsLoading && TotalCount > 0;
    public bool NoResults => HasList && Visible.Count == 0 && !string.IsNullOrWhiteSpace(SearchText);
    public bool NothingSelected => SelectedCount == 0;
    public bool CanEdit => !IsWriting;
    public bool HasToFormat => ToFormatCount > 0;
    public bool CanSelectVisible => Filter == FormatFilter.ToFormat;
    public string AllFormattedText => UnchangedCount == 1 ? "A medida já está formatada." : $"Todas as {UnchangedCount} medidas já estão formatadas.";

    public string ApplyText => SelectedCount == 0 ? "Gravar formatação" : $"Gravar formatação ({SelectedCount})";

    public string NothingToFormatText =>
        $"Nada a formatar: {TableItem.Plural(UnchangedCount, "medida já está formatada", "medidas já estão formatadas")} e {TableItem.Plural(RejectedCount, "fica como está", "ficam como estão")}.";

    public bool IsToFormatFilter { get => Filter == FormatFilter.ToFormat; set { if (value) Filter = FormatFilter.ToFormat; } }
    public bool IsUnchangedFilter { get => Filter == FormatFilter.Unchanged; set { if (value) Filter = FormatFilter.Unchanged; } }
    public bool IsRejectedFilter { get => Filter == FormatFilter.Rejected; set { if (value) Filter = FormatFilter.Rejected; } }

    /// <summary>Header check box: all visible selectable measures checked (true), none (false) or some (null).</summary>
    public bool? AllVisibleSelected
    {
        get
        {
            var selectable = Visible.Where(i => i.CanSelect).ToList();
            if (selectable.Count == 0 || selectable.All(i => !i.IsSelected)) return false;
            return selectable.All(i => i.IsSelected) ? true : null;
        }
        set
        {
            // Clicking the mixed state checks everything, as in Windows.
            var check = value != false || AllVisibleSelected is null;
            foreach (var i in Visible.Where(i => i.CanSelect)) i.IsSelected = check;
        }
    }

    /// <summary>Formats every measure off the UI thread.</summary>
    public async Task LoadAsync()
    {
        var measures = _snapshot.Tables.SelectMany(t => t.Measures).ToList();
        var items = await Task.Run(() => measures.Select(m => new FormatItem(m, DaxFormatter.Format(m.Expression))).ToList());

        foreach (var i in _all) i.PropertyChanged -= OnItemChanged;
        _all = items.OrderBy(i => i.Status switch { DaxFormatStatus.Formatted => 0, DaxFormatStatus.Rejected => 1, _ => 2 })
            .ThenBy(i => i.Table, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var i in _all) i.PropertyChanged += OnItemChanged;

        ToFormatCount = _all.Count(i => i.Status == DaxFormatStatus.Formatted);
        UnchangedCount = _all.Count(i => i.Status == DaxFormatStatus.Unchanged);
        RejectedCount = _all.Count(i => i.Status == DaxFormatStatus.Rejected);
        SelectedCount = _all.Count(i => i.IsSelected);
        if (ToFormatCount == 0) Filter = RejectedCount > 0 ? FormatFilter.Rejected : FormatFilter.Unchanged;
        IsLoading = false;
        Refresh();
        OnPropertyChanged(string.Empty); // counts, chips and states all at once
    }

    /// <summary>Opens the page with this measure in the preview (from the Medidas page).</summary>
    public void Select(string table, string name)
    {
        var item = _all.FirstOrDefault(i => i.Table == table && i.Name == name);
        if (item is null) return;
        SearchText = "";
        Filter = item.Status switch
        {
            DaxFormatStatus.Formatted => FormatFilter.ToFormat,
            DaxFormatStatus.Unchanged => FormatFilter.Unchanged,
            _ => FormatFilter.Rejected,
        };
        SelectedItem = item;
    }

    public FormatItem? Find(string table, string name) => _all.FirstOrDefault(i => i.Table == table && i.Name == name);

    partial void OnFilterChanged(FormatFilter value)
    {
        OnPropertyChanged(nameof(IsToFormatFilter));
        OnPropertyChanged(nameof(IsUnchangedFilter));
        OnPropertyChanged(nameof(IsRejectedFilter));
        OnPropertyChanged(nameof(CanSelectVisible));
        Refresh();
    }

    partial void OnSearchTextChanged(string value) => Refresh();

    private void Refresh()
    {
        var selected = SelectedItem;
        Visible.Clear();
        foreach (var i in _all.Where(Matches)) Visible.Add(i);
        SelectedItem = selected is not null && Visible.Contains(selected) ? selected : Visible.FirstOrDefault();
        OnPropertyChanged(nameof(NoResults));
        OnPropertyChanged(nameof(AllVisibleSelected));
    }

    private bool Matches(FormatItem i)
    {
        var status = Filter switch
        {
            FormatFilter.ToFormat => DaxFormatStatus.Formatted,
            FormatFilter.Unchanged => DaxFormatStatus.Unchanged,
            _ => DaxFormatStatus.Rejected,
        };
        if (i.Status != status) return false;
        var q = SearchText.Trim();
        return q.Length == 0
            || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || i.Table.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FormatItem.IsSelected)) return;
        SelectedCount = _all.Count(i => i.IsSelected);
        OnPropertyChanged(nameof(AllVisibleSelected));
    }

    /// <summary>Space on the focused row checks or unchecks it.</summary>
    [RelayCommand]
    private void ToggleSelected()
    {
        if (SelectedItem is { CanSelect: true } item && !IsWriting) item.IsSelected = !item.IsSelected;
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        Filter = FormatFilter.ToFormat;
    }

    private bool CanApply() => !IsWriting && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var changes = _all.Where(i => i.IsSelected && i.CanSelect).Select(i => i.ToChange()).ToList();
        if (changes.Count == 0) return;

        bool ok;
        var n = TableItem.Plural(changes.Count, "medida", "medidas");
        try
        {
            ok = await _confirm.ConfirmAsync(
                $"Gravar a formatação de {n}?",
                $"{Names(changes)}\n\n" +
                "Só o texto DAX muda; o cálculo continua igual. Antes de gravar, as expressões originais vão para um backup.\n\n" +
                "O Ctrl+Z do Power BI não desfaz esta gravação: use Desfazer aqui. Depois, salve o arquivo no Power BI Desktop.",
                $"Gravar {n}",
                "Cancelar");
        }
        catch (Exception ex)
        {
            ShowError("Nada foi gravado", "Não foi possível abrir a confirmação.", ex);
            return;
        }
        if (!ok) return;

        await WriteAsync(changes, isUndo: false);
    }

    private bool CanUndo() => !IsWriting && CanUndoLastWrite;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (LastWrite is not { IsUndo: false } last) return;
        var changes = UndoChanges(last);
        if (changes.Count == 0)
        {
            ShowError("Nada a desfazer", "As medidas formatadas mudaram no Power BI depois da gravação. Os originais continuam no backup.", null);
            return;
        }

        bool ok;
        var n = TableItem.Plural(changes.Count, "medida", "medidas");
        try
        {
            ok = await _confirm.ConfirmAsync(
                $"Restaurar as expressões originais de {n}?",
                "As medidas voltam ao texto que tinham antes da formatação. Medidas alteradas no Power BI desde então ficam como estão.\n\n" +
                $"Antes de restaurar, o texto atual é salvo em:\n{_backups.Folder}",
                $"Restaurar {n}",
                "Cancelar");
        }
        catch (Exception ex)
        {
            ShowError("Nada foi restaurado", "Não foi possível abrir a confirmação.", ex);
            return;
        }
        if (!ok) return;

        await WriteAsync(changes, isUndo: true);
    }

    /// <summary>
    /// Restores what was written, starting from the expressions as read again after the write (the Desktop may store
    /// them with other line endings); a measure that no longer holds the formatted text is left alone.
    /// </summary>
    private List<MeasureChange> UndoChanges(WriteBatch last)
    {
        var current = _snapshot.Tables.SelectMany(t => t.Measures).ToDictionary(m => (m.Table, m.Name));
        return last.Changes
            .Where(c => current.TryGetValue((c.Table, c.Name), out var m) && DaxFormatter.Normalize(m.Expression) == DaxFormatter.Normalize(c.After))
            .Select(c => new MeasureChange(c.Table, c.Name, current[(c.Table, c.Name)].Expression, c.Before))
            .ToList();
    }

    /// <summary>Up to five "[Medida] (Tabela)" lines and "e mais N".</summary>
    private static string Names(IReadOnlyList<MeasureChange> changes)
    {
        var lines = changes.Take(5).Select(c => $"[{c.Name}] ({c.Table})").ToList();
        if (changes.Count > 5) lines.Add($"e mais {changes.Count - 5}");
        return string.Join("\n", lines);
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        try { _backups.OpenFolder(LastWrite?.BackupPath); }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta", ex.Message, null); }
    }

    private async Task WriteAsync(List<MeasureChange> changes, bool isUndo)
    {
        ErrorTitle = ErrorMessage = ErrorDetail = null;
        IsWriting = true;
        WritingChanged?.Invoke(true);
        try
        {
            ProgressText = "Salvando o backup…";
            string backupPath;
            try
            {
                backupPath = await _backups.SaveAsync(new MeasureBackup(
                    _instance.FileName ?? _snapshot.DatabaseName, _instance.Server, _snapshot.DatabaseId, DateTime.Now,
                    BackupStore.ToolVersion, changes));
            }
            catch (Exception ex)
            {
                ShowError("Nada foi gravado", $"Não foi possível salvar o backup ({ex.Message}). O modelo continua como estava.", ex);
                return;
            }

            ProgressText = isUndo ? "Restaurando no modelo…" : "Gravando no modelo…";
            ApplyResult result;
            try
            {
                result = await _models.ApplyAsync(_instance, _snapshot.DatabaseId, changes);
            }
            catch (Exception ex) when (ex is ModelConnectionException or ModelWriteException)
            {
                ShowError("Nada foi gravado", ex.Message, ex.InnerException ?? ex);
                return;
            }
            catch (Exception ex)
            {
                ShowError("Nada foi gravado", "Erro inesperado ao gravar. O modelo continua como estava.", ex);
                return;
            }

            ProgressText = "Lendo o modelo de novo…";
            Written?.Invoke(new WriteBatch(_snapshot.DatabaseId, result.Applied, result.Skipped, backupPath, isUndo));
        }
        finally
        {
            IsWriting = false;
            WritingChanged?.Invoke(false);
        }
    }

    private void ShowError(string title, string message, Exception? detail)
    {
        ErrorTitle = title;
        ErrorMessage = message;
        ErrorDetail = detail is null ? null : $"{detail.GetType().Name}: {detail.Message}";
    }
}
