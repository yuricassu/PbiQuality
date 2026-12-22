using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>One description of the spreadsheet next to the one in the model.</summary>
public sealed class SheetRow(SheetItem item, Action changed) : ValueRow(item.IsSelectedAtFirst, changed)
{
    public SheetItem Item { get; } = item;
    public override bool CanSelect => Item.CanWrite;
    public override string Reference => Item.Property is { } property ? ChangeText.Reference(Item.Table, Item.Name, property)
        : Item.Name.Length > 0 ? $"{Item.Table}[{Item.Name}]" : Item.Table;

    private string TypeText => Item.Property is not { } property ? "" : ModelChange.KindOf(property) switch
    {
        ModelObjectKind.Measure => $"Medida de {Item.Table}",
        ModelObjectKind.Column => "Coluna",
        _ => "Tabela",
    };

    public override string Caption => string.Join(" · ", new[] { TypeText, $"linha {Item.Line}" }.Where(t => t.Length > 0));

    /// <summary>Without one, "(sem descrição)" in every row would only be noise.</summary>
    public override bool HasCurrent => Item.Current.Length > 0;
    public override bool IsCurrentEmpty => false;
    public override bool IsNewEmpty => false;
    public override string CurrentText => Item.Current;
    public override string NewText => Item.Text;
    public override string NewLabel => "Nova";
    public override string SelectName => $"Gravar a descrição de {Reference}";

    public bool Replaces => Item.State is SheetState.Replaces or SheetState.Changed;
    public override bool IsWarning => Item.State == SheetState.Changed || Item.IsDoubtful;

    public override string? StateText => ChangeText.Sentences(Item.State == SheetState.Replaces ? "Já tem descrição, que será substituída." : null,
        Item.Note, Item.State == SheetState.Changed ? "Gravar descarta essa mudança." : null) is { Length: > 0 } text ? text : null;

    /// <summary>Without the brackets and dots that only make sense to the eye.</summary>
    private string SpokenName => Item.Name.Length == 0 ? $"Tabela {Item.Table}"
        : (Item.Property is { } property ? ModelChange.KindOf(property) == ModelObjectKind.Measure ? "Medida " : "Coluna " : "") + $"{Item.Name}, da tabela {Item.Table}";

    public override string AccessibleName =>
        $"{SpokenName}, linha {Item.Line}, {(HasCurrent ? $"atual: {CurrentLine}, " : "")}nova: {NewLine}.{(StateText is null ? "" : $" {StateText}")}" + MarkText;

    public bool Matches(string term) => Reference.ContainsText(term) || Item.Table.ContainsText(term) || Item.Text.ContainsText(term) || Item.Current.ContainsText(term);
}

public enum SheetFilter
{
    New,
    Described,
    LeftOut,
    All,
}

/// <summary>
/// "Descrever por planilha": export the objects, fill "Nova descrição" in Excel and bring it back. Writes what the user
/// marked in one go, through the same confirmation, backup and Desfazer as any other write.
/// </summary>
public sealed partial class SheetViewModel : ObservableObject
{
    private readonly ModelSnapshot _snapshot;
    private readonly PowerBiInstance _instance;
    private readonly ModelWriteFlow _writes;
    private readonly IUserFiles _files;
    private readonly Func<bool, IReadOnlyList<SheetTarget>> _targets;
    private bool _isWritten;
    private bool _isMarking; // many rows at once: the texts are worked out only at the end

