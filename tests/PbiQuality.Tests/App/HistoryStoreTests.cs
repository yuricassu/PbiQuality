using System.IO;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.Tests.App;

public sealed class HistoryStoreTests : IDisposable
{
    private const string Model = @"C:\x\Vendas.pbix";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-history-" + Guid.NewGuid().ToString("N"));
    private readonly HistoryStore _store;

    public HistoryStoreTests() => _store = new HistoryStore(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static Reading Reading(string session, params string[] measures) => new()
    {
        Session = session, ReadAt = new DateTime(2026, 12, 21, 10, 0, 0), ToolVersion = "1.3.0", ScoreVersion = 2, Score = 100 - measures.Length,
        Rules = [new RuleReading("DOC002", 1, 50)],
        Findings = measures.Select(m => new FindingKey("DOC002", new ObjectRef("Measure", "medidas", m))).ToList(),
    };

    private string SavedFile => Assert.Single(Directory.GetFiles(_folder, "*.json"));

    private async Task<string> Sessions() => string.Join(",", (await _store.LoadAsync(Model)).Select(r => r.Session));

    [Fact]
    public async Task Readings_are_there_the_next_time_oldest_first()
    {
        Assert.Empty(await _store.LoadAsync(Model));
        await _store.SaveAsync(Model, Reading("a", "x", "ação"));
        await _store.SaveAsync(Model.ToUpperInvariant(), Reading("b", "x"));

        var read = await new HistoryStore(_folder).LoadAsync(Model);
        Assert.Equal(["a", "b"], read.Select(r => r.Session));
        Assert.Equal("ação", read[0].Findings[1].Target.Name);
        Assert.Equal((98, 50), (read[0].Score, read[0].Rules[0].Population));
        Assert.Empty(await _store.LoadAsync(@"C:\y\Vendas.pbix"));
    }

    [Fact]
    public async Task Opening_without_changes_does_not_touch_the_file()
    {
        await _store.SaveAsync(Model, Reading("a", "x"));
        var before = File.GetLastWriteTimeUtc(SavedFile);
        await _store.SaveAsync(Model, Reading("b", "x"));
        Assert.Equal((before, "a"), (File.GetLastWriteTimeUtc(SavedFile), await Sessions()));
    }

    [Fact]
    public async Task A_window_replaces_its_own_reading_and_undoing_removes_it()
    {
        await _store.SaveAsync(Model, Reading("a", "x", "y"));
        await _store.SaveAsync(Model, Reading("b", "x"));
        await _store.SaveAsync(Model, Reading("b"));
        Assert.Equal("a,b", await Sessions());
        Assert.Empty((await _store.LoadAsync(Model))[1].Findings);

        await _store.SaveAsync(Model, Reading("b", "x", "y")); // Desfazer
        Assert.Equal("a", await Sessions());
    }

    [Fact]
    public async Task Only_the_last_ones_are_kept()
    {
        for (var i = 0; i < 13; i++) await _store.SaveAsync(Model, Reading($"s{i}", $"m{i}"));
        Assert.Equal(string.Join(",", Enumerable.Range(3, HistoryStore.KeepPerFile).Select(i => $"s{i}")), await Sessions());
    }

    [Fact]
    public async Task Very_large_readings_leave_sooner()
    {
        for (var i = 0; i < 6; i++) await _store.SaveAsync(Model, Reading($"s{i}", Enumerable.Range(i, 15_000).Select(n => $"m{n}").ToArray()));
        Assert.Equal("s3,s4,s5", await Sessions());
    }

    [Fact]
    public async Task Two_windows_do_not_lose_each_other_readings()
    {
        var other = new HistoryStore(_folder);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => (i % 2 == 0 ? _store : other).SaveAsync(Model, Reading($"s{i}", $"m{i}"))));
        Assert.Equal(8, (await _store.LoadAsync(Model)).Count);
    }

    [Theory]
    [InlineData("{ quebrado")]
    [InlineData("null")]
    [InlineData("{\"File\":\"x\"}")]
    [InlineData("{\"File\":\"x\",\"Readings\":[null]}")]
    [InlineData("{\"File\":\"x\",\"Readings\":[{\"Score\":1}]}")]
    [InlineData("{\"File\":\"x\",\"Readings\":[{\"ReadAt\":\"2026-12-21T10:00:00\",\"Session\":\"a\",\"ToolVersion\":\"1\",\"ScoreVersion\":2,\"Findings\":[{\"RuleId\":\"A\"}]}]}")]
    [InlineData("{\"File\":\"x\",\"Readings\":[{\"ReadAt\":\"2026-12-21T10:00:00\",\"Session\":\"a\",\"ToolVersion\":\"1\",\"ScoreVersion\":2,\"Rules\":[{\"Id\":\"A\"},{\"Id\":\"A\"}]}]}")]
    public async Task A_damaged_history_is_reported_and_set_aside_by_the_next_reading(string text)
    {
        await _store.SaveAsync(Model, Reading("a"));
        await File.WriteAllTextAsync(SavedFile, text);

        await Assert.ThrowsAsync<UnreadableModelFileException>(() => _store.LoadAsync(Model));
        Assert.Equal(text, await File.ReadAllTextAsync(SavedFile));

        await _store.SaveAsync(Model, Reading("b"));
        Assert.Equal("b", await Sessions());
        Assert.Equal(text, await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_folder, "*.ilegivel"))));
    }

    [Fact]
    public async Task A_history_from_a_newer_version_is_never_touched()
    {
        const string newer = "{\"File\":\"x\",\"Readings\":{},\"Version\":2}";
        await _store.SaveAsync(Model, Reading("a"));
        await File.WriteAllTextAsync(SavedFile, newer);

        await Assert.ThrowsAsync<NewerModelFileException>(() => _store.LoadAsync(Model));
        await Assert.ThrowsAsync<NewerModelFileException>(() => _store.SaveAsync(Model, Reading("b")));
        Assert.Equal(newer, await File.ReadAllTextAsync(SavedFile));
    }
}
