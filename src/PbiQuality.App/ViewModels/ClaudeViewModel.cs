using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Assist;
using PbiQuality.Files;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>Where the keyboard goes in the card.</summary>
public enum ClaudeFocus
{
    TurnOn,
    /// <summary>Of the question: Enter does not allow it.</summary>
    Cancel,
    TurnOff,
}

/// <summary>One line of what Claude read: when, and what it asked for. The list is in groups, one for each report.</summary>
public sealed record ReadingRow(DateTimeOffset At, string What, ClaudeReport Report)
{
    public string Time => ClaudeViewModel.TimeOf(At);
    public string AccessibleName => $"{Time}, {What}, {Report}";
    public override string ToString() => AccessibleName;
}

/// <summary>One line of the question.</summary>
/// <param name="IsNew">It did not go when the user allowed the reading.</param>
public sealed record SharedLine(string Text, bool IsNew)
{
    public override string ToString() => IsNew ? $"Novo: {Text}" : Text;
}

/// <summary>
/// "Conexão", in the page "Claude". The user allows the reading once in this account of Windows, after seeing what goes and what does not (CLAUDE.md rule 1); from
/// then on each window turns on by itself, with three ways to turn it off: here, always in this report, or for good. Use from the UI thread.
/// </summary>
public sealed partial class ClaudeViewModel : ObservableObject
{
    /// <summary>The report on the screen, and what the user said about it.</summary>
    private sealed record Open(string ModelId, string Name, string? FileName, string? Path, ClaudeReport Shared)
    {
        public bool IsBlocked { get; set; }
        /// <summary>It was blocked in another file: "Salvar como" of one that is blocked is still that one.</summary>
        public bool IsCopyOfBlocked { get; set; }
        /// <summary>"Ligar" when it is only known that another one of this name is blocked.</summary>
        public bool IsAllowedHere { get; set; }
        /// <summary>The last time its name was known, when it is not now.</summary>
        public Open? Known { get; init; }
    }

    private readonly IClaudeLink _link;
    private readonly IClaudeConsentStore _consent;
    private readonly IClaudeBlockStore _blocks;
    private readonly Action? _showExtension;
    private ClaudeLinkState _state;
    private volatile Open? _open; // also read by the pipe, before each answer
    private volatile bool _isAway;
    private string _shownText = "";
    private int? _list; // what the user allowed, as it was when it was last read
    private bool _isOffHere;
    private bool _settleAgain, _mayTurnOn;
    private Task _settling = Task.CompletedTask;

    /// <param name="showExtension">Null when PbiQuality is not installed: there is nothing for Claude to open.</param>
    public ClaudeViewModel(IClaudeLink link, IClaudeConsentStore consent, IClaudeBlockStore blocks, Action? showExtension = null)
    {
        (_link, _consent, _blocks, _showExtension, _state) = (link, consent, blocks, showExtension, link.State);
        _shownText = StateText; // nothing to tell yet
        link.Changed += Refresh; // the same life as the window
        link.Refused += () => _ = SettleAsync(mayTurnOn: false);
        Refresh();
    }

    // The list is the one of what the answers have, whole, and not a copy.
    public IReadOnlyList<SharedLine> Goes => LinesOf(SharedWithClaude.Goes, HasGrown ? SharedWithClaude.NewSince(_list!.Value) : []);
    internal static IReadOnlyList<SharedLine> LinesOf(IReadOnlyList<string> goes, IReadOnlyList<string> added) => [.. goes.Select(line => new SharedLine(line, added.Contains(line)))];
    public static IReadOnlyList<string> NeverGoes => SharedWithClaude.NeverGoes;

    public bool IsOn => _state != ClaudeLinkState.Off;

    /// <summary>In this account of Windows, for the list of now. One of a newer PbiQuality is of another list.</summary>
    public bool IsAllowed => _list == SharedWithClaude.List;
    public bool HasGrown => _list < SharedWithClaude.List;
    private bool IsBlocked => _open is { IsBlocked: true };
    private string Name => _open?.Name ?? "";

