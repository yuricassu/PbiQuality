using System.IO;
using System.Text;
using PbiQuality.GitHub;

namespace PbiQuality.Tests.GitHub;

/// <summary>What GitHub and Windows may answer, and what is done when nobody answers.</summary>
public sealed class GitVersionsAnswerTests : GitTestBed
{
    private static readonly GitResult Ok = new(0, [], "");
    private static readonly GitResult NoNetwork = FolderGitHub.Fails("fatal: unable to access 'https://github.com/ana/vendas/': Could not resolve host: github.com");
    private static readonly GitResult NoProxy = FolderGitHub.Fails("fatal: unable to access 'https://github.com/ana/vendas/': Failed to connect to proxy.exemplo port 8080 after 2 ms");
    private static readonly GitResult NotFound = FolderGitHub.Fails("remote: Repository not found.\nfatal: repository 'https://github.com/ana/vendas/' not found");

    public enum Reply { Ok, AsksForAccount, NotFound, NoNetwork, NoProxy, Denied, Expired, Strange, Broken }

    private static GitResult Of(Reply reply) => reply switch
    {
        Reply.Ok => Ok,
        Reply.AsksForAccount => FolderGitHub.AsksForAccount,
        Reply.NotFound => NotFound,
        Reply.NoNetwork => NoNetwork,
        Reply.NoProxy => NoProxy,
        Reply.Denied => FolderGitHub.Fails("remote: Permission to ana/vendas.git denied to ana-lima.\nfatal: unable to access 'https://github.com/ana/vendas/': The requested URL returned error: 403"),
        Reply.Expired => FolderGitHub.Fails("fatal: Authentication failed for 'https://github.com/ana/vendas/'"),
        Reply.Broken => FolderGitHub.Fails("fatal: unable to access 'https://github.com/ana/vendas/': The requested URL returned error: 503"),
        _ => FolderGitHub.Fails("fatal: algo novo em C:\\Users\\CANARIO"),
    };

    /// <summary>The table of the T0 (docs/fases/fase-17c.md), and what is not in it.</summary>
    [Theory]
    [InlineData(Reply.Ok, Reply.Ok, RemoteProblem.Public)]
    [InlineData(Reply.Ok, Reply.NotFound, RemoteProblem.Public)]
    [InlineData(Reply.AsksForAccount, Reply.NotFound, RemoteProblem.NoAccess)]
    [InlineData(Reply.AsksForAccount, Reply.Denied, RemoteProblem.NoAccess)]
    [InlineData(Reply.AsksForAccount, Reply.AsksForAccount, RemoteProblem.SignInFailed)]
    [InlineData(Reply.AsksForAccount, Reply.Expired, RemoteProblem.SignInFailed)]
    [InlineData(Reply.AsksForAccount, Reply.NoNetwork, RemoteProblem.Offline)]
    [InlineData(Reply.AsksForAccount, Reply.Broken, RemoteProblem.Offline)]
    [InlineData(Reply.AsksForAccount, Reply.Strange, RemoteProblem.Unexpected)]
    [InlineData(Reply.NoNetwork, Reply.Ok, RemoteProblem.Offline)]
    [InlineData(Reply.NoProxy, Reply.NoProxy, RemoteProblem.Offline)]
    [InlineData(Reply.NotFound, Reply.Ok, RemoteProblem.VisibilityUnknown)]
    [InlineData(Reply.Denied, Reply.Ok, RemoteProblem.VisibilityUnknown)]
    [InlineData(Reply.Strange, Reply.Ok, RemoteProblem.VisibilityUnknown)]
    public async Task Only_the_two_answers_of_a_private_repository_let_it_be_used(Reply anonymous, Reply signedIn, RemoteProblem problem)
    {
        var (versions, git) = Computer();
        git.Answer = command => !FolderGitHub.Is(command, "ls-remote") ? null : Of(FolderGitHub.IsAnonymous(command) ? anonymous : signedIn);

        var ex = await Fails(problem, () => versions.ConnectAsync(Target, None));
        await Fails(problem, () => versions.SendAsync(Target, "Vendas", Info(), Small(), null, None));

        Assert.DoesNotContain("CANARIO", ex.Message);
        Assert.DoesNotContain("fatal", ex.Message);
        Assert.DoesNotContain(git.Commands, c => FolderGitHub.Is(c, "push"));
    }

