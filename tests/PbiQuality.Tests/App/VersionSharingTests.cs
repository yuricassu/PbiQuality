using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Analysis.Versions;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.Files.Versions;
using PbiQuality.GitHub;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Files;
using PbiQuality.Tests.GitHub;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

/// <summary>The real service, with real versions on the disk and the installed git; only GitHub is a folder. Made up data only.</summary>
public sealed class VersionSharingTests : GitTestBed
{
    private const string Password = "S3gredo!Falso";

    /// <summary>What one computer has: the project, what PbiQuality keeps and its git.</summary>
    private sealed class Desk
    {
        public required string File { get; init; }
        public required VersionStore Store { get; init; }
        public required VersionKeyStore Keys { get; init; }
        public required RemoteLinkStore Links { get; init; }
        public required FolderGitHub Git { get; init; }
        public required VersionSharing Sharing { get; init; }

        public VersionContent Read(string? file = null)
        {
            var print = Keys.Get();
            var folder = ProjectFiles.ReadModel(ProjectFiles.Locate(file ?? File), None);
            return VersionContent.Of(print, VersionReader.ReadModel(folder, print), new ReportService().ReadAsync(file ?? File, print, None).GetAwaiter().GetResult().Snapshot);
        }

        public async Task<VersionEntry> KeepAsync(int minute = 15, bool withCopy = true)
        {
            var copy = withCopy ? ProjectArchive.Of(File) : null;
            var content = Read();
            return await Store.SaveAsync(new VersionManifest
            {
                File = File, CreatedAt = new DateTime(2026, 12, 29, 10, minute, 0, DateTimeKind.Local).AddTicks(1234567), Comment = "Antes de refazer margem", ToolVersion = "2.3.0", KeyId = content.KeyId,
                Score = 88, ScoreVersion = 5, Copy = copy is null ? null : new CopyInfo(copy.Kind, copy.Files.Count, copy.Size, HasSecret: false),
            }, content, copy, null, None);
        }

        public async Task<SharingLink> LinkAsync(string report = "vendas") => await Sharing.LinkAsync(File, await Sharing.ConnectAsync(Target, None), report);
        public async Task<VersionEntry> TheOneAsync() => Assert.Single(await Store.ListAsync(File));
    }

    private static Dictionary<string, byte[]> Project() => SampleProject.New()
        .With("vendas.SemanticModel/definition/tables/Ação.tmdl", """
            table 'Ação'
            	measure Total = SUM('Ação'[Valor])
            	column Valor
            		dataType: double
            		sourceColumn: Valor
            	partition 'Ação' = m
            		mode: import
            		source =
            				let
            				    Fonte = Sql.Database("srv-inventado", "vendas"),
            				    Tabela = Fonte{[Schema="dbo",Item="Acao"]}[Data]
            				in
            				    Tabela
            """)
        .With("vendas.SemanticModel/definition/tables/B b.tmdl", """
            table 'B b'
            	column Nome
            		dataType: string
            		sourceColumn: Nome
            	partition 'B b' = m
            		mode: import
            		source = #table(type table [Nome = text], {{"a"}})
            """)
        .With("vendas.SemanticModel/definition/roles/Vendedor.tmdl", """
            role Vendedor
            	modelPermission: read
            	tablePermission 'B b' = [Nome] = USERPRINCIPALNAME()
            """);

    private static Dictionary<string, byte[]> WithQuery(string m) => Project().With("vendas.SemanticModel/definition/expressions.tmdl", $"expression Consulta = {m}\n");

    private Desk DeskOf(string name, Dictionary<string, byte[]>? project = null)
    {
        var file = (project ?? Project()).WriteTo(Path.Combine(Root, name, "projeto"));
        return DeskOf(name, file);
    }

    private Desk DeskOf(string name, string file)
    {
        string In(string folder) => Path.Combine(Root, name, folder);
        var (versions, git) = Computer(Path.Combine(name, "github"));
        var (store, keys, links) = (new VersionStore(In("versions")), new VersionKeyStore(In("keys")), new RemoteLinkStore(In("remote-links")));
        return new Desk { File = file, Store = store, Keys = keys, Links = links, Git = git, Sharing = new VersionSharing(versions, store, store, links, keys) };
    }

