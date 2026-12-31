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
    /// <summary>The button under the message, which does what it says.</summary>
    Remedy,
    /// <summary>The form, comparison or card that has the place of the list.</summary>
    WhatIsOpen,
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
    internal bool IsStopped => _isStopped;
    private bool _isRunning;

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
    [NotifyPropertyChangedFor(nameof(IsLinked), nameof(Repository), nameof(LineText), nameof(BlockText), nameof(SettingsText), nameof(SettingsButton))]
    private SharingLink? _link;

    /// <summary>The link could not be read: not the same as not having one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsText), nameof(SettingsButton))]
    private bool _isUnknown;

    /// <summary>The link was looked for, found or not. Until then nothing is said about it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsText))]
    private bool _isRead;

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
    public string SettingsText => !IsRead ? "Vendo se o relatório aberto está conectado…"
        : IsUnknown ? "Não foi possível abrir a ligação deste relatório com o GitHub. A página Versões mostra o motivo."
        : Link is null ? "O relatório aberto não está conectado."
        : $"O relatório aberto está conectado a {Repository}, com a conta {Link.Target.Account}.";
    public string SettingsButton => IsUnknown ? "Ver o motivo em Versões" : IsLinked ? "Desconectar do GitHub…" : "Conectar ao GitHub…";
    public string? BlockText => IsLinked ? Block?.Message : null;

    /// <summary>Without the network and without git. Never throws.</summary>
    internal async Task<SharingState> ReadAsync()
    {
        try { return new SharingState(await _sharing.LinkOfAsync(_file), await _sharing.BlockOfAsync(_file)); }
        catch (Exception ex) { return new SharingState(null, null, ex); }
    }

    internal void Show(SharingState state)
    {
        (IsUnknown, IsRead) = (state.Problem is not null, true);
        if (state.Problem is { } problem)
        {
            // Not knowing is not being disconnected: what was known stays, also that a sending was not confirmed.
            _page.Say(InfoBarSeverity.Warning, "Não foi possível abrir a ligação com o GitHub", VersionsViewModel.Explain(problem));
            return;
        }
        Block = state.Block;
        if (Block is null) ShowsBlock = false;
        else Confirmation = null;
        if (state.Link == Link) return;
        // Connected, disconnected or changed, here or in Configurações: what was listed or shown was of another place.
        if (state.Link?.Target.Address != Link?.Target.Address || state.Link?.Report != Link?.Report) _uncertain.Clear();
        (Link, _listed, ListedAt, IsJustChecked, Confirmation) = (state.Link, null, null, false, null);
        UpdateActions();
    }

    /// <summary>The same version, here and there, is one row.</summary>
    internal IReadOnlyList<VersionRow> Merge(IReadOnlyList<VersionEntry> here)
    {
        var rows = here.Select(e => new VersionRow(e, _uncertain.Contains(e.Folder) && !IsHere(e.Manifest?.Remote), IsGone(e.Manifest?.Remote))).ToList();
        if (_listed is null) return rows;
        var known = here.Select(e => e.Manifest?.Remote?.Id).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var onlyThere = _listed.Where(r => known.Add(r.Id)).Select(r => new VersionRow(r)).ToList();
        return onlyThere.Count == 0 ? rows : [.. rows.Concat(onlyThere).OrderByDescending(r => r.CreatedAt)];
    }

    /// <summary>The page was opened again: what was checked before is not "agora", neither in the line nor in what is being confirmed.</summary>
    internal void OnOpened() => (IsJustChecked, Confirmation) = (false, null);

    // ---- Work and what is said about it ----

    /// <summary>Another file took the place of this one: nothing else starts, and what was signed in for nothing is signed out.</summary>
    internal void Stop()
    {
        _isStopped = true;
        if (!_isRunning) _ = LeaveAccountAsync();
    }

    /// <param name="then">However it ended, and before anything else can start: what changed is read again here.</param>
    internal async Task<WorkOutcome> RunAsync(string text, Func<CancellationToken, Task> work, Func<WorkOutcome, Task>? then = null)
    {
        if (_isStopped) return new WorkOutcome(WasCancelled: true);
        if (_page.IsWorking) return new WorkOutcome(IsBusy: true);
        (IsJustChecked, _isRunning) = (false, true);
        WorkOutcome outcome;
        try
        {
            outcome = await _page.TryWorkAsync(text, token =>
            {
                Focus(SharingFocus.CancelWork); // the button that was clicked cannot keep it: everything else waits
                return work(token);
            }, then);
        }
        finally { _isRunning = false; }
        if (_isStopped) await LeaveAccountAsync();
        return outcome;
    }

    /// <summary>Says how it went wrong and what can be done now; nothing when it went well.</summary>
    /// <param name="failure">The title for a problem without a name of its own.</param>
    /// <param name="retry">The same thing again.</param>
    internal void Report(WorkOutcome outcome, string failure, string cancelled, Func<Task> retry, string? cancelledNote = null)
    {
        if (outcome.WasCancelled) _page.Say(InfoBarSeverity.Informational, cancelled, cancelledNote);
        switch (outcome.Error)
        {
            case null: break;
            case SendBlockedException blocked:
                _page.Say(InfoBarSeverity.Warning, SharingText.TitleOf(blocked.Block), SharingText.MessageOf(blocked),
                    blocked.Block is not (SendBlock.Pbix or SendBlock.InsideGit) ? new StatusAction("Guardar outra versão", _page.StartSavingCommand) : null);
                break;
            case RemoteException remote:
                var isDoubt = remote.Problem is RemoteProblem.VisibilityUnknown or RemoteProblem.Behind or RemoteProblem.OutcomeUnknown or RemoteProblem.Public or RemoteProblem.UnknownAccount;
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
        _ when Connection is { } card => card.IsReady ? null : Again("Tentar de novo", retry),
        RemoteProblem.Behind or RemoteProblem.OutcomeUnknown or RemoteProblem.Refused => new StatusAction("Atualizar lista", RefreshCommand),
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

    /// <summary>An account signed in from the card, and no file uses it yet: it leaves if the user gives up or opens another file.</summary>
    internal bool HasUnusedAccount { get; set; }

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

    /// <summary>What the button of Configurações says, done here, where the questions and the answers show.</summary>
    internal void Change()
    {
        if (!IsRead || IsUnknown) return; // the page says why
        System.Windows.Input.ICommand command = IsLinked ? DisconnectCommand : StartCommand;
        if (command.CanExecute(null)) command.Execute(null);
        else if (!_page.IsWorking) // work shows by itself
        {
            if (IsLinked || !HasCard) _page.Say(InfoBarSeverity.Informational, "Termine ou feche o que está aberto nesta página", "Depois, volte a conectar ou desconectar o GitHub.");
            Focus(SharingFocus.WhatIsOpen);
        }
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

    /// <summary>The last step of the card: when it connected, the list has its place back.</summary>
    internal async Task<WorkOutcome> ConnectAsync(RemoteRepository repository, string folder)
    {
        SharingLink? link = null;
        var outcome = await RunAsync("Conectando…", async _ =>
        {
            link = await _sharing.LinkAsync(_file, repository, folder);
            HasUnusedAccount = false;
        }, async ended =>
        {
            if (ended.IsDone) Show(new SharingState(link, Block)); // known, even if it cannot be read now
            await _page.LoadAsync();
            if (ended.IsDone) Connection = null;
        });
        if (!outcome.IsDone) return outcome;
        IsJustChecked = true;
        _page.Say(InfoBarSeverity.Success, $"Conectado a {Repository}", "Nenhuma versão foi enviada agora. Atualize a lista para ver o que já está lá, ou escolha uma versão e use Enviar para o GitHub, no fim dos detalhes.");
        Focus(SharingFocus.Refresh);
        return outcome;
    }

    [RelayCommand]
    private async Task GiveUpAsync()
    {
        if (Connection is not { } card || _page.IsWorking) return;
        Connection = null;
        _page.Say(InfoBarSeverity.Informational, null);
        // Not connected, an account may also be left from a window that was closed in the middle.
        if (HasUnusedAccount || !IsLinked && card.Accounts.Count > 0) await SignOutAsync();
        Focus(_opener);
    }

    private async Task<bool> SignOutAsync()
    {
        var outcome = await RunAsync("Saindo da conta…", async token =>
        {
            await _sharing.SignOutUnusedAsync(token);
            HasUnusedAccount = false;
        });
        if (!outcome.IsDone) Report(outcome, "Não foi possível sair da conta", "A conta em que você entrou continua neste computador.", SignOutAgainAsync);
        return outcome.IsDone;
    }

    private async Task SignOutAgainAsync()
    {
        if (await SignOutAsync()) _page.Say(InfoBarSeverity.Success, "Você saiu da conta");
        Focus(IsLinked ? SharingFocus.Options : SharingFocus.Start);
    }

    private async Task LeaveAccountAsync()
    {
        Connection = null;
        if (!HasUnusedAccount) return;
        HasUnusedAccount = false;
        try { await _sharing.SignOutUnusedAsync(CancellationToken.None); }
        catch (Exception) { /* nobody is looking at this page any more, and the next one that gives up tries again */ }
    }

    [RelayCommand(CanExecute = nameof(CanUseLink))]
    private async Task DisconnectAsync()
    {
        if (Link is not { Target.Account: var account }) return;
        var repository = Repository;
        if (!await _confirm.ConfirmAsync("Desconectar do GitHub?", $"As versões deste computador ficam aqui, e as que já foram enviadas continuam em {repository}.\n\n"
                + $"Se nenhum outro relatório usa a conta {account}, o PbiQuality também sai dela.", "Desconectar", "Cancelar") || !IsFree)
        {
            Focus(SharingFocus.Options);
            return;
        }
        var outcome = await RunAsync("Desconectando…", token => _sharing.UnlinkAsync(_file, token), async ended =>
        {
            if (ended.IsDone) Show(new SharingState(null, Block));
            await _page.LoadAsync(); // what is true now, however it ended
        });
        if (outcome.IsDone) _page.Say(InfoBarSeverity.Success, "Desconectado do GitHub", $"O que já foi enviado continua em {repository}.");
        else if (IsLinked) Report(outcome, "Não foi possível desconectar", "Cancelado. O relatório continua conectado.", DisconnectAsync);
        else _page.Say(InfoBarSeverity.Warning, "Desconectado. A conta pode ter ficado neste computador.",
            outcome.Error is { } error ? VersionsViewModel.Explain(error) : null, Again(outcome.Error is RemoteException { Problem: RemoteProblem.GitMissing or RemoteProblem.GitTooOld } ? "Verificar de novo" : "Sair da conta", SignOutAgainAsync));
        Focus(IsLinked ? SharingFocus.Options : SharingFocus.Start);
    }

    // ---- The list ----

    [RelayCommand(CanExecute = nameof(CanUseLink))]
    private async Task RefreshAsync()
    {
        IReadOnlyList<RemoteVersion> listed = [];
        var outcome = await RunAsync("Atualizando a lista…", async token => listed = await _sharing.ListAsync(_file, token), async ended =>
        {
            if (!ended.IsDone) return;
            (_listed, ListedAt) = (listed, DateTime.Now);
            _uncertain.Clear(); // the versions of this computer that are there were noted
            await _page.LoadAsync();
        });
        if (outcome.IsDone)
        {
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

    /// <summary>It was sent to the repository of now.</summary>
    private bool WasSentHere(RemoteCopy? copy) => copy is not null && copy.Repository.Equals(Repository, StringComparison.OrdinalIgnoreCase);

    /// <summary>Sent there, but the list that was read does not have it: the repository was made again, or the folder is another one.</summary>
    private bool IsGone(RemoteCopy? copy) => WasSentHere(copy) && _listed is not null && !_listed.Any(r => r.Id.Equals(copy!.Id, StringComparison.OrdinalIgnoreCase));
    private bool IsHere(RemoteCopy? copy) => WasSentHere(copy) && !IsGone(copy);

    public bool ShowSend => IsLinked && _page.Selected?.IsReadable == true;
    public bool CanSendSelected => ShowSend && Block is null && _page.Selected is { HasCopy: true, IsUncertain: false } row && !IsHere(row.Entry!.Manifest!.Remote);
    public string? SendNote => !ShowSend ? null : _page.Selected switch
    {
        { IsUncertain: true } => SharingText.OutcomeUnknown,
        { Entry.Manifest.Remote: { } remote } when IsHere(remote) => $"Esta versão está em {Repository}.",
        _ when Block is not null => Block.Message,
        { HasCopy: false } => "Esta versão foi guardada sem os arquivos e não pode ser enviada. Guarde outra com a cópia.",
        { Entry.Manifest.Remote: { } gone } when IsGone(gone) => $"Esta versão não está na lista deste relatório em {Repository}. Antes de enviar, você vê tudo o que vai e confirma.",
        { Entry.Manifest.Remote.Repository: var other } => $"Esta versão foi enviada para {VersionRow.OneLine(other, VersionsViewModel.MaxComment)}, e não para {Repository}. Antes de enviar, você vê tudo o que vai e confirma.",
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
        var (sent, wasTooLate, isUncertain) = ((RemoteVersion?)null, false, false);
        var version = confirmation.Preview.Version;
        var outcome = await RunAsync($"Enviando para {confirmation.Address}…", async token =>
        {
            sent = await _sharing.SendAsync(confirmation.Preview, _page.Watch(), token);
            wasTooLate = token.IsCancellationRequested;
        }, async ended =>
        {
            // Only these are sure that nothing arrived.
            isUncertain = ended.Error is not (null or SendBlockedException or RemoteException { Problem: not RemoteProblem.OutcomeUnknown });
            if (isUncertain) _uncertain.Add(version.Folder);
            if (sent is not null && _listed is not null) _listed = [sent, .. _listed];
            await _page.LoadAsync();
            // Whatever happened, another try starts from a new check of the files and of the repository.
            Confirmation = null;
        });
        if (sent is not null)
        {
            IsJustChecked = true;
            _page.Say(InfoBarSeverity.Success, "Versão enviada", (wasTooLate ? "Ela já tinha chegado quando você cancelou. " : "") + $"{confirmation.Version} está em {confirmation.Address}.");
            Focus(SharingFocus.Version);
            return;
        }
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
        var outcome = await RunAsync("Trazendo a versão…", async token => brought = await _sharing.BringAsync(_file, row.Remote!, _page.Watch(), token),
            ended => ended.IsDone ? _page.LoadAsync(brought!.Folder) : Task.CompletedTask);
        if (outcome.IsDone)
        {
            _page.Say(InfoBarSeverity.Success, "Versão trazida para este computador", "Agora dá para comparar, salvar uma cópia e excluir, como as outras.");
            Focus(SharingFocus.Version);
            return;
        }
        Report(outcome, "A versão não foi trazida", "Cancelado. Nada foi trazido.", () => BringAsync(row));
        Focus(SharingFocus.Bring);
    }
}
