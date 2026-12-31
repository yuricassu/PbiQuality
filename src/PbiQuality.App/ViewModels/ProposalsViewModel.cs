using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>Where the keyboard goes when something of the page ends.</summary>
public enum ProposalFocus
{
    /// <summary>The proposal that is open, in the list; when there is none, what took the place of the list.</summary>
    Row,
    /// <summary>The top of what is shown of the proposal.</summary>
    Detail,
    /// <summary>The button that writes the open one.</summary>
    Write,
    WriteMarked,
    Undo,
}

/// <summary>What became of the last thing that was asked, above the list.</summary>
/// <param name="IsProblem">Nothing was done: it takes the place of the last write until the user closes it.</param>
public sealed record ProposalNotice(InfoBarSeverity Severity, string Title, string Message, string? Detail = null, bool IsProblem = false)
{
    public override string ToString() => $"{Title}. {Message}".Trim();
}

/// <summary>The one message about the open proposal: the most important of them.</summary>
public sealed record ProposalAlert(string Title, string Message);

/// <summary>
/// "Propostas do Claude": the person sees each one, and writes or refuses it. Claude never gets here: what comes from it are proposals, in
/// <see cref="IProposalReview"/>. One for the whole life of the window, since what was written and what is open go on after the model is read again. Use from
/// the UI thread.
/// </summary>
public sealed partial class ProposalsViewModel : ObservableObject
{
    private const string NothingWritten = "Nada foi gravado", UnknownError = "Erro inesperado. Leia o modelo de novo para conferir.";
    private static readonly TimeSpan ArrivalsTogether = TimeSpan.FromSeconds(1);

    private readonly IProposalReview _review;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private CancellationTokenSource? _looking;
    private ProposalNotice? _problem, _last;
    private List<string>? _notes;
    private bool _lookWaits;
    private int _arrived;

    /// <param name="wait">Task.Delay; a test does not wait.</param>
    public ProposalsViewModel(IProposalReview review, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        _review = review;
        _wait = wait ?? Task.Delay;
        Numbers = new ProposalNumbersViewModel(review.CompareAsync, _wait);
        Numbers.Told += text => Say(text);
        HoldOrGoOn();
        // The same life as the window.
        review.Changed += OnChanged;
        Refresh();
        if (review.LastWritten is { Count: > 0 } written) _last = new(InfoBarSeverity.Success, ProposalText.Written(written, 0), ProposalText.WrittenMessage(0));
    }

    /// <summary>After each reading of the model: the columns to split the numbers by, and whether asking for them reaches the source of the data.</summary>
    public void SetModel(ModelSnapshot model)
    {
        // Why something was not written was about the reading of before; what was written stays, unless it is in another file.
        SetNotice(null, _databaseId is not null && _databaseId != model.DatabaseId ? null : _last);
        _databaseId = model.DatabaseId;
        Numbers.SetModel(model);
    }

    private string? _databaseId;

    /// <summary>Something was taken back on another page: "3 textos gravados" or "desfeita", said of the last write, may not be true any more.</summary>
    public void OnTakenBack()
    {
        if (_review.LastWritten is not { Count: > 0 } written) SetNotice(_problem, null);
        else if (written[0].Change is ProposedChange.Text) SetNotice(_problem, new(InfoBarSeverity.Success, ProposalText.Written(written, 0), ProposalText.WrittenMessage(0)));
    }

    /// <summary>What is on the screen is not what the model has any more: the open one says so, instead of only when it is clicked.</summary>
    public void OnModelStale() => _ = LookAsync(Selected);

    // ---- The list ----

    /// <summary>First the ones that change numbers, and in each group in the order they came. A row stays where it is while its proposal is here.</summary>
    public ObservableCollection<ProposalRow> Rows { get; } = [];

    /// <summary>The ones that can still be written: the counter of the menu.</summary>
    public int WaitingCount => Rows.Count(r => !r.IsOutdated);

    public bool HasWaiting => WaitingCount > 0;
    public bool HasRows => Rows.Count > 0;