    private static async Task<SendBlockedException> Blocked(SendBlock block, Desk desk, VersionEntry version)
    {
        var ex = await Assert.ThrowsAsync<SendBlockedException>(() => desk.Sharing.PrepareAsync(desk.File, version, None));
        Assert.Equal(block, ex.Block);
        Assert.EndsWith(".", ex.Message);
        Assert.DoesNotContain(Password, SharingText.MessageOf(ex));
        Assert.DoesNotContain(desk.File, SharingText.MessageOf(ex), StringComparison.OrdinalIgnoreCase);
        return ex;
    }

    [Fact]
    public async Task A_version_sent_from_one_computer_is_the_same_on_another()
    {
        var home = DeskOf("casa");
        await home.LinkAsync();
        var preview = await home.Sharing.PrepareAsync(home.File, await home.KeepAsync(), None);
        var steps = new List<double>();
        var sent = await home.Sharing.SendAsync(preview, new Progress(steps.Add), None);
        Assert.Equal(new RemoteCopy("ana/vendas", sent.Id), (await home.TheOneAsync()).Manifest!.Remote);

        // Another project in another place: only what comes from GitHub is the same.
        var work = DeskOf("trabalho");
        await work.LinkAsync();
        var version = Assert.Single(await work.Sharing.ListAsync(work.File, None));
        steps.Clear();
        var brought = await work.Sharing.BringAsync(work.File, version, new Progress(steps.Add), None);

        Assert.Equal(1, steps[^1]);
        Assert.Equal(steps.Order(), steps);
        var kept = await work.TheOneAsync();
        Assert.Equal(brought.Folder, kept.Folder);
        var (here, there) = ((await home.TheOneAsync()).Manifest!, kept.Manifest!);
        Assert.Equal((here.CreatedAt, here.Comment, here.Score, here.ScoreVersion, here.Remote), (there.CreatedAt, there.Comment, there.Score, there.ScoreVersion, there.Remote));
        Assert.Equal((work.File, 2, 1, 2, true), (there.File, there.Tables, there.Measures, there.Pages, there.HasPages));
        Assert.Equal((false, false), (there.Copy!.HasSecret, there.Copy.IsUnchecked));

        var content = await work.Store.LoadAsync(kept);
        Assert.NotNull(content.Queries);
        Assert.Empty(VersionComparer.Compare(content, work.Read()).Differences);

        var opened = await work.Store.ExportAsync(kept, Path.Combine(Root, "copia"), work.File, null, None);
        Assert.Equal("vendas.pbip", Path.GetFileName(opened));
        Assert.Empty(VersionComparer.Compare(content, work.Read(opened)).Differences);
    }

    [Fact]
    public async Task What_the_user_sees_is_what_goes()
    {
        var desk = DeskOf("casa", SampleProject.LeftOut.Aggregate(Project(), (p, path) => path.StartsWith("vendas.", StringComparison.Ordinal) && path != "vendas.SemanticModel/definition/.pbi/x.tmdl" ? p.With(path) : p)
            .With("vendas.Report/CustomVisuals/meu/package.json"));
        await desk.LinkAsync();
        var preview = await desk.Sharing.PrepareAsync(desk.File, await desk.KeepAsync(), None);

        Assert.Equal((1, 1, 1, false), (preview.TypedTables, preview.Roles, preview.QueriesWithPlaces, preview.HasFilterValues));
        Assert.Contains("visuais particulares", new SendConfirmation(preview).VisualsText);
        Assert.Empty(Commits());

        await desk.Sharing.SendAsync(preview, null, None);
        var sent = Git("-c", "core.quotePath=false", "ls-tree", "-r", "--name-only", "main").Split('\n');
        Assert.Equal(preview.Package.Files.Select(f => "relatorios/vendas/" + f.Path).Append("pbiquality.json").Order(StringComparer.Ordinal), sent.Order(StringComparer.Ordinal));
        Assert.Equal(Project().Keys.Order(StringComparer.Ordinal), preview.Package.Files.Select(f => f.Path).Order(StringComparer.Ordinal));
        Assert.All(preview.Package.Files, f => Assert.Equal(Project()[f.Path], f.Content));
    }

