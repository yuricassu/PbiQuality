using PbiQuality.App.Services;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;

namespace PbiQuality.Tests.App;

/// <summary>GitHub without a network: what is there is a list. Made up data only.</summary>
internal sealed class FakeSharing(VersionsViewModelTests.Store store) : IVersionSharing
{
    /// <summary>These may run without a click.</summary>
    public static readonly string[] WithoutClick = [nameof(LinkOfAsync), nameof(BlockOfAsync)];

    public List<string> Calls { get; } = [];
    public SharingLink? Link { get; set; }
    public SendBlockedException? Block { get; set; }
    public List<string> Accounts { get; } = [];
    public string BrowserAccount { get; set; } = "ana-lima";
    public List<string> Reports { get; } = [];
    public List<RemoteVersion> There { get; } = [];
    public SendPreview? Sent { get; private set; }
    public int FileCount { get; set; } = 3;

    /// <summary>Runs inside the method of this name, before it does anything: waits, fails.</summary>
    public Dictionary<string, Func<CancellationToken, Task>> Before { get; } = [];

    /// <summary>The version arrives, and then this happens.</summary>
    public Func<CancellationToken, Task>? AfterArriving { get; set; }

    public static SharingLink LinkTo(string repository = "ana/vendas", string account = "ana-lima", string report = "vendas") =>
        new(new RemoteTarget(RepositoryAddress.TryParse(repository, out var address) ? address : throw new ArgumentException(repository), account), report);

    public static RemoteVersion Remote(string id, DateTime at, string? comment = null, int? score = 86, string author = "Ana Lima") =>
        new(id, "vendas", new RemoteVersionInfo(new DateTimeOffset(at), comment, "2.3.0") { Score = score, ScoreVersion = 5 }) { Author = author };

    public static ProjectPackage Package(int files = 3) => new([.. Enumerable.Range(1, files).Select(n => new PackageFile($"vendas.Report/definition/pages/pagina{n:00}/page.json", new byte[2048]))]);

    public static Func<CancellationToken, Task> Fails(RemoteProblem problem, string message = "Mensagem do serviço.") => _ => Task.FromException(new RemoteException(problem, message));
    public static Task Hangs(CancellationToken token) => Task.Delay(Timeout.Infinite, token);

    private Task Call(string name, CancellationToken token = default)
    {
        Calls.Add(name);
        return Before.TryGetValue(name, out var before) ? before(token) : Task.CompletedTask;
    }

    public async Task<SharingLink?> LinkOfAsync(string file) { await Call(nameof(LinkOfAsync)); return Link; }
    public async Task<SendBlockedException?> BlockOfAsync(string file) { await Call(nameof(BlockOfAsync)); return Block; }
    public async Task<IReadOnlyList<string>> AccountsAsync(CancellationToken cancellationToken) { await Call(nameof(AccountsAsync), cancellationToken); return [.. Accounts]; }

    public async Task<string> SignInAsync(CancellationToken cancellationToken)
    {
        await Call(nameof(SignInAsync), cancellationToken);
        if (!Accounts.Contains(BrowserAccount)) Accounts.Add(BrowserAccount);
        return BrowserAccount;
    }

    public async Task SignOutUnusedAsync(CancellationToken cancellationToken)
    {
        await Call(nameof(SignOutUnusedAsync), cancellationToken);
        Accounts.RemoveAll(a => a != Link?.Target.Account);
    }

    public async Task<RemoteRepository> ConnectAsync(RemoteTarget target, CancellationToken cancellationToken)
    {
        await Call(nameof(ConnectAsync), cancellationToken);
        return new RemoteRepository(target, [.. Reports]);
    }

    public async Task<SharingLink> LinkAsync(string file, RemoteRepository repository, string report)
    {
        await Call(nameof(LinkAsync));
        return Link = new SharingLink(repository.Target, report);
    }

    public async Task UnlinkAsync(string file, CancellationToken cancellationToken) { await Call(nameof(UnlinkAsync), cancellationToken); Link = null; }

    public async Task<IReadOnlyList<RemoteVersion>> ListAsync(string file, CancellationToken cancellationToken)
    {
        await Call(nameof(ListAsync), cancellationToken);
        foreach (var version in There) Note(version);
        return [.. There];
    }

    /// <summary>In the version of this computer kept at the same moment.</summary>
    private void Note(RemoteVersion version)
    {
        if (store.Kept.Keys.FirstOrDefault(k => k.Manifest?.CreatedAt == version.Info.CreatedAt.LocalDateTime) is { } here)
            store.Replace(here, here with { Manifest = here.Manifest! with { Remote = new RemoteCopy(Link!.Target.Address.ToString(), version.Id) } });
    }

    public async Task<SendPreview> PrepareAsync(string file, VersionEntry version, CancellationToken cancellationToken)
    {
        await Call(nameof(PrepareAsync), cancellationToken);
        return new SendPreview(Link!, version, Package(FileCount)) { TypedTables = 2, Roles = 3, QueriesWithPlaces = 3, HasFilterValues = true };
    }

    public async Task<RemoteVersion> SendAsync(SendPreview preview, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        await Call(nameof(SendAsync), cancellationToken);
        Sent = preview;
        var version = Remote($"c{There.Count + 1}", preview.Version.CreatedAt, preview.Version.Manifest!.Comment, preview.Version.Manifest.Score);
        There.Insert(0, version);
        if (AfterArriving is not null) await AfterArriving(cancellationToken);
        Note(version);
        return version;
    }

    public async Task<VersionEntry> BringAsync(string file, RemoteVersion version, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        await Call(nameof(BringAsync), cancellationToken);
        var manifest = VersionsViewModelTests.Manifest(version.Info.CreatedAt.LocalDateTime, version.Info.Comment, version.Info.Score) with { Remote = new RemoteCopy(Link!.Target.Address.ToString(), version.Id) };
        return store.Add(manifest, VersionsViewModelTests.Reading().Content);
    }
}
