using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;
using Wpf.Ui.Controls;
using static PbiQuality.Tests.App.VersionsViewModelTests;

namespace PbiQuality.Tests.App;

/// <summary>GitHub in the page "Versões", with a service that has no network.</summary>
public class SharingViewModelTests
{
    private const string Text = "Mensagem do serviço.";

    /// <summary>The page, as the window makes it, and what is behind it.</summary>
    private sealed class Rig
    {
        public Store Store { get; } = new();
        public FakeSharing GitHub { get; }
        public Confirm Confirm { get; }
        public VersionsViewModel Page { get; }
        public SharingViewModel Sharing => Page.Sharing!;
        public List<SharingFocus> Focus { get; } = [];
        public int Attention { get; private set; }
        /// <summary>What the page said when the window asked to be looked at.</summary>
        public string? Seen { get; private set; }
        public VersionReading Now { get; set; } = Reading();

        /// <param name="versions">Kept on this computer, one a day, with a copy.</param>
        public Rig(bool linked = true, int versions = 1, bool confirms = true)
        {
            for (var day = 0; day < versions; day++) Store.Add(Manifest(Saved.AddDays(day), $"dia {day}"), Reading().Content);
            GitHub = new FakeSharing(Store) { Link = linked ? FakeSharing.LinkTo() : null };
            if (linked) GitHub.Accounts.Add("ana-lima");
            Confirm = new Confirm(confirms);
            Page = new VersionsViewModel(new VersionServices(new Reader(() => Task.FromResult(Now)), Store, Confirm, () => @"C:\saida") { RetryDelay = TimeSpan.Zero, Sharing = GitHub, CallAttention = () => { Attention++; Seen = Page!.StatusTitle; } }, File);
            Attach();
            Sharing.FocusRequested += Focus.Add;
        }

        public void Attach() => Page.Attach(new ModelViewModel(Model(), new PowerBiInstance(1, "vendas", File), DateTime.Now, _ => { }, new PbiQuality.Files.ReportService(), new UserFiles()));

        public async Task<Rig> Open()
        {
            await Page.OpenAsync();
            return this;
        }

