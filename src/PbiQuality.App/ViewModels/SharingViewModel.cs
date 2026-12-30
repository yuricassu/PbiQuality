using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>Where the keyboard goes when something of GitHub opens, ends or closes.</summary>
public enum SharingFocus
{
    /// <summary>"Usar com o GitHub…".</summary>
    Start,
    Options,
    Refresh,
    /// <summary>The first field of the card that connects.</summary>
    Address,
    /// <summary>The button of that card that goes on.</summary>
    Next,
    /// <summary>The choice of the folder, in the same card.</summary>
    Folder,
    /// <summary>The button of the card that says why there is nothing to connect.</summary>
    CloseBlock,
    /// <summary>"Enviar para o GitHub…", which opens the confirmation.</summary>
    Send,
    /// <summary>The button of the confirmation that sends nothing.</summary>
    DoNotSend,
    Bring,
    /// <summary>The version that is selected in the list.</summary>
    Version,
    /// <summary>What stops the work that just started.</summary>
    CancelWork,
}

/// <summary>What is known without the network.</summary>
/// <param name="Problem">The link could not be read.</param>
internal sealed record SharingState(SharingLink? Link, SendBlockedException? Block, Exception? Problem = null);

/// <summary>
/// The part of the page "Versões" that is about GitHub: connect, list, send and bring. Only <see cref="ReadAsync"/> runs without a click, and it does
/// not use the network. One thing at a time, together with the rest of the page. Use from the UI thread.
/// </summary>
public sealed partial class SharingViewModel : ObservableObject
{
    private readonly IVersionSharing _sharing;
    private readonly IConfirmationService _confirm;
    private readonly VersionsViewModel _page;
    private readonly string _file;
    private readonly HashSet<string> _uncertain = [];
    private IReadOnlyList<RemoteVersion>? _listed;
    private SharingFocus _opener;
    private bool _isStopped;