    [Fact]
    public async Task Without_private_visuals_nothing_is_said_about_them()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        Assert.Null(new SendConfirmation(await desk.Sharing.PrepareAsync(desk.File, await desk.KeepAsync(), None)).VisualsText);
    }

    [Theory]
    [InlineData("vendas.Report/definition/pages/p1/page.json", """{ "name": "p1", "displayName": "Resumo", "filterConfig": { "filters": [{ "type": "Categorical", "filter": { "Version": 2 } }] } }""", true)]
    [InlineData("vendas.Report/definition/pages/p1/page.json", """{ "name": "p1", "displayName": "Resumo", "filterConfig": { "filters": [{ "type": "Categorical" }] } }""", false)]
    [InlineData("vendas.Report/definition/pages/p1/page.json", "isto não é json", true)]
    public async Task Says_when_the_report_has_chosen_values(string path, string text, bool has)
    {
        var desk = DeskOf("casa", Project().With(path, text));
        await desk.LinkAsync();
        Assert.Equal(has, (await desk.Sharing.PrepareAsync(desk.File, await desk.KeepAsync(), None)).HasFilterValues);
    }

    [Fact]
    public async Task Nothing_of_this_computer_goes_in_a_version()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var kept = await desk.KeepAsync();
        await desk.Sharing.SendAsync(await desk.Sharing.PrepareAsync(desk.File, kept, None), null, None);

        var all = Git("cat-file", "commit", "main") + Git("grep", "-a", "-h", "-e", "", "main");
        foreach (var mark in new[] { Root, Root.Replace('\\', '/'), Path.GetFileName(Root), Environment.UserName, desk.Keys.Get().KeyId })
            Assert.DoesNotContain(mark, all, StringComparison.OrdinalIgnoreCase);
        foreach (var print in (await desk.Store.LoadAsync(kept)).Queries!.Select(q => q.Print).OfType<string>()) Assert.DoesNotContain(print, all);
    }

    // ---- What does not go ----

    [Theory]
    [InlineData("\"" + Password + "\" meta [IsParameterQuery=true, Type=\"Text\"]", "SenhaApi")]
    [InlineData("let a = Odbc.DataSource(\"dsn=x;pwd=" + Password + "\") in a", "Consulta")]
    [InlineData("\"\" meta [IsParameterQuery=true, List={\"\", \"" + Password + "\"}, Type=\"Text\"]", "SenhaApi")]
    [InlineData("let a = 1 /* senha = \"" + Password + "\" */ in a", "Consulta")]
    [InlineData("let a = Web.Contents(\"https://exemplo.com\", [Headers=[Authorization=\"" + Password + "\"]]) in a", "Consulta")]
    [InlineData("let a = Odbc.DataSource(\"dsn=x;pwd=$" + Password + "\") in a", "Consulta")]
    [InlineData("\"@Dm1n2024\" meta [IsParameterQuery=true, Type=\"Text\"]", "SenhaApi")]
    public async Task A_password_blocks_even_when_the_version_says_there_is_none(string m, string name)
    {
        var desk = DeskOf("casa", Project().With("vendas.SemanticModel/definition/expressions.tmdl", $"expression {name} = {m}\n"));
        await desk.LinkAsync();
        var ex = await Blocked(SendBlock.Secret, desk, await desk.KeepAsync());
        Assert.Equal([name], ex.Queries);
        Assert.Empty(Commits());
    }

    [Fact]
    public async Task A_password_in_what_an_incremental_refresh_asks_blocks_too()
    {
        var text = Encoding.UTF8.GetString(Project()["vendas.SemanticModel/definition/tables/Ação.tmdl"]).Replace("\tmeasure Total", $"""
            	refreshPolicy
            		policyType: basic
            		rollingWindowGranularity: year
            		rollingWindowPeriods: 1
            		incrementalGranularity: day
            		incrementalPeriods: 1
            		pollingExpression = let a = Odbc.DataSource("dsn=x;pwd={Password}") in a
            		sourceExpression = let a = 1 in a

            	measure Total
            """);
        var desk = DeskOf("casa", Project().With("vendas.SemanticModel/definition/tables/Ação.tmdl", text));
        await desk.LinkAsync();
        Assert.Equal(["Ação"], (await Blocked(SendBlock.Secret, desk, await desk.KeepAsync())).Queries);
    }

    [Fact]
    public async Task A_password_in_the_description_or_in_a_table_made_only_by_a_policy_blocks_too()
    {
        var described = DeskOf("casa", Project().With("vendas.SemanticModel/definition/expressions.tmdl", $"/// usar api_key={Password}\nexpression Consulta = 1\n"));
        await described.LinkAsync();
        Assert.Equal(["Consulta"], (await Blocked(SendBlock.Secret, described, await described.KeepAsync())).Queries);

        var table = new Table { Name = "Fatos" };
        table.Columns.Add(new DataColumn { Name = "Id", DataType = DataType.Int64, SourceColumn = "Id" });
        table.Partitions.Add(new Partition { Name = "2026", Source = new PolicyRangePartitionSource { Start = new DateTime(2026, 1, 1), End = new DateTime(2027, 1, 1), Granularity = RefreshGranularityType.Year } });
        table.RefreshPolicy = new BasicRefreshPolicy
        {
            IncrementalPeriods = 1, IncrementalGranularity = RefreshGranularityType.Day, RollingWindowPeriods = 1, RollingWindowGranularity = RefreshGranularityType.Year,
            SourceExpression = $"let a = Odbc.DataSource(\"dsn=x;pwd={Password}\") in a",
        };
        var policy = DeskOf("outra", Project().With("vendas.SemanticModel/definition/tables/Fatos.tmdl", TmdlSerializer.SerializeObject(table)));
        await policy.LinkAsync();
        Assert.Equal(["Fatos"], (await Blocked(SendBlock.Secret, policy, await policy.KeepAsync())).Queries);
        Assert.Empty(Commits());
    }

    [Fact]
    public async Task An_old_data_source_blocks_and_its_password_is_not_said()
    {
        var source = new ProviderDataSource { Name = "Antiga", ConnectionString = $"Data Source=srv-inventado;Password={Password}", Provider = "System.Data.SqlClient" };
        var desk = DeskOf("casa", Project().With("vendas.SemanticModel/definition/dataSources.tmdl", TmdlSerializer.SerializeObject(source)));
        await desk.LinkAsync();
        Assert.Empty((await Blocked(SendBlock.OldDataSource, desk, await desk.KeepAsync())).Queries);
        Assert.Empty(Commits());
    }

    [Fact]
    public async Task An_old_data_source_in_a_model_bim_blocks()
    {
        var bim = """{ "name": "vendas", "compatibilityLevel": 1550, "model": { "dataSources": [{ "name": "Antiga", "connectionString": "Data Source=s;Password=x", "provider": "p" }] } }""";
        var desk = DeskOf("casa", SampleProject.Legacy().With("vendas.SemanticModel/model.bim", bim));
        await desk.LinkAsync();
        await Blocked(SendBlock.OldDataSource, desk, await desk.KeepAsync());
    }

    [Fact]
    public async Task A_query_that_cannot_be_read_blocks()
    {
        var desk = DeskOf("casa", WithQuery("let a = (((\"x\" in"));
        await desk.LinkAsync();
        Assert.Equal(["Consulta"], (await Blocked(SendBlock.UnreadQuery, desk, await desk.KeepAsync())).Queries);
    }

    [Fact]
    public async Task A_model_that_this_tool_does_not_read_blocks()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        // The version was kept by a tool that read it.
        var content = desk.Read();
        Project().With("vendas.SemanticModel/definition/functions.tmdl", "function Dobro = (x) => x * 2\n").WriteTo(Path.GetDirectoryName(desk.File)!);
        var copy = ProjectArchive.Of(desk.File);
        var version = await desk.Store.SaveAsync(new VersionManifest { File = desk.File, CreatedAt = DateTime.Now, ToolVersion = "9", KeyId = content.KeyId, Copy = new CopyInfo(copy.Kind, 1, 1, false) }, content, copy, null, None);
        await Blocked(SendBlock.UnreadQuery, desk, version);
    }

    [Fact]
    public async Task A_version_without_its_files_and_a_pbix_do_not_go()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        await Blocked(SendBlock.NoCopy, desk, await desk.KeepAsync(withCopy: false));
        var version = await desk.KeepAsync(20);
        await Blocked(SendBlock.Pbix, desk, version with { Manifest = version.Manifest! with { Copy = version.Manifest!.Copy! with { Kind = CopyKind.Pbix } } });
        Assert.Equal(SendBlock.Pbix, (await desk.Sharing.BlockOfAsync(@"C:\relatorios\vendas.PBIX"))!.Block);
        Assert.Null(await desk.Sharing.BlockOfAsync(desk.File));
    }

    [Fact]
    public async Task A_project_in_a_repository_of_the_user_does_not_go_and_the_repository_stays_as_it_was()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var version = await desk.KeepAsync();
        var git = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(desk.File)!, ".git")).FullName;
        File.WriteAllText(Path.Combine(git, "config"), "[core]\n\tbare = false\n");
        File.WriteAllText(Path.Combine(git, "HEAD"), "ref: refs/heads/main\n");
        List<(string, string, DateTime)> State() => [.. Directory.EnumerateFiles(git, "*", SearchOption.AllDirectories).Order().Select(f => (f, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), File.GetLastWriteTimeUtc(f)))];
        var before = State();
        desk.Git.Commands.Clear();

        Assert.Equal(SendBlock.InsideGit, (await desk.Sharing.BlockOfAsync(desk.File))!.Block);
        await Blocked(SendBlock.InsideGit, desk, version);
        Assert.Equal(before, State());
        Assert.Empty(desk.Git.Commands);
    }

    [Fact]
    public async Task A_repository_that_became_public_blocks_before_and_after_the_confirmation()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var version = await desk.KeepAsync();
        var preview = await desk.Sharing.PrepareAsync(desk.File, version, None);
        desk.Git.Answer = c => FolderGitHub.IsAnonymous(c) ? new GitResult(0, [], "") : null;

        await Fails(RemoteProblem.Public, () => desk.Sharing.PrepareAsync(desk.File, version, None));
        await Fails(RemoteProblem.Public, () => desk.Sharing.SendAsync(preview, null, None));
        Assert.Empty(Commits());
        Assert.Null((await desk.TheOneAsync()).Manifest!.Remote);
    }

    // ---- The same version, once ----

    [Fact]
    public async Task After_a_sending_that_was_not_known_the_list_notes_the_version_and_it_does_not_go_twice()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var version = await desk.KeepAsync();
        var preview = await desk.Sharing.PrepareAsync(desk.File, version, None);
        var sent = await desk.Sharing.SendAsync(preview, null, None);
        // As if it had ended before the note.
        await desk.Store.DeleteAsync(await desk.TheOneAsync());
        version = await desk.KeepAsync();
        Assert.Null(version.Manifest!.Remote);

        Assert.Equal(sent.Id, (await desk.Sharing.SendAsync(await desk.Sharing.PrepareAsync(desk.File, version, None), null, None)).Id);
        await desk.Store.DeleteAsync(await desk.TheOneAsync());
        await desk.KeepAsync();
        Assert.Equal(sent.Id, Assert.Single(await desk.Sharing.ListAsync(desk.File, None)).Id);
        Assert.Equal(sent.Id, (await desk.TheOneAsync()).Manifest!.Remote!.Id);
        Assert.Single(Commits());
    }

    [Fact]
    public async Task A_version_that_is_already_here_is_not_brought_again()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var version = await desk.KeepAsync();
        var sent = await desk.Sharing.SendAsync(await desk.Sharing.PrepareAsync(desk.File, version, None), null, None);
        Assert.Equal(version.Folder, (await desk.Sharing.BringAsync(desk.File, sent, null, None)).Folder);
        await desk.TheOneAsync();
    }

    [Fact]
    public async Task Two_windows_that_bring_the_same_version_keep_one()
    {
        var home = DeskOf("casa");
        await home.LinkAsync();
        var sent = await home.Sharing.SendAsync(await home.Sharing.PrepareAsync(home.File, await home.KeepAsync(), None), null, None);
        var work = DeskOf("trabalho");
        await work.LinkAsync();
        var other = DeskOf("trabalho", work.File);

        var brought = await Task.WhenAll(work.Sharing.BringAsync(work.File, sent, null, None), other.Sharing.BringAsync(work.File, sent, null, None));
        Assert.Equal(brought[0].Folder, brought[1].Folder);
        await work.TheOneAsync();
        Assert.Single(Directory.EnumerateDirectories(Path.GetDirectoryName(brought[0].Folder)!)); // nothing unfinished
    }

    [Fact]
    public async Task Another_version_with_the_same_moment_is_not_taken_for_the_one_that_is_here()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var sent = await desk.Sharing.SendAsync(await desk.Sharing.PrepareAsync(desk.File, await desk.KeepAsync(), None), null, None);
        Commit("main", Git("log", "-1", "--format=%B", "main"), ("100644", "relatorios/vendas/vendas.SemanticModel/definition/expressions.tmdl", "expression Outra = 1\n"));

        // The same repository, written in another way.
        await desk.Links.SaveAsync(desk.File, new RemoteLink("Ana/VENDAS", "ana-lima", "vendas"));
        var list = await desk.Sharing.ListAsync(desk.File, None);
        Assert.Equal(sent.Id, (await desk.TheOneAsync()).Manifest!.Remote!.Id);
        var brought = await desk.Sharing.BringAsync(desk.File, Assert.Single(list, v => v.Id != sent.Id), null, None);
        Assert.Equal(2, (await desk.Store.ListAsync(desk.File)).Count);
        Assert.Contains((await desk.Store.LoadAsync(brought)).Queries!, q => q.Name == "Outra");
    }

    [Fact]
    public async Task A_sending_cut_in_the_middle_is_not_known_and_the_list_tells_that_it_arrived()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var preview = await desk.Sharing.PrepareAsync(desk.File, await desk.KeepAsync(), None);
        var hanging = Hang("post-receive");
        using var stop = new CancellationTokenSource();
        desk.Git.Answer = c => stop.IsCancellationRequested && FolderGitHub.Is(c, "ls-remote") ? FolderGitHub.Fails("fatal: unable to access: Could not resolve host: github.com") : null;
        var sending = desk.Sharing.SendAsync(preview, null, stop.Token);
        await hanging;
        stop.Cancel();
        await Fails(RemoteProblem.OutcomeUnknown, () => sending);
        desk.Git.Answer = _ => null;
        Assert.Null((await desk.TheOneAsync()).Manifest!.Remote);

        var sent = Assert.Single(Commits());
        Assert.Equal(sent, Assert.Single(await desk.Sharing.ListAsync(desk.File, None)).Id);
        Assert.Equal(sent, (await desk.TheOneAsync()).Manifest!.Remote!.Id);
    }

    [Fact]
    public async Task An_old_project_goes_and_comes_back_the_same()
    {
        var home = DeskOf("casa", SampleProject.Legacy());
        await home.LinkAsync();
        var preview = await home.Sharing.PrepareAsync(home.File, await home.KeepAsync(), None);
        var sent = await home.Sharing.SendAsync(preview, null, None);
        foreach (var file in preview.Package.Files)
            Assert.Equal(Git("hash-object", "--no-filters", OnDisk(file)), Git("rev-parse", $"{sent.Id}:relatorios/vendas/{file.Path}"));
        var work = DeskOf("trabalho", SampleProject.Legacy());
        await work.LinkAsync();
        Assert.Empty(VersionComparer.Compare(await work.Store.LoadAsync(await work.Sharing.BringAsync(work.File, sent, null, None)), work.Read()).Differences);

        string OnDisk(PackageFile file)
        {
            var path = Path.Combine(Root, Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(path, file.Content);
            return path;
        }
    }

    [Fact]
    public async Task The_folder_that_is_there_gives_the_name_of_the_report()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync("Vendas");
        await desk.Sharing.SendAsync(await desk.Sharing.PrepareAsync(desk.File, await desk.KeepAsync(), None), null, None);
        Assert.Equal("Vendas", (await desk.LinkAsync("VENDAS")).Report);
        Assert.Equal("Vendas", (await desk.Sharing.LinkOfAsync(desk.File))!.Report);
    }

    [Fact]
    public async Task A_version_deleted_here_while_it_goes_was_sent_all_the_same()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        var version = await desk.KeepAsync();
        var preview = await desk.Sharing.PrepareAsync(desk.File, version, None);
        await desk.Store.DeleteAsync(version);
        var sent = await desk.Sharing.SendAsync(preview, null, None);
        Assert.Equal([sent.Id], Commits());
    }

    [Fact]
    public async Task A_version_that_was_tampered_with_is_refused_and_nothing_is_kept()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        await desk.Sharing.SendAsync(await desk.Sharing.PrepareAsync(desk.File, await desk.KeepAsync(), None), null, None);
        var message = Git("log", "-1", "--format=%B", "main").Replace("T10:15:", "T10:16:");
        Commit("main", message, ("100644", "relatorios/vendas/vendas.Report/definition.pbir", """{ "version": "4.0", "datasetReference": { "byPath": { "path": "//servidor/pasta" } } }"""));

        var work = DeskOf("trabalho");
        await work.LinkAsync();
        var list = await work.Sharing.ListAsync(work.File, None);
        Assert.Equal(2, list.Count);
        await Assert.ThrowsAsync<VersionException>(() => work.Sharing.BringAsync(work.File, list[0], null, None));
        Assert.Empty(await work.Store.ListAsync(work.File));
        await work.Sharing.BringAsync(work.File, list[1], null, None);
    }

    [Fact]
    public async Task A_password_that_comes_from_another_computer_is_told_in_the_version()
    {
        var home = DeskOf("casa");
        await home.LinkAsync();
        await home.Sharing.SendAsync(await home.Sharing.PrepareAsync(home.File, await home.KeepAsync(), None), null, None);
        Commit("main", Git("log", "-1", "--format=%B", "main").Replace("T10:15:", "T10:16:"),
            ("100644", "relatorios/vendas/vendas.SemanticModel/definition/expressions.tmdl", $"expression SenhaApi = \"{Password}\"\n"));
        var work = DeskOf("trabalho");
        await work.LinkAsync();
        var brought = await work.Sharing.BringAsync(work.File, (await work.Sharing.ListAsync(work.File, None))[0], null, None);
        Assert.True((await work.TheOneAsync()).Manifest!.Copy!.HasSecret);
        Assert.DoesNotContain(Password, string.Concat(Directory.EnumerateFiles(brought.Folder).Where(f => !f.EndsWith(".zip", StringComparison.Ordinal)).Select(File.ReadAllText)));
    }

    // ---- Accounts and links ----

    [Fact]
    public async Task An_account_leaves_only_when_no_report_uses_it()
    {
        var desk = DeskOf("casa");
        var other = Path.Combine(Root, "casa", "outro.pbip");
        desk.Git.Accounts.Add("bia");
        await desk.Links.SaveAsync(other, new RemoteLink("ana/estoque", "ANA-lima", "estoque"));
        await desk.LinkAsync();
        Assert.Equal(["ana-lima"], desk.Git.Accounts);
        Assert.Equal(new SharingLink(Target, "vendas"), await desk.Sharing.LinkOfAsync(desk.File));

        await desk.Sharing.UnlinkAsync(desk.File, None);
        Assert.Null(await desk.Sharing.LinkOfAsync(desk.File));
        Assert.Equal(["ana-lima"], desk.Git.Accounts);

        await desk.Sharing.UnlinkAsync(other, None);
        Assert.Empty(desk.Git.Accounts);
    }

    [Fact]
    public async Task An_account_that_does_not_leave_does_not_undo_the_connection()
    {
        var desk = DeskOf("casa");
        var repository = await desk.Sharing.ConnectAsync(Target, None);
        desk.Git.Answer = c => FolderGitHub.Is(c, "list") ? FolderGitHub.Fails("falhou") : null;
        Assert.Equal("vendas", (await desk.Sharing.LinkAsync(desk.File, repository, "vendas")).Report);
        Assert.NotNull(await desk.Sharing.LinkOfAsync(desk.File));
    }

    [Fact]
    public async Task What_runs_without_a_click_does_not_start_git()
    {
        var desk = DeskOf("casa");
        await desk.LinkAsync();
        desk.Git.Commands.Clear();
        await desk.Sharing.LinkOfAsync(desk.File);
        await desk.Sharing.BlockOfAsync(desk.File);
        Assert.Empty(desk.Git.Commands);
    }

    [Fact]
    public async Task Without_a_link_or_with_one_that_is_not_an_address_nothing_goes_out()
    {
        var desk = DeskOf("casa");
        var version = await desk.KeepAsync();
        await Assert.ThrowsAsync<VersionException>(() => desk.Sharing.PrepareAsync(desk.File, version, None));
        await desk.Links.SaveAsync(desk.File, new RemoteLink("https://exemplo.com/a/b", "ana-lima", "vendas"));
        await Assert.ThrowsAsync<VersionException>(() => desk.Sharing.ListAsync(desk.File, None));
        Assert.Empty(desk.Git.Commands);
    }

    [Fact]
    public async Task Cancelled_while_it_is_prepared_or_brought_leaves_nothing()
    {
        var home = DeskOf("casa");
        await home.LinkAsync();
        var version = await home.KeepAsync();
        using var already = new CancellationTokenSource();
        already.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => home.Sharing.PrepareAsync(home.File, version, already.Token));

        var sent = await home.Sharing.SendAsync(await home.Sharing.PrepareAsync(home.File, version, None), null, None);
        var work = DeskOf("trabalho");
        await work.LinkAsync();
        using var later = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.Sharing.BringAsync(work.File, sent, new Progress(v => { if (v >= 0.8) later.Cancel(); }), later.Token));
        Assert.Empty(await work.Store.ListAsync(work.File));
    }
}