    /// <summary>The page has something to show or to undo, even after the user turned Claude off.</summary>
    public bool IsNeeded => HasRows || _review.LastWritten.Count > 0;

    /// <summary>The name of the counter, for a screen reader.</summary>
    public string WaitingText => TableItem.Plural(WaitingCount, "proposta esperando", "propostas esperando");

    /// <summary>For the footer of the window; null when there is nothing to see.</summary>
    public string? FooterText => HasWaiting && !IsOpen ? $"Ver {TableItem.Plural(WaitingCount, "proposta", "propostas")}" : null;

    /// <summary>Asked before the window closes; null when nothing would be lost.</summary>
    public string? CloseQuestion => WaitingCount switch
    {
        0 => null,
        1 => "Há 1 proposta do Claude esperando. Se fechar, ela se perde. Fechar mesmo assim?",
        var n => $"Há {n} propostas do Claude esperando. Se fechar, elas se perdem. Fechar mesmo assim?",
    };

    public string Subtitle
    {
        get
        {
            if (!HasRows) return "Nada é gravado sem a sua confirmação.";
            var outdated = Rows.Count - WaitingCount;
            return $"{WaitingCount} esperando{(outdated == 0 ? "" : $", {TableItem.Plural(outdated, "vencida", "vencidas")}")}. Nada é gravado sem a sua confirmação.";
        }
    }

    private void OnChanged()
    {
        var notes = Refresh();
        if (_notes is not null) _notes.AddRange(notes); // told with the result of what the user asked for
        else if (notes.Count > 0) Say(string.Join(" ", notes));
    }

    /// <summary>What the list has to tell because of what is being done, to say it once and at the end.</summary>
    private List<string> TakeNotes()
    {
        var notes = _notes ?? [];
        _notes = null;
        notes.AddRange(Refresh());
        return notes;
    }

    /// <summary>Only what changed: the selection, the focus and the place of the list are of the user.</summary>
    /// <returns>What a screen reader has to tell of the ones that were already here.</returns>
    private List<string> Refresh()
    {
        var pending = new Dictionary<string, Proposal>();
        foreach (var proposal in _review.Pending) pending[proposal.Id] = proposal;

        var gone = Rows.Where(r => !pending.ContainsKey(r.Id)).ToHashSet();
        if (Selected is { } open && gone.Contains(open)) Selected = NextOf(open, gone); // before it goes, so that the list never picks one
        foreach (var row in gone) Rows.Remove(row);

        var notes = new List<string>();
        foreach (var row in Rows)
        {
            var (hadNewer, wasOutdated) = (row.Newer is not null, row.IsOutdated);
            var unmarked = row.Update(pending[row.Id], isOpen: row == Selected);
            if (row == Selected && !hadNewer && row.Newer is not null) notes.Add("O Claude mandou outra versão da proposta aberta.");
            else if (row == Selected && !wasOutdated && row.IsOutdated) notes.Add("A proposta aberta venceu.");
            if (unmarked) notes.Add($"{row.Name} foi desmarcada: {(row.IsOutdated ? "a proposta venceu" : "o Claude mandou outro texto")}.");
        }

        var known = Rows.Select(r => r.Id).ToHashSet();
        var came = pending.Values.Where(p => !known.Contains(p.Id)).Select(p => new ProposalRow(p, OnMarkChanged)).ToList();
        foreach (var row in came) Rows.Insert(row.IsText ? Rows.Count : Rows.Count(r => !r.IsText), row);

        if (Selected is { } still && !ReferenceEquals(Detail?.Shown, still.Shown)) Open(still);
        NotifyList();
        if (came.Count > 0) _ = TellArrivalsAsync(came.Count);
        return notes;
    }

    private ProposalRow? NextOf(ProposalRow row, HashSet<ProposalRow> gone)
    {
        var at = Rows.IndexOf(row);
        return Rows.Skip(at).FirstOrDefault(r => !gone.Contains(r)) ?? Rows.Take(at).LastOrDefault(r => !gone.Contains(r));
    }

    // ---- For a screen reader ----