    /// <param name="targets">The objects to export: only what is missing, or (true) all of them.</param>
    public SheetViewModel(ModelSnapshot snapshot, PowerBiInstance instance, ModelWriteFlow writes, IUserFiles files, Func<bool, IReadOnlyList<SheetTarget>> targets)
    {
        (_snapshot, _instance, _writes, _files, _targets) = (snapshot, instance, writes, files, targets);
        _writes.WritingChanged += writing => IsWriting = writing; // same lifetime as this page
        _writes.ProgressChanged += text => ProgressText = text;
        _writes.Written += _ => _isWritten |= IsImporting;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(IsBusy), nameof(CanMarkVisible))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(ChooseCommand))]
    private bool _isWriting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSteps), nameof(IsBusy))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(ChooseCommand))]
    private bool _isLoading;

    public bool IsBusy => IsLoading || IsWriting;
    public bool CanEdit => !IsWriting;

    /// <summary>The write in progress came from here: its result opens on the page of what was written.</summary>
    public bool IsImporting { get; private set; }

    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _errorDetail;

    // ---- Export ----

    [ObservableProperty] private string? _exportMessage;

    private IReadOnlyList<SheetTarget> _missing = [];
    public int MissingCount => _missing.Count;
    public string ExportMissingText => MissingCount == 0 ? "Exportar o que falta…" : $"Exportar o que falta ({MissingCount})…";

    /// <summary>The rules ended: what is missing is what they say, without what was ignored.</summary>
    public void UpdateMissing()
    {
        _missing = _targets(false);
        OnPropertyChanged(nameof(MissingCount));
        OnPropertyChanged(nameof(ExportMissingText));
        ExportMissingCommand.NotifyCanExecuteChanged();
    }

    private bool HasMissing() => MissingCount > 0;

    [RelayCommand(CanExecute = nameof(HasMissing))]
    private Task ExportMissingAsync() => ExportAsync(_missing, "descricoes-que-faltam.csv");

    [RelayCommand]
    private Task ExportAllAsync() => ExportAsync(_targets(true), "descricoes.csv");

    private async Task ExportAsync(IReadOnlyList<SheetTarget> rows, string suggestedName)
    {
        ExportMessage = null;
        if (_files.PickCsvDestination(suggestedName) is not { } path) return;
        try
        {
            await _files.WriteTextAsync(path, DescriptionSheet.Export(_snapshot, _instance.FileName, rows));
            ExportMessage = $"{TableItem.Plural(rows.Count, "item exportado", "itens exportados")} para {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExportMessage = $"Não foi possível salvar. Se o arquivo está aberto no Excel, feche-o e tente de novo.";
        }
    }

    // ---- Import ----

    private DescriptionSheet? _sheet;

    [ObservableProperty] private string? _sheetName;

    /// <summary>A sheet still to be written when the model was read again: it was compared with values that may no longer be there.</summary>
    public bool WasLeft => HasSheet && !_isWritten;

    /// <summary>Why the sheet that was open is not, or null.</summary>
    [ObservableProperty] private string? _notice;

    public bool HasSheet => _sheet is not null;
    public bool ShowsSteps => _sheet is null && !IsLoading;

    private bool CanChoose() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanChoose))]
    private async Task ChooseAsync()
    {
        if (_files.PickCsv() is not { } path) return;
        ErrorTitle = ErrorMessage = ErrorDetail = ExportMessage = Notice = null;
        IsLoading = true;
        var name = Path.GetFileName(path);
        try
        {
            var bytes = await _files.ReadBytesAsync(path, CsvReader.MaxBytes);
            Open(await Task.Run(() => DescriptionSheet.Read(CsvReader.Read(bytes), _snapshot, _instance.FileName)), name);
        }
        catch (SheetException ex)
        {
            Open(null, null);
            ShowError($"Não foi possível usar {name}", ex.Message, null);
        }
        catch (Exception ex) // the user chose any file: whatever happens is told, and nothing was written
        {
            Open(null, null);
            ShowError($"Não foi possível ler {name}", "O modelo continua como estava. Confira se o arquivo ainda existe e pode ser aberto.", ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Open(DescriptionSheet? sheet, string? name)
    {
        (_sheet, SheetName) = (sheet, name);
        // The ones already equal have nothing to be decided: only counted.
        _rows = sheet?.Items.Where(i => i.State != SheetState.Same).Select(i => new SheetRow(i, OnMarked)).ToList() ?? [];
        IsOriginConfirmed = false;
        SearchText = "";
        Filter = _rows.Any(IsNew) ? SheetFilter.New : _rows.Any(r => r.Replaces) ? SheetFilter.Described : SheetFilter.All;
        Refresh();
        OnPropertyChanged(string.Empty); // everything on the page is about the sheet
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private IReadOnlyList<SheetRow> _rows = [];
    private static bool IsNew(SheetRow row) => row.Item.State == SheetState.New;

    [ObservableProperty] private IReadOnlyList<SheetRow> _visible = [];
    [ObservableProperty] private SheetRow? _selectedRow;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewFilter), nameof(IsDescribedFilter), nameof(IsLeftOutFilter), nameof(IsAllFilter))]
    private SheetFilter _filter;

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnFilterChanged(SheetFilter value) => Refresh();

    private void Refresh()
    {
        var term = SearchText.Trim();
        Visible = _rows.Where(r => Filter switch
        {
            SheetFilter.New => IsNew(r),
            SheetFilter.Described => r.Replaces,
            SheetFilter.LeftOut => !r.CanSelect,
            _ => true,
        } && (term.Length == 0 || r.Matches(term))).ToList();
        SelectedRow = Visible.FirstOrDefault();
        OnPropertyChanged(nameof(NoResults));
        NotifyMarks();
    }

    public bool HasRows => _rows.Count > 0;
    public bool NoResults => HasRows && Visible.Count == 0;

    /// <summary>The sheet is fine, but there is nothing in it to write.</summary>
    public string? NothingText => _sheet is null || HasRows ? null
        : _sheet.Items.Count > 0 ? "O modelo já tem todas as descrições desta planilha."
        : "A coluna Nova descrição está vazia. Preencha, salve a planilha e escolha de novo.";

    public bool IsNewFilter { get => Filter == SheetFilter.New; set { if (value) Filter = SheetFilter.New; } }
    public bool IsDescribedFilter { get => Filter == SheetFilter.Described; set { if (value) Filter = SheetFilter.Described; } }
    public bool IsLeftOutFilter { get => Filter == SheetFilter.LeftOut; set { if (value) Filter = SheetFilter.LeftOut; } }
    public bool IsAllFilter { get => Filter == SheetFilter.All; set { if (value) Filter = SheetFilter.All; } }

    public bool HasNew => _rows.Any(IsNew);
    public bool HasDescribed => _rows.Any(r => r.Replaces);
    public bool HasLeftOut => _rows.Any(r => !r.CanSelect);
    public string NewChip => $"Novas {_rows.Count(IsNew)}";
    public string DescribedChip => $"Já têm descrição {_rows.Count(r => r.Replaces)}";
    public string LeftOutChip => $"Não entram {_rows.Count(r => !r.CanSelect)}";
    public string AllChip => $"Todas {_rows.Count}";

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        Filter = SheetFilter.All;
    }

    // ---- What the user should know about the file ----

    /// <summary>What has nothing to be decided, or null: "3 já são iguais no modelo. 40 linhas estão sem descrição nova."</summary>
    public string? QuietText => _sheet is null ? null : ChangeText.Sentences(
        _sheet.Items.Count(i => i.State == SheetState.Same) is > 0 and var same && HasRows ? $"{TableItem.Plural(same, "descrição já é igual", "descrições já são iguais")} no modelo." : null,
        _sheet.Blank > 0 ? $"{TableItem.Plural(_sheet.Blank, "linha está", "linhas estão")} sem descrição nova e não {(_sheet.Blank == 1 ? "muda" : "mudam")} nada." : null) is { Length: > 0 } text ? text : null;

    public bool NeedsAccentCheck => _sheet?.CheckAccents == true && HasRows;
    public bool NeedsConfirmation => _sheet?.OtherFile is not null && _rows.Any(r => r.CanSelect);
    public string OriginHelp => _sheet?.OtherFile is { } other ? $"Ela foi exportada de \"{other}\", e o arquivo aberto é \"{_instance.FileName}\"." : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isOriginConfirmed;

    // ---- What will be written ----

    private List<SheetRow> Marked => _rows.Where(r => r is { IsSelected: true, CanSelect: true }).ToList();
    public int MarkedCount => _rows.Count(r => r is { IsSelected: true, CanSelect: true });
    public string MarkedText => MarkedCount == 0 ? "Nada a gravar ainda" : $"A gravar: {TableItem.Plural(MarkedCount, "descrição", "descrições")}";
    public string ApplyText => MarkedCount == 0 ? "Gravar" : $"Gravar {TableItem.Plural(MarkedCount, "descrição", "descrições")}";

    /// <summary>Why the button is off, or what the marks do not show.</summary>
    public string? Hint => !_rows.Any(r => r.CanSelect) ? "Nenhuma linha pode ser gravada. O motivo está em cada uma."
        : NeedsConfirmation && !IsOriginConfirmed ? "Marque a caixa acima para liberar a gravação."
        : MarkedCount - Visible.Count(r => r is { IsSelected: true, CanSelect: true }) is > 0 and var outside ? $"Inclui {outside} fora da lista atual."
        : MarkedCount == 0 ? "Marque o que quer gravar."
        : HasDescribed && !Marked.Any(r => r.Replaces) ? "As que já têm descrição vêm desmarcadas." : null;

    private void OnMarked()
    {
        if (!_isMarking) NotifyMarks();
    }

    private void NotifyMarks()
    {
        foreach (var name in new[] { nameof(MarkedCount), nameof(MarkedText), nameof(ApplyText), nameof(Hint), nameof(AreVisibleMarked), nameof(CanMarkVisible) }) OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Of the list on screen: true, false or, when only some are marked, null. Setting it marks the whole list, or unmarks it when it already is.</summary>
    public bool? AreVisibleMarked // the value set is not used on purpose: from "some", a check box would go to "none"
    {
        get
        {
            var (can, marked) = (Visible.Count(r => r.CanSelect), Visible.Count(r => r is { IsSelected: true, CanSelect: true }));
            return marked == 0 ? false : marked == can ? true : null;
        }
        set
        {
            var mark = AreVisibleMarked != true;
            _isMarking = true;
            foreach (var row in Visible.Where(r => r.CanSelect)) row.IsSelected = mark;
            _isMarking = false;
            NotifyMarks();
        }
    }

    public bool CanMarkVisible => CanEdit && Visible.Any(r => r.CanSelect);

    [RelayCommand]
    private void ToggleRow()
    {
        if (SelectedRow is { CanSelect: true } row && CanEdit) row.IsSelected = !row.IsSelected;
    }

    private bool CanApply() => !IsBusy && MarkedCount > 0 && (!NeedsConfirmation || IsOriginConfirmed);

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var marked = Marked;
        ErrorTitle = ErrorMessage = ErrorDetail = null;
        IsImporting = true;
        try
        {
            var failure = await _writes.RunAsync(marked.Select(r => r.Item.ToChange()).ToList(),
                DetailsConfirmation.ForSheet(marked, SheetName ?? "", _sheet?.OtherFile), WriteKind.Write);
            if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
        }
        finally
        {
            IsImporting = false;
        }
    }

    private void ShowError(string title, string message, Exception? detail) =>
        (ErrorTitle, ErrorMessage, ErrorDetail) = (title, message, detail is null ? null : $"{detail.GetType().Name}: {detail.Message}");
}