    public SharingViewModel(IVersionSharing sharing, IConfirmationService confirm, VersionsViewModel page, string file)
    {
        (_sharing, _confirm, _page, _file) = (sharing, confirm, page, file);
        // Same lifetime as this one.
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(VersionsViewModel.Selected) or nameof(VersionsViewModel.CanEdit) or nameof(VersionsViewModel.IsCardOpen)
                or nameof(VersionsViewModel.IsComparing)) UpdateActions();
        };
    }

    /// <summary>The view gives the focus to what is asked.</summary>
    public event Action<SharingFocus>? FocusRequested;
    internal void Focus(SharingFocus target) => FocusRequested?.Invoke(target);

    private void UpdateActions()
    {
        foreach (var name in new[] { nameof(ShowSend), nameof(CanSendSelected), nameof(SendNote) }) OnPropertyChanged(name);
        foreach (var command in new IRelayCommand[] { StartCommand, ChangeAccountCommand, ChangeRepositoryCommand, DisconnectCommand, RefreshCommand, PrepareCommand, BringCommand }) command.NotifyCanExecuteChanged();
    }

    // ---- The link ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLinked), nameof(Repository), nameof(LineText), nameof(BlockText))]
    private SharingLink? _link;

    /// <summary>Why no version of this file can be sent.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlockText))]
    private SendBlockedException? _block;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineText))]
    private DateTime? _listedAt;

    /// <summary>The last thing that was done saw that not everyone can see the repository. It may change at any time: said only right after.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineText))]
    private bool _isJustChecked;

    public bool IsLinked => Link is not null;
    public string Repository => Link?.Target.Address.ToString() ?? "";
    public string LineText => Link is null ? "" : string.Join(" · ", new[]
    {
        Repository, IsJustChecked ? "não é público, conferido agora" : null, $"conta {Link.Target.Account}",
        ListedAt is { } at ? $"lista atualizada {(at.Date == DateTime.Today ? $"às {at:HH:mm}" : $"em {VersionRow.Date(at)}")}" : "lista ainda não atualizada",
    }.OfType<string>());
    public string? BlockText => IsLinked ? Block?.Message : null;

    /// <summary>Without the network and without git. Never throws.</summary>
    internal async Task<SharingState> ReadAsync()
    {
        try { return new SharingState(await _sharing.LinkOfAsync(_file), await _sharing.BlockOfAsync(_file)); }
        catch (Exception ex) { return new SharingState(null, null, ex); }
    }

    internal void Show(SharingState state)
    {
        if (state.Problem is { } problem) _page.Say(InfoBarSeverity.Warning, "Não foi possível abrir a ligação com o GitHub", VersionsViewModel.Explain(problem));
        Block = state.Block;
        if (state.Link == Link) return;
        // Connected, disconnected or changed, here or in Configurações: what was listed or shown was of another place.
        if (state.Link?.Target.Address != Link?.Target.Address || state.Link?.Report != Link?.Report) _uncertain.Clear();
        (Link, _listed, ListedAt, IsJustChecked, Confirmation) = (state.Link, null, null, false, null);
        UpdateActions();
    }

    /// <summary>The same version, here and there, is one row.</summary>
    internal IReadOnlyList<VersionRow> Merge(IReadOnlyList<VersionEntry> here)
    {
        var rows = here.Select(e => new VersionRow(e, _uncertain.Contains(e.Folder))).ToList();
        if (_listed is null) return rows;
        var known = here.Select(e => e.Manifest?.Remote?.Id).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var onlyThere = _listed.Where(r => known.Add(r.Id)).Select(r => new VersionRow(r)).ToList();
        return onlyThere.Count == 0 ? rows : [.. rows.Concat(onlyThere).OrderByDescending(r => r.CreatedAt)];
    }

    /// <summary>The page was opened again: what was checked before is not "agora".</summary>
    internal void OnOpened() => IsJustChecked = false;

    // ---- Work and what is said about it ----

    /// <summary>Another file took the place of this one: what was signed in for nothing is signed out.</summary>
    internal void Stop()
    {
        _isStopped = true;
        if (!_page.IsWorking) _ = LeaveAccountAsync();
    }

    internal async Task<WorkOutcome> RunAsync(string text, Func<CancellationToken, Task> work)
    {
        IsJustChecked = false;
        var outcome = await _page.TryWorkAsync(text, token =>
        {
            Focus(SharingFocus.CancelWork); // the button that was clicked cannot keep it: everything else waits
            return work(token);
        });
        if (_isStopped && !outcome.IsBusy) await LeaveAccountAsync();
        return outcome;
    }

    /// <summary>Says how it went wrong and what can be done now; nothing when it went well.</summary>
    /// <param name="failure">The title for a problem without a name of its own.</param>
    /// <param name="retry">The same thing again.</param>
    internal void Report(WorkOutcome outcome, string failure, string cancelled, Func<Task> retry)
    {
        if (outcome.WasCancelled) _page.Say(InfoBarSeverity.Informational, cancelled);
        switch (outcome.Error)
        {
            case null: break;
            case SendBlockedException blocked:
                _page.Say(InfoBarSeverity.Warning, SharingText.TitleOf(blocked.Block), SharingText.MessageOf(blocked),
                    blocked.Block is SendBlock.NoCopy or SendBlock.Secret ? new StatusAction("Guardar outra versão", _page.StartSavingCommand) : null);
                break;
            case RemoteException remote:
                var isDoubt = remote.Problem is RemoteProblem.VisibilityUnknown or RemoteProblem.Behind or RemoteProblem.OutcomeUnknown or RemoteProblem.Public;
                _page.Say(isDoubt ? InfoBarSeverity.Warning : InfoBarSeverity.Error, SharingText.TitleOf(remote.Problem) ?? failure, remote.Message, NextOf(remote.Problem, retry));
                break;
            case { } other:
                _page.Say(InfoBarSeverity.Error, failure, VersionsViewModel.Explain(other), Again("Tentar de novo", retry));
                break;
        }
    }

    private static StatusAction Again(string text, Func<Task> action) => new(text, new AsyncRelayCommand(action));

    /// <summary>In the card that connects, its own fields and buttons are the next thing to do.</summary>
    private StatusAction? NextOf(RemoteProblem problem, Func<Task> retry) => problem switch
    {
        RemoteProblem.GitMissing or RemoteProblem.GitTooOld => Again("Verificar de novo", retry),
        RemoteProblem.Behind or RemoteProblem.OutcomeUnknown or RemoteProblem.Refused => new StatusAction("Atualizar lista", RefreshCommand),
        _ when Connection is not null => null,
        RemoteProblem.SignInFailed => Again("Entrar de novo", () => OpenAsync(signsIn: true)),
        RemoteProblem.NoAccess => new StatusAction("Trocar de conta", ChangeAccountCommand),
        RemoteProblem.Public or RemoteProblem.NotOurs => new StatusAction("Usar outro repositório", ChangeRepositoryCommand),
        _ => Again("Tentar de novo", retry),
    };

    // ---- Connecting ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnecting), nameof(HasCard))]
    private ConnectViewModel? _connection;

    /// <summary>Says why there is nothing to connect, instead of the form.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCard))]
    private bool _showsBlock;

    public bool IsConnecting => Connection is not null;

    /// <summary>One of the cards has the place of the list.</summary>
    public bool HasCard => IsConnecting || IsConfirming || ShowsBlock;

    private bool IsFree => _page.CanEdit && !_page.IsCardOpen && !_page.IsComparing;
    private bool CanStart() => IsFree && !IsLinked;
    private bool CanUseLink() => IsFree && IsLinked;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (Block is null)
        {
            await OpenAsync(signsIn: false);
            return;
        }
        ShowsBlock = true;
        Focus(SharingFocus.CloseBlock);
    }

    [RelayCommand]
    private void CloseBlock()
    {
        ShowsBlock = false;
        Focus(SharingFocus.Start);
    }

    [RelayCommand(CanExecute = nameof(CanUseLink))]
    private Task ChangeAccountAsync() => OpenAsync(signsIn: true);

    [RelayCommand(CanExecute = nameof(CanUseLink))]
    private Task ChangeRepositoryAsync() => OpenAsync(signsIn: false);

    private Task OpenAsync(bool signsIn)
    {
        if (!IsFree) return Task.CompletedTask;
        _page.Say(InfoBarSeverity.Informational, null);
        _opener = IsLinked ? SharingFocus.Options : SharingFocus.Start;
        Connection = new ConnectViewModel(_sharing, this, _page, _file, Link);
        return Connection.StartAsync(signsIn);
    }

    /// <summary>The card connected: it gives its place back to the list.</summary>
    internal async Task FinishConnectingAsync()
    {
        Connection = null;
        await _page.LoadAsync();
        IsJustChecked = true;
        _page.Say(InfoBarSeverity.Success, $"Conectado a {Repository}", "Nada foi enviado ainda. Atualize a lista para ver o que já está lá.");
        Focus(SharingFocus.Refresh);
    }

    [RelayCommand]
    private async Task GiveUpAsync()
    {
        if (Connection is not { } card || _page.IsWorking) return;
        Connection = null;
        _page.Say(InfoBarSeverity.Informational, null);
        if (card.HasSignedIn) await SignOutAsync();
        Focus(_opener);
    }

    private async Task SignOutAsync()
    {
        var outcome = await RunAsync("Saindo da conta…", _sharing.SignOutUnusedAsync);
        if (!outcome.IsDone) Report(outcome, "Não foi possível sair da conta", "A conta em que você entrou continua neste computador.", SignOutAsync);
    }

    private async Task LeaveAccountAsync()
    {
        if (Connection is not { HasSignedIn: true }) return;
        Connection = null;
        try { await _sharing.SignOutUnusedAsync(CancellationToken.None); }
        catch (Exception) { /* nobody is looking at this page any more, and the next one that gives up tries again */ }
    }

    [RelayCommand(CanExecute = nameof(CanUseLink))]
    private async Task DisconnectAsync()
    {
        var (repository, account) = (Repository, Link!.Target.Account);
        if (!await _confirm.ConfirmAsync("Desconectar do GitHub?", $"As versões deste computador ficam aqui, e as que já foram enviadas continuam em {repository}.\n\n"
                + $"Se nenhum outro relatório usa a conta {account}, o PbiQuality também sai dela.", "Desconectar", "Cancelar") || !IsFree)
        {
            Focus(SharingFocus.Options);
            return;
        }
        var outcome = await RunAsync("Desconectando…", token => _sharing.UnlinkAsync(_file, token));
        await _page.LoadAsync(); // what is true now, however it ended
        Report(outcome, "Não foi possível desconectar", IsLinked ? "Cancelado. O relatório continua conectado." : "Desconectado. A conta pode ter ficado neste computador.", DisconnectAsync);
        if (outcome.IsDone) _page.Say(InfoBarSeverity.Success, "Desconectado do GitHub", $"O que já foi enviado continua em {repository}.");
        Focus(IsLinked ? SharingFocus.Options : SharingFocus.Start);
    }

    // ---- The list ----

    [RelayCommand(CanExecute = nameof(CanUseLink))]
    private async Task RefreshAsync()
    {
        IReadOnlyList<RemoteVersion> listed = [];
        var outcome = await RunAsync("Atualizando a lista…", async token => listed = await _sharing.ListAsync(_file, token));
        if (outcome.IsDone)
        {
            (_listed, ListedAt) = (listed, DateTime.Now);
            _uncertain.Clear(); // the versions of this computer that are there were noted
            await _page.LoadAsync();
            _page.Say(InfoBarSeverity.Success, "Lista atualizada", listed.Count == 0 ? $"Ainda não há versões deste relatório em {Repository}." : $"{TableItem.Plural(listed.Count, "versão", "versões")} em {Repository}.");
        }
        Report(outcome, "A lista não foi atualizada", "Cancelado. A lista ficou como estava.", RefreshAsync);
        Focus(SharingFocus.Refresh);
    }

    // ---- Sending ----

    /// <summary>What the user is being asked to confirm.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming), nameof(HasCard))]
    private SendConfirmation? _confirmation;
    public bool IsConfirming => Confirmation is not null;

    private bool IsHere(RemoteCopy? copy) => copy is not null && copy.Repository.Equals(Repository, StringComparison.OrdinalIgnoreCase);

    public bool ShowSend => IsLinked && _page.Selected?.IsReadable == true;
    public bool CanSendSelected => ShowSend && Block is null && _page.Selected is { HasCopy: true, IsUncertain: false } row && !IsHere(row.Entry!.Manifest!.Remote);
    public string? SendNote => !ShowSend ? null : _page.Selected switch
    {
        { IsUncertain: true } => SharingText.OutcomeUnknown,
        { Entry.Manifest.Remote: { } remote } when IsHere(remote) => $"Esta versão está em {Repository}.",
        _ when Block is not null => Block.Message,
        { HasCopy: false } => "Esta versão foi guardada sem os arquivos e não pode ser enviada. Guarde outra com a cópia.",
        _ => "Antes de enviar, você vê tudo o que vai e confirma.",
    };

    private bool CanPrepare() => IsFree && CanSendSelected;

    [RelayCommand(CanExecute = nameof(CanPrepare))]
    private Task PrepareAsync() => PrepareAsync(_page.Selected!);

    private async Task PrepareAsync(VersionRow row)
    {
        if (!Select(row) || !CanSendSelected) return;
        SendPreview? preview = null;
        var version = _page.Selected!.Entry!;
        var outcome = await RunAsync("Conferindo os arquivos e o repositório…", async token => preview = await _sharing.PrepareAsync(_file, version, token));
        if (outcome.IsDone)
        {
            IsJustChecked = true;
            Confirmation = new SendConfirmation(preview!);
            Focus(SharingFocus.DoNotSend);
            return;
        }
        Report(outcome, "A versão não foi enviada", "Cancelado. Nada foi enviado.", () => PrepareAsync(row));
        Focus(SharingFocus.Send);
    }

    /// <summary>A second try is about the same version, even if the user looked at another one meanwhile.</summary>
    private bool Select(VersionRow row)
    {
        if (_page.Versions.FirstOrDefault(row.IsSameAs) is not { } shown || !IsFree) return false;
        _page.Selected = shown;
        return true;
    }

    [RelayCommand]
    private void DoNotSend()
    {
        if (_page.IsWorking) return;
        Confirmation = null;
        Focus(SharingFocus.Send);
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (Confirmation is not { } confirmation || _page.IsWorking) return;
        var (sent, wasTooLate) = ((RemoteVersion?)null, false);
        var outcome = await RunAsync($"Enviando para {confirmation.Address}…", async token =>
        {
            sent = await _sharing.SendAsync(confirmation.Preview, _page.Watch(), token);
            wasTooLate = token.IsCancellationRequested;
        });
        // Whatever happened, another try starts from a new check of the files and of the repository.
        Confirmation = null;
        var version = confirmation.Preview.Version;
        if (sent is not null)
        {
            _listed = _listed is null ? null : [sent, .. _listed];
            await _page.LoadAsync();
            IsJustChecked = true;
            _page.Say(InfoBarSeverity.Success, "Versão enviada", (wasTooLate ? "Ela já tinha chegado quando você cancelou. " : "") + $"{confirmation.Version} está em {confirmation.Address}.");
            Focus(SharingFocus.Version);
            return;
        }
        // Only these are sure that nothing arrived.
        var isUncertain = outcome.Error is not (null or SendBlockedException or RemoteException { Problem: not RemoteProblem.OutcomeUnknown });
        if (isUncertain) _uncertain.Add(version.Folder);
        await _page.LoadAsync();
        if (isUncertain) _page.Say(InfoBarSeverity.Warning, SharingText.TitleOf(RemoteProblem.OutcomeUnknown), SharingText.OutcomeUnknown, new StatusAction("Atualizar lista", RefreshCommand));
        else Report(outcome, "A versão não foi enviada", "Envio cancelado. Nada foi enviado.", () => PrepareAsync(new VersionRow(version)));
        Focus(isUncertain ? SharingFocus.Refresh : SharingFocus.Send);
    }

    // ---- Bringing ----

    private bool CanBring() => IsFree && IsLinked && _page.Selected?.IsOnlyRemote == true;

    [RelayCommand(CanExecute = nameof(CanBring))]
    private Task BringAsync() => BringAsync(_page.Selected!);

    private async Task BringAsync(VersionRow row)
    {
        if (!Select(row) || !CanBring()) return;
        VersionEntry? brought = null;
        var outcome = await RunAsync("Trazendo a versão…", async token => brought = await _sharing.BringAsync(_file, row.Remote!, _page.Watch(), token));
        if (outcome.IsDone)
        {
            await _page.LoadAsync(brought!.Folder);
            _page.Say(InfoBarSeverity.Success, "Versão trazida para este computador", "Agora dá para comparar, salvar uma cópia e excluir, como as outras.");
            Focus(SharingFocus.Version);
            return;
        }
        Report(outcome, "A versão não foi trazida", "Cancelado. Nada foi trazido.", () => BringAsync(row));
        Focus(SharingFocus.Bring);
    }
}
