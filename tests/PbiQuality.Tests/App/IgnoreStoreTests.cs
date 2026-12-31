using System.IO;
using PbiQuality.Analysis.Rules;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.Tests.App;

public sealed class IgnoreStoreTests : IDisposable
{
    private const string Model = @"C:\x\Vendas.pbix";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-ignored-" + Guid.NewGuid().ToString("N"));
    private readonly IgnoreStore _store;

    public IgnoreStoreTests() => _store = new IgnoreStore(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static IgnoredFinding Entry(string name, string rule = "DOC002") =>
        new(rule, new ObjectRef("Measure", "medidas", name), "é intencional", new DateTime(2026, 12, 19, 10, 0, 0));

    private Task Add(string model, params IgnoredFinding[] entries) => _store.ChangeAsync(model, list => IgnoreFilter.Merge(list, entries));

    private string SavedFile => Assert.Single(Directory.GetFiles(_folder, "*.json"));

    [Fact]
    public async Task What_was_ignored_is_there_the_next_time()
    {
        var entry = Entry("ação [1]") with { ObjectId = "guid", DaxSignature = "ABC", Members = ["a", "b"] };
        await Add(Model, entry);

        var read = Assert.Single(await new IgnoreStore(_folder).LoadAsync(Model.ToUpperInvariant()));

        Assert.Equal(entry with { Members = null }, read with { Members = null });
        Assert.Equal(entry.Members, read.Members);
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public async Task Each_file_has_its_own_list()
    {
        await Add(Model, Entry("a"));

        Assert.Empty(await _store.LoadAsync(@"C:\outra\Vendas.pbix"));
        Assert.Empty(await new IgnoreStore(Path.Combine(_folder, "nada")).LoadAsync(Model));
    }

    [Fact]
    public async Task Two_windows_do_not_lose_each_other_changes()
    {
        var other = new IgnoreStore(_folder);
        var all = Enumerable.Range(0, 40).Select(i => Entry($"m{i}")).ToList();

        await Task.WhenAll(all.Select((e, i) => (i % 2 == 0 ? _store : other).ChangeAsync(Model, list => IgnoreFilter.Merge(list, [e]))));

        Assert.Equal(all.Select(e => e.Target.Name).Order(), (await _store.LoadAsync(Model)).Select(e => e.Target.Name).Order());
    }

    [Theory]
    [InlineData("{ quebrado")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"File\":\"x\",\"Entries\":[null]}")]
    [InlineData("{\"File\":\"x\",\"Entries\":[{\"RuleId\":\"DOC002\",\"Reason\":\"m\"}]}")]
    [InlineData("{\"File\":\"x\",\"Entries\":[{\"RuleId\":\"DOC002\",\"Reason\":\" \",\"Target\":{\"ObjectType\":\"Measure\",\"Name\":\"a\"}}]}")]
    public async Task A_damaged_list_is_reported_and_never_overwritten(string text)
    {
        await Add(Model, Entry("a"));
        await File.WriteAllTextAsync(SavedFile, text);

        await Assert.ThrowsAsync<UnreadableModelFileException>(() => _store.LoadAsync(Model));
        Assert.Equal(text, await File.ReadAllTextAsync(SavedFile));

        await Add(Model, Entry("b"));
        Assert.Equal("b", Assert.Single(await _store.LoadAsync(Model)).Target.Name);
        Assert.Equal(text, await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_folder, "*.ilegivel"))));
    }

    [Fact]
    public async Task A_list_from_a_newer_version_is_never_touched()
    {
        const string newer = "{\"File\":\"x\",\"Entries\":{\"another\":\"shape\"},\"Version\":99}";
        await Add(Model, Entry("a"));
        await File.WriteAllTextAsync(SavedFile, newer);

        await Assert.ThrowsAsync<NewerModelFileException>(() => _store.LoadAsync(Model));
        await Assert.ThrowsAsync<NewerModelFileException>(() => Add(Model, Entry("b")));
        Assert.Equal(newer, await File.ReadAllTextAsync(SavedFile));
    }

    [Fact]
    public async Task A_change_that_fails_over_a_damaged_list_leaves_it_there_to_warn_about()
    {
        await Add(Model, Entry("a"));
        await File.WriteAllTextAsync(SavedFile, "{ quebrado");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ChangeAsync(Model, _ => throw new InvalidOperationException()));

        await Assert.ThrowsAsync<UnreadableModelFileException>(() => _store.LoadAsync(Model));
    }

    [Fact]
    public async Task Reading_while_writing_loses_nothing()
    {
        using var stop = new CancellationTokenSource();
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            var other = new IgnoreStore(_folder);
            while (!stop.IsCancellationRequested)
            {
                await other.LoadAsync(Model);
                await other.FindMovedAsync(@"D:\novo\Vendas.pbix"); // reads without the lock
            }
        })).ToList();

        for (var i = 0; i < 40; i++) await Add(Model, Entry($"m{i}"));
        stop.Cancel();
        await Task.WhenAll(readers);

        Assert.Equal(40, (await _store.LoadAsync(Model)).Count);
    }

    [Fact]
    public async Task A_program_holding_the_file_for_a_moment_does_not_stop_the_change()
    {
        await Add(Model, Entry("a"));
        var held = new FileStream(SavedFile, FileMode.Open, FileAccess.Read, FileShare.Read);

        var change = Add(Model, Entry("b"));
        // In a thread of its own: after an await it would wait for one of xUnit, and with all of them busy the file could be held for longer than the tries.
        var release = new Thread(() => { Thread.Sleep(150); held.Dispose(); });
        release.Start();
        await change;

        Assert.Equal(2, (await _store.LoadAsync(Model)).Count);
    }

    [Fact]
    public async Task Long_names_and_other_spellings_of_the_path_work()
    {
        await Add(@"C:\x\" + new string('n', 230) + ".pbix", Entry("a"));
        await Add(Model, Entry("b"));

        Assert.Single(await _store.LoadAsync("C:/x/Vendas.pbix"));
        Assert.Single(await _store.LoadAsync(@"C:\x\.\Vendas.pbix"));
    }

    [Fact]
    public async Task A_renamed_file_in_the_same_folder_is_found_after_one_with_the_same_name()
    {
        await Add(@"C:\x\Antigo.pbix", Entry("a"));
        Assert.Equal(@"C:\x\Antigo.pbix", (await _store.FindMovedAsync(@"C:\x\Novo.pbix"))!.File);

        await Add(@"D:\y\Novo.pbix", Entry("a"));
        await Add(@"C:\x\Outro.pbix", Entry("a"));
        Assert.Equal(@"D:\y\Novo.pbix", (await _store.FindMovedAsync(@"C:\x\Novo.pbix"))!.File);
    }

    [Fact]
    public async Task A_change_that_fails_leaves_the_list_as_it_was()
    {
        await Add(Model, Entry("a"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ChangeAsync(Model, _ => throw new InvalidOperationException()));

        Assert.Single(await _store.LoadAsync(Model));
        await Add(Model, Entry("b")); // the lock was released
    }

    [Fact]
    public async Task The_list_of_a_moved_file_is_found_by_its_name()
    {
        await Add(Model, Entry("a"));

        Assert.Equal(Model, (await _store.FindMovedAsync(@"D:\novo\vendas.pbix"))!.File);
        Assert.Null(await _store.FindMovedAsync(@"D:\novo\Compras.pbix"));
        Assert.Null(await _store.FindMovedAsync(Model)); // it has its own
    }

    [Fact]
    public async Task A_file_that_is_still_there_was_copied_not_moved()
    {
        Directory.CreateDirectory(_folder);
        var here = Path.Combine(_folder, "Vendas.pbix");
        await File.WriteAllTextAsync(here, "");
        await Add(here, Entry("a"));

        Assert.Null(await _store.FindMovedAsync(@"D:\novo\Vendas.pbix"));
    }

    [Theory]
    [InlineData(@"C:\x\Vendas.pbix", "Vendas", true)]
    [InlineData(@"C:\x\Vendas.pbix", "vendas", true)]
    [InlineData(@"C:\x\Vendas.pbix", "Vendas.pbix", true)]
    [InlineData(@"C:\x\Vendas.pbix", null, true)]
    [InlineData(@"C:\x\Vendas.pbix", "Vendas 2026", false)] // saved with another name meanwhile
    [InlineData(null, "Vendas", false)]
    public void The_path_counts_only_when_the_window_agrees(string? path, string? title, bool known) =>
        Assert.Equal(known ? path : null, ModelIdentity.PathOf(new PowerBiInstance(1, title, path)));
}
