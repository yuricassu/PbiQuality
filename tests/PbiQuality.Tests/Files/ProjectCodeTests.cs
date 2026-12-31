using System.IO;
using System.IO.Compression;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files.Versions;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Files;

public sealed class ProjectCodeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pbiq-code-").FullName;
    private readonly VersionStore _store;

    public ProjectCodeTests() => _store = new VersionStore(Path.Combine(_root, "guardadas"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(Dictionary<string, byte[]> project, string folder = "projeto") => project.WriteTo(Path.Combine(_root, folder));

    private Task<VersionEntry> Save(string file, bool withCopy = true)
    {
        var copy = withCopy ? ProjectArchive.Of(file) : null;
        var print = Fingerprint.Temporary();
        return _store.SaveAsync(new VersionManifest
        {
            File = file, CreatedAt = new DateTime(2026, 12, 31, 10, 0, 0), ToolVersion = "3.1.0", KeyId = print.KeyId,
            Copy = copy is null ? null : new CopyInfo(copy.Kind, copy.Files.Count, copy.Size, HasSecret: false),
        }, new VersionContent(print.KeyId, new ModelSnapshot { DatabaseName = "m", DatabaseId = "1" }, null, null), copy, null, default);
    }

    [Fact]
    public async Task The_saved_project_and_a_version_of_it_give_the_same()
    {
        var file = Write(SampleProject.New().With("vendas.SemanticModel/DAXQueries/consulta.dax", "EVALUATE x"));
        var version = await _store.ReadCodeAsync(await Save(file), default);
        var now = await _store.ReadCodeAsync(file, default);

        Assert.Equal(now.Files, version.Files);
        Assert.Equal(SampleProject.New().Keys.Order(), now.Files.Select(f => f.Path).Order());
        Assert.Equal((1, 1), (now.LeftOut, version.LeftOut));
        // Byte for byte: the mark and the ends of the lines too.
        Assert.Equal("\uFEFFmodel Model\r\n\tculture: pt-BR\r\n", now.Files.Single(f => f.Path.EndsWith("model.tmdl", StringComparison.Ordinal)).Text);
        Assert.All(now.Files, f => Assert.Equal(f.Path.EndsWith(".png", StringComparison.Ordinal) ? CodeFileKind.NotText : CodeFileKind.Text, f.Kind));
    }

    [Fact]
    public async Task Only_what_may_go_to_GitHub_is_read()
    {
        var project = SampleProject.New();
        foreach (var path in SampleProject.LeftOut) project = project.With(path, "segredo");
        var code = await _store.ReadCodeAsync(Write(project), default);
        Assert.Equal(SampleProject.New().Count, code.Files.Count);
        Assert.DoesNotContain(code.Files, f => f.Text?.Contains("segredo") == true);
        Assert.True(code.LeftOut > 0);
    }

    [Fact]
    public async Task What_is_not_text_or_is_too_large_only_tells_whether_it_changed()
    {
        const string large = "vendas.SemanticModel/definition/tables/Grande.tmdl", odd = "vendas.SemanticModel/definition/tables/Latim.tmdl";
        var project = SampleProject.New().With(large, new string('a', (int)ProjectCode.MaxFileSize + 1));
        project[odd] = [0x61, 0xE7, 0xE3];
        var before = await _store.ReadCodeAsync(Write(project), default);
        project[odd] = [0x61, 0xE7, 0xE4];
        project[large][5] = (byte)'b';
        var after = await _store.ReadCodeAsync(Write(project), default);

        foreach (var (path, kind) in new[] { (large, CodeFileKind.TooLarge), (odd, CodeFileKind.Unreadable) })
        {
            var (old, now) = (before.Files.Single(f => f.Path == path), after.Files.Single(f => f.Path == path));
            Assert.Equal((kind, (string?)null), (now.Kind, now.Text));
            Assert.NotEqual(old.Print, now.Print);
        }
        Assert.Contains(before.Files.Single(f => f.Kind == CodeFileKind.NotText), after.Files);
    }

    [Fact]
    public async Task A_project_saved_with_another_name_has_the_same_files()
    {
        var before = await _store.ReadCodeAsync(Write(SampleProject.New()), default);
        var renamed = SampleProject.New().ToDictionary(f => "antigos/" + f.Key.Replace("vendas.", "Vendas 2.", StringComparison.Ordinal), f => f.Value);
        var after = await ReadZip(renamed);
        Assert.DoesNotContain(after.Files, f => before.Files.Any(b => b.Path == f.Path));
        Assert.Equal(before.Files.Select(f => f.Path), after.NamedLike(before).Files.Select(f => f.Path));
        Assert.Equal(before.Files, before.NamedLike(before).Files);
        Assert.Equal(before.Files, before.NamedLike(new ProjectCode([], 0)).Files);
    }

    private async Task<ProjectCode> ReadZip(Dictionary<string, byte[]> files)
    {
        var version = await Save(Write(SampleProject.New(), Path.GetRandomFileName()));
        Rewrite(version, zip =>
        {
            foreach (var entry in zip.Entries.ToList()) entry.Delete();
            foreach (var (path, content) in files)
            {
                using var entry = zip.CreateEntry(path).Open();
                entry.Write(content);
            }
        });
        return await _store.ReadCodeAsync(version, default);
    }

    private static void Rewrite(VersionEntry version, Action<ZipArchive> change)
    {
        using var zip = ZipFile.Open(Path.Combine(version.Folder, "files.zip"), ZipArchiveMode.Update);
        change(zip);
    }

    [Fact]
    public async Task Without_files_to_read_it_says_why()
    {
        var file = Write(SampleProject.New());
        Assert.Contains("sem a cópia", await Problem(async () => await _store.ReadCodeAsync(await Save(file, withCopy: false), default)));

        var pbix = Path.Combine(_root, "vendas.pbix");
        File.WriteAllText(pbix, "x");
        Assert.Contains(".pbix", await Problem(() => _store.ReadCodeAsync(pbix, default)));
        Assert.Contains(".pbix", await Problem(async () => await _store.ReadCodeAsync(await Save(pbix), default)));

        var damaged = await Save(file);
        File.WriteAllText(Path.Combine(damaged.Folder, "files.zip"), "não é um zip");
        Assert.StartsWith("O código desta versão não pôde ser lido: ", await Problem(() => _store.ReadCodeAsync(damaged, default)));
        Assert.StartsWith("O código do projeto não pôde ser lido: ", await Problem(() => _store.ReadCodeAsync(Path.Combine(_root, "nada.pbip"), default)));
    }

    private static async Task<string> Problem(Func<Task> action) => (await Assert.ThrowsAsync<VersionException>(action)).Message;

    [Fact]
    public void A_file_saved_while_it_is_read_is_not_compared()
    {
        var source = ProjectArchive.Of(Write(SampleProject.New()));
        File.AppendAllText(source.Files[0].Path, " ");
        Assert.Throws<FilesChangedException>(() => ProjectArchive.ReadCode(source, default));
        File.Delete(source.Files[0].Path);
        Assert.Throws<FilesChangedException>(() => ProjectArchive.ReadCode(source, default));
    }

    [Fact]
    public async Task Stops_when_canceled_and_never_shows_the_text_by_accident()
    {
        var file = Write(SampleProject.New());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.ReadCodeAsync(file, new CancellationToken(canceled: true)));
        Assert.DoesNotContain("segredo", $"{new CodeFile("a.tmdl", CodeFileKind.Text, "segredo", null)}");
    }
}