        /// <summary>Starts a command, waits until it is in the middle of <paramref name="method"/>, and does something then.</summary>
        public async Task During(string method, System.Windows.Input.ICommand command, Action then)
        {
            GitHub.Before[method] = FakeSharing.Hangs;
            var calls = GitHub.Calls.Count(c => c == method);
            var running = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)command).ExecuteAsync(null);
            await UiThread.Until(() => GitHub.Calls.Count(c => c == method) > calls);
            then();
            await running;
            GitHub.Before.Remove(method);
        }

        public Task Cancel(string method, System.Windows.Input.ICommand command) => During(method, command, () => Page.CancelWorkCommand.Execute(null));
        public string[] Clicked => [.. GitHub.Calls.Except(FakeSharing.WithoutClick)];
    }

    private static Task<Rig> Open(bool linked = true, int versions = 1, bool confirms = true) => new Rig(linked, versions, confirms).Open();

    // ---- Without a click ----

    [Fact]
    public Task Without_the_service_the_page_is_as_it_was() => UiThread.Run(async () =>
    {
        var store = new Store();
        store.Add(Manifest(Saved), Reading().Content);
        var page = new VersionsViewModel(new VersionServices(new Reader(() => Task.FromResult(Reading())), store, new Confirm(true), () => null), File);
        await page.OpenAsync();
        Assert.Null(page.Sharing);
        Assert.Contains("Tudo fica neste computador", page.Subtitle);
        Assert.Equal("1 versão · 1 KB neste computador", page.TotalText);
        Assert.Equal("Nota 80 · com cópia", page.Selected!.Summary);
        Assert.True(page.ShowList && page.ShowDetail && page.ShowKeep);
    });

    /// <summary>CA1: opening the page, choosing versions, keeping, comparing and deleting never call what uses git or the network.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Nothing_uses_the_network_without_a_click(bool linked) => UiThread.Run(async () =>
    {
        var rig = await Open(linked, versions: 3);
        foreach (var version in rig.Page.Versions) rig.Page.Selected = version;
        await rig.Page.OpenAsync();
        rig.Attach();
        await rig.Page.StartSavingCommand.ExecuteAsync(null);
        await rig.Page.SaveCommand.ExecuteAsync(null);
        await rig.Page.CompareWithCurrentCommand.ExecuteAsync(null);
        rig.Page.CloseComparisonCommand.Execute(null);
        await rig.Page.DeleteCommand.ExecuteAsync(null);
        await rig.Page.KeepAsync("Antes de excluir 1 coluna");
        rig.Page.Stop();
        Assert.Empty(rig.Clicked);
        Assert.NotEmpty(rig.GitHub.Calls);
    });

    [Fact]
    public Task Off_there_is_only_a_link() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        Assert.True(rig.Sharing is { IsLinked: false, HasCard: false, ShowSend: false, SendNote: null });
        Assert.True(rig.Sharing.StartCommand.CanExecute(null));
        Assert.False(rig.Sharing.RefreshCommand.CanExecute(null) || rig.Sharing.DisconnectCommand.CanExecute(null) || rig.Sharing.PrepareCommand.CanExecute(null));
        Assert.Contains("Tudo fica neste computador", rig.Page.Subtitle);
    });

    [Fact]
    public Task A_link_that_cannot_be_read_does_not_hide_the_versions() => UiThread.Run(async () =>
    {
        var rig = new Rig();
        rig.GitHub.Before[nameof(IVersionSharing.LinkOfAsync)] = _ => Task.FromException(new PbiQuality.Files.UnreadableModelFileException("o repositório guardado para este arquivo está danificado"));
        await rig.Open();
        Assert.Single(rig.Page.Versions);
        Assert.Equal("O repositório guardado para este arquivo está danificado.", rig.Page.StatusMessage);
        Assert.False(rig.Sharing.IsLinked);
    });

    // ---- Connecting ----

    [Fact]
    public Task Connects_with_an_account_that_signs_in_now() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        Assert.True(card is { ShowsForm: true, HasAccount: false, NextText: "Entrar no GitHub" });
        Assert.True(rig.Page is { IsCardOpen: true, ShowList: false, ShowKeep: false, ShowDetail: false });
        Assert.False(rig.Page.StartSavingCommand.CanExecute(null));
        Assert.Equal(SharingFocus.Address, rig.Focus[^1]);

        card.Address = "ana/vendas";
        await card.NextCommand.ExecuteAsync(null);
        Assert.Equal("Conectado como ana-lima", card.AccountText); // in sight before anything else
        Assert.Contains("ana-lima", rig.Page.StatusTitle);
        Assert.DoesNotContain(nameof(IVersionSharing.ConnectAsync), rig.GitHub.Calls);

        await card.NextCommand.ExecuteAsync(null);
        Assert.True(card is { IsChoosingFolder: true, HasFolders: false, UsesNewFolder: true, NewFolder: "vendas" });
        Assert.Equal("ana/vendas (não é público, conferido agora)", card.RepositoryText);
        Assert.Null(rig.GitHub.Link); // nothing changes until the last button

        await card.FinishCommand.ExecuteAsync(null);
        Assert.Equal(FakeSharing.LinkTo(), rig.GitHub.Link);
        Assert.True(rig.Sharing is { IsLinked: true, HasCard: false });
        Assert.Equal("ana/vendas · não é público, conferido agora · conta ana-lima · lista ainda não atualizada", rig.Sharing.LineText);
        Assert.Equal("Conectado a ana/vendas", rig.Page.StatusTitle);
        Assert.Contains("Nada sai deste computador sem a sua confirmação", rig.Page.Subtitle);
        Assert.DoesNotContain(nameof(IVersionSharing.SignOutUnusedAsync), rig.GitHub.Calls);
        Assert.Equal(SharingFocus.Refresh, rig.Focus[^1]);

        await rig.Page.OpenAsync(); // later: "agora" would not be true
        Assert.Equal("ana/vendas · conta ana-lima · lista ainda não atualizada", rig.Sharing.LineText);
    });

    [Theory]
    [InlineData("")]
    [InlineData("vendas")]
    [InlineData("https://outro.exemplo.com/ana/vendas")]
    public Task An_address_that_is_not_one_never_reaches_the_service(string address) => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        rig.Sharing.Connection!.Address = address;
        await rig.Sharing.Connection.NextCommand.ExecuteAsync(null);
        Assert.Equal("Endereço não reconhecido", rig.Page.StatusTitle);
        Assert.Equal([nameof(IVersionSharing.AccountsAsync)], rig.Clicked);
        Assert.Equal(SharingFocus.Address, rig.Focus[^1]);
    });

    [Fact]
    public Task The_same_account_again_is_said() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        rig.GitHub.Accounts.Add("ana-lima");
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        Assert.True(card is { HasOneAccount: true, NextText: "Conferir repositório" });

        await card.SignInCommand.ExecuteAsync(null);
        Assert.Equal("O navegador entrou de novo com ana-lima", rig.Page.StatusTitle);
        Assert.Contains("saia dessa no site do GitHub", rig.Page.StatusMessage);

        rig.GitHub.BrowserAccount = "bia-souza";
        await card.SignInCommand.ExecuteAsync(null);
        Assert.Equal(("bia-souza", "Conectado como bia-souza", true), (card.Account, rig.Page.StatusTitle, card.HasManyAccounts));
        Assert.Equal(["ana-lima", "bia-souza"], card.Accounts);
    });

    [Fact]
    public Task Asks_whether_a_report_that_is_there_is_this_one() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        rig.GitHub.Accounts.Add("ana-lima");
        rig.GitHub.Reports.AddRange(["Vendas", "custos"]);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        card.Address = "ana/vendas";
        await card.NextCommand.ExecuteAsync(null);
        Assert.True(card is { HasFolders: true, UsesNewFolder: false });
        Assert.Equal(["Sim, é o da pasta \"Vendas\"", "Sim, é o da pasta \"custos\"", "Não, é outro relatório: usar uma pasta nova"], card.Folders.Select(f => f.Text));
        Assert.DoesNotContain(card.Folders, f => f.IsChosen); // not even the one with the same name: the user says

        await card.FinishCommand.ExecuteAsync(null);
        Assert.Contains("Diga se este relatório", rig.Page.StatusMessage);
        Assert.Null(rig.GitHub.Link);

        card.Folders[2].IsChosen = true;
        Assert.True(card.UsesNewFolder);
        Assert.Equal("vendas 2", card.NewFolder);
        foreach (var wrong in new[] { "", "VENDAS", "a/b", "..", "-x", "nul", "fim." })
        {
            card.NewFolder = wrong;
            await card.FinishCommand.ExecuteAsync(null);
            Assert.Null(rig.GitHub.Link);
        }

        (card.Folders[2].IsChosen, card.Folders[0].IsChosen) = (false, true);
        await card.FinishCommand.ExecuteAsync(null);
        Assert.Equal("Vendas", rig.GitHub.Link!.Report);
    });

    /// <summary>The last page of the browser may be blank: the window says how it ended, the first time, with another account and when it fails.</summary>
    [Fact]
    public Task The_window_asks_to_be_looked_at_when_the_browser_ends() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        Assert.Equal(0, rig.Attention);

        await card.SignInCommand.ExecuteAsync(null);
        Assert.Equal((1, "Conectado como ana-lima"), (rig.Attention, rig.Seen));

        rig.GitHub.BrowserAccount = "bia-souza";
        await card.SignInCommand.ExecuteAsync(null);
        Assert.Equal((2, "Conectado como bia-souza"), (rig.Attention, rig.Seen));

        rig.GitHub.Before[nameof(IVersionSharing.SignInAsync)] = FakeSharing.Fails(RemoteProblem.SignInFailed);
        await card.SignInCommand.ExecuteAsync(null);
        Assert.Equal((3, "Entrada não concluída"), (rig.Attention, rig.Seen));

        rig.GitHub.Before.Clear();
        await card.SignInCommand.ExecuteAsync(null); // the same account again
        Assert.Equal((4, "O navegador entrou de novo com bia-souza"), (rig.Attention, rig.Seen));

        rig.GitHub.Before[nameof(IVersionSharing.SignInAsync)] = FakeSharing.Fails(RemoteProblem.UnknownAccount);
        await card.SignInCommand.ExecuteAsync(null);
        Assert.Equal((5, "Confira a conta"), (rig.Attention, rig.Seen));

        await rig.Cancel(nameof(IVersionSharing.SignInAsync), card.SignInCommand);
        Assert.Contains("Continua escolhida a conta bia-souza", rig.Page.StatusMessage);
        Assert.Equal(5, rig.Attention);
    });

    /// <summary>Said before the click: afterwards the browser is over the window.</summary>
    [Fact]
    public Task The_card_says_first_that_the_browser_may_end_blank() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        Assert.Contains(ConnectViewModel.BlankPageNote, card.AccountText);
        Assert.Contains(ConnectViewModel.BlankPageNote, card.ChangeAccountNote);
        card.Address = "ana/vendas";
        await card.NextCommand.ExecuteAsync(null); // "Entrar no GitHub"
        Assert.Equal((1, "Conectado como ana-lima"), (rig.Attention, rig.Seen));
    });

    /// <summary>The browser ended in the very moment another file was opened.</summary>
    [Fact]
    public Task Another_file_is_not_interrupted_by_the_sign_in_of_the_old_one() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        rig.GitHub.Before[nameof(IVersionSharing.SignInAsync)] = _ => { rig.Page.Stop(); return Task.CompletedTask; };
        await rig.Sharing.Connection!.SignInCommand.ExecuteAsync(null);
        Assert.Equal(0, rig.Attention);
        Assert.Empty(rig.GitHub.Accounts);
    });

    /// <summary>What was signed in from the card, and only that, is signed out when the user gives up.</summary>
    [Fact]
    public Task Giving_up_signs_out_what_signed_in() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        await rig.Sharing.GiveUpCommand.ExecuteAsync(null);
        Assert.DoesNotContain(nameof(IVersionSharing.SignOutUnusedAsync), rig.GitHub.Calls);
        Assert.Equal(SharingFocus.Start, rig.Focus[^1]);

        await rig.Sharing.StartCommand.ExecuteAsync(null);
        await rig.Sharing.Connection!.SignInCommand.ExecuteAsync(null);
        await rig.Sharing.GiveUpCommand.ExecuteAsync(null);
        Assert.Contains(nameof(IVersionSharing.SignOutUnusedAsync), rig.GitHub.Calls);
        Assert.Empty(rig.GitHub.Accounts);
        Assert.True(rig.Page is { ShowList: true, IsCardOpen: false, HasStatus: false });
        Assert.Equal(SharingFocus.Start, rig.Focus[^1]);
    });

    [Fact]
    public Task An_account_that_could_not_be_signed_out_is_said() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        await rig.Sharing.Connection!.SignInCommand.ExecuteAsync(null);
        rig.GitHub.Before[nameof(IVersionSharing.SignOutUnusedAsync)] = FakeSharing.Fails(RemoteProblem.Unexpected);
        await rig.Sharing.GiveUpCommand.ExecuteAsync(null);
        Assert.Equal(("Não foi possível sair da conta", Text), (rig.Page.StatusTitle, rig.Page.StatusMessage));
        rig.GitHub.Before.Clear();
        rig.Page.StatusAction!.Command.Execute(null);
        Assert.Empty(rig.GitHub.Accounts);
    });

    [Fact]
    public Task Without_git_the_card_says_so_and_can_look_again() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        rig.GitHub.Before[nameof(IVersionSharing.AccountsAsync)] = FakeSharing.Fails(RemoteProblem.GitMissing, "Falta o Git for Windows.");
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        Assert.False(rig.Sharing.Connection!.ShowsForm);
        Assert.Equal(SharingFocus.Remedy, rig.Focus[^1]); // not on "Desistir"
        Assert.Equal(("Git não encontrado", "Falta o Git for Windows.", "Verificar de novo"), (rig.Page.StatusTitle, rig.Page.StatusMessage, rig.Page.StatusAction!.Text));
        await rig.Sharing.Connection.NextCommand.ExecuteAsync(null); // Enter
        Assert.DoesNotContain(nameof(IVersionSharing.SignInAsync), rig.GitHub.Calls);

        rig.GitHub.Before.Clear();
        rig.Page.StatusAction.Command.Execute(null);
        Assert.True(rig.Sharing.Connection.ShowsForm);
    });

    [Fact]
    public Task When_git_fails_for_another_reason_the_card_can_also_try_again() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        rig.GitHub.Before[nameof(IVersionSharing.AccountsAsync)] = FakeSharing.Fails(RemoteProblem.Unexpected);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        Assert.Equal(("Não foi possível usar o Git", "Tentar de novo", SharingFocus.Remedy), (rig.Page.StatusTitle, rig.Page.StatusAction!.Text, rig.Focus[^1]));
        rig.GitHub.Before.Clear();
        rig.Page.StatusAction.Command.Execute(null);
        Assert.True(rig.Sharing.Connection!.ShowsForm);
    });

    /// <summary>A .pbix, and a project that is already in git.</summary>
    [Fact]
    public Task A_file_that_cannot_be_sent_does_not_open_the_form() => UiThread.Run(async () =>
    {
        var rig = new Rig(linked: false);
        rig.GitHub.Block = new SendBlockedException(SendBlock.Pbix, "Só projetos (.pbip) podem ser enviados.");
        await rig.Open();
        Assert.Null(rig.Sharing.BlockText); // off: no difference to who does not use it
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        Assert.True(rig.Sharing is { ShowsBlock: true, HasCard: true, IsConnecting: false });
        Assert.Empty(rig.Clicked);
        rig.Sharing.CloseBlockCommand.Execute(null);
        Assert.True(rig.Page.ShowList);
        Assert.Equal([SharingFocus.CloseBlock, SharingFocus.Start], rig.Focus);
    });

    [Fact]
    public Task Another_account_keeps_the_folder_and_the_old_link_until_the_end() => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.Reports.AddRange(["custos", "vendas"]);
        rig.GitHub.BrowserAccount = "bia-souza";
        await rig.Sharing.ChangeAccountCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        Assert.Equal(("bia-souza", "ana/vendas"), (card.Account, card.Address));
        await card.NextCommand.ExecuteAsync(null);
        Assert.Equal("vendas", card.Folders.Single(f => f.IsChosen).Name);
        Assert.Equal("ana-lima", rig.GitHub.Link!.Target.Account);
        await rig.Sharing.GiveUpCommand.ExecuteAsync(null);
        Assert.Equal(["ana-lima"], rig.GitHub.Accounts);
        Assert.Equal(SharingFocus.Options, rig.Focus[^1]);

        await rig.Sharing.ChangeAccountCommand.ExecuteAsync(null);
        await rig.Sharing.Connection!.NextCommand.ExecuteAsync(null);
        await rig.Sharing.Connection.FinishCommand.ExecuteAsync(null);
        Assert.Equal(FakeSharing.LinkTo(account: "bia-souza"), rig.GitHub.Link);
    });

    [Theory]
    [InlineData(RemoteProblem.Public, "Repositório público")]
    [InlineData(RemoteProblem.VisibilityUnknown, "Repositório não conferido")]
    [InlineData(RemoteProblem.NoAccess, "Sem acesso ao repositório")]
    [InlineData(RemoteProblem.NotOurs, "Repositório em uso para outra coisa")]
    [InlineData(RemoteProblem.Offline, "Sem conexão com o GitHub")]
    [InlineData(RemoteProblem.SignInFailed, "Entrada não concluída")]
    [InlineData(RemoteProblem.Unexpected, "Não foi possível conferir o repositório")]
    public Task A_repository_that_does_not_serve_leaves_the_form_open(RemoteProblem problem, string title) => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        rig.GitHub.Accounts.Add("ana-lima");
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        card.Address = "ana/vendas";
        rig.GitHub.Before[nameof(IVersionSharing.ConnectAsync)] = FakeSharing.Fails(problem);
        await card.NextCommand.ExecuteAsync(null);
        Assert.Equal((title, Text), (rig.Page.StatusTitle, rig.Page.StatusMessage));
        Assert.True(card is { ShowsForm: true, Address: "ana/vendas", HasAccount: true });
        Assert.Equal(SharingFocus.Next, rig.Focus[^1]);
    });

    // ---- Cancelling ----

    [Fact]
    public Task Each_step_of_connecting_can_be_cancelled() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Cancel(nameof(IVersionSharing.AccountsAsync), rig.Sharing.StartCommand);
        Assert.True(rig.Page is { IsCardOpen: false, IsWorking: false });

        await rig.Sharing.StartCommand.ExecuteAsync(null);
        var card = rig.Sharing.Connection!;
        card.Address = "ana/vendas";
        await rig.During(nameof(IVersionSharing.SignInAsync), card.SignInCommand, () =>
        {
            Assert.Contains("a página pode ficar em branco: é normal, volte para cá", rig.Page.WorkText);
            Assert.Equal(SharingFocus.CancelWork, rig.Focus[^1]);
            rig.Page.CancelWorkCommand.Execute(null);
        });
        Assert.Equal("Entrada cancelada", rig.Page.StatusTitle);
        Assert.EndsWith("clique em Entrar no GitHub.", rig.Page.StatusMessage);
        Assert.Null(card.Account);
        Assert.Equal(0, rig.Attention); // who cancelled is looking at the window
        Assert.True(rig.Sharing.HasUnusedAccount); // it may have arrived in the last moment: giving up signs out

        await card.SignInCommand.ExecuteAsync(null);
        await rig.Cancel(nameof(IVersionSharing.ConnectAsync), card.NextCommand);
        Assert.Equal("Cancelado. Nada mudou.", rig.Page.StatusTitle);
        Assert.True(card.ShowsForm);

        await rig.Cancel(nameof(IVersionSharing.SignOutUnusedAsync), rig.Sharing.GiveUpCommand);
        Assert.Contains("continua neste computador", rig.Page.StatusTitle);
    });

    [Fact]
    public Task Listing_sending_and_bringing_can_be_cancelled() => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.There.Add(FakeSharing.Remote("r1", Saved.AddDays(9)));
        await rig.Cancel(nameof(IVersionSharing.ListAsync), rig.Sharing.RefreshCommand);
        Assert.Equal(("Cancelado. A lista ficou como estava.", 1), (rig.Page.StatusTitle, rig.Page.Versions.Count));
        Assert.Null(rig.Sharing.ListedAt);

        await rig.Cancel(nameof(IVersionSharing.PrepareAsync), rig.Sharing.PrepareCommand);
        Assert.Equal(("Cancelado. Nada foi enviado.", false), (rig.Page.StatusTitle, rig.Sharing.HasCard));

        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        await rig.Cancel(nameof(IVersionSharing.SendAsync), rig.Sharing.SendCommand);
        Assert.Equal(("Envio cancelado. Nada foi enviado.", false), (rig.Page.StatusTitle, rig.Sharing.HasCard));
        Assert.Equal("Nota 80 · com cópia", rig.Page.Selected!.Summary);
        Assert.Equal(SharingFocus.Send, rig.Focus[^1]);

        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        rig.Page.Selected = rig.Page.Versions[0];
        await rig.Cancel(nameof(IVersionSharing.BringAsync), rig.Sharing.BringCommand);
        Assert.Equal(("Cancelado. Nada foi trazido.", true), (rig.Page.StatusTitle, rig.Page.Selected!.IsOnlyRemote));
        Assert.Single(rig.Store.Kept);
    });

    // ---- The list ----

    [Fact]
    public Task One_list_by_date_and_each_version_once() => UiThread.Run(async () =>
    {
        var rig = await Open(versions: 2);
        rig.GitHub.There.AddRange([FakeSharing.Remote("r3", Saved.AddDays(2), "da Ana"), FakeSharing.Remote("r1", Saved, "dia 0"), FakeSharing.Remote("r0", Saved.AddDays(-1), null, null)]);
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(["da Ana", "dia 1", "dia 0", "Sem comentário"], rig.Page.Versions.Select(v => v.Comment));
        Assert.Equal(["Só no GitHub · Ana Lima", "Nota 80 · com cópia", "Nota 80 · enviada", "Só no GitHub · Ana Lima"], rig.Page.Versions.Select(v => v.Summary));
        Assert.Equal("2 versões · 2 KB neste computador · 2 só no GitHub", rig.Page.TotalText);
        Assert.Equal("28/12/2026 09:00, dia 0, Nota 80, enviada ao GitHub", rig.Page.Versions[2].AccessibleName);
        Assert.Equal("30/12/2026 09:00, da Ana, Nota 86, só no GitHub, enviada por Ana Lima", rig.Page.Versions[0].AccessibleName);
        Assert.Contains("lista atualizada às", rig.Sharing.LineText);
        Assert.Equal("3 versões em ana/vendas.", rig.Page.StatusMessage);
    });

    [Fact]
    public Task What_is_only_there_cannot_be_compared_saved_nor_deleted() => UiThread.Run(async () =>
    {
        var rig = await Open(versions: 0);
        Assert.True(rig.Page.ShowEmpty);
        rig.GitHub.There.Add(FakeSharing.Remote("r1", Saved));
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        Assert.True(rig.Page is { ShowEmpty: false, ShowList: true, TotalText: "0 versões · 0 KB neste computador · 1 só no GitHub" });
        Assert.False(rig.Page.CompareWithCurrentCommand.CanExecute(null) || rig.Page.DeleteCommand.CanExecute(null) || rig.Page.ExportCommand.CanExecute(null) || rig.Page.ShowPicker);
        Assert.False(rig.Sharing.ShowSend);
        Assert.True(rig.Sharing.BringCommand.CanExecute(null));
    });

    [Fact]
    public void What_was_written_by_others_stays_in_one_line()
    {
        var row = new VersionRow(FakeSharing.Remote("r", Saved, "linha 1\r\nlinha 2\u202E\t" + new string('x', 400), author: "\u200B \n"));
        Assert.StartsWith("linha 1 linha 2 xxx", row.Comment);
        Assert.Equal(VersionsViewModel.MaxComment + 1, row.Comment.Length);
        Assert.Equal("Só no GitHub · autor desconhecido", row.Summary);
    }

    [Fact]
    public Task Offline_the_list_stays_and_the_rest_of_the_page_works() => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.There.Add(FakeSharing.Remote("r1", Saved.AddDays(3)));
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        rig.GitHub.Before[nameof(IVersionSharing.ListAsync)] = FakeSharing.Fails(RemoteProblem.Offline);
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(("Sem conexão com o GitHub", "Tentar de novo", 2), (rig.Page.StatusTitle, rig.Page.StatusAction!.Text, rig.Page.Versions.Count));
        rig.Page.Selected = rig.Page.Versions[1];
        Assert.True(rig.Page.StartSavingCommand.CanExecute(null) && rig.Page.CompareWithCurrentCommand.CanExecute(null));
        await rig.Page.CompareWithCurrentCommand.ExecuteAsync(null);
        Assert.True(rig.Page.IsComparing);
    });

    // ---- Sending ----

    [Fact]
    public Task Shows_what_goes_and_sends_only_that() => UiThread.Run(async () =>
    {
        var rig = await Open(versions: 2);
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        var shown = rig.Sharing.Confirmation!;
        Assert.True(rig.Page is { IsCardOpen: true, ShowList: false });
        Assert.Equal(SharingFocus.DoNotSend, rig.Focus[^1]);
        Assert.DoesNotContain(nameof(IVersionSharing.SendAsync), rig.GitHub.Calls);
        Assert.Equal(("29/12/2026 09:00, dia 1", "ana/vendas (não é público, conferido agora)", "ana-lima", "3 arquivos · 6 KB", "Enviar para ana/vendas"),
            (shown.Version, shown.Repository, shown.Account, shown.FilesText, shown.SendText));
        Assert.Equal(3, shown.Files.Count);
        Assert.Equal("Vão o modelo, o texto das consultas, as páginas, a nota e o seu comentário. Os dados carregados não vão, mas estes vão:", shown.GoesText);
        Assert.Equal(["2 tabelas digitadas em \"Inserir dados\"", "os valores escolhidos em filtros", "3 regras de segurança (podem ter e-mails)"], shown.Extras);
        Assert.Equal("3 consultas mostram servidor ou pasta.", shown.PlacesText);

        await rig.Sharing.SendCommand.ExecuteAsync(null);
        Assert.Same(shown.Preview, rig.GitHub.Sent);
        Assert.Equal(("Versão enviada", "29/12/2026 09:00, dia 1 está em ana/vendas."), (rig.Page.StatusTitle, rig.Page.StatusMessage));
        Assert.Equal("Nota 80 · enviada", rig.Page.Selected!.Summary);
        Assert.True(rig.Sharing is { HasCard: false, CanSendSelected: false, SendNote: "Esta versão está em ana/vendas." });
        Assert.Equal(SharingFocus.Version, rig.Focus[^1]);
    });

    [Fact]
    public void Nothing_extra_is_said_when_there_is_nothing_extra()
    {
        var entry = new VersionEntry("v", Manifest(Saved, null, null), null, 1) { CreatedAt = Saved };
        var shown = new SendConfirmation(new SendPreview(FakeSharing.LinkTo(), entry, FakeSharing.Package(1)));
        Assert.Equal("Vão o modelo, o texto das consultas e as páginas. Os dados carregados não vão.", shown.GoesText);
        Assert.Empty(shown.Extras);
        Assert.Null(shown.PlacesText);
        Assert.Equal("1 arquivo · 2 KB", shown.FilesText);
    }

    [Fact]
    public Task Not_sending_closes_the_card_and_goes_back_to_the_button() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        rig.Sharing.DoNotSendCommand.Execute(null);
        Assert.True(rig.Page is { IsCardOpen: false, ShowList: true });
        Assert.Equal(SharingFocus.Send, rig.Focus[^1]);
        await rig.Sharing.SendCommand.ExecuteAsync(null); // there is nothing confirmed any more
        Assert.Null(rig.GitHub.Sent);
    });

    [Fact]
    public Task A_double_click_sends_once() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        await rig.During(nameof(IVersionSharing.SendAsync), rig.Sharing.SendCommand, () =>
        {
            Assert.False(rig.Sharing.SendCommand.CanExecute(null));
            _ = rig.Sharing.SendCommand.ExecuteAsync(null);
            rig.Sharing.DoNotSendCommand.Execute(null);
            Assert.True(rig.Sharing.IsConfirming);
            rig.Page.CancelWorkCommand.Execute(null);
        });
        Assert.Single(rig.GitHub.Calls, nameof(IVersionSharing.SendAsync));
    });

    [Fact]
    public Task Cancelled_too_late_it_was_sent() => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.AfterArriving = async token =>
        {
            rig.Page.CancelWorkCommand.Execute(null);
            await Task.Yield();
            Assert.True(token.IsCancellationRequested);
        };
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        await rig.Sharing.SendCommand.ExecuteAsync(null);
        Assert.Equal("Versão enviada", rig.Page.StatusTitle);
        Assert.Contains("já tinha chegado quando você cancelou", rig.Page.StatusMessage);
        Assert.True(rig.Page.Selected!.IsSent);
    });

    /// <summary>Neither "enviada" nor "não enviada", until the list says.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task An_uncertain_result_waits_for_the_list(bool arrived) => UiThread.Run(async () =>
    {
        foreach (var error in new Exception[] { new RemoteException(RemoteProblem.OutcomeUnknown, "x"), new VersionException("disco cheio"), new OperationCanceledException() })
        {
            var rig = await Open();
            if (arrived) rig.GitHub.AfterArriving = _ => Task.FromException(error);
            else rig.GitHub.Before[nameof(IVersionSharing.SendAsync)] = _ => Task.FromException(error);
            await rig.Sharing.PrepareCommand.ExecuteAsync(null);
            await rig.Sharing.SendCommand.ExecuteAsync(null);
            Assert.Equal(("Envio não confirmado", SharingText.OutcomeUnknown, "Atualizar lista"), (rig.Page.StatusTitle, rig.Page.StatusMessage, rig.Page.StatusAction!.Text));
            Assert.Equal("Nota 80 · envio não confirmado", rig.Page.Selected!.Summary);
            Assert.False(rig.Page.Selected.IsSent || rig.Sharing.CanSendSelected || rig.Sharing.PrepareCommand.CanExecute(null));
            Assert.Equal(SharingFocus.Refresh, rig.Focus[^1]);

            // Failing to list does not decide it either.
            rig.GitHub.Before[nameof(IVersionSharing.ListAsync)] = FakeSharing.Fails(RemoteProblem.Offline);
            await rig.Sharing.RefreshCommand.ExecuteAsync(null);
            Assert.True(rig.Page.Selected!.IsUncertain);

            rig.GitHub.Before.Clear();
            await rig.Sharing.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(arrived ? "Nota 80 · enviada" : "Nota 80 · com cópia", Assert.Single(rig.Page.Versions).Summary);
            Assert.Equal(!arrived, rig.Sharing.CanSendSelected);
        }
    });

    [Theory]
    [InlineData(RemoteProblem.GitMissing, "Git não encontrado", "Verificar de novo")]
    [InlineData(RemoteProblem.GitTooOld, "Git desatualizado", "Verificar de novo")]
    [InlineData(RemoteProblem.SignInFailed, "Entrada não concluída", "Entrar de novo")]
    [InlineData(RemoteProblem.Offline, "Sem conexão com o GitHub", "Tentar de novo")]
    [InlineData(RemoteProblem.Public, "Repositório público", "Usar outro repositório")]
    [InlineData(RemoteProblem.VisibilityUnknown, "Repositório não conferido", "Tentar de novo")]
    [InlineData(RemoteProblem.NoAccess, "Sem acesso ao repositório", "Trocar de conta")]
    [InlineData(RemoteProblem.NotOurs, "Repositório em uso para outra coisa", "Usar outro repositório")]
    [InlineData(RemoteProblem.Behind, "Lista desatualizada", "Atualizar lista")]
    [InlineData(RemoteProblem.Unexpected, "A versão não foi enviada", "Tentar de novo")]
    public Task Each_problem_says_what_happened_and_what_to_do(RemoteProblem problem, string title, string next) => UiThread.Run(async () =>
    {
        foreach (var method in new[] { nameof(IVersionSharing.PrepareAsync), nameof(IVersionSharing.SendAsync) })
        {
            var rig = await Open();
            rig.GitHub.Before[method] = FakeSharing.Fails(problem);
            await rig.Sharing.PrepareCommand.ExecuteAsync(null);
            if (rig.Sharing.IsConfirming) await rig.Sharing.SendCommand.ExecuteAsync(null);
            Assert.Equal((title, Text, next), (rig.Page.StatusTitle, rig.Page.StatusMessage, rig.Page.StatusAction!.Text));
            Assert.Equal("Nota 80 · com cópia", rig.Page.Selected!.Summary);
            Assert.True(rig.Page is { IsCardOpen: false, IsWorking: false });
            Assert.DoesNotContain("conferido agora", rig.Sharing.LineText);
            Assert.True(rig.Page.StatusAction.Command.CanExecute(null));
        }
    });

    [Fact]
    public Task Every_problem_and_every_block_has_a_title() => UiThread.Run(() =>
    {
        var titles = Enum.GetValues<RemoteProblem>().Where(p => p != RemoteProblem.Unexpected).Select(SharingText.TitleOf).Concat(Enum.GetValues<SendBlock>().Select(SharingText.TitleOf)).ToList();
        Assert.DoesNotContain(null, titles);
        Assert.Equal(titles.Count, titles.Distinct().Count());
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_password_blocks_and_the_queries_are_named() => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.Before[nameof(IVersionSharing.PrepareAsync)] = _ => Task.FromException(new SendBlockedException(SendBlock.Secret, "2 consultas têm senha ou chave escrita. Nada foi enviado.", ["Vendas", "Custos"]));
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        Assert.Equal(("Senha nas consultas", "2 consultas têm senha ou chave escrita. Nada foi enviado. Consultas: Vendas, Custos."), (rig.Page.StatusTitle, rig.Page.StatusMessage));
        Assert.Equal("Guardar outra versão", rig.Page.StatusAction!.Text);
        Assert.False(rig.Sharing.HasCard);

        var many = new SendBlockedException(SendBlock.UnreadQuery, "Nada foi enviado.", [.. Enumerable.Range(1, 11).Select(n => $"C{n}")]);
        Assert.EndsWith("C8 e mais 3. Confira essas consultas no Power Query, salve e guarde outra versão.", SharingText.MessageOf(many));

        foreach (var block in new[] { SendBlock.UnreadQuery, SendBlock.OldDataSource, SendBlock.NoCopy })
        {
            rig.GitHub.Before[nameof(IVersionSharing.PrepareAsync)] = _ => Task.FromException(new SendBlockedException(block, Text));
            await rig.Sharing.PrepareCommand.ExecuteAsync(null);
            Assert.Equal("Guardar outra versão", rig.Page.StatusAction!.Text);
        }
    });

    [Fact]
    public Task What_cannot_be_sent_says_why_instead_of_a_button() => UiThread.Run(async () =>
    {
        var rig = new Rig(versions: 0);
        rig.Store.Add(Manifest(Saved) with { Copy = null }, Reading().Content);
        await rig.Open();
        Assert.False(rig.Sharing.CanSendSelected);
        Assert.Contains("guardada sem os arquivos", rig.Sharing.SendNote);

        rig = new Rig();
        rig.GitHub.Block = new SendBlockedException(SendBlock.InsideGit, "Este projeto já está num repositório git.");
        await rig.Open();
        Assert.False(rig.Sharing.PrepareCommand.CanExecute(null));
        Assert.Equal((rig.GitHub.Block.Message, rig.GitHub.Block.Message), (rig.Sharing.SendNote, rig.Sharing.BlockText));
        Assert.True(rig.Sharing.RefreshCommand.CanExecute(null)); // what is there can still be brought
    });

    [Fact]
    public Task Trying_again_is_about_the_same_version() => UiThread.Run(async () =>
    {
        var rig = await Open(versions: 2);
        rig.GitHub.Before[nameof(IVersionSharing.PrepareAsync)] = FakeSharing.Fails(RemoteProblem.Offline);
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        rig.GitHub.Before.Clear();
        rig.Page.Selected = rig.Page.Versions[1];
        rig.Page.StatusAction!.Command.Execute(null);
        Assert.Equal("dia 1", rig.Sharing.Confirmation!.Preview.Version.Manifest!.Comment);
        Assert.Equal("dia 1", rig.Page.Selected!.Comment);
    });

    [Fact]
    public Task A_version_sent_to_another_repository_can_go_to_this_one() => UiThread.Run(async () =>
    {
        var rig = new Rig(versions: 0);
        rig.Store.Add(Manifest(Saved) with { Remote = new RemoteCopy("ana/antigo", "x") }, Reading().Content);
        await rig.Open();
        Assert.True(rig.Sharing.CanSendSelected);
        rig.Store.Replace(rig.Store.Kept.Keys.Single(), rig.Page.Selected!.Entry! with { Manifest = Manifest(Saved) with { Remote = new RemoteCopy("ANA/Vendas", "x") } });
        await rig.Page.LoadAsync();
        Assert.False(rig.Sharing.CanSendSelected);
    });

    // ---- Bringing and deleting ----

    [Fact]
    public Task A_version_that_came_is_like_the_others() => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.There.Add(FakeSharing.Remote("r1", Saved.AddDays(3), "da Ana"));
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        rig.Page.Selected = rig.Page.Versions[0];
        await rig.Sharing.BringCommand.ExecuteAsync(null);
        Assert.Equal("Versão trazida para este computador", rig.Page.StatusTitle);
        Assert.Equal(2, rig.Page.Versions.Count);
        Assert.Equal(("da Ana", "Nota 86 · enviada"), (rig.Page.Selected!.Comment, rig.Page.Selected.Summary));
        Assert.True(rig.Page.CompareWithCurrentCommand.CanExecute(null) && rig.Page.ExportCommand.CanExecute(null) && rig.Page.DeleteCommand.CanExecute(null));
        Assert.False(rig.Sharing.BringCommand.CanExecute(null) || rig.Sharing.CanSendSelected);

        await rig.Page.DeleteCommand.ExecuteAsync(null);
        Assert.Contains("A que está no GitHub, em ana/vendas, continua lá.", rig.Confirm.Asked);
        Assert.True(rig.Page.Versions[0].IsOnlyRemote);
    });

    [Fact]
    public Task Deleting_what_was_not_sent_does_not_speak_of_GitHub() => UiThread.Run(async () =>
    {
        var rig = await Open(confirms: false);
        await rig.Page.DeleteCommand.ExecuteAsync(null);
        Assert.DoesNotContain("GitHub", rig.Confirm.Asked);
    });

    [Fact]
    public Task A_refused_version_stays_there() => UiThread.Run(async () =>
    {
        var rig = await Open(versions: 0);
        rig.GitHub.There.Add(FakeSharing.Remote("r1", Saved));
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        rig.GitHub.Before[nameof(IVersionSharing.BringAsync)] = FakeSharing.Fails(RemoteProblem.Refused);
        await rig.Sharing.BringCommand.ExecuteAsync(null);
        Assert.Equal(("Versão do GitHub recusada", Text), (rig.Page.StatusTitle, rig.Page.StatusMessage));
        Assert.Empty(rig.Store.Kept);
        Assert.Equal(SharingFocus.Bring, rig.Focus[^1]);
    });

    // ---- What was sent and what is there now ----

    /// <summary>The repository was deleted and made again, or the folder is another one.</summary>
    [Fact]
    public Task A_version_that_is_not_there_any_more_can_be_sent_again() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        await rig.Sharing.SendCommand.ExecuteAsync(null);
        Assert.Equal("Nota 80 · enviada", rig.Page.Selected!.Summary);
        rig.GitHub.There.Clear();
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Nota 80 · com cópia", rig.Page.Selected!.Summary);
        Assert.StartsWith("Esta versão não está na lista deste relatório em ana/vendas.", rig.Sharing.SendNote);
        Assert.True(rig.Sharing.PrepareCommand.CanExecute(null));
        await rig.Page.DeleteCommand.ExecuteAsync(null);
        Assert.DoesNotContain("GitHub", rig.Confirm.Asked);
    });

    /// <summary>It went to another repository before: that does not say anything about this sending.</summary>
    [Fact]
    public Task An_uncertain_result_is_not_hidden_by_an_older_sending() => UiThread.Run(async () =>
    {
        var rig = new Rig(versions: 0);
        rig.Store.Add(Manifest(Saved) with { Remote = new RemoteCopy("ana/antigo", "x") }, Reading().Content);
        await rig.Open();
        Assert.StartsWith("Esta versão foi enviada para ana/antigo, e não para ana/vendas.", rig.Sharing.SendNote);
        rig.GitHub.Before[nameof(IVersionSharing.SendAsync)] = FakeSharing.Fails(RemoteProblem.OutcomeUnknown);
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        await rig.Sharing.SendCommand.ExecuteAsync(null);
        Assert.Equal("Nota 80 · envio não confirmado", rig.Page.Selected!.Summary);
        Assert.False(rig.Sharing.PrepareCommand.CanExecute(null));
    });

    /// <summary>Not being able to read the link is not being disconnected.</summary>
    [Theory]
    [InlineData(nameof(IVersionSharing.LinkOfAsync))]
    [InlineData(nameof(IVersionSharing.BlockOfAsync))]
    public Task A_link_that_cannot_be_read_now_forgets_nothing(string method) => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.Before[nameof(IVersionSharing.SendAsync)] = FakeSharing.Fails(RemoteProblem.OutcomeUnknown);
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        rig.GitHub.Before[method] = _ => Task.FromException(new System.IO.IOException("em uso"));
        await rig.Sharing.SendCommand.ExecuteAsync(null);
        Assert.True(rig.Sharing.IsLinked);
        Assert.True(rig.Page.Selected!.IsUncertain);
        Assert.True(rig.Page.StatusAction!.Command.CanExecute(null));
        rig.GitHub.Before.Clear();
        await rig.Page.OpenAsync();
        Assert.True(rig.Page.Selected!.IsUncertain);
    });

    [Fact]
    public Task Connecting_says_the_new_repository_even_if_it_cannot_be_read_back() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.ChangeRepositoryCommand.ExecuteAsync(null);
        rig.Sharing.Connection!.Address = "ana/novo";
        await rig.Sharing.Connection.NextCommand.ExecuteAsync(null);
        rig.GitHub.Before[nameof(IVersionSharing.LinkOfAsync)] = _ => Task.FromException(new System.IO.IOException("em uso"));
        await rig.Sharing.Connection.FinishCommand.ExecuteAsync(null);
        Assert.Equal(("ana/novo", "Conectado a ana/novo", false), (rig.Sharing.Repository, rig.Page.StatusTitle, rig.Sharing.HasCard));
    });

    [Fact]
    public Task What_was_brought_stays_in_one_line() => UiThread.Run(async () =>
    {
        var rig = await Open(versions: 0);
        rig.GitHub.There.Add(FakeSharing.Remote("r1", Saved, "linha 1\r\nlinha 2\u202E" + new string('x', 400)));
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        await rig.Sharing.BringCommand.ExecuteAsync(null);
        Assert.True(rig.Page.Selected!.IsReadable);
        Assert.StartsWith("linha 1 linha 2xxx", rig.Page.Selected.Comment);
        Assert.Equal(VersionsViewModel.MaxComment + 1, rig.Page.Selected.Comment.Length);

        var entry = new VersionEntry("v", Manifest(Saved, "a\nb"), null, 1) { CreatedAt = Saved };
        var shown = new SendConfirmation(new SendPreview(FakeSharing.LinkTo(report: "ven\u202Edas"), entry, FakeSharing.Package(1)));
        Assert.Equal(("vendas", "28/12/2026 09:00, a b"), (shown.Folder, shown.Version));
        Assert.Equal("Enviar a versão 28/12/2026 09:00, a b, 1 arquivo · 2 KB, para ana/vendas (não é público, conferido agora), com a conta ana-lima?", shown.Summary);
    });

    /// <summary>Between the answer of the service and the list on screen, the old button must not work.</summary>
    [Fact]
    public Task Nothing_else_starts_until_the_list_is_read_again() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        var (isReading, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        rig.Store.BeforeList = () => { isReading.TrySetResult(); return goOn.Task; };
        var sending = rig.Sharing.SendCommand.ExecuteAsync(null);
        await isReading.Task;
        Assert.NotNull(rig.GitHub.Sent);
        Assert.True(rig.Page.IsWorking && rig.Sharing.IsConfirming);
        Assert.False(rig.Sharing.PrepareCommand.CanExecute(null) || rig.Sharing.StartCommand.CanExecute(null));
        goOn.SetResult();
        await sending;
        Assert.False(rig.Page.IsWorking || rig.Sharing.IsConfirming || rig.Sharing.PrepareCommand.CanExecute(null));
        Assert.Single(rig.GitHub.Calls, nameof(IVersionSharing.SendAsync));
    });

    [Fact]
    public Task What_was_being_confirmed_is_not_there_after_leaving_the_page() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        await rig.Page.OpenAsync(); // "conferido agora" would not be true any more
        Assert.False(rig.Sharing.HasCard);
        Assert.True(rig.Sharing.PrepareCommand.CanExecute(null));
    });

    [Fact]
    public Task On_another_computer_the_empty_page_says_where_the_versions_are() => UiThread.Run(async () =>
    {
        var rig = await Open(versions: 0);
        Assert.Contains("clique em Atualizar lista", rig.Page.EmptyNote);
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        Assert.StartsWith("Guarde uma antes", rig.Page.EmptyNote);
        Assert.StartsWith("Guarde uma antes", (await Open(linked: false, versions: 0)).Page.EmptyNote);
    });

    // ---- Disconnecting and changes in the middle ----

    [Theory]
    [InlineData(RemoteProblem.Unexpected, "Sair da conta")]
    [InlineData(RemoteProblem.GitMissing, "Verificar de novo")] // what its message says to click
    public Task Disconnected_by_half_says_so_and_the_button_signs_out(RemoteProblem problem, string next) => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.Before[nameof(IVersionSharing.UnlinkAsync)] = _ =>
        {
            rig.GitHub.Link = null;
            return Task.FromException(new RemoteException(problem, Text));
        };
        await rig.Sharing.DisconnectCommand.ExecuteAsync(null);
        Assert.False(rig.Sharing.IsLinked);
        Assert.Equal(("Desconectado. A conta pode ter ficado neste computador.", Text, next), (rig.Page.StatusTitle, rig.Page.StatusMessage, rig.Page.StatusAction!.Text));
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)rig.Page.StatusAction.Command).ExecuteAsync(null);
        Assert.Empty(rig.GitHub.Accounts);
        Assert.Equal(("Você saiu da conta", SharingFocus.Start), (rig.Page.StatusTitle, rig.Focus[^1]));
    });

    /// <summary>The window was closed in the middle of connecting: nobody uses the account that stayed.</summary>
    [Fact]
    public Task Giving_up_also_signs_out_what_stayed_from_before() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        rig.GitHub.Accounts.Add("ana-lima");
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        await rig.Sharing.GiveUpCommand.ExecuteAsync(null);
        Assert.Empty(rig.GitHub.Accounts);
    });

    [Fact]
    public Task Another_file_while_signing_out_still_signs_out() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        await rig.Sharing.Connection!.SignInCommand.ExecuteAsync(null);
        await rig.During(nameof(IVersionSharing.SignOutUnusedAsync), rig.Sharing.GiveUpCommand, () =>
        {
            rig.GitHub.Before.Clear(); // the second time it ends
            rig.Page.Stop();
        });
        Assert.Equal(2, rig.GitHub.Calls.Count(c => c == nameof(IVersionSharing.SignOutUnusedAsync)));
        Assert.Empty(rig.GitHub.Accounts);
    });

    /// <summary>The accounts were found right when the file changed: the browser does not open for a page that is gone.</summary>
    [Fact]
    public Task After_another_file_the_browser_does_not_open() => UiThread.Run(async () =>
    {
        var rig = await Open();
        rig.GitHub.Before[nameof(IVersionSharing.AccountsAsync)] = async _ =>
        {
            await Task.Yield();
            rig.Page.Stop();
        };
        await rig.Sharing.ChangeAccountCommand.ExecuteAsync(null);
        Assert.DoesNotContain(nameof(IVersionSharing.SignInAsync), rig.GitHub.Calls);
        Assert.False(rig.Page.IsWorking);
    });

    [Fact]
    public Task Disconnecting_asks_first_and_forgets_the_list() => UiThread.Run(async () =>
    {
        var rig = await Open(confirms: false);
        await rig.Sharing.DisconnectCommand.ExecuteAsync(null);
        Assert.NotNull(rig.GitHub.Link);
        Assert.Equal(SharingFocus.Options, rig.Focus[^1]);

        rig = await Open();
        rig.GitHub.There.Add(FakeSharing.Remote("r1", Saved.AddDays(3)));
        await rig.Sharing.RefreshCommand.ExecuteAsync(null);
        await rig.Sharing.DisconnectCommand.ExecuteAsync(null);
        Assert.Contains("continuam em ana/vendas", rig.Confirm.Asked);
        Assert.False(rig.Sharing.IsLinked);
        Assert.False(Assert.Single(rig.Page.Versions).IsOnlyRemote);
        Assert.Equal(SharingFocus.Start, rig.Focus[^1]);
    });

    [Fact]
    public Task Cancelling_the_disconnection_says_what_is_true_now() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Cancel(nameof(IVersionSharing.UnlinkAsync), rig.Sharing.DisconnectCommand);
        Assert.Equal("Cancelado. O relatório continua conectado.", rig.Page.StatusTitle);
        await rig.During(nameof(IVersionSharing.UnlinkAsync), rig.Sharing.DisconnectCommand, () =>
        {
            rig.GitHub.Link = null; // forgotten, and only the account was missing
            rig.Page.CancelWorkCommand.Execute(null);
        });
        Assert.StartsWith("Desconectado.", rig.Page.StatusTitle);
    });

    /// <summary>In Configurações, or in another window.</summary>
    [Fact]
    public Task A_link_that_changed_elsewhere_closes_the_confirmation() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        rig.GitHub.Link = null;
        await rig.Page.OpenAsync();
        Assert.True(rig.Sharing is { HasCard: false, IsLinked: false });
        await rig.Sharing.SendCommand.ExecuteAsync(null);
        Assert.Null(rig.GitHub.Sent);
    });

    [Fact]
    public Task Reading_the_model_again_loses_nothing() => UiThread.Run(async () =>
    {
        var rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        var shown = rig.Sharing.Confirmation;
        rig.Attach();
        Assert.Same(shown, rig.Sharing.Confirmation);
        await rig.During(nameof(IVersionSharing.SendAsync), rig.Sharing.SendCommand, () =>
        {
            rig.Attach();
            Assert.True(rig.Page.IsWorking);
            rig.GitHub.Before.Remove(nameof(IVersionSharing.SendAsync));
            rig.Page.CancelWorkCommand.Execute(null);
        });
        Assert.False(rig.Sharing.IsConfirming);
    });

    /// <summary>The page of the old file goes away: what it was doing stops, and an account that nobody will use does not stay.</summary>
    [Fact]
    public Task Another_file_stops_the_work_and_signs_out() => UiThread.Run(async () =>
    {
        var rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        await rig.During(nameof(IVersionSharing.SignInAsync), rig.Sharing.Connection!.SignInCommand, rig.Page.Stop);
        Assert.Contains(nameof(IVersionSharing.SignOutUnusedAsync), rig.GitHub.Calls);

        rig = await Open(linked: false);
        await rig.Sharing.StartCommand.ExecuteAsync(null);
        await rig.Sharing.Connection!.SignInCommand.ExecuteAsync(null);
        rig.Page.Stop();
        Assert.Contains(nameof(IVersionSharing.SignOutUnusedAsync), rig.GitHub.Calls);

        rig = await Open();
        await rig.Sharing.PrepareCommand.ExecuteAsync(null);
        await rig.During(nameof(IVersionSharing.SendAsync), rig.Sharing.SendCommand, rig.Page.Stop);
        Assert.Null(rig.GitHub.Sent);
        Assert.DoesNotContain(nameof(IVersionSharing.SignOutUnusedAsync), rig.GitHub.Calls);
    });
}
