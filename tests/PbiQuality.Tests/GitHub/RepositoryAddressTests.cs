using PbiQuality.GitHub;

namespace PbiQuality.Tests.GitHub;

public class RepositoryAddressTests
{
    [Theory]
    [InlineData("https://github.com/ana/vendas")]
    [InlineData("https://github.com/ana/vendas/")]
    [InlineData("https://github.com/ana/vendas.git")]
    [InlineData("  HTTPS://GitHub.com/ana/vendas ")]
    [InlineData("https://github.com/ana/vendas\r\n")]
    [InlineData("github.com/ana/vendas")]
    [InlineData("ana/vendas")]
    public void The_ways_to_write_a_repository_give_the_same_address(string text)
    {
        Assert.True(RepositoryAddress.TryParse(text, out var address));
        Assert.Equal("https://github.com/ana/vendas", address.Url);
        Assert.Equal("ana/vendas", address.ToString());
    }

    [Theory]
    [InlineData("empresa_x/rel.vendas-2026_a")]
    [InlineData("ana/.github")]
    public void Unusual_names_are_accepted(string text)
    {
        Assert.True(RepositoryAddress.TryParse(text, out var address));
        Assert.Equal("https://github.com/" + text, address.Url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("vendas")]
    [InlineData("ana/")]
    [InlineData("/vendas")]
    [InlineData("ana/vendas/tree/main")]
    [InlineData("ana/..")]
    [InlineData("ana/.git")]
    [InlineData("-ana/vendas")]
    [InlineData("ana/--upload-pack=x")]
    [InlineData("ana/vendas?x=1")]
    [InlineData("ana/vendas\nfoo")]
    [InlineData("http://github.com/ana/vendas")]
    [InlineData("https://gitlab.com/ana/vendas")]
    [InlineData("https://github.com.evil.example/ana/vendas")]
    [InlineData("https://ana:chave@github.com/ana/vendas")]
    [InlineData("https://github.com@evil.example/ana/vendas")]
    [InlineData("git@github.com:ana/vendas.git")]
    [InlineData("file:///c:/vendas")]
    [InlineData(@"\\servidor\pasta")]
    public void Anything_else_is_refused(string? text)
        => Assert.False(RepositoryAddress.TryParse(text, out _));
}
