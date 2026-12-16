using PbiQuality.Core;

namespace PbiQuality.Tests;

public class ToolArgumentsTests
{
    [Fact]
    public void Parses_server_and_database()
    {
        Assert.True(ToolArguments.TryParse(["localhost:52123", "a1b2c3"], out var r, out _));
        Assert.Equal("localhost:52123", r!.Server);
        Assert.Equal("a1b2c3", r.Database);
    }

    [Fact]
    public void Database_is_optional()
    {
        Assert.True(ToolArguments.TryParse(["localhost:52123"], out var r, out _));
        Assert.Null(r!.Database);
    }

    [Theory]
    [InlineData("")]
    [InlineData("myserver:1234")]
    [InlineData("localhost:abc")]
    [InlineData("localhost:0")]
    [InlineData("localhost:70000")]
    public void Rejects_invalid_server(string server)
    {
        Assert.False(ToolArguments.TryParse([server], out var r, out var error));
        Assert.Null(r);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Rejects_missing_arguments()
    {
        Assert.False(ToolArguments.TryParse([], out _, out var error));
        Assert.Contains("Ferramentas Externas", error);
    }
}
