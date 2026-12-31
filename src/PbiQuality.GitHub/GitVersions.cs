using System.Text.RegularExpressions;
using PbiQuality.Files.Versions;

namespace PbiQuality.GitHub;

/// <summary><see cref="IRemoteVersions"/> with the installed git, and a work repository in a folder of PbiQuality.</summary>
public sealed partial class GitVersions : IRemoteVersions
{
    /// <summary>In %LOCALAPPDATA%\PbiQuality.</summary>
    public const string FolderName = "github";

    /// <summary>How many times a version is put after what another computer sent meanwhile.</summary>
    private const int Retries = 3;

    private static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(40);

    private readonly string _folder;
    private readonly IGitRunner _git;
    private readonly IReadOnlyList<TimeSpan> _waits;

    /// <param name="folder">Null for the one of this user, in %LOCALAPPDATA%. Nothing is written in it before the first use.</param>
    public GitVersions(string? folder = null)
    {
        _folder = Path.GetFullPath(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", FolderName));
        _git = new GitRunner(_folder);
        // GitHub may still be keeping what it got when the sending was interrupted: asks more than once before saying that it is not known.
        _waits = [TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];
    }

    /// <summary>For the tests.</summary>
    internal GitVersions(string folder, IGitRunner git, IReadOnlyList<TimeSpan> waits) => (_folder, _git, _waits) = (folder, git, waits);

    public Task<IReadOnlyList<string>> AccountsAsync(CancellationToken cancellationToken) => Work(() => ListAccountsAsync(cancellationToken));

    public Task<string> SignInAsync(CancellationToken cancellationToken) => Work(async () =>
    {
        var before = await ListAccountsAsync(cancellationToken);
        var result = await _git.RunAsync(new GitCommand("credential-manager", "github", "login", "--browser") { MayOpenBrowser = true }, cancellationToken);
        if (AlreadyIn().Match(result.Said) is { Success: true } known) return known.Groups[1].Value;
        if (GitAnswer.IsOffline(result)) throw GitAnswer.Unreachable();
        if (!result.IsOk) throw new RemoteException(RemoteProblem.SignInFailed, "Não foi possível entrar no GitHub. Confira a internet e tente de novo.");

        var after = await ListAccountsAsync(cancellationToken);
        return (after.Except(before, StringComparer.OrdinalIgnoreCase).ToList(), after) switch
        {
            ([var account], _) => account,
            (_, [var account]) => account,
            (_, []) => throw new RemoteException(RemoteProblem.SignInFailed, "O GitHub não confirmou a entrada. Tente de novo."),
            // The browser used one of several that were here, and git does not tell which.
            _ => throw new RemoteException(RemoteProblem.UnknownAccount, "O navegador entrou com uma das contas que já estavam aqui, e o Git não diz qual. Escolha a conta na lista."),
        };
    });

    public Task SignOutAsync(string account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        return Work(async () =>
        {
            if (Find(await ListAccountsAsync(cancellationToken), account) is not { } known) return true;
            await _git.RunAsync(new GitCommand("credential-manager", "github", "logout", known), cancellationToken);
            return Find(await ListAccountsAsync(cancellationToken), account) is null
                ? true
                : throw new RemoteException(RemoteProblem.Unexpected, $"Não foi possível tirar a conta {known} do Windows. Tente de novo.");
        });
    }

    public Task<RemoteRepository> ConnectAsync(RemoteTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Work(async () =>
        {
            (target, var pin) = await PinAsync(target, cancellationToken);
            using var alone = await WorkRepository.LockAsync(_folder, target.Address, cancellationToken);
            var state = await CheckAsync(target, pin, cancellationToken);
            var repository = await OpenAsync(target, pin, state, null, cancellationToken);
            await repository.IsMarkedAsync(state, cancellationToken);
            return new RemoteRepository(target, state.Tip is null ? [] : await repository.ReportsAsync(state.Tip, cancellationToken));
        });
    }

    public Task<IReadOnlyList<RemoteVersion>> ListAsync(RemoteTarget target, string report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(report);
        return Work<IReadOnlyList<RemoteVersion>>(async () =>
        {
            (target, var pin) = await PinAsync(target, cancellationToken);
            using var alone = await WorkRepository.LockAsync(_folder, target.Address, cancellationToken);
            var state = await AskAsync(target, pin, cancellationToken);
            var repository = await OpenAsync(target, pin, state, null, cancellationToken);
            if (!await repository.IsMarkedAsync(state, cancellationToken)) return [];
            return (await repository.VersionsAsync(state.Tip!, report, cancellationToken)).OrderByDescending(v => v.Info.CreatedAt).ToList();
        });
    }

    public Task<RemoteVersion> SendAsync(
        RemoteTarget target, string report, RemoteVersionInfo info, ProjectPackage package, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(package);
        if (!WorkRepository.IsReport(report)) throw new ArgumentException("not the name of a folder", nameof(report));
        if (package.Files.Count == 0) throw new ArgumentException("no files", nameof(package));
        return Work(async () =>
        {
            if (package.Files.Count > WorkRepository.MaxFiles || package.Size > WorkRepository.MaxVersion || package.Files.Any(f => f.Content.Length > WorkRepository.MaxFile))
                throw new RemoteException(RemoteProblem.Refused, "Esta versão é grande demais para o GitHub. Nada foi enviado.");
            if (!WorkRepository.Fits(report, info)) throw new RemoteException(RemoteProblem.Refused, "O comentário desta versão é grande demais. Nada foi enviado.");

            var done = 0.0;
            (target, var pin) = await PinAsync(target, cancellationToken);
            using var alone = await WorkRepository.LockAsync(_folder, target.Address, cancellationToken);
            var state = await CheckAsync(target, pin, cancellationToken);
            Report(0.1);
            for (var attempt = 0; attempt <= Retries; attempt++)
            {
                var repository = await OpenAsync(target, pin, state, null, cancellationToken);
                var isMarked = await repository.IsMarkedAsync(state, cancellationToken);
                // On Windows "Vendas" and "vendas" are the same folder: the name that is there stays.
                var reports = state.Tip is null ? [] : await repository.ReportsAsync(state.Tip, cancellationToken);
                if (!reports.Contains(report)) report = reports.FirstOrDefault(r => r.Equals(report, StringComparison.OrdinalIgnoreCase)) ?? report;
                // One that was interrupted may have arrived after all: the same version does not go twice.
                if (isMarked && (await repository.VersionsAsync(state.Tip!, report, cancellationToken)).FirstOrDefault(v => v.Info.CreatedAt == info.CreatedAt) is { } sent) return sent;

                var commit = await repository.CommitAsync(state.Tip, isMarked, report, info, package, target.Account, cancellationToken);
                Report(0.3);
                // Making it took a while: the repository may be public now, or have something new.
                var now = await CheckAsync(target, pin, cancellationToken);
                if (now == state && await PushAsync(repository, target, pin, state, commit, part => Report(0.3 + 0.6 * part), cancellationToken))
                {
                    await repository.NoteAsync(commit);
                    Report(1);
                    return new RemoteVersion(commit, report, info) { Author = target.Account };
                }
                state = now == state ? await CheckAsync(target, pin, cancellationToken) : now;
            }
            throw new RemoteException(RemoteProblem.Behind, "Outra pessoa enviou uma versão antes. Nada foi enviado. Atualize a lista e envie de novo; a dela continua lá.");

            void Report(double value) => progress?.Report(done = Math.Max(done, value)); // never back, when it tries again
        });
    }

    public Task<IReadOnlyList<PackageFile>> FetchAsync(RemoteTarget target, RemoteVersion version, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(version);
        if (!WorkRepository.IsId(version.Id) || !WorkRepository.IsReport(version.Report)) throw new ArgumentException("not a version of a list", nameof(version));
        return Work(async () =>
        {
            (target, var pin) = await PinAsync(target, cancellationToken);
            using var alone = await WorkRepository.LockAsync(_folder, target.Address, cancellationToken);
            var state = await AskAsync(target, pin, cancellationToken);
            progress?.Report(0.1);
            var repository = await OpenAsync(target, pin, state, part => progress?.Report(0.1 + 0.6 * part), cancellationToken);
            if (state.Tip is null || !await repository.HasAsync(state.Tip, version.Id, cancellationToken))
                throw new RemoteException(RemoteProblem.Refused, "Esta versão não está mais no GitHub. Atualize a lista.");
            var files = await repository.FilesAsync(version, part => progress?.Report(0.7 + 0.3 * part), cancellationToken);
            progress?.Report(1);
            return files;
        });
    }

    /// <summary>Sends, and does not come back before knowing whether it arrived.</summary>
    /// <returns>False when another computer sent first.</returns>
    /// <exception cref="OperationCanceledException">Cancelled, and it did not arrive.</exception>
    /// <exception cref="RemoteException"/>
    private async Task<bool> PushAsync(
        WorkRepository repository, RemoteTarget target, string pin, RemoteState before, string commit, Action<double> progress, CancellationToken cancellationToken)
    {
        Exception failure;
        var given = 0.0; // how much of the version git gave to GitHub
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var result = await repository.PushAsync(target, pin, commit, part => progress(given = Math.Max(given, part)), cancellationToken);
            if (result.IsOk) return true;
            if (Rejected().Match(result.Text) is { Success: true } answer)
            {
                if (IsBehind().IsMatch(answer.Value)) return false;
                throw new RemoteException(RemoteProblem.NoAccess, $"O GitHub não aceitou o envio para {target.Address}: uma regra do repositório não deixa. Nada foi enviado.");
            }
            failure = GitAnswer.Failure(result, target);
            if (failure is RemoteException { Problem: RemoteProblem.NoAccess or RemoteProblem.SignInFailed }) throw failure;
        }
        catch (OperationCanceledException ex) { failure = ex; }
        catch (Exception ex) when (ex is IOException and not RemoteException) { failure = GitAnswer.Unexpected(); }

        // It ended without an answer. GitHub does nothing with a part, but once everything went it goes on by itself: only asking tells, and only a
        // "yes" is sure, because it may still be working.
        if (given < 1) throw failure;
        return await HasArrivedAsync(repository, target, pin, before, commit)
            ? true
            : throw new RemoteException(RemoteProblem.OutcomeUnknown, "Não sabemos se o envio terminou. Atualize a lista para conferir.");
    }

