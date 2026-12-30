using System.IO;
using System.Text.Json;
using PbiQuality.Files;

namespace PbiQuality.Tests.Files;

public sealed class RemoteLinkStoreTests : IDisposable
{
    private const string Model = @"C:\x\Vendas.pbip";
    private static readonly RemoteLink Link = new("ana/vendas", "ana-lima", "Vendas");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-links-" + Guid.NewGuid().ToString("N"));
    private readonly RemoteLinkStore _store;

    public RemoteLinkStoreTests() => _store = new RemoteLinkStore(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string SavedFile => Assert.Single(Directory.GetFiles(_folder, "*.json"));

    [Fact]
    public async Task Each_file_has_its_own_and_only_names_are_kept()
    {
        Assert.Null(await _store.LoadAsync(Model));
        await _store.SaveAsync(Model, Link);
        Assert.Equal(Link, await new RemoteLinkStore(_folder).LoadAsync(Model.ToUpperInvariant()));
        Assert.Null(await _store.LoadAsync(@"C:\outra\Vendas.pbip"));

        using var saved = JsonDocument.Parse(File.ReadAllText(SavedFile));
        Assert.Equal(["File", "Link", "Version"], saved.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["Repository", "Account", "Report"], saved.RootElement.GetProperty("Link").EnumerateObject().Select(p => p.Name));

        await _store.SaveAsync(Model, Link with { Repository = "ana/outro" });
        Assert.Equal("ana/outro", (await _store.LoadAsync(Model))!.Repository);
    }

    [Fact]
    public async Task An_account_is_used_while_any_file_goes_with_it()
    {
        Assert.False(await _store.IsAccountUsedAsync("ana-lima"));
        await _store.SaveAsync(Model, Link);
        await _store.SaveAsync(@"C:\x\Outro.pbip", Link);
        await _store.RemoveAsync(Model);
        Assert.Null(await _store.LoadAsync(Model));
        Assert.True(await _store.IsAccountUsedAsync("Ana-Lima"));
        Assert.False(await _store.IsAccountUsedAsync("ana"));
        await _store.RemoveAsync(@"C:\x\Outro.pbip");
        await _store.RemoveAsync(@"C:\x\Outro.pbip"); // already gone
        Assert.False(await _store.IsAccountUsedAsync("ana-lima"));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData("{ quebrado")]
    [InlineData("null")]
    [InlineData("""{"File":"x"}""")]
    [InlineData("""{"File":"x","Link":{"Repository":"a/b","Account":" ","Report":"r"}}""")]
    [InlineData("""{"File":"x","Link":{"Repository":"a/b","Report":"r"}}""")]
    public async Task A_damaged_one_is_said_and_kept_aside(string text)
    {
        foreach (var change in new[] { () => _store.SaveAsync(Model, Link), () => _store.RemoveAsync(Model) })
        {
            await _store.SaveAsync(Model, Link);
            await File.WriteAllTextAsync(SavedFile, text);
            await Assert.ThrowsAsync<UnreadableModelFileException>(() => _store.LoadAsync(Model));
            Assert.Equal(text, await File.ReadAllTextAsync(SavedFile));
            Assert.False(await _store.IsAccountUsedAsync("ana-lima"));
            await change();
            var aside = Assert.Single(Directory.GetFiles(_folder, "*.ilegivel"));
            Assert.Equal(text, await File.ReadAllTextAsync(aside));
            File.Delete(aside);
        }
        Assert.Null(await _store.LoadAsync(Model));
    }

    [Fact]
    public async Task One_of_a_newer_version_is_never_touched()
    {
        const string newer = """{"File":"x","Version":2,"Outro":true}""";
        await _store.SaveAsync(Model, Link);
        await File.WriteAllTextAsync(SavedFile, newer);
        await Assert.ThrowsAsync<NewerModelFileException>(() => _store.LoadAsync(Model));
        await Assert.ThrowsAsync<NewerModelFileException>(() => _store.SaveAsync(Model, Link));
        await Assert.ThrowsAsync<NewerModelFileException>(() => _store.RemoveAsync(Model));
        Assert.Equal(newer, await File.ReadAllTextAsync(SavedFile));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task An_incomplete_one_is_not_saved() =>
        await Assert.ThrowsAsync<ArgumentException>(() => _store.SaveAsync(Model, Link with { Account = "" }));

    /// <summary>Otherwise the account would be signed out while another file goes with it.</summary>
    [Fact]
    public async Task In_doubt_an_account_is_used()
    {
        await _store.SaveAsync(Model, Link);
        using (new FileStream(SavedFile, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.True(await _store.IsAccountUsedAsync("outra"));
        Assert.False(await _store.IsAccountUsedAsync("outra"));
        await File.WriteAllTextAsync(SavedFile, """{"File":"x","Version":2}""");
        Assert.True(await _store.IsAccountUsedAsync("outra"));
    }
}