    /// <summary>Git writes the address, and the folder of the user, in what it says.</summary>
    [Theory]
    [InlineData("fatal: 'C:/Users/Russlan/schannel/too slow' não serve", RemoteProblem.Unexpected)]
    [InlineData("error: C:/Users/Russlan/crossland: bad object", RemoteProblem.Unexpected)]
    [InlineData("fatal: unable to access 'https://github.com/ana/vendas/': schannel: next InitializeSecurityContext failed", RemoteProblem.Offline)]
    [InlineData("fatal: unable to access 'https://github.com/ana/vendas/': SSL certificate problem: unable to get local issuer certificate", RemoteProblem.Offline)]
    public async Task A_name_does_not_change_what_was_answered(string said, RemoteProblem problem)
    {
        var (versions, git) = Computer();
        git.Answer = command => FolderGitHub.Is(command, "ls-remote") && !FolderGitHub.IsAnonymous(command) ? FolderGitHub.Fails(said) : null;
        await Fails(problem, () => versions.ConnectAsync(Target, None));
    }

    [Fact]
    public async Task One_that_became_public_at_the_last_moment_gets_nothing()
    {
        var (versions, git) = Computer();
        await versions.ConnectAsync(Target, None);
        git.Answer = command => FolderGitHub.IsAnonymous(command) && git.Commands.Any(c => FolderGitHub.Is(c, "fast-import")) ? Ok : null;

        await Fails(RemoteProblem.Public, () => versions.SendAsync(Target, "Vendas", Info(), Small(), null, None));

        Assert.DoesNotContain(git.Commands, c => FolderGitHub.Is(c, "push"));
        Assert.Empty(Commits());
    }

    [Fact]
    public async Task The_question_comes_right_before_each_sending()
    {
        var (versions, git) = Computer();
        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);

