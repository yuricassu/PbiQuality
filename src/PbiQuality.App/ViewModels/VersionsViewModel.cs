using System.IO;
using System.Text.Json;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Versions;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <param name="PickFolder">Asks for a folder; null when cancelled.</param>
public sealed record VersionServices(IVersionReader Reader, IVersionStore Store, IConfirmationService Confirm, Func<string?> PickFolder)
{
    /// <summary>Before reading again what was being saved in Power BI.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Versions on GitHub; without it, the page only has those of this computer.</summary>
    public IVersionSharing? Sharing { get; init; }

    /// <summary>The code of two versions; without it, a comparison only has the summary.</summary>
    public ICodeReader? Code { get; init; }

    /// <summary>What the user went to do in the browser ended: the window asks to be looked at.</summary>
    public Action? CallAttention { get; init; }
}

/// <summary>What the user can do about what the page just said.</summary>
public sealed record StatusAction(string Text, ICommand Command);

/// <param name="IsBusy">Something else was going on: nothing was started.</param>
internal readonly record struct WorkOutcome(bool IsBusy = false, bool WasCancelled = false, Exception? Error = null)
{
    public bool IsDone => !IsBusy && !WasCancelled && Error is null;
}

/// <summary>
/// The page "Versões" of one Power BI file: keep how the report is now, compare, delete, and put the kept files in another folder. It stays while the
/// model is read again, so that nothing in progress is lost. Never writes to the model nor to the files of the project. Use from the UI thread.
/// </summary>
public sealed partial class VersionsViewModel : ObservableObject
{
    private const int Attempts = 3;
    private readonly VersionServices _services;
    private CancellationTokenSource? _work;
    private ModelViewModel? _model;
    private VersionReading? _reading;
    private int _loads;

