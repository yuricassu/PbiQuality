using System.IO;
using PbiQuality.Files;

namespace PbiQuality.Tests.Files;

public sealed class ClaudeStoresTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbiq-claude-" + Guid.NewGuid().ToString("N"));
    private const string Report = @"C:\projeto\Vendas v1.2.pbix";

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void What_was_allowed_is_the_same_for_every_window_until_it_is_forgotten()
    {
        var (one, other) = (new ClaudeConsentStore(_folder), new ClaudeConsentStore(_folder));
        Assert.Null(one.Read());
        one.Forget(); // nothing to forget
        one.Allow(3);
        Assert.Equal(3, other.Read());
        one.Allow(4);
        Assert.Equal(4, other.Read());
        other.Forget();
        Assert.Null(one.Read());
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Version\":1,\"List\":")]
    [InlineData("{\"Version\":2,\"List\":1}")] // of a newer PbiQuality
    [InlineData("{\"Version\":1}")]
    [InlineData("{\"Version\":1,\"List\":0}")]
    [InlineData("{\"Version\":1,\"List\":\"1\"}")]
    public void What_cannot_be_understood_allows_nothing(string text)
    {
        var store = new ClaudeConsentStore(_folder);
        store.Allow(1);
        File.WriteAllText(Assert.Single(Directory.GetFiles(_folder)), text);
        Assert.Null(store.Read());
        store.Allow(1); // the user read the list again
        Assert.Equal(1, store.Read());
    }

    [Fact]
    public void What_cannot_be_opened_allows_nothing()
    {
        var store = new ClaudeConsentStore(_folder);
        store.Allow(1);
        using var held = new FileStream(Assert.Single(Directory.GetFiles(_folder)), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(store.Read());
    }

    [Fact]
    public void A_blocked_report_is_known_by_its_path_or_by_its_name()
    {
        var store = new ClaudeBlockStore(_folder);
        Assert.False(store.IsBlocked(Report, "Vendas v1.2") || store.IsBlocked(null, "Vendas v1.2"));
        store.Block(Report);
        Assert.True(store.IsBlocked(Report.ToUpperInvariant(), "x"));
        Assert.True(store.IsBlocked(null, "vendas v1.2") && store.IsBlocked(null, "Vendas v1.2.pbix"));
        Assert.False(store.IsBlocked(@"C:\outra\Vendas v1.2.pbix", "Vendas v1.2")); // the path is known, and it is another file
        Assert.False(store.IsBlocked(null, "Vendas v1") || store.IsBlocked(null, "Vendas"));

        Assert.True(store.IsBlocked(null, null)); // it may be that one
        Assert.False(new ClaudeBlockStore(_folder + "-vazia").IsBlocked(null, null));

        var file = Assert.Single(Directory.GetFiles(_folder));
        File.WriteAllText(file, "estragado");
        Assert.True(store.IsBlocked(Report, "x"));
        store.Unblock(Report);
        Assert.False(store.IsBlocked(Report, "x") || store.IsBlocked(null, "Vendas v1.2"));
    }

    /// <summary>The names of the files that are already there do not change.</summary>
    [Theory]
    [InlineData(@"C:\projeto\Vendas v1.2.pbix", "Vendas v1.2")]
    [InlineData(@"C:\projeto\Vendas.2026", "Vendas")]
    [InlineData(@"C:\projeto\0123456789012345678901234567890123456789012345678901234567890123456789.pbip", "012345678901234567890123456789012345678901234567890123456789")]
    public void The_file_has_the_name_of_the_report(string path, string name)
    {
        new ClaudeBlockStore(_folder).Block(path);
        var file = Path.GetFileNameWithoutExtension(Assert.Single(Directory.GetFiles(_folder)));
        Assert.Equal(name, file[..file.LastIndexOf('_')]);
    }
}
