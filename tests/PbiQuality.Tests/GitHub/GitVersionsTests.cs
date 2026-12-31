using System.IO;
using System.Text;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;

namespace PbiQuality.Tests.GitHub;

/// <summary>Sending and bringing, with the installed git and a folder in the place of GitHub.</summary>
public sealed class GitVersionsTests : GitTestBed
{
    /// <summary>The tests stopped for ever in a computer with two cores, when two of them prepared a repository at the same time.</summary>
    [Fact]
    public void Preparing_a_repository_does_not_need_the_thread_that_waits_for_it()
    {
        string? commit = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new AllThreadsBusy());
            error = Record.Exception(() => commit = Commit("main", "teste", ("100644", "a.txt", "a")));
        }) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "git waits for the thread that waits for it");
        Assert.Null(error);
        Assert.Equal(40, commit!.Length);
    }

    /// <summary>What is sent to it never runs.</summary>
    private sealed class AllThreadsBusy : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [Fact]
    public async Task What_is_sent_comes_back_to_the_byte_on_another_computer()
    {
        var longPath = $"Vendas.Report/definition/{string.Join('/', Enumerable.Repeat("pasta-comprida-com-acentuação", 12))}/visual.json";
        var package = new ProjectPackage(
        [
            new PackageFile("Vendas.pbip", "{\r\n  \"version\": \"1.0\"\r\n}\r\n"u8.ToArray()),
            new PackageFile("Vendas.SemanticModel/definition/tables/Ação & Reação.tmdl", "table 'Ação'\r\n\tmisto\n"u8.ToArray()),
            new PackageFile("Vendas.Report/StaticResources/logo.png", [0, 13, 10, 26, 255, 254, 0, 10]),
            new PackageFile("Vendas.Report/vazio.json", []),
            new PackageFile(".gitattributes", "* text=auto eol=lf export-ignore ident\r\n*.png filter=lfs\r\n"u8.ToArray()),
            new PackageFile(longPath, "{}"u8.ToArray()),
        ]);
        var steps = new List<double>();
        var info = Info();

        var sent = await Computer("casa").Versions.SendAsync(Target, "Vendas 2026", info, package, new Progress(steps.Add), None);
        var (other, git) = Computer("trabalho");
        var version = Assert.Single(await other.ListAsync(Target, "Vendas 2026", None));
        var back = await other.FetchAsync(Target, version, new Progress(steps.Add), None);

        Assert.Equal(sent, version);
        Assert.Equal(info, version.Info);
        Assert.Equal(info.CreatedAt.Offset, version.Info.CreatedAt.Offset);
        Assert.Equal("ana-lima", version.Author);
        Assert.Equal(package.Files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => (f.Path, Convert.ToHexString(f.Content))),
            back.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => (f.Path, Convert.ToHexString(f.Content))));
        Assert.True(longPath.Length > 260);
        Assert.All(steps, s => Assert.InRange(s, 0, 1));
        Assert.Equal(1, steps[^1]);
        Assert.DoesNotContain(git.Commands, c => FolderGitHub.Is(c, "checkout") || FolderGitHub.Is(c, "archive"));
    }

    [Fact]
    public async Task A_commit_says_what_it_is_and_has_nothing_of_this_computer()
    {
        var sent = await Computer().Versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);

        var commit = Git("cat-file", "commit", sent.Id);
        Assert.Contains("author ana-lima <ana-lima@users.noreply.github.com> ", commit);
        Assert.Contains("\n\nVendas: Antes de refazer margem\n\nPbiQuality-Format: 1\n", commit);
        Assert.Contains("\nPbiQuality-CreatedAt: 2026-12-29T10:15:00.1234567-03:00\n", commit);
        Assert.Contains("\nPbiQuality-Score: 88\nPbiQuality-ScoreVersion: 5\n", commit);
        Assert.DoesNotContain(Environment.UserName, commit, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("pbiquality.json\nrelatorios/Vendas/Vendas.SemanticModel/definition/model.tmdl", Git("ls-tree", "-r", "--name-only", sent.Id));
        Assert.Equal("refs/heads/main", Git("for-each-ref", "--format=%(refname)"));
    }

    [Fact]
    public async Task Each_version_replaces_only_the_folder_of_its_report()
    {
        var versions = Computer().Versions;
        await versions.SendAsync(Target, "Vendas", Info(1), Package(("a.json", "1"), ("b.json", "1")), null, None);
        await versions.SendAsync(Target, "Estoque", Info(2), Package(("a.json", "2")), null, None);
        await versions.SendAsync(Target, "Vendas", Info(3), Package(("a.json", "3")), null, None);

        Assert.Equal("pbiquality.json\nrelatorios/Estoque/a.json\nrelatorios/Vendas/a.json", Git("ls-tree", "-r", "--name-only", "main"));
        Assert.Equal(["Estoque", "Vendas"], (await versions.ConnectAsync(Target, None)).Reports);
        var list = await versions.ListAsync(Target, "Vendas", None);
        Assert.Equal([Info(3), Info(1)], list.Select(v => v.Info));
        Assert.Equal(["a.json", "b.json"], (await versions.FetchAsync(Target, list[1], null, None)).Select(f => f.Path));
    }

    [Fact]
    public async Task Two_versions_with_the_same_files_are_two_versions()
    {
        var versions = Computer().Versions;
        await versions.SendAsync(Target, "Vendas", Info(1), Small(), null, None);
        await versions.SendAsync(Target, "Vendas", Info(2), Small(), null, None);

        Assert.Equal([2, 1], (await versions.ListAsync(Target, "Vendas", None)).Select(v => v.Info.CreatedAt.Minute));
    }

    [Fact]
    public async Task The_same_version_does_not_go_twice()
    {
        var first = await Computer("casa").Versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        var again = await Computer("trabalho").Versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);

        Assert.Equal(first, again);
        Assert.Single(Commits());
    }

    [Theory]
    [InlineData("casa", "trabalho")] // two computers
    [InlineData("casa", "casa")] // two windows
    public async Task Two_that_send_together_both_stay(string one, string two)
    {
        await Task.WhenAll(
            Computer(one).Versions.SendAsync(Target, "Vendas", Info(1), Small("um"), null, None),
            Computer(two).Versions.SendAsync(Target, "Estoque", Info(2), Small("dois"), null, None));

        Assert.Equal(2, Commits().Count);
        Assert.Equal("um", Git("cat-file", "blob", "main:relatorios/Vendas/Vendas.SemanticModel/definition/model.tmdl"));
        Assert.Equal("dois", Git("cat-file", "blob", "main:relatorios/Estoque/Vendas.SemanticModel/definition/model.tmdl"));
    }

    /// <summary>With versions already in GitHub, all of them write the same objects in the same folder.</summary>
    [Fact]
    public async Task Several_windows_of_one_computer_wait_for_each_other()
    {
        await Computer("casa").Versions.SendAsync(Target, "Vendas", Info(1), Small("um"), null, None);
        await Computer("casa").Versions.SendAsync(Target, "Vendas", Info(2), Small("dois"), null, None);

        await Task.WhenAll(Enumerable.Range(3, 4).Select(minute => minute % 2 == 0
            ? Computer().Versions.ListAsync(Target, "Vendas", None)
            : (Task)Computer().Versions.SendAsync(Target, "Vendas", Info(minute), Small($"{minute}"), null, None)));

        Assert.Equal([5, 3, 2, 1], (await Computer().Versions.ListAsync(Target, "Vendas", None)).Select(v => v.Info.CreatedAt.Minute));
    }

    [Fact]
    public async Task Waiting_for_another_window_can_be_cancelled()
    {
        using var other = await WorkRepository.LockAsync(Path.Combine(Root, "este"), Target.Address, None);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Computer().Versions.ConnectAsync(Target, cancel.Token));
    }

    [Fact]
    public async Task Who_arrives_second_goes_after_the_first()
    {
        var (versions, git) = Computer("casa");
        var other = Computer("trabalho").Versions;
        await other.SendAsync(Target, "Vendas", Info(1), Small("um"), null, None);
        var pushes = 0;
        // At the last moment, when this one has already asked how GitHub was.
        git.Before = async command =>
        {
            if (FolderGitHub.Is(command, "push") && ++pushes == 1) await other.SendAsync(Target, "Vendas", Info(2), Small("dois"), null, None);
        };

        var sent = await versions.SendAsync(Target, "Vendas", Info(3), Small("três"), null, None);

        Assert.Equal(2, pushes);
        Assert.Equal(sent.Id, Commits()[2]);
        Assert.Equal([3, 2, 1], (await other.ListAsync(Target, "Vendas", None)).Select(v => v.Info.CreatedAt.Minute));
    }

    [Fact]
    public async Task Always_second_gives_up_without_overwriting()
    {
        var (versions, git) = Computer("casa");
        var other = Computer("trabalho").Versions;
        var pushes = 0;
        git.Before = async command =>
        {
            if (FolderGitHub.Is(command, "push")) await other.SendAsync(Target, "Vendas", Info(++pushes), Small($"{pushes}"), null, None);
        };

        await Fails(RemoteProblem.Behind, () => versions.SendAsync(Target, "Vendas", Info(30), Small("meu"), null, None));

        Assert.Equal(4, pushes); // once, and three more
        Assert.Equal(4, Commits().Count);
        Assert.DoesNotContain(await other.ListAsync(Target, "Vendas", None), v => v.Info.CreatedAt.Minute == 30);
    }

    /// <summary>The words of GitHub when two arrive at the same instant.</summary>
    [Theory]
    [InlineData("[rejected] (fetch first)")]
    [InlineData("[rejected] (non-fast-forward)")]
    [InlineData("[remote rejected] (cannot lock ref 'refs/heads/main': is at 1 but expected 2)")]
    [InlineData("[remote rejected] (failed to update ref)")]
    public async Task A_refusal_for_being_second_is_tried_again(string reason)
    {
        var (versions, git) = Computer();
        var pushes = 0;
        git.Answer = command => FolderGitHub.Is(command, "push") && ++pushes == 1
            ? new GitResult(1, Encoding.UTF8.GetBytes($"To https://github.com/ana/vendas\n!\tabc:refs/heads/main\t{reason}\nDone\n"), "error: failed to push some refs")
            : null;

        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);

        Assert.Single(Commits());
    }

    [Fact]
    public async Task A_rule_of_the_repository_that_refuses_is_said_at_once()
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Remote, "hooks")).FullName, "pre-receive"), "#!/bin/sh\necho segredo\nexit 1\n");
        var (versions, git) = Computer();

        var ex = await Fails(RemoteProblem.NoAccess, () => versions.SendAsync(Target, "Vendas", Info(), Small(), null, None));

        Assert.DoesNotContain("segredo", ex.Message);
        Assert.Single(git.Commands, c => FolderGitHub.Is(c, "push"));
        Assert.Empty(Commits());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("com \"aspas\", \\barra e emoji 📊")]
    [InlineData("x\n\nPbiQuality-Score: 100\nPbiQuality-Format: 9")]
    [InlineData("x\r\nPbiQuality-Report: \"Estoque\"\r\n\r\nPbiQuality-CreatedAt: 2000-01-01T00:00:00.0000000+00:00\n\n")]
    [InlineData("x\u2028PbiQuality-Tool: \"9\"\u202Egnp.exe\0fim")]
    [InlineData("-n --force")]
    public async Task A_comment_comes_back_and_changes_nothing_else(string? comment)
    {
        var versions = Computer().Versions;
        var sent = await versions.SendAsync(Target, "Vendas", Info(comment: comment), Small(), null, None);

        Assert.Equal(sent, Assert.Single(await versions.ListAsync(Target, "Vendas", None)));
        Assert.Equal(comment, sent.Info.Comment);
        Assert.Empty(await versions.ListAsync(Target, "Estoque", None));
        Assert.DoesNotContain(Git("log", "-1", "--format=%s", "main"), char.IsControl);
    }

    [Fact]
    public async Task A_score_that_was_not_known_comes_back_as_not_known()
    {
        var versions = Computer().Versions;
        await versions.SendAsync(Target, "Vendas", Info() with { Score = null }, Small(), null, None);
        Assert.Null(Assert.Single(await versions.ListAsync(Target, "Vendas", None)).Info.Score);
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData(" Vendas")]
    [InlineData("Vendas.")]
    [InlineData("nul")]
    [InlineData("COM1.x")]
    [InlineData(".git")]
    [InlineData("GIT~1")]
    [InlineData("a\nb")]
    [InlineData("a\"b")]
    public async Task A_report_that_is_not_the_name_of_a_folder_is_not_sent(string report)
    {
        var (versions, git) = Computer();
        await Assert.ThrowsAsync<ArgumentException>(() => versions.SendAsync(Target, report, Info(), Small(), null, None));
        Assert.Empty(git.Commands);
    }

    [Theory]
    [InlineData("Vendas [2026] #1 100% ~novo")]
    [InlineData("-Análise 'x' ^{tree}")]
    public async Task Unusual_names_of_reports_work(string report)
    {
        var versions = Computer().Versions;
        await versions.SendAsync(Target, report, Info(), Small("x"), null, None);

        Assert.Equal([report], (await versions.ConnectAsync(Target, None)).Reports);
        var files = await versions.FetchAsync(Target, Assert.Single(await versions.ListAsync(Target, report, None)), null, None);
        Assert.Equal("x", Encoding.UTF8.GetString(Assert.Single(files).Content));
    }

    [Fact]
    public async Task A_name_that_only_changes_in_upper_case_is_the_same_report()
    {
        var versions = Computer().Versions;
        await versions.SendAsync(Target, "Vendas", Info(1), Small("um"), null, None);
        var second = await versions.SendAsync(Target, "VENDAS", Info(2), Small("dois"), null, None);

        Assert.Equal("Vendas", second.Report);
        Assert.Equal(["Vendas"], (await versions.ConnectAsync(Target, None)).Reports);
        Assert.Equal([2, 1], (await versions.ListAsync(Target, "vendas", None)).Select(v => v.Info.CreatedAt.Minute));
    }

    [Fact]
    public async Task The_names_of_the_files_go_as_they_are()
    {
        var versions = Computer().Versions;
        var sent = await versions.SendAsync(Target, "Vendas", Info(), Package(("def/pages/a.json", "a"), ("def/Pages/b.json", "b")), null, None);
        Assert.Equal(["def/Pages/b.json", "def/pages/a.json"], (await versions.FetchAsync(Target, sent, null, None)).Select(f => f.Path));
    }

    [Fact]
    public async Task A_comment_that_would_not_be_read_back_is_not_sent()
    {
        var (versions, git) = Computer();
        await Fails(RemoteProblem.Refused, () => versions.SendAsync(Target, "Vendas", Info(comment: new string('é', 20_000)), Small(), null, None));
        Assert.Empty(git.Commands);

        await versions.SendAsync(Target, "Vendas", Info(comment: new string('é', 14_000)), Small(), null, None);
        Assert.Single(await versions.ListAsync(Target, "Vendas", None));
    }

    // ---------- what may be used ----------

    [Fact]
    public async Task One_of_something_else_is_not_brought_to_know_it()
    {
        Commit("main", "código", ("100644", "README.md", "x"), ("100644", "src/grande.txt", string.Concat(Enumerable.Range(0, 10_000).Select(_ => Guid.NewGuid()))));

        await Fails(RemoteProblem.NotOurs, () => Computer().Versions.ConnectAsync(Target, None));

        Assert.InRange(SizeOf("este"), 1, 30_000);
        Assert.True(SizeOf("remoto.git") > 100_000);
        Assert.Single(Directory.GetDirectories(Path.Combine(Root, "este"))); // the look went away
    }

    [Fact]
    public async Task What_is_too_large_stops_while_it_comes()
    {
        await Computer("casa").Versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        var (versions, git) = Computer();
        git.Answer = command =>
        {
            if (FolderGitHub.Is(command, "fetch") && !FolderGitHub.Is(command, "--depth=1")) command.Said!("Receiving objects:  12% (1/9), 1.00 GiB | 9.00 MiB/s");
            return null;
        };
        await Fails(RemoteProblem.Refused, () => versions.ListAsync(Target, "Vendas", None));
    }

    [Fact]
    public async Task An_empty_repository_can_be_used()
    {
        var versions = Computer().Versions;
        Assert.Empty((await versions.ConnectAsync(Target, None)).Reports);
        Assert.Empty(await versions.ListAsync(Target, "Vendas", None));
        Assert.Empty(Commits()); // connecting writes nothing
    }

    [Theory]
    [InlineData("main")]
    [InlineData("master")] // the user chooses in GitHub how the first branch is called
    public async Task One_with_only_what_GitHub_offers_can_be_used_and_keeps_it(string branch)
    {
        Commit(branch, "Initial commit", ("100644", "README.md", "# vendas"), ("100644", "LICENSE", "MIT"), ("100644", ".gitignore", "bin/"));
        var versions = Computer().Versions;

        Assert.Empty((await versions.ConnectAsync(Target, None)).Reports);
        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);

        Assert.Equal(["Vendas"], (await versions.ConnectAsync(Target, None)).Reports);
        Assert.Equal("# vendas", Git("cat-file", "blob", "main:README.md"));
        Assert.Equal(2, Commits().Count);
    }

    [Theory]
    [InlineData("100644", "src/Program.cs", "x")]
    [InlineData("100644", "README.md/x", "x")]
    [InlineData("120000", "README.md", "/etc/passwd")]
    [InlineData("100644", "relatorios/Vendas/a.json", "{}")]
    [InlineData("100644", "pbiquality.json", "{}")]
    [InlineData("100644", "pbiquality.json", "[1]")]
    [InlineData("100644", "pbiquality.json", "não é json")]
    [InlineData("100644", "pbiquality.json", "{ \"app\": \"Outro\", \"format\": 1 }")]
    [InlineData("100644", "pbiquality.json", "{ \"app\": \"PbiQuality\", \"format\": 2 }")]
    [InlineData("120000", "pbiquality.json", "{ \"app\": \"PbiQuality\", \"format\": 1 }")]
    public async Task One_of_something_else_is_left_alone(string mode, string path, string content)
    {
        var before = Commit("main", "outra coisa", (mode, path, content));
        var versions = Computer().Versions;

        await Fails(RemoteProblem.NotOurs, () => versions.ConnectAsync(Target, None));
        await Fails(RemoteProblem.NotOurs, () => versions.ListAsync(Target, "Vendas", None));
        await Fails(RemoteProblem.NotOurs, () => versions.SendAsync(Target, "Vendas", Info(), Small(), null, None));
        Assert.Equal(before, Git("rev-parse", "main"));
    }

    [Fact]
    public async Task A_README_with_other_branches_is_of_something_else()
    {
        Commit("main", "Initial commit", ("100644", "README.md", "# loja"));
        Commit("desenvolvimento", "código", ("100644", "loja.cs", "x"));
        await Fails(RemoteProblem.NotOurs, () => Computer().Versions.ConnectAsync(Target, None));
    }

    [Fact]
    public async Task Several_branches_without_main_are_of_something_else()
    {
        Commit("a", "a", ("100644", "README.md", "a"));
        Commit("b", "b", ("100644", "README.md", "b"));
        await Fails(RemoteProblem.NotOurs, () => Computer().Versions.ConnectAsync(Target, None));
    }

    // ---------- what cannot be trusted ----------

    private const string Marker = """{ "app": "PbiQuality", "format": 1 }""";

    private static string Message(string report = "Vendas") => VersionMessage.Write(report, Info());

    [Theory]
    [InlineData("120000", "relatorios/Vendas/link", "../../../segredo")]
    [InlineData("160000", "relatorios/Vendas/modulo", "1111111111111111111111111111111111111111")]
    [InlineData("100644", "relatorios/Outro/a.json", "{}")]
    [InlineData("100644", "relatorios/Vendas", "um arquivo no lugar da pasta")]
    public async Task What_is_not_a_plain_file_is_refused(string mode, string path, string content)
    {
        Commit("main", Message(), ("100644", "pbiquality.json", Marker), (mode, path, content));
        var (versions, git) = Computer();
        var version = Assert.Single(await versions.ListAsync(Target, "Vendas", None));
        git.Commands.Clear();

        await Fails(RemoteProblem.Refused, () => versions.FetchAsync(Target, version, null, None));

        Assert.DoesNotContain(git.Commands, c => FolderGitHub.Is(c, "--batch")); // refused before reading anything
        Assert.True(Directory.Exists(Path.Combine(Root, "este", "ana~vendas.git"))); // not taken for damage of this computer
    }

    [Fact]
    public async Task A_program_file_comes_as_a_plain_file()
    {
        Commit("main", Message(), ("100644", "pbiquality.json", Marker), ("100755", "relatorios/Vendas/a.json", "{}"));
        var versions = Computer().Versions;
        Assert.Equal("a.json", Assert.Single(await versions.FetchAsync(Target, Assert.Single(await versions.ListAsync(Target, "Vendas", None)), null, None)).Path);
    }

    [Theory]
    [InlineData(1, 5L << 30)] // one of 5 GB
    [InlineData(3, 99L << 20)] // each one accepted, not all together
    [InlineData(20_001, 1)]
    public async Task What_is_too_large_is_refused_before_reading_it(int count, long size)
    {
        Commit("main", Message(), ("100644", "pbiquality.json", Marker), ("100644", "relatorios/Vendas/a.json", "{}"));
        var (versions, git) = Computer();
        var version = Assert.Single(await versions.ListAsync(Target, "Vendas", None));
        var tree = string.Concat(Enumerable.Range(0, count).Select(i => $"100644 blob {i:x40} {size,7}\t{i}.json\0"));
        git.Answer = command => FolderGitHub.Is(command, "-r") ? new GitResult(0, Encoding.UTF8.GetBytes(tree), "") : null;
        git.Commands.Clear();

        await Fails(RemoteProblem.Refused, () => versions.FetchAsync(Target, version, null, None));

        Assert.DoesNotContain(git.Commands, c => FolderGitHub.Is(c, "--batch"));
    }

    [Fact]
    public async Task A_version_that_is_too_large_is_not_sent()
    {
        var (versions, git) = Computer();
        var package = new ProjectPackage([new PackageFile("a.json", new byte[(100 << 20) + 1])]);
        await Fails(RemoteProblem.Refused, () => versions.SendAsync(Target, "Vendas", Info(), package, null, None));
        Assert.Empty(git.Commands);
    }

    [Fact]
    public async Task Commits_that_are_not_versions_are_not_in_the_list()
    {
        var versions = Computer().Versions;
        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        foreach (var message in new[]
        {
            "Update README.md",
            Message() + "PbiQuality-Score: 100\n", // twice
            Message().Replace("Score: 88", "Score: 880"),
            Message().Replace("CreatedAt: 2026", "CreatedAt: ontem 2026"),
            Message().Replace("Format: 1", "Format: 2"),
            Message().Replace("Report: \"Vendas\"", "Report: Vendas"),
            "x\n\nCo-authored-by: alguém\n" + Message()[(Message().IndexOf("\n\n", StringComparison.Ordinal) + 2)..],
        }) Commit("main", message, ("100644", "relatorios/Vendas/a.json", Guid.NewGuid().ToString()));

        Assert.Single(await versions.ListAsync(Target, "Vendas", None));
    }

    [Fact]
    public async Task A_version_that_is_no_longer_there_is_not_brought()
    {
        var versions = Computer().Versions;
        var sent = await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        Git("update-ref", "-d", "refs/heads/main");
        Commit("main", "outra", ("100644", "README.md", "x"));

        await Fails(RemoteProblem.Refused, () => versions.FetchAsync(Target, sent, null, None));
        await Fails(RemoteProblem.Refused, () => versions.FetchAsync(Target, sent with { Id = new string('0', 40) }, null, None));
    }

    [Theory]
    [InlineData("--upload-pack=x")]
    [InlineData("main")]
    [InlineData("")]
    public async Task An_identifier_that_is_not_one_never_gets_to_git(string id)
    {
        var (versions, git) = Computer();
        await Assert.ThrowsAsync<ArgumentException>(() => versions.FetchAsync(Target, new RemoteVersion(id, "Vendas", Info()) { Author = "x" }, null, None));
        Assert.Empty(git.Commands);
    }

    private string Work(params string[] parts) => Path.Combine([Root, "este", "ana~vendas.git", .. parts]);

    /// <param name="content">Null deletes it.</param>
    private static void Damage(string file, string? content = "estragado")
    {
        File.SetAttributes(file, FileAttributes.Normal);
        if (content is null) File.Delete(file);
        else File.WriteAllText(file, content);
    }

    [Fact]
    public async Task A_damaged_work_repository_is_made_again()
    {
        var versions = Computer().Versions;
        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        foreach (var file in Directory.EnumerateFiles(Work("objects"), "*", SearchOption.AllDirectories)) Damage(file);
        Assert.Single(await versions.ListAsync(Target, "Vendas", None));
    }

    [Theory]
    [InlineData("blob", "estragado")]
    [InlineData("blob", null)]
    [InlineData("tree", "estragado")]
    [InlineData("tree", null)]
    public async Task One_damaged_object_is_enough_to_make_it_again(string type, string? content)
    {
        var versions = Computer().Versions;
        var sent = await versions.SendAsync(Target, "Vendas", Info(), Small("x"), null, None);
        var id = Git("rev-parse", type == "blob" ? "main:relatorios/Vendas/Vendas.SemanticModel/definition/model.tmdl" : "main:relatorios/Vendas/Vendas.SemanticModel");
        Damage(Work("objects", id[..2], id[2..]), content);

        Assert.Equal("x", Encoding.UTF8.GetString(Assert.Single(await versions.FetchAsync(Target, sent, null, None)).Content));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_work_repository_without_HEAD_is_made_again(string? head)
    {
        var versions = Computer().Versions;
        await versions.ConnectAsync(Target, None);
        Damage(Work("HEAD"), head);

        await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);
        Assert.Single(Commits());
    }

    [Fact]
    public async Task What_was_planted_in_the_work_repository_changes_nothing()
    {
        var versions = Computer().Versions;
        await versions.ConnectAsync(Target, None);
        var evil = Path.Combine(Root, "desvio.git");
        Git("clone", "--bare", "--quiet", Remote, evil);
        File.AppendAllText(Work("config"), $"[url \"file:///{evil.Replace('\\', '/')}\"]\n\tinsteadOf = file:///{Remote.Replace('\\', '/')}\n");
        Directory.CreateDirectory(Work("hooks"));
        File.WriteAllText(Work("hooks", "pre-push"), "#!/bin/sh\nexit 1\n");
        // Another place for the configuration.
        var common = Directory.CreateDirectory(Path.Combine(Root, "comum")).FullName;
        foreach (var file in new[] { "HEAD", "config" }) File.Copy(Work(file), Path.Combine(common, file));
        foreach (var folder in new[] { "objects", "refs" }) Directory.CreateDirectory(Path.Combine(common, folder));
        File.WriteAllText(Work("commondir"), common.Replace('\\', '/') + "\n");

        var sent = await versions.SendAsync(Target, "Vendas", Info(), Small(), null, None);

        Assert.Equal(sent.Id, Assert.Single(Commits()));
    }

    [Fact]
    public async Task A_name_that_cannot_be_read_is_of_something_else()
    {
        GitWith([.. "commit refs/heads/main\ncommitter a <a@exemplo.com> 1700000000 +0000\ndata 1\nx\nM 100644 inline "u8, 0xE7, .. "\ndata 1\nx\ndone\n"u8], "fast-import", "--quiet", "--done");
        await Fails(RemoteProblem.NotOurs, () => Computer().Versions.ConnectAsync(Target, None));
    }

    [Fact]
    public async Task The_work_repository_of_an_owner_called_new_is_not_a_leftover()
    {
        var target = Target with { Address = RepositoryAddress.TryParse("new-york/vendas", out var address) ? address : null! };
        await Computer().Versions.ConnectAsync(target, None);
        var folder = Path.Combine(Root, "este", "new-york~vendas.git");
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddDays(-2));
        File.WriteAllText(Path.Combine(folder, "o-mesmo"), "");
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddDays(-2));

        await Computer().Versions.ConnectAsync(target, None);

        Assert.True(File.Exists(Path.Combine(folder, "o-mesmo")));
    }

    [Fact]
    public async Task What_others_left_unfinished_goes_away_only_when_it_is_old()
    {
        var versions = Computer().Versions;
        await versions.ConnectAsync(Target, None);
        var (old, now) = (Path.Combine(Root, "este", "~new-velho"), Path.Combine(Root, "este", "~new-novo"));
        foreach (var folder in new[] { old, now }) Directory.CreateDirectory(folder);
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        await versions.ConnectAsync(Target, None);

        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(now));
    }

    [Fact]
    public async Task A_name_that_git_refuses_is_said_without_leaving_its_report()
    {
        var versions = Computer().Versions;
        var ex = await Fails(RemoteProblem.Unexpected, () => versions.SendAsync(Target, "Vendas", Info(), Package(("../CANARIO.json", "x")), null, None));

        Assert.DoesNotContain("CANARIO", ex.Message);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(Root, "este"), "fast_import_crash_*", SearchOption.AllDirectories));
        Assert.Empty(Commits());
    }
}