        var network = git.Commands.Where(c => FolderGitHub.Is(c, "ls-remote") || FolderGitHub.Is(c, "push")).ToList();
        var push = network.FindIndex(c => FolderGitHub.Is(c, "push"));
        Assert.True(FolderGitHub.IsAnonymous(network[push - 2]));
        Assert.Contains("credential.https://github.com/.username=ana-lima", network[push - 1].Arguments);
        var last = git.Commands.TakeWhile(c => !FolderGitHub.Is(c, "push")).Last();
        Assert.True(FolderGitHub.Is(last, "ls-remote"));
    }

    [Fact]
    public async Task Everything_that_uses_the_network_has_the_account_or_says_that_it_has_none()
    {
        var (versions, git) = Computer();
        var sent = await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        var other = Computer("outro");
        await other.Versions.FetchAsync(Target, sent, null, None);

        var network = git.Commands.Concat(other.Git.Commands).Where(c => c.Arguments.Any(a => a.StartsWith("https://", StringComparison.Ordinal))).ToList();
        Assert.All(network, c => Assert.True(c.Arguments[0] == "-c" && c.Arguments[1] is "credential.helper=" or "credential.https://github.com/.username=ana-lima"));
        Assert.All(network, c => Assert.Contains("https://github.com/ana/vendas", c.Arguments));
        Assert.All(git.Commands, c => Assert.False(c.MayOpenBrowser));
    }

    // ---------- accounts ----------

    [Fact]
    public async Task The_accounts_come_from_the_error_output_without_what_is_not_a_name()
    {
        var (versions, git) = Computer();
        git.Answer = _ => new GitResult(0, [], "warning: algo mudou\r\nana-lima\r\n\r\nana_empresa\r\ninfo: x\r\n");
        Assert.Equal(["ana-lima", "ana_empresa"], await versions.AccountsAsync(None));
    }

    [Fact]
    public async Task Without_the_credential_manager_the_message_says_what_to_install()
    {
        var (versions, git) = Computer();
        git.Answer = _ => FolderGitHub.Fails("git: 'credential-manager' is not a git command. See 'git --help'.", 1);
        Assert.Contains("Credential Manager", (await Fails(RemoteProblem.GitMissing, () => versions.AccountsAsync(None))).Message);
    }

    [Fact]
    public async Task An_account_that_is_not_signed_in_uses_no_network()
    {
        var (versions, git) = Computer();
        git.Accounts.Clear();
        var version = new RemoteVersion(new string('a', 40), "Vendas", Info()) { Author = "x" };

        await Fails(RemoteProblem.SignInFailed, () => versions.ConnectAsync(Target, None));
        await Fails(RemoteProblem.SignInFailed, () => versions.ListAsync(Target, "Vendas", None));
        await Fails(RemoteProblem.SignInFailed, () => versions.SendAsync(Target, "Vendas", Info(), Small(), null, None));
        await Fails(RemoteProblem.SignInFailed, () => versions.FetchAsync(Target, version, null, None));

        Assert.All(git.Commands, c => Assert.Equal(["credential-manager", "github", "list"], c.Arguments));
    }

    [Theory]
    [InlineData("ana-lima", "ana-lima,rui", "", "rui")] // a new one
    [InlineData("", "rui", "", "rui")]
    [InlineData("rui", "rui", "", "rui")] // the browser used the one that was here
    [InlineData("ana-lima,rui", "ana-lima,rui", "error: Account 'rui' already has credential; use --x to re-authenticate", "rui")]
    public async Task Signing_in_says_which_account(string before, string after, string said, string expected)
    {
        var (versions, git) = Computer();
        SignIn(git, before, after, new GitResult(said.Length > 0 ? -1 : 0, [], said));

        Assert.Equal(expected, await versions.SignInAsync(None));

        Assert.True(Assert.Single(git.Commands, c => c.MayOpenBrowser).Arguments is ["credential-manager", "github", "login", "--browser"]);
    }

    [Theory]
    [InlineData("ana-lima,rui", "ana-lima,rui", 0, "", RemoteProblem.SignInFailed)] // one of the two, and git does not say which
    [InlineData("", "", 0, "", RemoteProblem.SignInFailed)]
    [InlineData("", "", 1, "fatal: User cancelled", RemoteProblem.SignInFailed)]
    [InlineData("", "", 1, "fatal: Could not resolve host: github.com", RemoteProblem.Offline)]
    public async Task Signing_in_that_did_not_work_is_said(string before, string after, int code, string said, RemoteProblem problem)
    {
        var (versions, git) = Computer();
        SignIn(git, before, after, new GitResult(code, [], said));
        await Fails(problem, () => versions.SignInAsync(None));
    }

    private static void SignIn(FolderGitHub git, string before, string after, GitResult result)
    {
        Set(before);
        git.Answer = command =>
        {
            if (!FolderGitHub.Is(command, "login")) return null;
            Set(after);
            return result;
        };

        void Set(string accounts)
        {
            git.Accounts.Clear();
            git.Accounts.AddRange(accounts.Split(',', StringSplitOptions.RemoveEmptyEntries));
        }
    }

    [Fact]
    public async Task Signing_out_takes_only_that_account_and_is_fine_twice()
    {
        var (versions, git) = Computer();
        git.Accounts.Add("rui");

        await versions.SignOutAsync("Rui", None);
        await versions.SignOutAsync("rui", None);
        Assert.Equal(["ana-lima"], await versions.AccountsAsync(None));
        Assert.Single(git.Commands, c => FolderGitHub.Is(c, "logout"));

        git.Answer = command => FolderGitHub.Is(command, "logout") ? FolderGitHub.Fails("erro") : null;
        await Fails(RemoteProblem.Unexpected, () => versions.SignOutAsync("ana-lima", None));
    }

    // ---------- interrupted ----------

    /// <summary>A program of the repository "in GitHub" that tells that it started and does not end.</summary>
    private Task Hang(string hook)
    {
        var started = Path.Combine(Root, "comecou");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Remote, "hooks")).FullName, hook),
            $"#!/bin/sh\n: > '{started.Replace('\\', '/')}'\nwhile :; do sleep 1; done\n");
        return Task.Run(async () =>
        {
            for (var i = 0; i < 600 && !File.Exists(started); i++) await Task.Delay(50);
            Assert.True(File.Exists(started), "the sending did not start");
        });
    }

    /// <summary>GitHub has all of it and is still working: nobody can say that it will not arrive.</summary>
    [Fact]
    public async Task Cancelled_after_everything_went_and_before_it_is_there_the_end_is_not_known()
    {
        var hanging = Hang("pre-receive");
        var (versions, _) = Computer();
        using var cancel = new CancellationTokenSource();

        var sending = versions.SendAsync(Target, "Vendas", Info(), Small(), null, cancel.Token);
        await hanging;
        cancel.Cancel();

        await Fails(RemoteProblem.OutcomeUnknown, () => sending);
        Assert.Empty(Commits());
        await NothingRuns();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Writing objects:  99% (299/300)")]
    public async Task Cancelled_before_everything_went_it_did_not_arrive(string? said)
    {
        var (versions, git) = Computer();
        using var cancel = new CancellationTokenSource();
        git.Answer = command =>
        {
            if (!FolderGitHub.Is(command, "push")) return null;
            if (said is not null) command.Said!(said);
            cancel.Cancel();
            throw new OperationCanceledException(cancel.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => versions.SendAsync(Target, "Vendas", Info(), Small(), null, cancel.Token));

        Assert.True(FolderGitHub.Is(git.Commands.Last(), "push")); // no need to ask
    }

    [Theory]
    [InlineData("--filter=blob:limit=32k")]
    [InlineData("fetch")]
    [InlineData("ls-tree")]
    [InlineData("--batch")]
    public async Task Cancelled_while_it_comes_nothing_runs_and_the_next_one_works(string during)
    {
        await Computer("casa").Versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        var (versions, git) = Computer();
        using var cancel = new CancellationTokenSource();
        git.Before = command =>
        {
            if (FolderGitHub.Is(command, during)) cancel.CancelAfter(TimeSpan.FromMilliseconds(15));
            return Task.CompletedTask;
        };

        try { await versions.ListAsync(Target, "Vendas", cancel.Token); }
        catch (OperationCanceledException) { /* or it was faster */ }

        await NothingRuns();
        git.Before = _ => Task.CompletedTask;
        Assert.Single(await versions.ListAsync(Target, "Vendas", None));
    }

    [Fact]
    public async Task Cancelled_too_late_the_version_is_returned()
    {
        var hanging = Hang("post-receive"); // GitHub already has it, but did not answer
        var (versions, _) = Computer();
        using var cancel = new CancellationTokenSource();

        var sending = versions.SendAsync(Target, "Vendas", Info(), Small(), null, cancel.Token);
        await hanging;
        cancel.Cancel();

        Assert.Equal((await sending).Id, Assert.Single(Commits()));
        await NothingRuns();
    }

    [Fact]
    public async Task Cancelled_too_late_and_with_another_one_after_it_is_still_found()
    {
        var hanging = Hang("post-receive");
        var (versions, git) = Computer("casa");
        using var cancel = new CancellationTokenSource();
        var pushed = false;
        git.Before = async command =>
        {
            pushed |= FolderGitHub.Is(command, "push");
            if (!pushed || !FolderGitHub.Is(command, "ls-remote")) return;
            pushed = false;
            File.Delete(Path.Combine(Remote, "hooks", "post-receive"));
            await Computer("trabalho").Versions.SendAsync(Target, "Vendas", Info(20), Small("outro"), null, None);
        };

        var sending = versions.SendAsync(Target, "Vendas", Info(), Small(), null, cancel.Token);
        await hanging;
        cancel.Cancel();

        Assert.Equal((await sending).Id, Commits()[0]);
        Assert.Equal(2, Commits().Count);
    }

    [Fact]
    public async Task Cancelled_and_without_an_answer_the_end_is_not_known()
    {
        var hanging = Hang("post-receive");
        var (versions, git) = Computer();
        using var cancel = new CancellationTokenSource();
        git.Answer = command => cancel.IsCancellationRequested && FolderGitHub.Is(command, "ls-remote") ? NoNetwork : null;

        var sending = versions.SendAsync(Target, "Vendas", Info(), Small(), null, cancel.Token);
        await hanging;
        cancel.Cancel();

        await Fails(RemoteProblem.OutcomeUnknown, () => sending);

        // It had arrived. Sending again finds it instead of putting a second one.
        git.Answer = _ => null;
        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        Assert.Single(Commits());
    }

    [Theory]
    [InlineData(true, 100, null)] // the network fell after it arrived
    [InlineData(false, 100, RemoteProblem.OutcomeUnknown)]
    [InlineData(false, 40, RemoteProblem.Offline)]
    public async Task A_sending_that_lost_the_network_is_checked(bool arrived, int percent, RemoteProblem? problem)
    {
        var (versions, git) = Computer();
        var commit = "";
        git.Answer = command =>
        {
            if (!FolderGitHub.Is(command, "push")) return null;
            commit = command.Arguments[^1].Split(':')[0];
            command.Said!($"Writing objects: {percent,3}% (9/9)");
            if (arrived) GitWith(null, "fetch", "--quiet", $"file:///{command.Repository!.Replace('\\', '/')}", $"{commit}:refs/heads/main");
            return FolderGitHub.Fails("error: RPC failed; curl 56 Recv failure: Connection was reset\nfatal: the remote end hung up unexpectedly", 1);
        };

        var sending = () => versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);

        if (problem is { } expected) await Fails(expected, sending);
        else
        {
            var sent = await sending();
            Assert.Equal(commit, sent.Id);
        }
    }

    [Fact]
    public async Task Cancelled_before_sending_nothing_is_asked_nor_left()
    {
        var (versions, git) = Computer();
        using var cancel = new CancellationTokenSource();
        git.Before = command =>
        {
            if (FolderGitHub.Is(command, "fast-import")) cancel.Cancel();
            return Task.CompletedTask;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => versions.SendAsync(Target, "Vendas", Info(), Small(), null, cancel.Token));

        Assert.DoesNotContain(git.Commands, c => FolderGitHub.Is(c, "push"));
        Assert.Empty(Commits());
        // And the next one works.
        git.Before = _ => Task.CompletedTask;
        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        Assert.Single(Commits());
    }

    [Fact]
    public async Task A_folder_that_cannot_be_used_is_said_without_its_path()
    {
        File.WriteAllText(Path.Combine(Root, "este"), "um arquivo no lugar da pasta");
        var ex = await Fails(RemoteProblem.Unexpected, () => Computer().Versions.ConnectAsync(Target, None));
        Assert.DoesNotContain("este\\", ex.Message);
        Assert.DoesNotContain(Root, ex.ToString());
    }
}
