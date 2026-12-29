using System.IO;
using System.IO.Compression;
using System.Text;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.Files.Versions;
using PbiQuality.PowerQuery;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Files;

public sealed class VersionStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pbiq-versions-").FullName;
    private readonly VersionStore _store;

    public VersionStoreTests() => _store = new VersionStore(Path.Combine(_root, "guardadas"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly Fingerprint Print = Fingerprint.Temporary();

    private string Project(string name = "vendas")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "projeto")).FullName;
        void Write(string path, string text)
        {
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        Write($"{name}.pbip", $$"""{ "artifacts": [{ "report": { "path": "{{name}}.Report" } }] }""");
        Write($"{name}.Report/definition.pbir", $$"""{ "datasetReference": { "byPath": { "path": "../{{name}}.SemanticModel" } } }""");
        Write($"{name}.Report/definition/report.json", "{}");
        Write($"{name}.Report/.pbi/localSettings.json", "local");
        Write($"{name}.SemanticModel/definition/model.tmdl", "model Model");
        Write($"{name}.SemanticModel/definition/tables/A.tmdl", "senha CANARIO7");
        Write($"{name}.SemanticModel/.pbi/cache.abf", "dados CANARIO8");
        Write($"{name}.SemanticModel/.pbi/unappliedChanges.json", "senha CANARIO9");
        Write($"{name}.SemanticModel/.pbi/editorSettings.json", "{}");
        Write("leia-me.txt", "não é do projeto");
        return Path.Combine(folder, $"{name}.pbip");
    }

    private static VersionContent Content() => new(Print.KeyId,
        new ModelSnapshot { DatabaseName = "m", DatabaseId = "1", Tables = [new TableSnapshot { Name = "Vendas", LineageTag = "t" }] },
        QuerySetReader.Read([new QueryText("Vendas", "let Fonte = Sql.Database(\"CANARIO7\", \"b\", [Password=\"CANARIO7\"]) in Fonte") { IsLoaded = true }], Print).Select(QuerySnapshot.Of).ToList(),
        new ReportSnapshot { Format = ReportFormat.PbipPbir, Pages = [new PageSnapshot("p", "Resumo")] });

    private static VersionManifest Manifest(string file, DateTime? at = null, CopySource? copy = null) => new()
    {
        File = file, CreatedAt = at ?? new DateTime(2026, 12, 28, 10, 30, 0), Comment = "antes da limpeza", ToolVersion = "2.1.0", KeyId = Print.KeyId, Score = 88, ScoreVersion = 5,
        Copy = copy is null ? null : new CopyInfo(copy.Kind, copy.Files.Count, copy.Size, true),
    };

    private Task<VersionEntry> Save(string file, CopySource? copy = null, DateTime? at = null, IProgress<double>? progress = null, CancellationToken token = default) =>
        _store.SaveAsync(Manifest(file, at, copy), Content(), copy, progress, token);

    private sealed class Now(Action<double> report) : IProgress<double> { public void Report(double value) => report(value); }

    [Fact]
    public async Task What_is_kept_comes_back()
    {
        var file = Project();
        await Save(file);
        var entry = Assert.Single(await _store.ListAsync(file));
        Assert.Equal(("antes da limpeza", 88, null), (entry.Manifest!.Comment, entry.Manifest.Score, entry.Problem));
        Assert.True(entry.Size > 0);
        var content = await _store.LoadAsync(entry);
        Assert.Equal(Print.KeyId, content.KeyId);
        Assert.Equal("Vendas", Assert.Single(content.Model.Tables).Name);
        Assert.Equal(Content().Queries!.Single().Steps.Single(), content.Queries!.Single().Steps.Single());
        Assert.Equal("Resumo", content.Report!.Pages.Single().Name);
    }

    [Fact]
    public async Task What_a_kept_version_does_not_have_is_not_told_as_a_change()
    {
        var now = Content() with
        {
            Model = new ModelSnapshot
            {
                DatabaseName = "m", DatabaseId = "1",
                Tables = [new TableSnapshot
                {
                    Name = "Vendas", LineageTag = "t", Precedence = 3, SourcePrint = "s", RefreshPrint = "r",
                    Columns = [new ColumnSnapshot { Table = "Vendas", Name = "Ano", DataType = "String", SourceColumn = "Ano" }],
                    Hierarchies = [new HierarchySnapshot { Table = "Vendas", Name = "H", LevelColumns = ["Ano"], LevelNames = ["Um"] }],
                }],
                Relationships = [new RelationshipSnapshot { Name = "r", CrossFilteringBehavior = "OneDirection", FromCardinality = "Many", ToCardinality = "One", FromTable = "Vendas", FromColumn = "Ano", ToTable = "Vendas", ToColumn = "Ano", Options = "x" }],
            },
            Report = new ReportSnapshot
            {
                Format = ReportFormat.PbipPbir,
                Pages = [new PageSnapshot("p", "Resumo")
                {
                    Visuals = [new VisualSnapshot("v", "Cartão", null)
                    {
                        // Already broken when it was kept: the level and the color ask in vain.
                        Fields = [new VisualField("Values", new FieldRef("Vendas", "H", FieldKind.HierarchyLevel, "Dois"), null, null)],
                        RuleFields = [new FieldRef("Vendas", "Sumiu", FieldKind.Column)], Calculations = ["c"],
                    }],
                }],
            },
        };
        var file = Project();
        await _store.SaveAsync(Manifest(file), now, null, null, default);
        var kept = await _store.LoadAsync(Assert.Single(await _store.ListAsync(file)));

        var diff = PbiQuality.Analysis.Versions.VersionComparer.Compare(kept, now);
        Assert.Empty(diff.Differences);
        Assert.Empty(PbiQuality.Analysis.Versions.VersionComparer.Compare(now, now).Differences);
    }

    [Fact]
    public async Task Newest_first_and_only_of_that_file()
    {
        var file = Project();
        await Save(file, at: new DateTime(2026, 1, 1));
        await Save(file, at: new DateTime(2026, 3, 1));
        await Save(file, at: new DateTime(2026, 2, 1));
        await Save(Path.Combine(_root, "outra", "vendas.pbip"));
        Assert.Equal([3, 2, 1], (await _store.ListAsync(file.ToUpperInvariant())).Select(v => v.CreatedAt.Month));
    }

    /// <summary>Outside the copy the user asked for, nothing of a query, not even in the names of the files.</summary>
    [Fact]
    public async Task The_text_of_the_queries_is_only_in_the_copy()
    {
        var file = Project();
        var entry = await Save(file, ProjectArchive.Of(file));
        foreach (var path in Directory.GetFiles(entry.Folder).Where(f => !f.EndsWith("files.zip")))
            Assert.DoesNotContain("CANARIO", File.ReadAllText(path));
        Assert.True(File.Exists(Path.Combine(entry.Folder, "files.zip")));
        var without = await Save(file);
        Assert.False(File.Exists(Path.Combine(without.Folder, "files.zip")));
    }

    [Fact]
    public void The_copy_has_the_project_without_data_and_settings_of_this_computer()
    {
        var copy = ProjectArchive.Of(Project());
        Assert.Equal(CopyKind.Project, copy.Kind);
        Assert.Equal(["vendas.pbip", "vendas.Report/definition.pbir", "vendas.Report/definition/report.json", "vendas.SemanticModel/.pbi/editorSettings.json",
            "vendas.SemanticModel/definition/model.tmdl", "vendas.SemanticModel/definition/tables/A.tmdl"], copy.Files.Select(f => f.Entry).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_saved_copy_is_the_same_byte_by_byte_and_the_project_is_not_touched()
    {
        var file = Project();
        Dictionary<string, string> Files(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f), f => Convert.ToHexString(File.ReadAllBytes(f)) + File.GetLastWriteTimeUtc(f).Ticks);
        var before = Files(Path.GetDirectoryName(file)!);
        var entry = await Save(file, ProjectArchive.Of(file));
        var target = Path.Combine(_root, "copia nova");
        Assert.Equal(Path.Combine(target, "vendas.pbip"), await _store.ExportAsync(entry, target, file, null, default));
        Assert.Equal(before, Files(Path.GetDirectoryName(file)!));
        Assert.Equal("senha CANARIO7", File.ReadAllText(Path.Combine(target, "vendas.SemanticModel", "definition", "tables", "A.tmdl")));
        Assert.False(File.Exists(Path.Combine(target, "vendas.SemanticModel", ".pbi", "cache.abf")));
    }

    [Fact]
    public async Task A_pbix_open_in_another_program_is_copied()
    {
        var file = Path.Combine(_root, "relatorio.pbix");
        File.WriteAllBytes(file, Enumerable.Range(0, 3_000_000).Select(i => (byte)i).ToArray());
        using var open = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var progress = new List<double>();
        var entry = await Save(file, ProjectArchive.Of(file), progress: new Now(progress.Add));
        Assert.Equal(CopyKind.Pbix, entry.Manifest!.Copy!.Kind);
        Assert.Equal(1, progress[^1]);
        var copy = await _store.ExportAsync(entry, Path.Combine(_root, "saida"), file, null, default);
        Assert.Equal(new FileInfo(file).Length, new FileInfo(copy).Length);
    }

    [Fact]
    public async Task A_file_saved_after_it_was_read_is_refused()
    {
        var file = Path.Combine(_root, "relatorio.pbix");
        File.WriteAllBytes(file, new byte[10]);
        var source = ProjectArchive.Of(file);
        await Assert.ThrowsAsync<FilesChangedException>(() => Save(file, source, progress: new Now(_ => File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1)))));
        File.WriteAllBytes(file, new byte[20]);
        await Assert.ThrowsAsync<FilesChangedException>(() => Save(file, source));
        Assert.Empty(await _store.ListAsync(file));
        Assert.Equal(20, (await Save(file, ProjectArchive.Of(file))).Manifest!.Copy!.Size);
    }

    [Fact]
    public async Task Cancelling_leaves_nothing()
    {
        var file = Project();
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Save(file, ProjectArchive.Of(file), progress: new Now(_ => cancel.Cancel()), token: cancel.Token));
        Assert.Empty(await _store.ListAsync(file));
        Assert.Empty(Directory.GetDirectories(Directory.GetDirectories(_store.Folder).Single()));
    }

    [Fact]
    public async Task What_a_closed_window_left_in_the_middle_is_not_a_version()
    {
        var file = Project();
        var entry = await Save(file);
        var parent = Path.GetDirectoryName(entry.Folder)!;
        var (recent, old) = (Directory.CreateDirectory(Path.Combine(parent, ".tmp-1")), Directory.CreateDirectory(Path.Combine(parent, ".tmp-2")));
        File.WriteAllText(Path.Combine(old.FullName, "files.zip"), "x");
        old.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-2);
        Assert.Single(await _store.ListAsync(file));
        Assert.True(Directory.Exists(recent.FullName)); // another window may still be writing it
        Assert.False(Directory.Exists(old.FullName));
    }

    [Fact]
    public async Task Two_windows_can_keep_at_the_same_moment()
    {
        var file = Project();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => new VersionStore(_store.Folder).SaveAsync(Manifest(file), Content(), ProjectArchive.Of(file), null, default)));
        Assert.Equal(6, (await _store.ListAsync(file)).Count);
    }

    [Fact]
    public async Task Deleting_takes_only_that_one()
    {
        var file = Project();
        var (a, b) = (await Save(file), await Save(file));
        await _store.DeleteAsync(a);
        Assert.Equal(b.Folder, Assert.Single(await _store.ListAsync(file)).Folder);
        await _store.DeleteAsync(a); // already gone
        await Assert.ThrowsAsync<ArgumentException>(() => _store.DeleteAsync(new VersionEntry(Path.GetDirectoryName(file)!, null, null, 0)));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task A_version_in_use_is_not_half_deleted()
    {
        var file = Project();
        var entry = await Save(file);
        using (new FileStream(Path.Combine(entry.Folder, "report.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.StartsWith("A versão não foi excluída", (await Assert.ThrowsAsync<VersionException>(() => _store.DeleteAsync(entry))).Message);
        Assert.Null(Assert.Single(await _store.ListAsync(file)).Problem);
    }

    [Fact]
    public async Task One_of_a_newer_version_is_seen_and_not_touched()
    {
        var file = Project();
        var path = Path.Combine((await Save(file)).Folder, "manifest.json");
        File.WriteAllText(path, """{ "Format": 2, "Outro": true }""");
        var entry = Assert.Single(await _store.ListAsync(file));
        Assert.True(entry.IsNewer);
        Assert.Equal(new DateTime(2026, 12, 28, 10, 30, 0), entry.CreatedAt);
        await Assert.ThrowsAsync<VersionException>(() => _store.LoadAsync(entry));
        await Assert.ThrowsAsync<VersionException>(() => _store.DeleteAsync(entry));
        Assert.True(File.Exists(path));
    }

    [Theory]
    [InlineData("manifest.json", "{ quebrado")]
    [InlineData("manifest.json", "null")]
    [InlineData("manifest.json", null)]
    [InlineData("model.json", null)]
    public async Task A_damaged_one_is_said_and_can_be_deleted(string name, string? text)
    {
        var file = Project();
        var path = Path.Combine((await Save(file)).Folder, name);
        if (text is null) File.Delete(path); else File.WriteAllText(path, text);
        var entry = Assert.Single(await _store.ListAsync(file));
        Assert.Equal("Os arquivos desta versão estão incompletos ou danificados.", entry.Problem);
        await _store.DeleteAsync(entry);
        Assert.Empty(await _store.ListAsync(file));
    }

    [Fact]
    public async Task A_damaged_model_is_said_when_opened()
    {
        var file = Project();
        var entry = await Save(file);
        File.WriteAllText(Path.Combine(entry.Folder, "model.json"), "{");
        Assert.Contains("danificados", (await Assert.ThrowsAsync<VersionException>(() => _store.LoadAsync(entry))).Message);
    }

    [Fact]
    public async Task Never_writes_over_anything()
    {
        var file = Project();
        var entry = await Save(file, ProjectArchive.Of(file));
        var used = Directory.CreateDirectory(Path.Combine(_root, "usada")).FullName;
        File.WriteAllText(Path.Combine(used, "meu.txt"), "meu");
        Task<string> To(string folder) => _store.ExportAsync(entry, folder, file, null, default);
        Assert.Contains("pasta vazia", (await Assert.ThrowsAsync<VersionException>(() => To(used))).Message);
        Assert.Equal("meu", File.ReadAllText(Path.Combine(used, "meu.txt")));
        Assert.Contains("projeto aberto", (await Assert.ThrowsAsync<VersionException>(() => To(Path.Combine(_root, "projeto", "vendas.Report", "x")))).Message);
        Assert.Contains("versões guardadas", (await Assert.ThrowsAsync<VersionException>(() => To(Path.Combine(_store.Folder, "x")))).Message);
    }

    [Fact]
    public async Task What_the_user_put_in_the_folder_meanwhile_stays_when_it_fails()
    {
        var file = Project();
        var entry = await Save(file, ProjectArchive.Of(file));
        var target = Directory.CreateDirectory(Path.Combine(_root, "saida")).FullName;
        using var cancel = new CancellationTokenSource();
        var watch = new Now(_ => { File.WriteAllText(Path.Combine(target, "meu.txt"), "meu"); cancel.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.ExportAsync(entry, target, file, watch, cancel.Token));
        Assert.Equal([Path.Combine(target, "meu.txt")], Directory.GetFileSystemEntries(target, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_damaged_copy_is_not_saved_as_if_it_were_good()
    {
        var file = Path.Combine(_root, "relatorio.pbix");
        File.WriteAllBytes(file, Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray());
        var entry = await Save(file, ProjectArchive.Of(file));
        var target = Path.Combine(_root, "saida");
        Assert.True(File.Exists(await _store.ExportAsync(entry, Path.Combine(_root, "boa"), file, null, default)));
        using (var zip = File.Open(Path.Combine(entry.Folder, "files.zip"), FileMode.Open))
        {
            zip.Position = 50_000;
            zip.WriteByte((byte)(zip.ReadByte() ^ 0xFF));
        }
        Assert.Contains("danificado", (await Assert.ThrowsAsync<VersionException>(() => _store.ExportAsync(entry, target, file, null, default))).Message);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Without_room_or_with_a_locked_file_nothing_is_kept()
    {
        var file = Path.Combine(_root, "relatorio.pbix");
        File.WriteAllText(file, "x");
        var copy = ProjectArchive.Of(file);
        var huge = copy with { Files = [copy.Files[0] with { Length = long.MaxValue / 4 }] };
        Assert.Contains("espaço livre", (await Assert.ThrowsAsync<VersionException>(() => Save(file, huge))).Message);
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<VersionException>(() => Save(file, copy));
        Assert.Empty(await _store.ListAsync(file));
    }

    [Fact]
    public async Task Nothing_goes_out_of_the_chosen_folder()
    {
        var file = Project();
        var entry = await Save(file, ProjectArchive.Of(file));
        using (var zip = new ZipArchive(File.Open(Path.Combine(entry.Folder, "files.zip"), FileMode.Create), ZipArchiveMode.Create))
        {
            using (var ok = zip.CreateEntry("a.txt").Open()) ok.Write("a"u8);
            using var bad = zip.CreateEntry("../fora.txt").Open();
            bad.Write("x"u8);
        }
        var target = Path.Combine(_root, "saida");
        await Assert.ThrowsAsync<VersionException>(() => _store.ExportAsync(entry, target, file, null, default));
        Assert.False(File.Exists(Path.Combine(_root, "fora.txt")));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Cancelling_a_saved_copy_empties_the_folder_that_was_chosen()
    {
        var file = Project();
        var entry = await Save(file, ProjectArchive.Of(file));
        var target = Directory.CreateDirectory(Path.Combine(_root, "saida")).FullName;
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.ExportAsync(entry, target, file, new Now(_ => cancel.Cancel()), cancel.Token));
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    [Fact]
    public async Task A_model_in_another_folder_goes_along()
    {
        var file = Project();
        var root = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(Path.Combine(root, "relatorios"));
        Directory.Move(Path.Combine(root, "vendas.Report"), Path.Combine(root, "relatorios", "vendas.Report"));
        File.Move(file, Path.Combine(root, "relatorios", "vendas.pbip"));
        File.WriteAllText(Path.Combine(root, "relatorios", "vendas.Report", "definition.pbir"), """{ "datasetReference": { "byPath": { "path": "../../vendas.SemanticModel" } } }""");
        var copy = ProjectArchive.Of(Path.Combine(root, "relatorios", "vendas.pbip"));
        Assert.Contains("relatorios/vendas.pbip", copy.Files.Select(f => f.Entry));
        Assert.Contains("vendas.SemanticModel/definition/model.tmdl", copy.Files.Select(f => f.Entry));
        var entry = await Save(file, copy);
        Assert.Equal(Path.Combine(_root, "s", "relatorios", "vendas.pbip"), await _store.ExportAsync(entry, Path.Combine(_root, "s"), null, null, default));
    }

    [Fact]
    public void The_key_is_made_once_and_a_damaged_one_is_replaced()
    {
        var folder = Path.Combine(_root, "chave");
        var key = new VersionKeyStore(folder).Get().KeyId;
        Assert.Equal(key, new VersionKeyStore(folder).Get().KeyId);
        File.WriteAllText(Path.Combine(folder, "versions.key"), "%%%");
        var other = new VersionKeyStore(folder).Get().KeyId;
        Assert.NotEqual(key, other);
        Assert.Equal(other, new VersionKeyStore(folder).Get().KeyId);
        Assert.Single(Enumerable.Range(0, 8).AsParallel().Select(_ => new VersionKeyStore(Path.Combine(_root, "nova")).Get().KeyId).Distinct());
    }
}