    public string StateText => _state switch
    {
        ClaudeLinkState.Waiting => $"Ligado: o Claude pode ler {Name}. Abra o aplicativo dele e pergunte sobre este relatório.",
        ClaudeLinkState.Connected => $"Claude conectado a {Name}." + (Readings.Count > 0 ? $" Última leitura às {Readings[0].Time}." : ""),
        _ => WhyOff + (Readings.Count > 0 ? " As propostas que já chegaram ficam." : ""),
    };

    private string WhyOff =>
        HasGrown ? "Desligado. O que vai para o Claude aumentou desde que você autorizou. Leia de novo para continuar."
        : !IsAllowed ? "Desligado. O Claude não lê nada dos seus relatórios até você autorizar."
        : IsBlocked && _open!.IsCopyOfBlocked ? "Desligado. Este relatório é uma cópia de um em que você desligou o Claude sempre."
        : IsBlocked && _open!.FileName is null ? "Desligado. Não sabemos qual relatório é este, e há algum em que você desligou o Claude sempre."
        : IsBlocked && _open!.Path is null ? $"Desligado. O Claude foi desligado sempre em um relatório chamado {Name}, e não sabemos se é este."
        : IsBlocked ? "Desligado sempre neste relatório."
        : _isOffHere ? "Desligado nesta janela, até você fechá-la ou ligar de novo."
        : "Desligado. Clique em Ligar para o Claude ler este relatório.";

    public string TurnOnText => !IsAllowed ? "Autorizar…" : IsBlocked ? "Ligar neste relatório" : "Ligar";
    public string TurnOnHelp => !IsAllowed ? "Mostra antes o que vai para o Claude." : IsBlocked && _open!.Path is not null ? "Este relatório volta a ligar sozinho." : "Volta a ligar sozinho nesta janela.";
    public string AboutText => "Peça ao Claude, no aplicativo dele, melhorias nas medidas. Ele lê e propõe; só você grava, aqui, vendo o antes e o depois."
        + (IsAllowed ? "" : " Você autoriza uma vez nesta conta do Windows, e o Claude liga sozinho em cada relatório que você abrir.");

    /// <summary>In the footer, on every page: it turns on without a click, so it has to be in sight. Null when Claude cannot read.</summary>
    public string? FooterText => IsOn ? "O Claude pode ler este relatório" : null;
    /// <summary>For a screen reader, when it turns on or passes to another report.</summary>
    public string FooterNews => IsOn ? $"O Claude pode ler {Name}" : "";

    /// <summary>Installing it is done once, in Claude. After it connects there is no need to say it.</summary>
    public string? FirstTimeText => _state == ClaudeLinkState.Connected ? null
        : _showExtension is null ? "Para o Claude chegar até aqui, falta a extensão dele, que vem com o PbiQuality instalado. Instale o PbiQuality, ou instale de novo se ele já está instalado."
        : "Na primeira vez, instale a extensão no aplicativo do Claude: Configurações > Aplicativo para desktop > Extensões > Configurações avançadas > Instalar extensão, e escolha o arquivo PbiQuality.mcpb.";
    public bool ShowsExtension => FirstTimeText is not null && _showExtension is not null;

    /// <summary>For a screen reader: that it turned on, connected or turned off, and not each reading.</summary>
    [ObservableProperty] private string _news = "";

    public SymbolRegular Icon => _state switch
    {
        ClaudeLinkState.Off => SymbolRegular.PlugDisconnected24,
        ClaudeLinkState.Waiting => SymbolRegular.Clock24,
        _ => SymbolRegular.PlugConnected24,
    };

    /// <summary>What was read in this session, the newest first. It stays after it is turned off: what was read does not come back.</summary>
    public ObservableCollection<ReadingRow> Readings { get; } = [];
    public bool HasReadings => Readings.Count > 0;
    public string? NothingReadText => IsOn && !Readings.Any(r => r.Report == _open?.Shared) ? "O Claude ainda não leu nada deste relatório." : null;

