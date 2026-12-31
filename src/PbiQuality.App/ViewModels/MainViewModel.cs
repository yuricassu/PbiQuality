using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;

namespace PbiQuality.App.ViewModels;

public enum ShellState
{
    Searching,
    Choosing,
    NoInstance,
    Loading,
    Error,
    Ready,
}

/// <summary>Window-level flow: find Power BI Desktop → choose → load → show the model.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IModelService _models;
    private readonly ISnapshotStore _store;
    private readonly Action<string> _copy;
    private readonly IReportService _reports;
    private readonly IUserFiles _files;
    private readonly IBackupStore? _backups;
    private readonly IConfirmationService? _confirm;
    private readonly IQualityReportStore? _reportStore;
    private readonly IIgnoreStore? _ignoreStore;
    private readonly IHistoryStore? _historyStore;
    private readonly IReportListStore? _reportLists;
    private readonly IStorageService? _storage;
    private readonly VersionServices? _versionServices;
    private readonly IColumnService? _columns;
    private readonly ClaudeServices? _claudeServices;
    private readonly ProposalDesk? _desk;
    private readonly IClaudeLink? _link;
    private Task _sizes = Task.CompletedTask;
    private CancellationTokenSource? _loadCts;

    public MainViewModel(
        IModelService models, ISnapshotStore store, Action<string> copyToClipboard, IReportService reports, IUserFiles files,
        IBackupStore? backups = null, IConfirmationService? confirm = null, IQualityReportStore? reportStore = null,
        IIgnoreStore? ignoreStore = null, INarrator? narrator = null, IHistoryStore? historyStore = null,
        IReportListStore? reportLists = null, IStorageService? storage = null, VersionServices? versions = null,
        IColumnService? columns = null, ClaudeServices? claude = null)
    {
        _columns = columns;
        _versionServices = versions;
        _storage = storage;
        _reportLists = reportLists;
        _historyStore = historyStore;
        Narrator = narrator is null ? null : new NarratorViewModel(narrator);
        _ignoreStore = ignoreStore;
        _reportStore = reportStore;
        _backups = backups;
        _confirm = confirm;
        _models = models;
        _store = store;
        _copy = copyToClipboard;
        _reports = reports;
        _files = files;
        if (claude is null || backups is null || confirm is null) return;
        // One of each for the whole life of the window: what Claude proposed goes on after the model is read again.
        var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Create it on the thread of the window.");
        _claudeServices = claude;
        _desk = new ProposalDesk(claude, ui);
        _desk.Written += OnProposalsWritten;
        _link = claude.Link(_desk, ui);
        Proposals = new ProposalsViewModel(_desk);
        Claude = new ClaudeViewModel(_link, claude.Consent, claude.Blocks, claude.ShowExtension);
    }

    public ObservableCollection<PowerBiInstance> Instances { get; } = [];

    /// <summary>Settings page: the screen reader of Windows.</summary>
    public NarratorViewModel? Narrator { get; }

    /// <summary>"Propostas do Claude"; null when the window was built without the services for it (tests).</summary>
    public ProposalsViewModel? Proposals { get; }

    /// <summary>"Conexão", in the same page; null as above.</summary>
    public ClaudeViewModel? Claude { get; }

    /// <summary>The page "Claude" shows "Conexão", and not "Propostas".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsProposalsView))]
    private bool _showsConnection;
    public bool ShowsProposalsView { get => !ShowsConnection; set { if (value) ShowsConnection = false; } }
    partial void OnShowsConnectionChanged(bool value) => TellClaudePage();
    private bool _isClaudePageOpen, _isViewChosen;

    /// <summary>From the menu it opens where there is something to do; from the footer, in what was clicked.</summary>
    public void OnClaudePageShown(bool isOpen)
    {
        _isClaudePageOpen = isOpen;
        if (isOpen && !_isViewChosen) ShowsConnection = Proposals?.IsNeeded != true;
        _isViewChosen = false;
        TellClaudePage();
    }

    private void TellClaudePage()
    {
        if (Proposals is not null) Proposals.IsOpen = _isClaudePageOpen && !ShowsConnection;
    }

    private void OpenClaudePage(bool connection)
    {
        (ShowsConnection, _isViewChosen) = (connection, !_isClaudePageOpen);
        ProposalsPageRequested?.Invoke();
    }

    [RelayCommand]
    private void OpenConnection()
    {
        OpenClaudePage(connection: true);
        Claude?.FocusOnAction();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching), nameof(IsChoosing), nameof(IsNoInstance), nameof(IsLoading), nameof(IsError), nameof(IsReady), nameof(IsBusy))]
    private ShellState _state = ShellState.Searching;

    /// <summary>Without the report on the screen there is no footer to say that Claude reads it: it stops. While the same one is read again, the desk is paused.</summary>
    partial void OnStateChanged(ShellState value)
    {
        if (value is ShellState.Ready or ShellState.Loading) return;
        _desk?.Pause();
        Claude?.Leave();
    }

    [ObservableProperty] private string _searchMessage = "";
    [ObservableProperty] private string? _searchWarning;
    [ObservableProperty] private PowerBiInstance? _currentInstance;
    [ObservableProperty] private string _loadingStep = "";
    [ObservableProperty] private string _errorTitle = "";
    [ObservableProperty] private string _errorMessage = "";
    [ObservableProperty] private string? _errorDetail;
    [ObservableProperty] private ModelViewModel? _model;

    /// <summary>The page "Versões": the same one while the file is the same, so that reading the model again loses nothing.</summary>
    [ObservableProperty] private VersionsViewModel? _versions;

    [ObservableProperty] private string? _snapshotWarning;

    /// <summary>Last writes and drafts: survive the reload that follows a write. A manual reload clears only the writes.</summary>
    public EditSession Edits { get; } = new();

    /// <summary>True once anything was written to the model in this session: the footer stops saying "somente leitura".</summary>
    [ObservableProperty] private bool _modelChanged;

    /// <summary>The model was just written and not yet read again: an error screen must not say "nada foi alterado".</summary>
    [ObservableProperty] private bool _errorAfterWrite;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand), nameof(RemoveCommand))]
    private bool _isWriting;

    /// <summary>Raised to show the format page (from the Medidas page).</summary>
    public event Action? FormatPageRequested;

    /// <summary>The window should open "Restaurar de um backup".</summary>
    public event Action? RestorePageRequested;

    /// <summary>The window should open "Excluir colunas".</summary>
    public event Action? DeletionPageRequested;

    /// <summary>The window should open "Descrever por planilha".</summary>
    public event Action? SheetPageRequested;

    /// <summary>The window should open "Ajustar medidas" (from a rule it can fix).</summary>
    public event Action? DetailsPageRequested;

    /// <summary>From the footer.</summary>
    public event Action? ProposalsPageRequested;

    [RelayCommand]
    private void OpenProposals()
    {
        var isHere = _isClaudePageOpen;
        OpenClaudePage(connection: false);
        if (isHere) Proposals?.FocusOnRow(); // the button of the footer went away
    }

    /// <summary>Raised to show "Colunas e tabelas", already on the right list.</summary>
    public event Action? StructurePageRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string? _fileName;

    partial void OnModelChanged(ModelViewModel? oldValue, ModelViewModel? newValue) => oldValue?.StopTracking();

    public bool IsSearching => State == ShellState.Searching;
    public bool IsChoosing => State == ShellState.Choosing;
    public bool IsNoInstance => State == ShellState.NoInstance;
    public bool IsLoading => State == ShellState.Loading;
    public bool IsError => State == ShellState.Error;
    public bool IsReady => State == ShellState.Ready;
    public bool IsBusy => State is ShellState.Searching or ShellState.Loading;
    public string WindowTitle => FileName is null ? "PbiQuality" : $"PbiQuality · {FileName}";

    /// <summary>Entry point. With arguments (External Tools) goes straight to the model.</summary>
    public async Task StartAsync(ToolArguments? args)
    {
        if (args is null)
        {
            await SearchAsync();
            return;
        }

        State = ShellState.Loading;
        LoadingStep = "Identificando o arquivo…";
        PowerBiInstance instance;
        try
        {
            instance = await _models.DescribeAsync(args);
        }
        catch (Exception)
        {
            // Naming the file is a nicety: without it we still connect by port.
            instance = new PowerBiInstance(args.Port, null, null);
        }
        await LoadAsync(instance);
    }

    /// <summary>Invalid command-line arguments: explain and offer to search instead.</summary>
    public Task ShowStartupErrorAsync(string message)
    {
        ShowError("Argumentos inválidos", message, null);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task SearchAsync() => FindAsync(autoLoad: true);

    /// <summary>Lists the open Desktops. With autoLoad, a single one is opened right away.</summary>
    private async Task FindAsync(bool autoLoad)
    {
        State = ShellState.Searching;
        SearchWarning = null;
        Instances.Clear();

        IReadOnlyList<PowerBiInstance> found;
        try
        {
            found = await _models.FindInstancesAsync();
        }
        catch (Exception ex)
        {
            ShowError("Não foi possível procurar o Power BI Desktop nesta máquina.", "Nada foi alterado no Power BI.", ex);
            return;
        }

        var usable = found.Where(i => i.HasDesktopWindow).ToList();
        if (usable.Count == 0)
        {
            SearchWarning = found.Count > 0
                ? "Só encontramos um modelo sem a janela do Power BI Desktop. Abra o arquivo de novo no Desktop e procure de novo."
                : null;
            State = ShellState.NoInstance;
            return;
        }

        if (autoLoad && usable.Count == 1 && found.Count == 1)
        {
            await LoadAsync(usable[0]);
            return;
        }

        foreach (var i in found) Instances.Add(i);
        SearchMessage = usable.Count == 1
            ? (found.Count == 1 ? "Leitura cancelada. Escolha o modelo para ler de novo." : "Encontramos um Power BI Desktop aberto e um modelo sem janela.")
            : $"Há {usable.Count} Power BI Desktop abertos. Escolha o modelo para analisar.";
        State = ShellState.Choosing;
    }

    [RelayCommand]
    private async Task ChooseAsync(PowerBiInstance? instance)
    {
        if (instance is null || !instance.HasDesktopWindow) return;
        await LoadAsync(instance);
    }

    [RelayCommand]
    private async Task RetryAsync()
    {
        if (CurrentInstance is null) await SearchAsync();
        else await LoadAsync(CurrentInstance, identifyAgain: true);
    }

    private bool NotWriting() => !IsWriting;

    /// <summary>The window should open "Versões" and then run this: what is asked and what happened show there.</summary>
    public event Action<Action>? VersionsPageRequested;

    /// <summary>From Configurações: connects the open report to GitHub, or disconnects it.</summary>
    [RelayCommand]
    private void ChangeSharing()
    {
        if (Versions?.Sharing is { IsRead: true } sharing) VersionsPageRequested?.Invoke(sharing.Change);
    }

    /// <summary>Only the installed program can be removed: opened from another folder there is nothing to take out.</summary>
    public bool IsInstalled { get; init; }

    public event Action? RemoveRequested;

    [RelayCommand(CanExecute = nameof(NotWriting))]
    private void Remove() => RemoveRequested?.Invoke();

    [RelayCommand(CanExecute = nameof(NotWriting))]
    private async Task ReloadAsync()
    {
        if (CurrentInstance is not null) await LoadAsync(CurrentInstance, forgetWrites: true, identifyAgain: true);
    }

    [RelayCommand]
    private void OpenFormatted(MeasureItem? measure)
    {
        if (measure is null || Model?.Format is not { } format) return;
        format.Select(measure.Table, measure.Name);
        FormatPageRequested?.Invoke();
    }

    private async void OnWritten(WriteBatch batch)
    {
        Edits.AddWrite(batch);
        if (batch.Kind is WriteKind.Restore or WriteKind.Undo && _desk is not null)
        {
            _desk.OnTakenBack(batch);
            Proposals!.OnTakenBack();
        }
        if (batch.Kind == WriteKind.Restore || Model?.Sheet?.IsImporting == true) // its result and Desfazer are on the page of what was restored
            ShowWritePage(PageOf(batch));
        if (batch.Changes.Count > 0)
        {
            ModelChanged = true;
            ErrorAfterWrite = true;
        }

        await ReadAgainAsync();
    }

    private async void OnColumnsWritten(ColumnBatch batch)
    {
        Edits.LastColumns = batch;
        if (batch.Kind == WriteKind.Restore) DeletionPageRequested?.Invoke(); // its result is there
        if (batch.Columns.Count > 0) ModelChanged = ErrorAfterWrite = true;
        await ReadAgainAsync();
    }

    /// <summary>A measure that came back by a backup: the page "Restaurar", made again with the model, tells it.</summary>
    private ProposalBatch? _restored;

    private async void OnProposalsWritten(ProposalBatch batch)
    {
        if (batch.Kind == WriteKind.Restore)
        {
            _restored = batch;
            Proposals!.OnTakenBack();
        }
        ModelChanged = ErrorAfterWrite = true;
        await ReadAgainAsync();
    }

    /// <summary>What Claude reads: only of the model on the screen, and with the pages already done.</summary>
    private void PublishFacts(ModelViewModel model)
    {
        if (Model != model || State != ShellState.Ready || model.Usage.IsLoading) return;
        // While the rules have not run with this usage, or when they could not, nothing is said of them.
        var run = ReferenceEquals(model.Rules.LastRunUsage, model.Usage.Analysis) && model.Rules.LastRun is { } last && !last.Failures.Any(f => f.RuleId == RulesViewModel.EngineFailure) ? last : null;
        _desk?.Publish(model.Usage.Analysis, run?.Findings, run is null ? null : model.Report.Score);
    }

    /// <summary>Asked before the window closes; null when nothing would be lost.</summary>
    public string? CloseQuestion
    {
        get
        {
            const string anyway = "Fechar mesmo assim?";
            return (Edits.CloseQuestion, Proposals?.CloseQuestion) switch
            {
                ({ } edits, { } proposals) => (edits.EndsWith(anyway, StringComparison.Ordinal) ? edits[..^anyway.Length] : edits + "\n\n") + proposals,
                var (edits, proposals) => edits ?? proposals,
            };
        }
    }

    /// <summary>The window closed: Claude cannot read anything any more.</summary>
    public void Close() => _link?.Close();

    /// <summary>For the "async void" handlers of a write: nothing may escape, or the dispatcher would take the app down.</summary>
    private async Task ReadAgainAsync()
    {
        try
        {
            if (CurrentInstance is not null) await LoadAsync(CurrentInstance, identifyAgain: true);
        }
        catch (Exception ex)
        {
            ShowError("Não foi possível ler o modelo de novo", "", ex);
        }
    }

    // ---- Restoring a backup ----

    /// <summary>The page the user came from, where "Voltar" goes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloseRestoreText))]
    private WritePage _restoreFrom;

    public string CloseRestoreText => $"Voltar para {WritePages.NameOf(RestoreFrom)}";

    [RelayCommand]
    private void OpenRestoreFromDax() => OpenRestore(WritePage.Dax);

    [RelayCommand]
    private void OpenRestoreFromDetails() => OpenRestore(WritePage.Measures);

    [RelayCommand]
    private void OpenRestoreFromStructure() => OpenRestore(WritePage.Structure);

    [RelayCommand]
    private void OpenRestoreFromColumns() => OpenRestore(WritePage.Columns);

    private void OpenRestore(WritePage from)
    {
        if (Model?.Restore is null) return;
        RestoreFrom = from;
        RestorePageRequested?.Invoke();
    }

    [RelayCommand]
    private void CloseRestore() => ShowWritePage(RestoreFrom);

    // ---- Deleting columns ----

    [RelayCommand]
    private void OpenDeletion()
    {
        if (Model?.Deletion is not null) DeletionPageRequested?.Invoke();
    }

    [RelayCommand]
    private void CloseDeletion() => NavigateRequested?.Invoke(Analysis.Overview.ObservationArea.Usage);

    // ---- Descriptions from a spreadsheet ----

    /// <summary>The page the user came from; null is the rules page.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloseSheetText))]
    private WritePage? _sheetFrom;

    public string CloseSheetText => $"Voltar para {(SheetFrom is { } page ? WritePages.NameOf(page) : "Regras")}";

    [RelayCommand]
    private void OpenSheetFromRules() => OpenSheet(null);

    [RelayCommand]
    private void OpenSheetFromDetails() => OpenSheet(WritePage.Measures);

    [RelayCommand]
    private void OpenSheetFromStructure() => OpenSheet(WritePage.Structure);

    private void OpenSheet(WritePage? from)
    {
        if (Model?.Sheet is null) return;
        SheetFrom = from;
        SheetPageRequested?.Invoke();
    }

    [RelayCommand]
    private void CloseSheet()
    {
        if (SheetFrom is { } page) ShowWritePage(page);
        else NavigateRequested?.Invoke(Analysis.Overview.ObservationArea.Rules);
    }

    private void ShowWritePage(WritePage page) => (page switch
    {
        WritePage.Dax => FormatPageRequested,
        WritePage.Measures => DetailsPageRequested,
        WritePage.Columns => DeletionPageRequested,
        _ => StructurePageRequested,
    })?.Invoke();

    /// <summary>Of several, the page that says where the others are (<see cref="WritePageViewModel.AlsoText"/>).</summary>
    private static WritePage PageOf(WriteBatch batch)
    {
        var pages = batch.Changes.Concat(batch.Skipped.Select(s => s.Change)).Select(c => WritePages.Of(c.Property)).Distinct().ToList();
        return pages is [var only] ? only : pages.Contains(WritePage.Measures) ? WritePage.Measures : WritePage.Structure;
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        BackupFolderError = null;
        try { _backups?.OpenFolder(); }
        catch (Exception ex) { BackupFolderError = $"Não foi possível abrir a pasta: {ex.Message}"; }
    }

    [ObservableProperty] private string? _backupFolderError;

    [RelayCommand]
    private Task ChooseAnotherAsync() => SearchAsync();

    [RelayCommand]
    private void Cancel()
    {
        _loadCts?.Cancel();
    }

    /// <summary>Raised to show the page of an area (e.g. clicking an observation). The window maps it to a page.</summary>
    public event Action<Analysis.Overview.ObservationArea>? NavigateRequested;

    [RelayCommand]
    private void Navigate(Analysis.Overview.ObservationArea area) => NavigateRequested?.Invoke(area);

    /// <summary>Overview line: opens its rule on the rules page, or the page of its area.</summary>
    [RelayCommand]
    private void OpenObservation(ObservationItem? item)
    {
        if (item is null) return;
        if (item.RuleId is { } ruleId && Model is not null)
        {
            Model.Rules.Select(ruleId);
            NavigateRequested?.Invoke(Analysis.Overview.ObservationArea.Rules);
        }
        else
        {
            NavigateRequested?.Invoke(item.Area);
        }
    }

    /// <summary>"Ver a regra", on a warning of a query.</summary>
    [RelayCommand]
    private void OpenRule(string? ruleId)
    {
        if (Model is null || ruleId is null) return;
        Model.Rules.Select(ruleId, new ObjectRef(Analysis.Usage.ObjectTypes.Query, null, Model.Queries.SelectedQuery?.Name ?? ""));
        NavigateRequested?.Invoke(Analysis.Overview.ObservationArea.Rules);
    }

    /// <summary>"Ver em Power Query", on a rule about queries: the page on the query selected there, or on the first one.</summary>
    [RelayCommand]
    private void ShowQuery()
    {
        if (Model?.Rules.QueryToShow is not { } name) return;
        Model.Queries.Show(name);
        NavigateRequested?.Invoke(Analysis.Overview.ObservationArea.Queries);
    }

    /// <summary>"Ver o que mudou": the rules page, on the new findings or on what was resolved.</summary>
    [RelayCommand]
    private void ShowChanges()
    {
        if (Model is null) return;
        Model.Rules.ShowChanges();
        NavigateRequested?.Invoke(Analysis.Overview.ObservationArea.Rules);
    }

    /// <summary>"Ver o que falta descrever": the rules page, only with documentation, on the first missing description.</summary>
    [RelayCommand]
    private void ShowMissingDescriptions()
    {
        if (Model is null) return;
        Model.Rules.ShowMissingDescriptions();
        NavigateRequested?.Invoke(Analysis.Overview.ObservationArea.Rules);
    }

    [RelayCommand]
    private void OpenSnapshotFolder()
    {
        try { _store.OpenFolder(); }
        catch (Exception ex) { SnapshotWarning = $"Não foi possível abrir a pasta: {ex.Message}"; }
    }

    /// <summary>The same Desktop, with the file name its window shows now; null when that cannot be known.</summary>
    private async Task<PowerBiInstance?> IdentifyAsync(PowerBiInstance instance)
    {
        try
        {
            var now = await _models.DescribeAsync(new ToolArguments(instance.Server, null));
            return now.FileName is null ? null : now;
        }
        catch (Exception)
        {
            return null; // the read that follows says what is wrong, if anything is
        }
    }

    /// <param name="forgetWrites">Manual reload: the last writes stop being offered for Desfazer, once the read succeeds.</param>
    /// <param name="identifyAgain">The file may have another name since it was found ("Salvar como").</param>
    private async Task LoadAsync(PowerBiInstance instance, bool forgetWrites = false, bool identifyAgain = false)
    {
        _loadCts?.Cancel();
        using var cts = new CancellationTokenSource();
        _loadCts = cts;

        CurrentInstance = instance;
        FileName = instance.DisplayName;
        State = ShellState.Loading;
        LoadingStep = "Lendo o modelo…";
        SnapshotWarning = null;
        _desk?.Pause();

        ModelViewModel model;
        var isNameOld = false;
        try
        {
            if (identifyAgain)
            {
                var now = await IdentifyAsync(instance).WaitAsync(cts.Token);
                isNameOld = now is null;
                CurrentInstance = instance = now ?? instance;
                FileName = instance.DisplayName;
            }
            var snapshot = await _models.ReadAsync(instance, cts.Token);
            cts.Token.ThrowIfCancellationRequested(); // cancelled just as the read ended: keep what was on screen
            if (isNameOld && Model is { } shown && shown.Instance.Port == instance.Port && shown.Snapshot.DatabaseId != snapshot.DatabaseId)
            {
                // Another file was opened there, and it is not known which: what is kept about the one of before is not of this one.
                CurrentInstance = instance = instance with { FileName = null, FilePath = null };
                FileName = instance.DisplayName;
            }
            if (forgetWrites) Edits.ClearWrites();
            Edits.OpenModel(snapshot, instance);
            FormatViewModel? format = null;
            MeasureDetailsViewModel? details = null;
            StructureViewModel? structure = null;
            RestoreViewModel? restore = null;
            ModelWriteFlow? writes = null;
            if (_backups is not null && _confirm is not null)
            {
                // One per loaded model: every page that writes shares it.
                writes = new ModelWriteFlow(snapshot, instance, _models, _backups, _confirm, _columns, _claudeServices?.Measures) { HasPendingQueries = () => ProjectFiles.HasPendingQueries(ModelIdentity.PathOf(instance)) };
                writes.Written += OnWritten;
                writes.ColumnsWritten += OnColumnsWritten;
                writes.WritingChanged += writing => IsWriting = writing;
                format = new FormatViewModel(snapshot, writes, Edits.LastWrite(ModelProperty.Expression));
                details = new MeasureDetailsViewModel(snapshot, writes, Edits);
                structure = new StructureViewModel(snapshot, writes, Edits);
                structure.Load();
                restore = new RestoreViewModel(snapshot, instance, writes, _backups, _desk is null ? null : _desk.RestoreAsync, _restored?.DatabaseId == snapshot.DatabaseId ? _restored : null);
            }
            var path = ModelIdentity.PathOf(instance);
            // After "Salvar como" the path is no longer known: what was accepted and the reports stay, for this session.
            if (path is null && Model is { } last && last.Snapshot.DatabaseId == snapshot.DatabaseId)
            {
                if (Edits.SessionIgnores.Count == 0) Edits.KeepIgnores(last.Ignores.Entries);
                if (Edits.SessionReports is null && last.Usage.Reports.Choices is { IsEmpty: false } choices) Edits.KeepReports(snapshot, instance, choices);
            }
            var reportList = new ReportList(_reportLists, path, Edits.SessionReports, choices => Edits.KeepReports(snapshot, instance, choices));
            var ignores = new IgnoreList(_ignoreStore, path, Edits.SessionIgnores, Edits.KeepIgnores, Edits.DeclinedLists);
            var readAt = DateTime.Now;
            var history = new HistoryTracker(_historyStore, path, Edits.History, readAt);
            model = new ModelViewModel(snapshot, instance, readAt, _copy, _reports, _files, format, _reportStore, details, ignores, history, reportList, structure) { Restore = restore };
            if (writes is not null)
            {
                var sheet = new SheetViewModel(snapshot, instance, writes, _files, model.Rules.DescriptionTargets)
                {
                    Notice = Model?.Sheet?.WasLeft == true ? "O modelo foi lido de novo. Escolha a planilha outra vez, para comparar com o que ele tem agora." : null,
                };
                model.Sheet = sheet;
                model.Rules.Completed += _ => sheet.UpdateMissing();
            }
            Model?.Usage.Reports.Cancel(); // its page is gone: the disk is for the new one
            if (_versionServices is not null)
            {
                if (Versions is null || Versions.File != path)
                {
                    Versions?.Stop();
                    Versions = new VersionsViewModel(_versionServices, path);
                }
                Versions.Attach(model);
            }
            if (writes is { CanDeleteColumns: true })
                model.Deletion = new DeleteColumnsViewModel(snapshot, writes, Edits, model.Usage, _reports, _copy, Versions is { HasFile: true } versions ? versions.KeepAsync : null);
            Model = model;
            _restored = null; // told once
            State = ShellState.Ready;
            ErrorAfterWrite = false;
            if (_desk is not null && writes is not null)
            {
                Proposals!.SetModel(snapshot); // first: the page asks for the numbers as soon as the desk has the new reading
                _desk.SetModel(instance, snapshot, writes, () => model.Usage.Reports.ReadAgainAsync(snapshot));
                _ = Claude!.OnModelReadAsync(snapshot.DatabaseId, instance.FileName, path, instance.DisplayName); // another model closes the pipe right here
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (_loadCts != cts) return; // superseded by a newer load
            if (Model is not null)
            {
                // Back to the model on screen, which may not be the one that was being read.
                CurrentInstance = Model.Instance;
                FileName = Model.Instance.DisplayName;
                State = ShellState.Ready;
                _desk?.Resume(isStale: ErrorAfterWrite);
                _ = Claude?.ComeBackAsync();
                if (ErrorAfterWrite)
                {
                    Proposals?.OnModelStale();
                    Model.Restore?.OnModelStale();
                }
                PublishFacts(Model); // something may have changed meanwhile
            }
            else await FindAsync(autoLoad: false); // never reload on its own after the user cancels
            return;
        }
        catch (Exception) when (_loadCts != cts)
        {
            return; // a newer load owns the screen
        }
        catch (ModelConnectionException ex)
        {
            ShowError("Não foi possível conectar ao modelo", ex.Message, ex.InnerException);
            return;
        }
        catch (Exception ex)
        {
            ShowError("Erro inesperado ao ler o modelo", "Nada foi alterado no Power BI.", ex);
            return;
        }
        finally
        {
            if (_loadCts == cts) _loadCts = null;
        }

        _sizes = LoadSizesAsync(model, _sizes);
        try
        {
            await _store.SaveAsync(model.Snapshot, instance.FileName);
        }
        catch (Exception ex)
        {
            SnapshotWarning = $"Não foi possível salvar o retrato do modelo ({ex.Message}). Você ainda pode explorar o modelo.";
        }

        // Model rules and report reading together; the report then re-runs the rules with its usage.
        // RunAsync never throws: failures show on the rules page.
        var rules = model.AnalyzeAsync();
        var formatting = model.Format?.LoadAsync() ?? Task.CompletedTask;
        model.Rules.FixRequested += filter =>
        {
            if (model.Details is not { } page) return;
            page.Show(filter);
            DetailsPageRequested?.Invoke();
        };
        model.Rules.AdjustRequested += filter =>
        {
            if (model.Structure is not { } page) return;
            page.Show(filter);
            StructurePageRequested?.Invoke();
        };
        var findingDetails = model.Details?.LoadAsync() ?? Task.CompletedTask;
        await model.Usage.LoadAsync(_reports.Locate(instance));
        await rules;
        await formatting;
        await findingDetails;
        if (_desk is not null)
        {
            model.Rules.Completed += _ => PublishFacts(model);
            model.Rules.ShowFailed += () => PublishFacts(model);
            PublishFacts(model);
        }
        if (Model == model) await model.StartTrackingAsync(); // last: another window may be holding the history
    }

    /// <summary>Beside everything else: nothing waits for the sizes. One at a time, since a query that is running cannot be stopped.</summary>
    private async Task LoadSizesAsync(ModelViewModel model, Task previous)
    {
        if (_storage is null) return;
        try
        {
            await previous;
            if (Model != model) return;
            var storage = await _storage.ReadAsync(model.Instance, model.Snapshot.DatabaseId, CancellationToken.None);
            if (storage is not null && Model == model) await model.ApplySizesAsync(storage);
        }
        catch (Exception)
        {
            // Nice to have: without the sizes, the pages are as they were.
        }
    }

    private void ShowError(string title, string message, Exception? detail)
    {
        ErrorTitle = title;
        ErrorMessage = ErrorAfterWrite
            ? "A gravação foi feita, mas não foi possível ler o modelo de novo. Salve o arquivo no Power BI Desktop (Ctrl+S) e tente de novo."
            : message;
        ErrorDetail = detail?.ToString();
        State = ShellState.Error;
    }
}