    /// <param name="file">Path of the open file; null when it is not known.</param>
    public VersionsViewModel(VersionServices services, string? file)
    {
        (_services, File) = (services, file);
        Picker = new VersionPickerViewModel((before, after) => CompareAsync(before, after, ReturnToPicker));
        if (services.Sharing is not { } sharing || file is null) return;
        Sharing = new SharingViewModel(sharing, services.Confirm, this, file);
        Sharing.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SharingViewModel.HasCard)) OnCardChanged();
            if (e.PropertyName == nameof(SharingViewModel.IsLinked)) OnPropertyChanged(nameof(Subtitle));
            if (e.PropertyName is nameof(SharingViewModel.IsLinked) or nameof(SharingViewModel.ListedAt)) OnPropertyChanged(nameof(EmptyNote));
        };
    }

    internal void CallAttention() => _services.CallAttention?.Invoke();

    public string? File { get; }
    public bool HasFile => File is not null;

    /// <summary>"Antes" and "Depois".</summary>
    public VersionPickerViewModel Picker { get; }

    /// <summary>GitHub; null when there is nothing to show about it.</summary>
    public SharingViewModel? Sharing { get; }

    public string Subtitle => "Guarde como o relatório está e veja depois o que mudou. " + (Sharing?.IsLinked == true
        ? "Nada sai deste computador sem a sua confirmação, e o relatório aberto não é alterado."
        : "Tudo fica neste computador, e o relatório aberto não é alterado.");

    /// <summary>What is on screen now: gives the score, when it is of the same content.</summary>
    public void Attach(ModelViewModel model) => _model = model;

    // ---- List ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVersions), nameof(ShowEmpty), nameof(ShowList), nameof(ShowPicker), nameof(TotalText))]
    private IReadOnlyList<VersionRow> _versions = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetail), nameof(CanCompare))]
    [NotifyCanExecuteChangedFor(nameof(CompareWithCurrentCommand), nameof(DeleteCommand), nameof(ExportCommand))]
    private VersionRow? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private bool _isListed;

    public bool HasVersions => Versions.Count > 0;
    /// <summary>A form, or a card of GitHub, has the place of the list.</summary>
    public bool IsCardOpen => IsSaving || Sharing?.HasCard == true;
    public bool ShowEmpty => HasFile && IsListed && !HasVersions && !IsCardOpen && Comparison is null;
    public bool ShowList => HasVersions && !IsCardOpen && Comparison is null;
    public bool ShowPicker => ShowList && Picker.HasChoices;
    /// <summary>On another computer, the versions may be only on GitHub.</summary>
    public string EmptyNote => Sharing is { IsLinked: true, ListedAt: null } ? "Se este relatório já tem versões no GitHub, clique em Atualizar lista para trazer uma. Ou guarde a primeira deste computador."
        : "Guarde uma antes de uma mudança grande. Depois, compare com o relatório atual para ver o que mudou no modelo, nas consultas e nas páginas.";
    public bool ShowDetail => Selected is not null && !IsCardOpen;
    public string TotalText
    {
        get
        {
            var (here, there) = (Versions.Select(v => v.Entry).OfType<VersionEntry>().ToList(), Versions.Count(v => v.IsOnlyRemote));
            return $"{TableItem.Plural(here.Count, "versão", "versões")} · {(here.Count == 0 ? "0 KB" : VersionRow.FileSize(here.Sum(v => v.Size)))} neste computador" + (there > 0 ? $" · {there} só no GitHub" : "");
        }
    }

    private void OnCardChanged()
    {
        foreach (var name in new[] { nameof(IsCardOpen), nameof(ShowEmpty), nameof(ShowList), nameof(ShowPicker), nameof(ShowDetail), nameof(ShowKeep) }) OnPropertyChanged(name);
        StartSavingCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The page is on screen. Never uses the network.</summary>
    public Task OpenAsync()
    {
        Sharing?.OnOpened();
        return LoadAsync();
    }

    public async Task LoadAsync(string? select = null)
    {
        if (File is null) return;
        var load = ++_loads;
        try
        {
            // First, and on its own: it is known even when the versions of this computer cannot be read.
            var link = Sharing is null ? null : await Sharing.ReadAsync();
            if (load != _loads) return; // a newer list is on its way
            if (link is not null) Sharing!.Show(link);
            var entries = await _services.Store.ListAsync(File);
            if (load != _loads) return;
            var rows = Sharing?.Merge(entries) ?? entries.Select(v => new VersionRow(v)).ToList();
            var current = Selected; // the user may have chosen another meanwhile
            Picker.Update(rows);
            Versions = rows;
            Selected = rows.FirstOrDefault(r => select is null ? r.IsSameAs(current) : r.Entry?.Folder == select) ?? rows.FirstOrDefault();
            IsListed = true;
        }
        catch (Exception ex) { Fail("Não foi possível abrir as versões guardadas", ex); }
    }

    // ---- What is going on ----

    /// <summary>Reading, keeping, comparing or copying: one thing at a time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking), nameof(CanEdit), nameof(CanCompare))]
    [NotifyCanExecuteChangedFor(nameof(StartSavingCommand), nameof(SaveCommand), nameof(CancelSavingCommand), nameof(CompareWithCurrentCommand),
        nameof(DeleteCommand), nameof(ExportCommand))]
    private string? _workText;
    partial void OnWorkTextChanged(string? value) => Picker.SetFree(value is null);

    public bool IsWorking => WorkText is not null;
    public bool CanEdit => !IsWorking;

    /// <summary>From 0 to 100; null while there is nothing to measure.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress), nameof(ProgressValue))]
    private double? _progress;
    public bool HasProgress => Progress is not null;
    public double ProgressValue => Progress ?? 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus), nameof(StatusName))]
    private string? _statusTitle;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusName))]
    private string? _statusMessage;
    [ObservableProperty] private InfoBarSeverity _statusSeverity;
    [ObservableProperty] private StatusAction? _statusAction;
    public bool HasStatus => StatusTitle is not null;
    public string StatusName => StatusTitle is null ? "" : $"{StatusTitle}. {StatusMessage}";

    internal void Say(InfoBarSeverity severity, string? title, string? message = null, StatusAction? action = null) =>
        (StatusSeverity, StatusAction, StatusMessage, StatusTitle) = (severity, action, message, title);
    private void Fail(string title, Exception ex) => Say(InfoBarSeverity.Error, title, Explain(ex));

    [RelayCommand]
    private void CancelWork() => _work?.Cancel();

    /// <summary>Another file took the place of this one.</summary>
    public void Stop()
    {
        Sharing?.Stop(); // first: what goes on inside Cancel must already know
        _work?.Cancel();
        Comparison?.Code?.Cancel();
    }

    /// <returns>False when it failed or was cancelled; the page already says so.</returns>
    private async Task<bool> WorkAsync(string text, string failure, string cancelled, Func<CancellationToken, Task> work)
    {
        var outcome = await TryWorkAsync(text, work);
        if (outcome.WasCancelled) Say(InfoBarSeverity.Informational, cancelled);
        if (outcome.Error is { } error) Fail(failure, error);
        return outcome.IsDone;
    }

    /// <summary>Never throws, and says nothing about how it ended: that is for the caller.</summary>
    /// <param name="then">Runs however it ended, before anything else can start. Must not throw.</param>
    internal async Task<WorkOutcome> TryWorkAsync(string text, Func<CancellationToken, Task> work, Func<WorkOutcome, Task>? then = null)
    {
        if (IsWorking) return new WorkOutcome(IsBusy: true);
        using var cancel = new CancellationTokenSource();
        _work = cancel;
        Say(InfoBarSeverity.Informational, null);
        (Progress, WorkText) = (null, text);
        try
        {
            var outcome = new WorkOutcome();
            try { await work(cancel.Token); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { outcome = new WorkOutcome(WasCancelled: true); }
            catch (Exception ex) { outcome = new WorkOutcome(Error: ex); }
            if (then is not null) await then(outcome);
            return outcome;
        }
        finally
        {
            _work = null;
            (WorkText, Progress) = (null, null);
        }
    }

    internal Progress<double> Watch() => new(value => { if (IsWorking) Progress = Math.Round(value * 100); });

    // ---- Keeping ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCardOpen), nameof(ShowDetail), nameof(ShowEmpty), nameof(ShowList), nameof(ShowPicker), nameof(ShowKeep))]
    [NotifyCanExecuteChangedFor(nameof(StartSavingCommand))]
    private bool _isSaving;

    /// <summary>The button gives its place to the form it opens.</summary>
    public bool ShowKeep => HasFile && !IsCardOpen;

    [ObservableProperty] private string _comment = "";
    [ObservableProperty] private bool _includesCopy;
    [ObservableProperty] private bool _canCopy;
    [ObservableProperty] private string _copyLabel = "";
    [ObservableProperty] private string _copyNote = "";
    [ObservableProperty] private string? _copyWarning;
    [ObservableProperty] private string _sourceNote = "";
    [ObservableProperty] private string? _sourceWarning;

    public const int MaxComment = 200;

    /// <summary>The form is open and shows what was read.</summary>
    public event Action? SavingStarted;

    /// <summary>The list or the detail is back.</summary>
    public event Action? ReturnedToList;

    /// <summary>The comparison that began above the list is over.</summary>
    public event Action? ReturnedToPicker;

    private bool CanStartSaving() => HasFile && !IsWorking && !IsCardOpen;

    [RelayCommand(CanExecute = nameof(CanStartSaving))]
    private async Task StartSavingAsync()
    {
        var read = await WorkAsync("Lendo o relatório…", "Não foi possível ler o relatório", "Cancelado. Nada foi guardado.", async token => _reading = await ReadAsync(token));
        if (!read || _reading is not { } reading) return;
        Comment = "";
        Describe(reading);
        IsSaving = true;
        SavingStarted?.Invoke();
    }

    private Task<VersionReading> ReadAsync(CancellationToken token) =>
        _services.Reader.ReadAsync(_model?.Instance ?? throw new InvalidOperationException("no model"), File!, token).WaitAsync(token);

    private void Describe(VersionReading reading)
    {
        var saved = reading.SavedAt is { } at ? $" salvo em {VersionRow.Date(at)}" : "";
        SourceNote = reading.IsProject ? $"Guarda o que está nos arquivos do projeto{saved}: modelo, consultas e páginas."
            : $"O modelo e as consultas vêm do que está aberto no Power BI, mesmo sem salvar. As páginas vêm do arquivo{saved}.";
        var warnings = new List<string>();
        if (reading.UnsavedChanges is > 0 and var unsaved)
            warnings.Add($"O modelo aberto tem {TableItem.Plural(unsaved, "mudança que ainda não foi salva e não será guardada", "mudanças que ainda não foram salvas e não serão guardadas")}. Para incluir, salve no Power BI (Ctrl+S) e guarde de novo.");
        else if (reading.IsProject && reading.UnsavedChanges is null) warnings.Add("Não foi possível conferir se o modelo aberto tem mudanças sem salvar.");
        if (reading.ReportProblem is { } problem) warnings.Add($"As páginas não puderam ser lidas e não serão guardadas: {problem}");
        SourceWarning = warnings.Count == 0 ? null : string.Join("\n", warnings);

        CanCopy = reading.Copy is not null;
        var isPbix = reading.Copy?.Kind == CopyKind.Pbix;
        CopyLabel = reading.Copy is { } copy ? $"Guardar também uma cópia dos arquivos ({VersionRow.FileSize(copy.Size)})" : "Guardar também uma cópia dos arquivos";
        CopyNote = reading.Copy is null ? $"Não dá para copiar os arquivos. {reading.CopyProblem}"
            : isPbix ? "É o que permite abrir esta versão no Power BI depois. A cópia é do arquivo salvo, que contém os dados das tabelas. A procura por senhas é no que está aberto: salve antes de guardar."
            : "É o que permite abrir esta versão no Power BI depois. Os dados das tabelas e o que ainda não foi aplicado no Power Query não vão junto.";
        var (secrets, unknown) = Secrets(reading.Content.Model);
        CopyWarning = reading.Copy is null ? null
            : secrets > 0 ? $"{TableItem.Plural(secrets, "consulta tem", "consultas têm")} senha ou chave escrita. A cópia leva esse texto para uma pasta deste computador; sem a cópia, ele não é guardado."
            : reading.Content.Model.OldDataSources > 0 ? "O modelo tem uma fonte de dados antiga, guardada fora das consultas, onde o PbiQuality não procura senhas: a cópia pode levar uma."
            : unknown > 0 ? $"{TableItem.Plural(unknown, "consulta não pôde ser verificada", "consultas não puderam ser verificadas")}: a cópia pode levar uma senha escrita nela{(unknown == 1 ? "" : "s")}."
            : null;
        IncludesCopy = reading.Copy is not null && !isPbix && CopyWarning is null;
    }

    private static (int Secrets, int Unknown) Secrets(ModelSnapshot model) => model.Queries is not { } queries ? (0, 1)
        : (queries.Count(q => q.Hits.Any(h => h.Kind == QueryHitKind.Secret)), queries.Count(q => !q.IsReadable) + model.OldDataSources);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SaveAsync()
    {
        if (!IsSaving) return;
        VersionEntry? saved = null;
        var done = await WorkAsync("Guardando a versão…", "A versão não foi guardada", "Cancelado. Nada foi guardado.", async token =>
        {
            for (var attempt = 1; ; attempt++)
            {
                // Read again: it may have been saved in Power BI while the form was open.
                var reading = await ReadAsync(token);
                if (NewRisk(reading))
                {
                    _reading = reading;
                    Describe(reading);
                    throw new VersionException("O relatório mudou desde que esta página foi aberta. Confira os avisos e guarde de novo.");
                }
                _reading = reading;
                try
                {
                    var copy = IncludesCopy ? reading.Copy : null;
                    saved = await _services.Store.SaveAsync(await ManifestAsync(reading, copy), reading.Content, copy, Watch(), token);
                    return;
                }
                catch (FilesChangedException) when (attempt < Attempts) 
                {
                    Progress = null;
                    await Task.Delay(_services.RetryDelay, token);
                }
            }
        });
        if (!done) return;
        IsSaving = false;
        await LoadAsync(saved!.Folder);
        Say(InfoBarSeverity.Success, "Versão guardada", Selected?.Name);
        ReturnedToList?.Invoke();
    }

    /// <summary>Asked by another page, right before it changes the model: keeps a version without the copy of the files.</summary>
    /// <returns>Why it was not kept, or null.</returns>
    public async Task<string?> KeepAsync(string comment)
    {
        if (File is null) return "o arquivo do relatório não é conhecido.";
        if (IsWorking) return "a página Versões está fazendo outra coisa.";
        try
        {
            var reading = await ReadAsync(CancellationToken.None);
            if (_model is null) return "o modelo ainda não foi lido.";
            var unsaved = reading.IsProject && reading.UnsavedChanges is not 0; // only what is saved is kept, and the version says so
            var manifest = await ManifestAsync(reading, null) with { Comment = comment + (unsaved ? " (sem o que ainda não estava salvo)" : "") };
            await _services.Store.SaveAsync(manifest, reading.Content, null, null, CancellationToken.None);
            await LoadAsync();
            return null;
        }
        catch (Exception ex) { return Explain(ex); }
    }

    /// <summary>The user said yes without knowing it: something else stays out, there is a password in the copy, or what they asked to copy is not there.</summary>
    private bool NewRisk(VersionReading now)
    {
        if (_reading is not { } then) return false;
        if (now.ReportProblem is not null && then.ReportProblem is null) return true;
        if (now.IsProject && (now.UnsavedChanges ?? int.MaxValue) > (then.UnsavedChanges ?? int.MaxValue)) return true;
        var ((secrets, unknown), (oldSecrets, oldUnknown)) = (Secrets(now.Content.Model), Secrets(then.Content.Model));
        return IncludesCopy && (now.Copy is null || secrets > oldSecrets || unknown > oldUnknown);
    }

    private async Task<VersionManifest> ManifestAsync(VersionReading reading, CopySource? copy) => new()
    {
        File = File!,
        CreatedAt = DateTime.Now,
        SavedAt = reading.SavedAt,
        Comment = string.IsNullOrWhiteSpace(Comment) ? null : Comment.Trim(),
        ToolVersion = BackupStore.ToolVersion,
        KeyId = reading.Content.KeyId,
        Score = await ScoreOfAsync(reading),
        ScoreVersion = ScoreRules.Version,
        Tables = reading.Content.Model.Tables.Count(t => t.Kind != TableKind.AutoDate),
        Measures = reading.Content.Model.AllMeasures.Count(),
        Pages = reading.Content.Report?.Pages.Count ?? 0,
        HasPages = reading.Content.Report is not null,
        Copy = copy is null ? null : new CopyInfo(copy.Kind, copy.Files.Count, copy.Size, Secrets(reading.Content.Model).Secrets > 0, Secrets(reading.Content.Model).Unknown > 0),
    };

    /// <summary>The score on screen, when the window read the same content; null otherwise, rather than the score of another moment.</summary>
    private async Task<int?> ScoreOfAsync(VersionReading reading)
    {
        if (_model is not { } model || model.Rules.LastRun is null || model.Rules.IsLoading || model.Rules.IsRefreshing || model.Usage.IsLoading || model.Report.Score?.Overall is not { } score) return null;
        var (shown, readAt) = (model.Snapshot, model.ReadAt);
        return await Task.Run(() => IsOfSameContent(shown, readAt, reading)) ? score : null;
    }

    /// <summary>What the rules see is the same in what the window read and in what is being kept.</summary>
    internal static bool IsOfSameContent(ModelSnapshot shown, DateTime readAt, VersionReading reading)
    {
        if (reading.PagesSavedAt is not { } saved || saved > readAt) return false;
        // The window reads the queries without their prints: compared by the facts the rules use.
        static IEnumerable<string> Queries(ModelSnapshot model) => (model.Queries ?? []).Select(q => JsonSerializer.Serialize(new
        {
            q.Kind, q.Name, q.IsReadable, q.Sources, q.ReadsFiles, q.Uses, q.MayUseAny, q.IsUsedByTables,
            Hits = q.Hits.Select(h => new { h.Kind, h.Place, h.Step?.Number, h.Step?.Name }),
        })).Order(StringComparer.Ordinal);
        if ((shown.Queries is null) != (reading.Content.Model.Queries is null) || !Queries(shown).SequenceEqual(Queries(reading.Content.Model))) return false;
        VersionContent Of(ModelSnapshot snapshot) => new(reading.Content.KeyId, snapshot, null, null);
        return VersionComparer.Compare(Of(shown), Of(reading.Content.Model)).IsSame;
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void CancelSaving()
    {
        IsSaving = false;
        _reading = null;
        Say(InfoBarSeverity.Informational, null);
        ReturnedToList?.Invoke();
    }

    // ---- Comparing ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComparing), nameof(ShowEmpty), nameof(ShowList), nameof(ShowPicker))]
    private VersionComparisonViewModel? _comparison;
    public bool IsComparing => Comparison is not null;

    public event Action? ComparisonShown;

    public bool CanCompare => CanEdit && Selected?.IsReadable == true;

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private Task CompareWithCurrentAsync() => Picker.WithCurrent(Selected!) is var (before, after) ? CompareAsync(before, after, ReturnToList) : Task.CompletedTask;

    /// <summary>One side as it was read. With another list, the picker may already show something else.</summary>
    /// <param name="Entry">Null for the report of now, which has a reading instead.</param>
    private sealed record LoadedSide(ComparedSide Side, VersionContent Content, VersionEntry? Entry, VersionReading? Reading);

    private async Task<LoadedSide> ReadSideAsync(CompareChoice choice, CancellationToken token)
    {
        if (choice.Row?.Entry is { } entry)
            return new(new ComparedSide(choice.Name, choice.At, entry.Manifest?.Score, entry.Manifest?.ScoreVersion ?? 0), await _services.Store.LoadAsync(entry).WaitAsync(token), entry, null);
        var reading = await ReadAsync(token);
        var what = reading.IsProject ? $"{CompareChoice.Current}, dos arquivos salvos" : CompareChoice.Current;
        return new(new ComparedSide(what, choice.At, await ScoreOfAsync(reading), ScoreRules.Version), reading.Content, null, reading);
    }

    private void ReturnToList() => ReturnedToList?.Invoke();
    private void ReturnToPicker() => ReturnedToPicker?.Invoke();
    private Action? _return;

    /// <param name="goBack">Where the keyboard was: it goes there when the comparison closes, or does not happen.</param>
    private async Task CompareAsync(CompareChoice first, CompareChoice second, Action goBack)
    {
        VersionComparisonViewModel? result = null;
        var outcome = await TryWorkAsync("Comparando…", async token =>
        {
            var (before, after) = (await ReadSideAsync(first, token), await ReadSideAsync(second, token));
            var diff = await Task.Run(() => VersionComparer.Compare(before.Content, after.Content), token);
            token.ThrowIfCancellationRequested();
            result = new VersionComparisonViewModel(diff, before.Side, after.Side, (before.Reading ?? after.Reading) is { IsProject: true } reading ? reading.UnsavedChanges : 0) { Code = CodeOf(before, after, diff, first, second, goBack) };
        }, outcome => outcome.Error is null ? Task.CompletedTask : LoadAsync()); // another window may have deleted it
        if (outcome.IsBusy) return;
        if (outcome.WasCancelled) Say(InfoBarSeverity.Informational, "Comparação cancelada.");
        if (outcome.Error is { } error) Fail("Não foi possível comparar", error);
        if (!outcome.IsDone)
        {
            if (Comparison is null) goBack(); // the one before is still on the page
            return;
        }
        Comparison?.Code?.Cancel();
        (Comparison, _return) = (result, goBack);
        ComparisonShown?.Invoke();
        _ = result!.Code?.LoadAsync(); // never throws: a failure is shown in its place
    }

    /// <summary>From the same reading as the summary: if the report was saved since, it says so.</summary>
    private CodeViewModel? CodeOf(LoadedSide before, LoadedSide after, VersionDiff diff, CompareChoice first, CompareChoice second, Action goBack)
    {
        if (_services.Code is not { } reader) return null;
        static CodeSide Of(LoadedSide side) => side.Entry is { } entry ? CodeSide.Of(entry, side.Content.Report) : CodeSide.Of(side.Reading!);
        var (old, now) = (Of(before), Of(after));
        var missing = new[] { old.Missing is { } o ? $"Antes {o}" : null, now.Missing is { } n ? $"Depois {n}" : null }.OfType<string>().ToList();
        return missing.Count > 0
            ? new CodeViewModel(token => Task.Run(() => CodeReader.OfDax(diff, before.Content.Model, after.Content.Model, token), token), $"{string.Join(", e ", missing.Select((m, i) => i == 0 ? m : char.ToLowerInvariant(m[0]) + m[1..]))}.")
            : new CodeViewModel(token => reader.CompareAsync(old, now, token), compareAgain: new AsyncRelayCommand(() => CompareAsync(first, second, goBack)));
    }

    [RelayCommand]
    private void CloseComparison()
    {
        _work?.Cancel(); // comparing again would open it once more
        Comparison?.Code?.Cancel();
        Comparison = null;
        Say(InfoBarSeverity.Informational, null);
        _return?.Invoke();
    }

    // ---- Deleting and copying out ----

    private bool CanDelete() => CanEdit && Selected?.CanDelete == true;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        var row = Selected!;
        var what = row.HasCopy ? "O retrato e a cópia dos arquivos desta versão serão apagados deste computador." : "O retrato desta versão será apagado deste computador.";
        if (row.IsSent) what += $" A que está no GitHub, em {row.Entry!.Manifest!.Remote!.Repository}, continua lá.";
        if (row.IsUncertain) what += " Se o envio terminou, a que está no GitHub continua lá.";
        if (!await _services.Confirm.ConfirmAsync("Excluir esta versão?", $"{row.Name}\n\n{what} O relatório aberto não muda. Não dá para desfazer.", "Excluir versão", "Cancelar") || IsWorking) return;
        var index = Versions.TakeWhile(v => v != row).Count();
        if (!await WorkAsync("Excluindo…", "A versão não foi excluída", "Cancelado.", async _ =>
        {
            await _services.Store.DeleteAsync(row.Entry!);
            await LoadAsync(); // before anything else can start with the one that is gone
        })) return;
        if (HasVersions) Selected = Versions[Math.Min(index, Versions.Count - 1)];
        Say(InfoBarSeverity.Success, "Versão excluída", row.Name);
        ReturnedToList?.Invoke();
    }

    private bool CanExport() => CanEdit && Selected?.HasCopy == true;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        var row = Selected!;
        if (_services.PickFolder() is not { } folder) return;
        var path = "";
        if (await WorkAsync("Salvando a cópia…", "A cópia não foi salva", "Cancelado. A pasta ficou como estava.", async token =>
                path = await _services.Store.ExportAsync(row.Entry!, folder, File, Watch(), token)))
            Say(InfoBarSeverity.Success, "Cópia salva", $"Para abrir, use {Path.GetFileName(path)}, em {Path.GetDirectoryName(path)}.{(row.Entry!.Manifest?.Copy?.Kind == CopyKind.Project ? " Os dados só aparecem depois de atualizar no Power BI." : "")} O relatório aberto não mudou.");
    }

    /// <summary>pt-BR, whole sentence, without technical text and without anything of the files.</summary>
    internal static string Explain(Exception ex) => ex switch
    {
        VersionException or ProjectFileException or ModelConnectionException or RemoteException or SendBlockedException => ex.Message,
        FilesChangedException or BusyModelFileException or UnreadableModelFileException => Sentence(ex.Message),
        ProjectModelException => $"O modelo do projeto não pôde ser lido: {ex.Message}",
        IOException or UnauthorizedAccessException => "O Windows não deixou usar os arquivos das versões.",
        _ => $"Ocorreu um erro inesperado ({ex.GetType().Name}).",
    };

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..].TrimEnd('.') + ".";
}