    /// <summary>The question has the place of the card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTurnOn), nameof(ShowTurnOff), nameof(ShowBlock), nameof(ShowForget), nameof(Goes))]
    private bool _isAsking;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TurnOnCommand), nameof(AllowCommand), nameof(CancelAskingCommand), nameof(TurnOffCommand), nameof(BlockCommand), nameof(ForgetCommand))]
    private bool _isWorking;

    /// <summary>Why it could not be turned on or off.</summary>
    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty] private string? _error;

    public bool ShowTurnOn => !IsOn && !IsAsking && _open is not null;
    public bool ShowTurnOff => IsOn && !IsAsking;
    public bool ShowBlock => IsAllowed && !IsAsking && _open is not null && !(IsBlocked && _open.Path is not null);
    public bool ShowForget => IsAllowed && !IsAsking;
    public string BlockHelp => _open?.Path is not null ? "Este arquivo não liga mais sozinho, em nenhuma janela." : "Para usar, salve o relatório e abra-o pelo arquivo: agora não sabemos qual ele é.";

    /// <summary>It waits in <see cref="TakeFocus"/> until the card can be seen.</summary>
    public event Action? FocusRequested;
    private ClaudeFocus? _focus;

    private void Focus(ClaudeFocus target)
    {
        _focus = target;
        FocusRequested?.Invoke();
    }

    /// <summary>For who asked, once.</summary>
    public ClaudeFocus? TakeFocus()
    {
        var target = _focus;
        _focus = null;
        return target;
    }

    /// <summary>The user came here from the footer, or what had the focus went away.</summary>
    public void FocusOnAction() => Focus(IsAsking ? ClaudeFocus.Cancel : IsOn ? ClaudeFocus.TurnOff : ClaudeFocus.TurnOn);

    // ---- What the window does ----

    /// <summary>The model was read. Another one stops the reading at once, before anything is known of it; then it turns on, unless the user said no.</summary>
    /// <param name="modelId">The Desktop gives another one each time it opens a file.</param>
    /// <param name="fileName">Of the title of the window; null when it could not be read, and then <paramref name="path"/> does not count: it may be of another file.</param>
    /// <param name="path">Null when it is not known.</param>
    public Task OnModelReadAsync(string modelId, string? fileName, string? path, string? shownName = null)
    {
        if (fileName is null) path = null;
        var name = fileName ?? shownName ?? "(arquivo sem nome)";
        var last = _open is { } open && open.ModelId == modelId ? open : null;
        // "Salvar como" of one that is blocked is still that one.
        var known = last?.FileName is null ? last?.Known : last; // without the title nothing was learned about which one it is
        var isCopy = last is { IsCopyOfBlocked: true } || known is { IsBlocked: true } && fileName is not null && (known.Path is null ? fileName != known.FileName : path != known.Path);
        _open = new(modelId, name, fileName, path, last?.Shared ?? new ClaudeReport(name))
        {
            IsCopyOfBlocked = isCopy,
            IsBlocked = isCopy,
            Known = fileName is null ? known : null,
            IsAllowedHere = last is { IsAllowedHere: true } && path is null, // now it is known which one it is
        };
        _isAway = false;
        if (last is null) _ = OffAsync();
        Refresh();
        return SettleAsync(mayTurnOn: true);
    }

    /// <summary>There is no report on the screen any more, nor the warning that Claude can read it.</summary>
    public void Leave()
    {
        _isAway = true;
        _ = OffAsync(); // also what is still turning on
    }

    /// <summary>The report of before is on the screen again.</summary>
    public Task ComeBackAsync()
    {
        _isAway = false;
        return SettleAsync(mayTurnOn: true);
    }

    /// <summary>The user came back to this window: another one may have turned it off.</summary>
    public Task CheckAsync() => _open is null ? Task.CompletedTask : SettleAsync(mayTurnOn: false);

    /// <summary>The pipe closes before anything that can fail.</summary>
    private async Task<string?> OffAsync()
    {
        try { await _link.TurnOffAsync(); return null; }
        catch (Exception ex) { return $"Erro inesperado: {ex.Message}"; }
    }

    /// <summary>Reads again what the user allowed, and leaves the link as it says. One at a time: what is asked meanwhile goes in another round.</summary>
    private Task SettleAsync(bool mayTurnOn)
    {
        (_settleAgain, _mayTurnOn) = (true, _mayTurnOn || mayTurnOn);
        return _settling.IsCompleted ? _settling = RunAsync() : _settling;

        async Task RunAsync()
        {
            while (_settleAgain)
            {
                var may = _mayTurnOn;
                (_settleAgain, _mayTurnOn) = (false, false);
                await SettleOnceAsync(may);
            }
        }
    }

    private async Task SettleOnceAsync(bool mayTurnOn)
    {
        if (_open is not { } open) return;
        var (list, isBlocked) = await Task.Run(() => (_consent.Read(), !open.IsAllowedHere && _blocks.IsBlocked(open.Path, open.FileName)));
        if (!ReferenceEquals(open, _open)) return; // whoever changed it asked for another round
        _list = list;
        open.IsBlocked = isBlocked || open.IsCopyOfBlocked;
        var mayRead = IsAllowed && !_isOffHere && !_isAway && !open.IsBlocked;
        string? problem = null;
        if (!mayRead) problem = await OffAsync();
        else if (!IsOn && mayTurnOn)
        {
            try { problem = await _link.TurnOnAsync(open.Shared, () => MayAnswer(open.ModelId)); }
            catch (Exception ex) { problem = $"Erro inesperado: {ex.Message}"; }
        }
        if (!ReferenceEquals(open, _open)) return;
        Refresh();
        if (IsOn) (ErrorTitle, Error) = (null, null); // of the time before
        if (problem is not null) Fail(mayRead ? "Não foi possível ligar" : "Não foi possível desligar", problem);
    }

    /// <summary>On a thread of the pipe, before each answer: the user may have said no in another window.</summary>
    private bool MayAnswer(string modelId) => !_isAway && _open is { IsCopyOfBlocked: false } open && open.ModelId == modelId && _consent.Read() == SharedWithClaude.List && (open.IsAllowedHere || !_blocks.IsBlocked(open.Path, open.FileName));

    // ---- What the user does ----

    private bool CanAct() => !IsWorking;

    /// <param name="work">Returns the title and the reason of what went wrong.</param>
    private async Task ActAsync(Func<Task<(string Title, string Why)?>> work)
    {
        (ErrorTitle, Error, IsWorking) = (null, null, true);
        (string Title, string Why)? problem;
        try { problem = await work(); }
        finally { IsWorking = false; }
        Refresh();
        if (problem is var (title, why)) Fail(title, why);
        if (!IsAsking) Focus(IsOn ? ClaudeFocus.TurnOff : ClaudeFocus.TurnOn);
    }

    /// <summary>Without what the user allowed, it asks first.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task TurnOnAsync()
    {
        if (IsOn || _open is not { } open) return;
        await ActAsync(async () =>
        {
            _list = await Task.Run(_consent.Read);
            if (!IsAllowed)
            {
                IsAsking = true;
                return null;
            }
            if (open.IsBlocked)
            {
                if (open.Path is null) open.IsAllowedHere = true;
                else if (await TryAsync(() => _blocks.Unblock(open.Path)) is { } why) return ("Não foi possível ligar neste relatório", why);
                (open.IsBlocked, open.IsCopyOfBlocked) = (false, false);
            }
            _isOffHere = false;
            await SettleAsync(mayTurnOn: true);
            return null;
        });
        if (IsAsking) Focus(ClaudeFocus.Cancel);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void CancelAsking()
    {
        IsAsking = false;
        Focus(ClaudeFocus.TurnOn);
    }

    /// <summary>Only from the question, with the lists on the screen.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task AllowAsync()
    {
        if (!IsAsking) return;
        await ActAsync(async () =>
        {
            var why = await TryAsync(() => _consent.Allow(SharedWithClaude.List));
            IsAsking = false;
            if (why is not null) return ("Não foi possível guardar a autorização", why);
            _isOffHere = false;
            await SettleAsync(mayTurnOn: true);
            return null;
        });
    }

    /// <summary>Until the window closes, whatever is opened in it. The others go on.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task TurnOffAsync() => ActAsync(async () =>
    {
        _isOffHere = true;
        return await OffAsync() is { } why ? ("Não foi possível desligar", why) : null;
    });

    /// <summary>In every window, also the next time this file is opened.</summary>
    [RelayCommand(CanExecute = nameof(CanBlock))]
    private async Task BlockAsync()
    {
        if (_open is not { Path: { } path } open) return;
        await ActAsync(async () =>
        {
            var wasOffHere = _isOffHere;
            _isOffHere = true; // until it is kept: nothing turns it on meanwhile
            var off = await OffAsync();
            await _settling; // it may have read what was there before
            if (await TryAsync(() => _blocks.Block(path)) is { } why)
                return ("Desligado só nesta janela: não foi possível guardar para este relatório", why);
            (open.IsBlocked, _isOffHere) = (true, wasOffHere);
            await SettleAsync(mayTurnOn: true); // another report may have been opened meanwhile
            return off is null ? null : ("Não foi possível desligar", off);
        });
    }

    /// <summary>For good, and in every window before its next answer.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task ForgetAsync() => ActAsync(async () =>
    {
        var wasOffHere = _isOffHere;
        _isOffHere = true;
        var off = await OffAsync();
        await _settling;
        if (await TryAsync(_consent.Forget) is { } why)
            return ("Desligado só nesta janela: a autorização não pôde ser apagada, e as outras podem continuar ligadas. Tente de novo", why);
        (_list, _isOffHere) = (null, wasOffHere);
        return off is null ? null : ("Não foi possível desligar", off);
    });

    /// <returns>Why it did not work; null when it did.</returns>
    private static async Task<string?> TryAsync(Action work)
    {
        try { await Task.Run(work); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
        catch (Exception ex) { return $"Erro inesperado: {ex.Message}"; }
    }

    [RelayCommand]
    private void ShowExtension()
    {
        (ErrorTitle, Error) = (null, null);
        try { _showExtension?.Invoke(); }
        catch (Exception ex) { (ErrorTitle, Error) = ("Não foi possível abrir a pasta", ex.Message); }
    }

    private void Fail(string title, string why)
    {
        (ErrorTitle, Error) = (title, why);
        News = "";
        News = $"{title}. {why}";
    }

    // ---- The screen ----

    private void Refresh()
    {
        var wasOn = _state;
        _state = _link.State;
        var latest = _link.Readings.Select(r => new ReadingRow(r.At, r.What, r.Report)).ToList();
        // Only the new ones get in, on top: the list is not made again while someone reads it.
        var added = Readings.Count == 0 ? latest.Count : latest.IndexOf(Readings[0]);
        if (added < 0)
        {
            Readings.Clear();
            added = latest.Count;
        }
        for (var i = added - 1; i >= 0; i--) Readings.Insert(0, latest[i]);
        while (Readings.Count > latest.Count) Readings.RemoveAt(Readings.Count - 1);
        if (!Readings.SequenceEqual(latest)) // one of the report of before came late, or the oldest of this one left
        {
            Readings.Clear();
            foreach (var row in latest) Readings.Add(row);
        }

        foreach (var name in new[] { nameof(IsOn), nameof(IsAllowed), nameof(StateText), nameof(Icon), nameof(HasReadings), nameof(NothingReadText), nameof(ShowTurnOn), nameof(ShowTurnOff), nameof(ShowBlock),
            nameof(ShowForget), nameof(BlockHelp), nameof(AboutText), nameof(HasGrown), nameof(TurnOnText), nameof(TurnOnHelp), nameof(FirstTimeText), nameof(ShowsExtension), nameof(FooterText), nameof(FooterNews) })
            OnPropertyChanged(name);
        BlockCommand.NotifyCanExecuteChanged();
        if (_state != wasOn || !IsOn && StateText != _shownText) News = StateText;
        _shownText = StateText;
    }

    private bool CanBlock() => !IsWorking && _open?.Path is not null;

    internal static string TimeOf(DateTimeOffset at) => at.ToLocalTime().ToString("HH:mm");
}
