using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.GitHub;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>A folder of the repository that may be of this report, or a new one.</summary>
/// <param name="name">Null for a new one.</param>
public sealed partial class FolderChoice(string? name) : ObservableObject
{
    public string? Name { get; } = name;
    public string Text => Name is null ? "Não, é outro relatório: usar uma pasta nova" : $"Sim, é o da pasta \"{VersionRow.OneLine(Name, ConnectViewModel.MaxFolder)}\"";
    [ObservableProperty] private bool _isChosen;
}

/// <summary>
/// The card that connects a file to a repository: address, account and, after the repository was checked, the folder of the report. Nothing changes
/// until the last button.
/// </summary>
/// <param name="current">What is being replaced, when it is already connected.</param>
public sealed partial class ConnectViewModel(IVersionSharing sharing, SharingViewModel owner, VersionsViewModel page, string file, SharingLink? current) : ObservableObject
{
    public const int MaxFolder = 60;
    private static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })];

    public string Title => current is null ? "Usar com o GitHub" : "Trocar de conta ou de repositório";

    /// <summary>Git was found; without it there is nothing to fill in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsForm))]
    private bool _isReady;

    // ---- Address and account ----

    /// <summary>What the user types; "dono/nome" or the address of the page of the repository.</summary>
    [ObservableProperty] private string _address = current?.Target.Address.ToString() ?? "";

    [ObservableProperty] private IReadOnlyList<string> _accounts = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccount), nameof(HasOneAccount), nameof(HasManyAccounts), nameof(AccountText), nameof(NextText))]
    private string? _account;

    public bool HasAccount => Account is not null;
    public bool HasManyAccounts => Accounts.Count > 1;
    public bool HasOneAccount => HasAccount && !HasManyAccounts;
    public string AccountText => HasAccount ? $"Conectado como {Account}" : $"Você entra pelo navegador, na página do GitHub. O PbiQuality não vê a sua senha. {BlankPageNote}";
    public string NextText => HasAccount ? "Conferir repositório" : "Entrar no GitHub";

    internal async Task StartAsync(bool signsIn)
    {
        IReadOnlyList<string> accounts = [];
        var outcome = await owner.RunAsync("Procurando o Git…", async token => accounts = await sharing.AccountsAsync(token));
        if (outcome.WasCancelled)
        {
            owner.GiveUpCommand.Execute(null);
            return;
        }
        owner.Report(outcome, "Não foi possível usar o Git", "", () => StartAsync(signsIn));
        IsReady = outcome.IsDone;
        if (!IsReady)
        {
            owner.Focus(SharingFocus.Remedy);
            return;
        }
        Show(accounts, accounts.FirstOrDefault(a => IsSame(a, current?.Target.Account)) ?? accounts.FirstOrDefault());
        if (signsIn) await SignInAsync();
        else owner.Focus(SharingFocus.Address);
    }

    private static bool IsSame(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private void Show(IReadOnlyList<string> accounts, string? chosen)
    {
        Accounts = accounts; // before the account: the list on screen would drop one that it does not have
        Account = chosen;
        foreach (var name in new[] { nameof(HasManyAccounts), nameof(HasOneAccount) }) OnPropertyChanged(name);
    }

    // The program that signs in closes the connection too soon, and the browser may lose its last page.
    internal const string BlankPageNote = "No fim, a página pode ficar em branco: é normal, volte para cá.";
    internal const string SigningInText = $"Continue no navegador, na página do GitHub. {BlankPageNote} Se você fechou o navegador, use Cancelar.";
    public string ChangeAccountNote { get; } = $"Trocar de conta abre o navegador. {BlankPageNote}";

    private string CancelledNote => "Se você já tinha confirmado no navegador, a conta pode ter entrado mesmo assim. "
        + (Account is { } account ? $"Continua escolhida a conta {account}. Para tentar de novo, clique em Trocar de conta." : "Para tentar de novo, clique em Entrar no GitHub.");

    /// <summary>The first time, or to use another account. The browser may finish by itself with the one it already had.</summary>
    [RelayCommand]
    private async Task SignInAsync()
    {
        if (page.IsWorking) return;
        var (before, account) = (Account, "");
        var outcome = await owner.RunAsync(SigningInText, async token =>
        {
            owner.HasUnusedAccount = true; // from here on: cancelled or failed in the last moment, it may have signed in
            account = await sharing.SignInAsync(token);
        });
        if (owner.IsStopped) return; // another file is open now: there is no page to say it
        owner.Report(outcome, "Não foi possível entrar", "Entrada cancelada", SignInAsync, CancelledNote);
        if (outcome.IsDone)
        {
            Show(Accounts.Any(a => IsSame(a, account)) ? Accounts : [.. Accounts, account], Accounts.FirstOrDefault(a => IsSame(a, account)) ?? account);
            if (IsSame(before, account))
                page.Say(InfoBarSeverity.Warning, $"O navegador entrou de novo com {account}", "Para usar outra conta, saia dessa no site do GitHub, no navegador, e clique em Trocar de conta outra vez.");
            else page.Say(InfoBarSeverity.Success, $"Conectado como {account}", "Confira se é a conta certa: o navegador pode ter entrado sozinho. Se a página dele ficou em branco, pode fechá-la.");
        }
        if (outcome.IsDone || outcome.Error is not null) page.CallAttention(); // the user is looking at the browser; who cancelled is here
        owner.Focus(SharingFocus.Next);
    }

    /// <summary>Signs in, or checks the repository when there is an account.</summary>
    [RelayCommand]
    private async Task NextAsync()
    {
        if (page.IsWorking || !IsReady) return;
        if (!RepositoryAddress.TryParse(Address, out var address))
        {
            page.Say(InfoBarSeverity.Warning, "Endereço não reconhecido", "Escreva dono/nome, como ana/vendas, ou cole o endereço da página do repositório no GitHub.");
            owner.Focus(SharingFocus.Address);
            return;
        }
        if (Account is not { } account)
        {
            await SignInAsync();
            return;
        }
        RemoteRepository? repository = null;
        var outcome = await owner.RunAsync("Conferindo o repositório…", async token => repository = await sharing.ConnectAsync(new RemoteTarget(address, account), token));
        owner.Report(outcome, "Não foi possível conferir o repositório", "Cancelado. Nada mudou.", NextAsync);
        if (outcome.IsDone) ChooseFolder(repository!);
        else owner.Focus(SharingFocus.Next);
    }

    // ---- The folder of the report ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosingFolder), nameof(ShowsForm), nameof(RepositoryText), nameof(HasFolders), nameof(FolderQuestion))]
    private RemoteRepository? _repository;

    [ObservableProperty] private IReadOnlyList<FolderChoice> _folders = [];
    [ObservableProperty] private string _newFolder = "";

    public bool ShowsForm => IsReady && Repository is null;
    public bool IsChoosingFolder => Repository is not null;
    public bool HasFolders => Repository?.Reports.Count > 0;

    /// <summary>The field of the new folder: always there when the repository has none.</summary>
    public bool UsesNewFolder => !HasFolders || Folders.Any(f => f is { Name: null, IsChosen: true });
    public string RepositoryText => Repository is null ? "" : $"{Repository.Target.Address} (não é público, conferido agora)";
    public string FolderQuestion => HasFolders ? "Já há relatórios neste repositório. Este é um deles?" : "Cada relatório fica numa pasta do repositório.";

    private void ChooseFolder(RemoteRepository repository)
    {
        // The one it already had, when only the account changes. Otherwise the user says: a wrong guess would mix two reports.
        var known = current is not null && repository.Target.Address == current.Target.Address ? current.Report : null;
        Folders = repository.Reports.Count == 0 ? [] : [.. repository.Reports.Select(r => new FolderChoice(r) { IsChosen = r == known }), new FolderChoice(null)];
        foreach (var folder in Folders) folder.PropertyChanged += (_, _) => OnPropertyChanged(nameof(UsesNewFolder));
        NewFolder = known is not null && Folders.All(f => !f.IsChosen) ? known : SuggestedFolder(repository.Reports);
        Repository = repository;
        OnPropertyChanged(nameof(UsesNewFolder));
        owner.Focus(SharingFocus.Folder);
    }

    private string SuggestedFolder(IReadOnlyList<string> taken)
    {
        var name = JsonFiles.SafeFileName(Path.GetFileNameWithoutExtension(file));
        if (name.Length > MaxFolder - 4) name = name[..(MaxFolder - 4)];
        name = name.TrimEnd('.', ' ');
        if (FolderProblem(name, []) is not null) name = "relatório";
        for (var number = 1; ; number++)
            if ((number == 1 ? name : $"{name} {number}") is var candidate && !taken.Contains(candidate, StringComparer.OrdinalIgnoreCase)) return candidate;
    }

    /// <summary>It becomes a folder, also on other computers.</summary>
    private static string? FolderProblem(string name, IReadOnlyList<string> taken) =>
        name.Length == 0 ? "Escreva o nome da pasta deste relatório."
        : name.Length > MaxFolder ? $"O nome da pasta pode ter até {MaxFolder} letras."
        : name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name[0] is '.' or '-' || name[^1] == '.' || Reserved.Contains(name.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase)
            ? "Esse nome não serve para uma pasta. Use letras, números e espaços."
        : taken.Contains(name, StringComparer.OrdinalIgnoreCase) ? "Já existe uma pasta com esse nome. Se é deste relatório, escolha-a na lista; se não, use outro nome."
        : null;

    [RelayCommand]
    private void Back()
    {
        if (page.IsWorking) return;
        Repository = null;
        page.Say(InfoBarSeverity.Informational, null);
        owner.Focus(SharingFocus.Address);
    }

    [RelayCommand]
    private async Task FinishAsync()
    {
        if (Repository is not { } repository || page.IsWorking) return;
        var chosen = Folders.FirstOrDefault(f => f.IsChosen);
        var name = chosen?.Name ?? NewFolder.Trim();
        var problem = HasFolders && chosen is null ? "Diga se este relatório é um dos que já estão no repositório." : chosen?.Name is null ? FolderProblem(name, repository.Reports) : null;
        if (problem is not null)
        {
            page.Say(InfoBarSeverity.Warning, "Falta a pasta do relatório", problem);
            owner.Focus(SharingFocus.Folder);
            return;
        }
        var outcome = await owner.ConnectAsync(repository, name);
        if (outcome.IsDone) return;
        owner.Report(outcome, "Não foi possível conectar", "Cancelado. Nada mudou.", FinishAsync);
        owner.Focus(SharingFocus.Folder);
    }
}