    /// <summary>Not cancelled by the user, who is waiting for this answer, but by a time limit.</summary>
    /// <returns>False when it is not there yet, or GitHub could not be asked.</returns>
    private async Task<bool> HasArrivedAsync(WorkRepository repository, RemoteTarget target, string pin, RemoteState before, string commit)
    {
        using var limit = new CancellationTokenSource(CheckLimit);
        try
        {
            foreach (var wait in _waits)
            {
                await Task.Delay(wait, limit.Token);
                var now = await AskAsync(target, pin, limit.Token);
                if (now.Tip == commit) return true;
                if (now.Tip is null || now.Tip == before.Tip) continue;
                await repository.BringAsync(target, pin, now.Tip, null, limit.Token);
                if (await repository.HasAsync(now.Tip, commit, limit.Token)) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or DamagedRepositoryException) { return false; }
    }

    private async Task<WorkRepository> OpenAsync(RemoteTarget target, string pin, RemoteState state, Action<double>? progress, CancellationToken cancellationToken)
    {
        var repository = await WorkRepository.OpenAsync(_git, _folder, target.Address, cancellationToken);
        if (state.Tip is null) return repository;
        if (!await repository.IsKnownAsync(cancellationToken)) await WorkRepository.PeekAsync(_git, _folder, target, pin, state, cancellationToken);
        await repository.BringAsync(target, pin, state.Tip, progress, cancellationToken);
        return repository;
    }

    /// <summary>Whether everyone can see it, and then whether the account can. Anything but the two expected answers stops here.</summary>
    /// <exception cref="RemoteException"/>
    private async Task<RemoteState> CheckAsync(RemoteTarget target, string pin, CancellationToken cancellationToken)
    {
        var anonymous = await _git.RunAsync(new GitCommand("-c", "credential.helper=", "ls-remote", target.Address.Url), cancellationToken);
        if (anonymous.IsOk) throw new RemoteException(RemoteProblem.Public, "Este repositório é público. Nada foi enviado. Torne-o privado no GitHub ou use outro.");
        if (GitAnswer.IsOffline(anonymous)) throw GitAnswer.Unreachable();
        if (!GitAnswer.AsksForAccount(anonymous))
            throw new RemoteException(RemoteProblem.VisibilityUnknown, "Não foi possível saber se o repositório é público. Nada foi enviado.");
        return await AskAsync(target, pin, cancellationToken);
    }

    private async Task<RemoteState> AskAsync(RemoteTarget target, string pin, CancellationToken cancellationToken)
    {
        var result = await _git.RunAsync(new GitCommand("-c", pin, "ls-remote", target.Address.Url), cancellationToken);
        return result.IsOk ? RemoteState.Of(result.Text) : throw GitAnswer.Failure(result, target);
    }

    /// <summary>The account as Windows has it, and the option that makes git use that one and no other.</summary>
    /// <exception cref="RemoteException"><see cref="RemoteProblem.SignInFailed"/></exception>
    private async Task<(RemoteTarget Target, string Pin)> PinAsync(RemoteTarget target, CancellationToken cancellationToken)
    {
        var account = Find(await ListAccountsAsync(cancellationToken), target.Account) ?? throw GitAnswer.NotSignedIn(target.Account);
        return (target with { Account = account }, $"credential.https://github.com/.username={account}");
    }

    private async Task<IReadOnlyList<string>> ListAccountsAsync(CancellationToken cancellationToken)
    {
        var result = await _git.RunAsync(new GitCommand("credential-manager", "github", "list"), cancellationToken);
        if (!result.IsOk) throw result.Said.Contains("is not a git command", StringComparison.Ordinal) ? GitAnswer.NoCredentialManager() : GitAnswer.Unexpected();
        // The names come in the error output when there is no console. Anything that is not a name, such as a warning, is left out.
        return $"{result.Text}\n{result.Said}".Split('\n', StringSplitOptions.TrimEntries).Where(l => AccountName().IsMatch(l)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? Find(IReadOnlyList<string> accounts, string account) => accounts.FirstOrDefault(a => a.Equals(account, StringComparison.OrdinalIgnoreCase));

    /// <summary>Away from the thread of the window. What the disk refuses is told like the rest, without the path that is in the message of Windows.</summary>
    private static Task<T> Work<T>(Func<Task<T>> work) => Task.Run(async () =>
    {
        try
        {
            try { return await work(); }
            catch (DamagedRepositoryException) { return await work(); } // the first one put it aside
        }
        catch (DamagedRepositoryException ex) { throw ex.Why; }
        catch (Exception ex) when (ex is IOException and not RemoteException or UnauthorizedAccessException)
        {
            throw new RemoteException(RemoteProblem.Unexpected, "Não foi possível usar a pasta do PbiQuality neste computador. Confira se o disco está cheio e tente de novo.");
        }
    });

    /// <summary>"_" is in the accounts that a company manages.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z")]
    private static partial Regex AccountName();

    [GeneratedRegex(@"Account '([A-Za-z0-9][A-Za-z0-9_-]{0,99})' already has credential")]
    private static partial Regex AlreadyIn();

    /// <summary>The line of "--porcelain" for a branch that was not changed.</summary>
    [GeneratedRegex(@"^!\t.*\[(remote )?rejected\].*$", RegexOptions.Multiline)]
    private static partial Regex Rejected();

    /// <summary>The second part is when the two arrive together: the repository of GitHub was changed between the question and the answer.</summary>
    [GeneratedRegex(@"\[rejected\]|cannot lock ref|failed to update ref|failed to lock|incorrect old value|reference already exists|fatal error in commit_refs")]
    private static partial Regex IsBehind();
}