    /// <summary>The page is on the screen: set by it.</summary>
    public bool IsOpen
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged(nameof(FooterText));
            if (value && Selected is null) Selected = Rows.FirstOrDefault();
            HoldOrGoOn();
        }
    }

    /// <summary>The model is only asked about the open proposal while somebody looks at it, and never during a write, which would wait for the answer.</summary>
    private bool CanAsk => IsOpen && !IsBusy;

    private void HoldOrGoOn()
    {
        Numbers.IsHeld = !CanAsk;
        if (CanAsk && _lookWaits) _ = LookAsync(Selected);
    }

    /// <summary>Said by the page.</summary>
    [ObservableProperty] private string _news = "";

    /// <summary>Said by the window, when the page is not there: only that proposals came.</summary>
    [ObservableProperty] private string _windowNews = "";

    private void Say(string text)
    {
        News = ""; // the same words again are news too
        News = text;
    }

    /// <summary>Ten that come together are told once.</summary>
    private async Task TellArrivalsAsync(int count)
    {
        _arrived += count;
        if (_arrived > count) return; // already waiting
        await _wait(ArrivalsTogether, CancellationToken.None);
        var text = $"{TableItem.Plural(_arrived, "proposta nova", "propostas novas")} do Claude. {WaitingCount} esperando.";
        _arrived = 0;
        if (IsOpen)
        {
            Say(text);
            return;
        }
        WindowNews = "";
        WindowNews = text;
    }

    // ---- The open one ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowChoose))]
    private ProposalRow? _selected;

    public bool HasSelection => Selected is not null;
    public bool ShowChoose => HasRows && Selected is null;

    /// <summary>What is on the screen of it, and what is written.</summary>
    [ObservableProperty] private ProposalDetail? _detail;

    public ProposalNumbersViewModel Numbers { get; }

    /// <summary>What uses it outside of the visuals: a filter of security, a calculation item. Null while not known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutsideText))]
    private IReadOnlyList<string>? _outside;

    /// <summary>"Também usada fora dos visuais, em 3 lugares: Filtro de segurança…": always in sight, with how many before the names; all of them are below and in the confirmation.</summary>
    public string? OutsideText => Outside is not { Count: > 0 } all ? null
        : $"{(Numbers.IsNewMeasure ? "O nome já é usado" : "Também usada")} fora dos visuais{(all.Count == 1 ? "" : $", em {all.Count} lugares")}: {string.Join(", ", all)}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLookAgain))]
    private bool _isLooking;

    private string? _lookError;

    /// <summary>The model could not be asked: it is not known whether it can be written.</summary>
    public bool CanLookAgain => _lookError is not null && !IsLooking && Selected?.Newer is null && Selected?.IsOutdated == false;

    public bool HasNewer => Selected?.Newer is not null;

    public ProposalAlert? Alert => Selected switch
    {
        null => null,
        { Newer: not null } => new("O Claude mandou outra versão desta proposta", "A que está na tela não pode mais ser gravada."),
        { IsOutdated: true } row => new("Proposta vencida", ChangeText.Sentences(row.LeftProblem ?? "O que esta proposta muda já não está como antes.", "Peça outra ao Claude ou recuse.")),
        _ when _lookError is not null => new("Não foi possível conferir no modelo aberto", _lookError),
        { Problem: { } problem } => new("Não dá para gravar agora", problem),
        { LeftProblem: { } left } => new("Não foi gravada", left),
        _ => null,
    };

    partial void OnSelectedChanged(ProposalRow? oldValue, ProposalRow? newValue)
    {
        oldValue?.TakeNewer(isOpen: false);
        newValue?.Open();
        Open(newValue);
    }

    private void Open(ProposalRow? row)
    {
        Detail = row is null ? null : new(row.Shown);
        Numbers.Open(row?.Shown);
        _ = LookAsync(row);
        NotifyOpen();
    }

    private async Task LookAsync(ProposalRow? row)
    {
        var old = _looking;
        _looking = null; // first: what ends with the cancel must not be taken for an answer
        _ = old?.CancelAsync();
        (Outside, _lookError) = (null, null);
        IsLooking = row is not null;
        _lookWaits = row is not null && !CanAsk;
        if (row is null || _lookWaits) return;

        var looking = new CancellationTokenSource(); // not disposed: it has no timer, and the cancel may still be running
        _looking = looking;
        ProposalLook? look = null;
        string? error = null;
        try { look = await _review.LookAsync(row.Shown, looking.Token); }
        catch (OperationCanceledException) when (looking.IsCancellationRequested) { return; }
        catch (ModelConnectionException ex) { error = ex.Message; } // it knows why, such as a closed Power BI
        catch (Exception) { error = "O Power BI Desktop não respondeu como esperado."; }
        if (_looking != looking) return; // another one is open
        _looking = null;
        (Outside, _lookError) = (look?.OutsideReports, error);
        IsLooking = false;
        row.SetProblem(look?.Problem);
        if (look is { Problem: null } && !row.IsOutdated) row.SetLeft(null); // what left it out is not there any more
        NotifyOpen();
        if (Alert is { } alert && row.Newer is null && !row.IsOutdated) Say($"{alert.Title}. {alert.Message}");
    }

    [RelayCommand]
    private async Task LookAgainAsync()
    {
        var row = Selected;
        await LookAsync(row);
        if (Selected != row || IsLooking) return;
        if (Alert is null) Say("Conferida no modelo aberto.");
    }

    [RelayCommand]
    private void ShowNewer()
    {
        if (Selected is not { Newer: not null } row) return;
        row.TakeNewer(isOpen: true);
        Open(row);
        NotifyList();
        FocusRequested?.Invoke(ProposalFocus.Detail);
    }

    // ---- Marks: only of texts ----

    public int TextCount => Rows.Count(r => r.IsText);
    public bool HasTexts => TextCount > 0;
    public int MarkedCount => Rows.Count(r => r.IsMarked);
    public string MarkedText => MarkedCount == 0 ? "Marque os textos para gravar juntos." : $"{MarkedCount} de {TextCount} {(TextCount == 1 ? "marcado" : "marcados")}";
    public string WriteMarkedText => MarkedCount == 0 ? "Gravar…" : $"Gravar {TableItem.Plural(MarkedCount, "texto", "textos")}…";

    /// <summary>With the number: this button does it to several without a question.</summary>
    public string RefuseMarkedText => MarkedCount == 0 ? "Recusar" : $"Recusar {MarkedCount}";

    /// <summary>What is marked is opened, so that the whole text was on the screen before it can be written.</summary>
    private void OnMarkChanged(ProposalRow row)
    {
        if (row.IsMarked) Selected = row;
        NotifyMarks();
    }

    /// <summary>Space on the row. On one that changes numbers it does nothing.</summary>
    [RelayCommand]
    private void ToggleMark()
    {
        if (Selected is not { } row || IsBusy) return;
        var was = row.IsMarked;
        row.IsMarked = !was;
        if (row.IsMarked != was) Say($"{(was ? "Desmarcada" : "Marcada")}. {(MarkedCount == 0 ? "Nenhum texto marcado." : $"{MarkedText}.")}");
    }

    // ---- Writing, refusing and undoing ----

    /// <summary>Something of the page ended and the keyboard has to go somewhere.</summary>
    public event Action<ProposalFocus>? FocusRequested;

    /// <summary>The user came here from the footer.</summary>
    public void FocusOnRow() => FocusRequested?.Invoke(ProposalFocus.Row);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUndo))]
    private bool _isBusy;

    partial void OnIsBusyChanged(bool value) => NotifyCommands();

    /// <summary>The failure of the last try, or else the last write.</summary>
    public ProposalNotice? Notice => _problem ?? _last;
    public bool HasNotice => Notice is not null;
    public bool CanUndo => !IsBusy && ShowUndo;

    /// <summary>What still can be undone is never closed.</summary>
    public bool CanDismiss => HasNotice && !ShowUndo;

    /// <summary>The last write, with its Desfazer, is under the failure.</summary>
    public string? DismissHelp => _problem is not null && _last is not null && _review.LastWritten.Count > 0 ? "Volta a mostrar a última gravação, com Desfazer" : null;

    /// <summary>Not beside a failure, which could be taken for what is undone.</summary>
    public bool ShowUndo => _problem is null && _last is not null && _review.LastWritten.Count > 0;

    private bool CanWrite() => !IsBusy && !IsLooking && _lookError is null && Selected is { Newer: null, Problem: null, Shown.Status: ProposalStatus.Waiting };

    /// <summary>The open one, and only it.</summary>
    [RelayCommand(CanExecute = nameof(CanWrite))]
    private Task WriteAsync()
    {
        var detail = Detail!;
        var shown = detail.Shown;
        return shown.Change.ChangesNumbers
            ? RunAsync(() => _review.WriteAsync(shown, ProposalText.ForWrite(shown, detail.Lines!, Outside ?? [], Numbers.IsCompared)), 1, ProposalFocus.Write)
            : RunAsync(() => _review.WriteTextsAsync([shown], ProposalText.ForTexts([shown])), 1, ProposalFocus.Write);
    }

    private bool HasMarks() => !IsBusy && MarkedCount > 0;

    [RelayCommand(CanExecute = nameof(HasMarks))]
    private Task WriteMarkedAsync()
    {
        var marked = Rows.Where(r => r.IsMarked).Select(r => r.Shown).ToList();
        return RunAsync(() => _review.WriteTextsAsync(marked, ProposalText.ForTexts(marked)), marked.Count, ProposalFocus.WriteMarked);
    }

    private async Task RunAsync(Func<Task<ProposalWriteResult>> write, int asked, ProposalFocus back)
    {
        SetNotice(null, _last);
        IsBusy = true;
        HoldOrGoOn();
        _notes = [];
        ProposalWriteResult result;
        try { result = await write(); }
        catch (Exception ex) { result = ProposalWriteResult.Cancelled with { Failure = new("Não foi possível confirmar a gravação", UnknownError, ex) }; }
        finally { IsBusy = false; }

        foreach (var left in result.Left) Rows.FirstOrDefault(r => r.Id == left.Proposal.Id && r.Shown.Revision == left.Proposal.Revision)?.SetLeft(left.Problem);
        var notes = TakeNotes();
        var count = result.Left.Count;
        if (result.Written.Count > 0)
            SetNotice(null, new(count == 0 && result.NewErrors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning, ProposalText.Written(result.Written, count),
                ProposalText.NewErrors(result.NewErrors) + ProposalText.WrittenMessage(count)));
        else if (result.Failure is { } failure) SetNotice(Failed(failure, asked), _last);
        else if (count > 0) SetNotice(new(InfoBarSeverity.Warning, NothingWritten, $"O modelo mudou depois da proposta. {ProposalText.Left(count)}".Trim(), IsProblem: true), _last);

        HoldOrGoOn();
        NotifyOpen();
        var isDone = result.Written.Count > 0;
        FocusRequested?.Invoke(isDone ? ProposalFocus.Row : back);
        if (isDone || _problem is not null) Say(string.Join(" ", [Notice!.ToString(), .. notes]));
        else if (notes.Count > 0) Say(string.Join(" ", notes));
    }

    /// <summary>What is still in the list, and that the model did not change, is said only when it is known.</summary>
    /// <param name="asked">How many were to be written.</param>
    private ProposalNotice Failed(WriteFailure failure, int asked)
    {
        const string same = "O modelo continua como estava.";
        var isKnown = failure.Title == NothingWritten;
        return new(InfoBarSeverity.Error, failure.Title, ChangeText.Sentences(failure.Message,
            isKnown && !failure.Message.Contains(same, StringComparison.Ordinal) ? same : null, !isKnown || !HasRows ? null : asked == 1 ? "A proposta segue na lista." : "As propostas seguem na lista."), DetailOf(failure), IsProblem: true);
    }

    private static string? DetailOf(WriteFailure failure) => failure.Detail is { } ex ? $"{ex.GetType().Name}: {ex.Message}" : null;

    private bool CanRefuse() => !IsBusy && Selected is { Newer: null };

    /// <summary>Without a question: nothing in the model changes, and Claude can propose again.</summary>
    [RelayCommand(CanExecute = nameof(CanRefuse))]
    private void Refuse() => Refuse([Selected!.Shown]);

    [RelayCommand(CanExecute = nameof(HasMarks))]
    private void RefuseMarked() => Refuse([.. Rows.Where(r => r.IsMarked).Select(r => r.Shown)]);

    private void Refuse(IReadOnlyList<Proposal> shown)
    {
        _notes = [];
        _review.Refuse(shown);
        var notes = TakeNotes();
        var refused = shown.Count(p => Rows.All(r => r.Id != p.Id));
        FocusRequested?.Invoke(ProposalFocus.Row);
        Say(string.Join(" ", [refused == 0 ? "Nada foi recusado." : $"{TableItem.Plural(refused, "proposta recusada", "propostas recusadas")}. O modelo não mudou.", .. notes]));
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        var written = _review.LastWritten.ToList();
        IsBusy = true;
        HoldOrGoOn();
        _notes = [];
        WriteFailure? failure;
        try { failure = await _review.UndoAsync(ProposalText.ForUndo(written)); }
        catch (Exception ex) { failure = new("Não foi possível confirmar", UnknownError, ex); }
        finally { IsBusy = false; }

        var notes = TakeNotes();
        var isUndone = failure is null && _review.LastWritten.Count == 0; // still there: the user cancelled
        if (failure is not null) SetNotice(new(InfoBarSeverity.Error, failure.Title, failure.Message, DetailOf(failure), IsProblem: true), _last);
        else if (isUndone)
        {
            var (title, message) = ProposalText.Undone(written, _review.NotUndone);
            SetNotice(null, new(InfoBarSeverity.Success, title, message));
        }
        HoldOrGoOn();
        FocusRequested?.Invoke(failure is null && !isUndone ? ProposalFocus.Undo : ProposalFocus.Row);
        if (failure is not null || isUndone) Say(string.Join(" ", [Notice!.ToString(), .. notes]));
        else if (notes.Count > 0) Say(string.Join(" ", notes));
    }

    /// <summary>Closes the message of a failure: the last write is under it.</summary>
    [RelayCommand]
    private void Dismiss()
    {
        SetNotice(null, _problem is null ? null : _last);
        FocusRequested?.Invoke(ProposalFocus.Row);
    }

    private void SetNotice(ProposalNotice? problem, ProposalNotice? last)
    {
        (_problem, _last) = (problem, last);
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(HasNotice));
        NotifyUndo();
    }

    // ---- What the screen has to ask again ----

    private void NotifyList()
    {
        foreach (var name in new[] { nameof(WaitingCount), nameof(HasWaiting), nameof(HasRows), nameof(WaitingText), nameof(FooterText), nameof(CloseQuestion), nameof(Subtitle), nameof(ShowChoose), nameof(TextCount), nameof(HasTexts) })
            OnPropertyChanged(name);
        NotifyMarks();
        NotifyUndo();
        NotifyOpen();
    }

    private void NotifyMarks()
    {
        OnPropertyChanged(nameof(MarkedCount));
        OnPropertyChanged(nameof(MarkedText));
        OnPropertyChanged(nameof(WriteMarkedText));
        OnPropertyChanged(nameof(RefuseMarkedText));
        WriteMarkedCommand.NotifyCanExecuteChanged();
        RefuseMarkedCommand.NotifyCanExecuteChanged();
    }

    private void NotifyUndo()
    {
        OnPropertyChanged(nameof(ShowUndo));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanDismiss));
        OnPropertyChanged(nameof(DismissHelp));
        OnPropertyChanged(nameof(IsNeeded));
        UndoCommand.NotifyCanExecuteChanged();
    }

    private void NotifyOpen()
    {
        OnPropertyChanged(nameof(Alert));
        OnPropertyChanged(nameof(HasNewer));
        OnPropertyChanged(nameof(CanLookAgain));
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        WriteCommand.NotifyCanExecuteChanged();
        RefuseCommand.NotifyCanExecuteChanged();
        WriteMarkedCommand.NotifyCanExecuteChanged();
        RefuseMarkedCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
    }
}
