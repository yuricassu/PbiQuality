using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using PbiQuality.Analysis.Versions;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files.Versions;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Files;

/// <summary>A version that goes to another computer, and one that comes from it.</summary>
public sealed class VersionPackagesTests : IDisposable
{
    private static readonly RemoteCopy Remote = new("ana/vendas", "0123456789abcdef0123456789abcdef01234567");

    private readonly string _root = Directory.CreateTempSubdirectory("pbiq-packages-").FullName;
    private readonly VersionStore _store;
    private readonly VersionStore _other;
    private readonly string _projectFolder;

    public VersionPackagesTests()
    {
        _store = new VersionStore(Path.Combine(_root, "guardadas"));
        _other = new VersionStore(Path.Combine(_root, "outro computador"));
        _projectFolder = Path.Combine(_root, "projeto");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly Fingerprint Print = Fingerprint.Temporary();

    private static VersionContent Content() => new(Print.KeyId, new ModelSnapshot { DatabaseName = "m", DatabaseId = "1", Tables = [new TableSnapshot { Name = "Vendas" }] },
        [], new ReportSnapshot { Format = ReportFormat.PbipPbir, Pages = [new PageSnapshot("p", "Resumo")] });

    private static VersionManifest Manifest(string file, CopyInfo? copy = null) => new()
    {
        File = file, CreatedAt = new DateTime(2026, 12, 29, 10, 15, 0), Comment = "antes de \"refazer\" a margem ção", ToolVersion = "2.3.0", KeyId = Print.KeyId, Score = 88, ScoreVersion = 5,
        SavedAt = new DateTime(2026, 12, 29, 10, 0, 0).AddTicks(1234567), Tables = 1, Pages = 1, HasPages = true, Copy = copy,
    };

    private Task<VersionEntry> Save(string file, bool withCopy = true)
    {
        var copy = withCopy ? ProjectArchive.Of(file) : null;
        return _store.SaveAsync(Manifest(file, copy is null ? null : new CopyInfo(copy.Kind, copy.Files.Count, copy.Size, HasSecret: false)), Content(), copy, null, default);
    }

    private static async Task<string> Problem(Func<Task> action) => (await Assert.ThrowsAsync<VersionException>(action)).Message;

    private sealed class Now(Action<double> report) : IProgress<double> { public void Report(double value) => report(value); }

    private static void Rewrite(VersionEntry version, Action<ZipArchive> change)
    {
        using var zip = ZipFile.Open(Path.Combine(version.Folder, "files.zip"), ZipArchiveMode.Update);
        change(zip);
    }

    [Fact]
    public async Task Only_what_is_in_the_list_goes()
    {
        var project = SampleProject.New();
        var all = SampleProject.LeftOut.Aggregate(project, (files, path) => files.With(path, "CANARIO"));
        // Out of the folders of the project, nothing is even copied: here it is put in the copy by hand.
        var version = await Save(all.WriteTo(_projectFolder));
        Rewrite(version, zip => { foreach (var path in SampleProject.LeftOut.Where(p => zip.GetEntry(p) is null)) zip.CreateEntry(path); });

        var package = await _store.PackAsync(version, default);
        Assert.Equal(project.Keys.Order(), package.Files.Select(f => f.Path).Order());
        Assert.All(package.Files, f => Assert.Equal(project[f.Path], f.Content));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_goes_and_comes_back_byte_by_byte_as_a_version_like_any_other(bool legacy)
    {
        var project = legacy ? SampleProject.Legacy() : SampleProject.New();
        var package = await _store.PackAsync(await Save(project.WriteTo(_projectFolder)), default);

        var file = Path.Combine(_root, "do outro", "vendas.pbip");
        var progress = new List<double>();
        await _other.SavePackageAsync(Manifest(file) with { Remote = Remote }, Content(), ProjectPackage.FromRemote(package.Files), new Now(progress.Add), default);
        Assert.Equal(1, progress[^1]);

        var version = Assert.Single(await _other.ListAsync(file));
        Assert.Equal(Remote, version.Manifest!.Remote);
        Assert.Equal(new CopyInfo(CopyKind.Project, project.Count, project.Values.Sum(c => c.Length), HasSecret: false, IsUnchecked: true), version.Manifest.Copy);
        Assert.Empty(VersionComparer.Compare(await _other.LoadAsync(version), Content()).Differences);

        // Again from there, and out to a folder.
        Assert.Equal(package.Files.Select(f => (f.Path, Convert.ToHexString(f.Content))), (await _other.PackAsync(version, default)).Files.Select(f => (f.Path, Convert.ToHexString(f.Content))));
        var target = Path.Combine(_root, "saida");
        Assert.Equal(Path.Combine(target, "vendas.pbip"), await _other.ExportAsync(version, target, null, null, default));
        Assert.Equal(project.OrderBy(f => f.Key).Select(f => (f.Key, Convert.ToHexString(f.Value))),
            Directory.GetFiles(target, "*", SearchOption.AllDirectories).Select(f => (Key: Path.GetRelativePath(target, f).Replace('\\', '/'), Convert.ToHexString(File.ReadAllBytes(f)))).OrderBy(f => f.Key));

        await _other.DeleteAsync(version);
        Assert.Empty(await _other.ListAsync(file));
    }

    [Fact]
    public async Task Whether_what_came_has_a_password_is_kept()
    {
        var file = Path.Combine(_root, "vendas.pbip");
        var package = ProjectPackage.FromRemote(SampleProject.New().Files());
        var version = await _store.SavePackageAsync(Manifest(file, new CopyInfo(CopyKind.Pbix, 1, 1, HasSecret: true)), Content(), package, null, default);
        Assert.Equal(new CopyInfo(CopyKind.Project, package.Files.Count, package.Size, HasSecret: true), version.Manifest!.Copy);
    }

    [Fact]
    public async Task What_cannot_go_is_said()
    {
        var file = SampleProject.New().WriteTo(_projectFolder);
        Assert.Equal("Esta versão foi guardada sem a cópia dos arquivos.", await Problem(async () => await _store.PackAsync(await Save(file, withCopy: false), default)));

        var pbix = Path.Combine(_root, "a.pbix");
        File.WriteAllText(pbix, "x");
        Assert.Contains("Só projetos (.pbip)", await Problem(async () => await _store.PackAsync(await Save(pbix), default)));

        var version = await Save(file);
        await _store.DeleteAsync(version);
        Assert.StartsWith("Esta versão não pode ser enviada: ", await Problem(() => _store.PackAsync(version, default)));
        Assert.Contains("mais novo", await Problem(() => _store.PackAsync(version with { Manifest = null, Problem = "Foi guardada por um PbiQuality mais novo." }, default)));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.PackAsync(version with { Folder = _projectFolder }, default));
    }

    [Theory]
    [InlineData("vendas.SemanticModel/definition.pbism", null, "falta o arquivo definition.pbism")]
    [InlineData(SampleProject.Pbir, """{ "datasetReference": { "byPath": { "path": "//servidor/a" } } }""", "fora do projeto")]
    [InlineData("vendas.SemanticModel/model.bim", "{}", "dois formatos")]
    public async Task What_would_be_refused_on_the_other_side_does_not_go(string path, string? text, string problem)
    {
        var version = await Save(SampleProject.New().WriteTo(_projectFolder));
        Rewrite(version, zip =>
        {
            zip.GetEntry(path)?.Delete();
            if (text is null) return;
            using var writer = new StreamWriter(zip.CreateEntry(path).Open());
            writer.Write(text);
        });
        var message = await Problem(() => _store.PackAsync(version, default));
        Assert.StartsWith("Esta versão não pode ser enviada: ", message);
        Assert.Contains(problem, message);
    }

    [Fact]
    public async Task A_damaged_copy_does_not_go()
    {
        var project = SampleProject.New();
        var image = new byte[50_000];
        new Random(1).NextBytes(image); // does not get smaller in the zip
        project["vendas.Report/StaticResources/a.png"] = image;
        var version = await Save(project.WriteTo(_projectFolder));
        var path = Path.Combine(version.Folder, "files.zip");
        var bytes = File.ReadAllBytes(path);
        // The name is in the entry and, near the end, in the list of the zip: after the first one are the contents.
        var at = bytes.AsSpan().IndexOf("StaticResources/a.png"u8) + 2_000;
        bytes[at] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        Assert.Contains("danificado", await Problem(() => _store.PackAsync(version, default)));
        File.WriteAllText(path, "não é um zip");
        Assert.Contains("danificado", await Problem(() => _store.PackAsync(version, default)));
    }

    [Fact]
    public async Task Stopping_in_the_middle_leaves_nothing()
    {
        var file = Path.Combine(_root, "vendas.pbip");
        var package = ProjectPackage.FromRemote(SampleProject.New().Files());
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.SavePackageAsync(Manifest(file), Content(), package, new Now(_ => cancel.Cancel()), cancel.Token));
        Assert.StartsWith("A versão não foi guardada: ", await Problem(() => _store.SavePackageAsync(Manifest(file), Content(), package, new Now(_ => throw new IOException("x")), default)));
        Assert.Empty(await _store.ListAsync(file));
        Assert.Empty(Directory.GetDirectories(Directory.GetDirectories(_store.Folder).Single()));

        var version = await Save(SampleProject.New().WriteTo(_projectFolder));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.PackAsync(version, cancel.Token));
    }

    [Fact]
    public async Task Where_it_is_in_GitHub_is_noted_and_nothing_else_changes()
    {
        var file = SampleProject.New().WriteTo(_projectFolder);
        var version = await Save(file);
        Dictionary<string, string> Others() => Directory.GetFiles(version.Folder).Where(f => !f.EndsWith("manifest.json")).ToDictionary(f => f, f => Convert.ToHexString(File.ReadAllBytes(f)));
        var before = Others();
        Assert.Null(version.Manifest!.Remote);

        await _store.NoteRemoteAsync(version, Remote);
        var noted = Assert.Single(await _store.ListAsync(file));
        Assert.Equal(version.Manifest with { Remote = Remote }, noted.Manifest);
        Assert.Equal(before, Others());

        await _store.NoteRemoteAsync(version, Remote with { Id = "outro" }); // the list of the window is of before
        Assert.Equal("outro", Assert.Single(await _store.ListAsync(file)).Manifest!.Remote!.Id);
        Assert.Equal(VersionManifest.CurrentFormat, noted.Manifest!.Format);
    }

    [Fact]
    public async Task What_this_version_does_not_know_in_the_manifest_stays()
    {
        var version = await Save(SampleProject.New().WriteTo(_projectFolder));
        var path = Path.Combine(version.Folder, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        manifest["Futuro"] = new JsonObject { ["a"] = 1.50m, ["b"] = "ção <&>" };
        File.WriteAllText(path, manifest.ToJsonString());

        await _store.NoteRemoteAsync(version, Remote);
        manifest["Remote"] = new JsonObject { ["Repository"] = Remote.Repository, ["Id"] = Remote.Id };
        Assert.True(JsonNode.DeepEquals(manifest, JsonNode.Parse(File.ReadAllText(path))));
    }

    [Fact]
    public async Task Two_windows_can_note_and_list_at_the_same_time()
    {
        var file = SampleProject.New().WriteTo(_projectFolder);
        var version = await Save(file);
        var notes = Enumerable.Range(0, 24).Select(i => new VersionStore(_store.Folder).NoteRemoteAsync(version, Remote with { Id = $"{i}" })).ToList();
        var lists = Enumerable.Range(0, 24).Select(_ => new VersionStore(_store.Folder).ListAsync(file)).ToList();
        await Task.WhenAll(notes);
        Assert.All(await Task.WhenAll(lists), list => Assert.Null(Assert.Single(list).Problem)); // never looks damaged meanwhile

        var last = Assert.Single(await _store.ListAsync(file)).Manifest!;
        Assert.InRange(int.Parse(last.Remote!.Id), 0, 23);
        Assert.Equal(version.Manifest, last with { Remote = null });
        Assert.Empty(Directory.GetFiles(version.Folder, "*.tmp"));
    }

    [Fact]
    public async Task What_cannot_be_noted_is_not_touched()
    {
        var file = SampleProject.New().WriteTo(_projectFolder);
        var version = await Save(file);
        var path = Path.Combine(version.Folder, "manifest.json");
        foreach (var (text, problem) in new[] { ("""{ "Format": 2, "Outro": true }""", "mais novo"), ("{ quebrado", "danificados"), ("[]", "danificados") })
        {
            File.WriteAllText(path, text);
            Assert.Contains(problem, await Problem(() => _store.NoteRemoteAsync(version, Remote)));
            Assert.Equal(text, File.ReadAllText(path));
        }
        await _store.DeleteAsync(Assert.Single(await _store.ListAsync(file)));
        Assert.Equal("Esta versão não está mais neste computador.", await Problem(() => _store.NoteRemoteAsync(version, Remote)));
        Assert.False(Directory.Exists(version.Folder));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.NoteRemoteAsync(version with { Folder = _projectFolder }, Remote));
    }

    [Fact]
    public async Task A_version_of_before_GitHub_is_read()
    {
        var file = SampleProject.New().WriteTo(_projectFolder);
        var path = Path.Combine((await Save(file)).Folder, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.False(manifest.ContainsKey("Remote")); // still written as before when there is none
        Assert.Equal(1, (int)manifest["Format"]!);
        var entry = Assert.Single(await _store.ListAsync(file));
        Assert.Null(entry.Problem);
        Assert.Null(entry.Manifest!.Remote);
    }

    /// <summary>A copy made on this computer has all that was in the folder of the report.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_file_to_open_is_never_one_among_the_files_of_the_report(bool withPbip)
    {
        var project = SampleProject.New().ToDictionary(f => f.Key.Replace("vendas.Report", "a.Report"), f => f.Value)
            .With(SampleProject.Pbip, """{ "artifacts": [{ "report": { "path": "a.Report" } }] }""")
            .With("a.Report/StaticResources/0.pbip", """{ "artifacts": [{ "report": { "path": "../../../fora" } }] }""").With("a.Report/StaticResources/0.pbix");
        var file = project.WriteTo(_projectFolder);
        if (!withPbip) File.Delete(file);
        var version = await Save(withPbip ? file : Path.Combine(_projectFolder, "a.Report"));
        var target = Path.Combine(_root, "saida");
        Assert.Equal(withPbip ? Path.Combine(target, "vendas.pbip") : target, await _store.ExportAsync(version, target, null, null, default));
        Assert.True(File.Exists(Path.Combine(target, "a.Report", "StaticResources", "0.pbip"))); // the copy is still whole
    }

    [Fact]
    public async Task A_key_repeated_by_hand_is_said_and_not_touched()
    {
        var version = await Save(SampleProject.New().WriteTo(_projectFolder));
        var path = Path.Combine(version.Folder, "manifest.json");
        var text = File.ReadAllText(path).Replace("\"ToolVersion\"", "\"ToolVersion\": \"1\", \"ToolVersion\"");
        File.WriteAllText(path, text);
        Assert.Contains("danificados", await Problem(() => _store.NoteRemoteAsync(version, Remote)));
        Assert.Equal(text, File.ReadAllText(path));
    }

    [Fact]
    public async Task Noting_and_deleting_at_the_same_time_does_not_bring_it_back()
    {
        var file = SampleProject.New().WriteTo(_projectFolder);
        for (var i = 0; i < 10; i++)
        {
            var version = await Save(file, withCopy: false);
            var note = Record.ExceptionAsync(() => new VersionStore(_store.Folder).NoteRemoteAsync(version, Remote));
            await _store.DeleteAsync(version);
            Assert.True(await note is null or VersionException);
            Assert.False(Directory.Exists(version.Folder));
        }
    }
}
