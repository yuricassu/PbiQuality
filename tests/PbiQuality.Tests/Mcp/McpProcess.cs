using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PbiQuality.Tests.Mcp;

/// <summary>The compiled pbiq-mcp.exe, with the test in the place of Claude: it writes and reads the lines, without the library.</summary>
internal sealed class McpProcess : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly Task<string> _errors;
    private int _lastId;

    public McpProcess()
    {
        var utf8 = new UTF8Encoding(false);
        _process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "pbiq-mcp.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        })!;
        _errors = _process.StandardError.ReadToEndAsync();
    }

    /// <summary>Everything that came by the output.</summary>
    public List<string> Output { get; } = [];

    /// <summary>What was written to the error output: complete only after <see cref="CloseAsync"/>.</summary>
    public Task<string> Errors => _errors;

    public async Task SendAsync(string line)
    {
        await _process.StandardInput.WriteAsync(line + "\n");
        await _process.StandardInput.FlushAsync();
    }

    /// <summary>The first words of the protocol.</summary>
    public async Task<JsonElement> StartAsync()
    {
        var result = await AskAsync("initialize", """{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"teste","version":"1"}}""");
        await SendAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        return result.GetProperty("result");
    }

    public async Task<int> RequestAsync(string method, string parameters)
    {
        await SendAsync($$"""{"jsonrpc":"2.0","id":{{++_lastId}},"method":"{{method}}","params":{{parameters}}}""");
        return _lastId;
    }

    /// <summary>The whole message of the answer, with "result" or "error". One request at a time.</summary>
    public async Task<JsonElement> AskAsync(string method, string parameters = "{}")
    {
        var id = await RequestAsync(method, parameters);
        while (true)
        {
            var line = await _process.StandardOutput.ReadLineAsync().WaitAsync(Patience) ?? throw new EndOfStreamException("pbiq-mcp.exe closed: " + await _errors);
            Output.Add(line);
            var message = JsonDocument.Parse(line).RootElement;
            if (message.TryGetProperty("id", out var answered) && answered.ValueKind == JsonValueKind.Number && answered.GetInt32() == id) return message;
        }
    }

    public async Task<(string Text, bool IsError)> CallAsync(string tool, string arguments)
    {
        var result = (await AskAsync("tools/call", $$"""{"name":"{{tool}}","arguments":{{arguments}}}""")).GetProperty("result");
        var content = Assert.Single(result.GetProperty("content").EnumerateArray());
        Assert.Equal("text", content.GetProperty("type").GetString());
        return (content.GetProperty("text").GetString()!, result.TryGetProperty("isError", out var error) && error.GetBoolean());
    }

    /// <summary>Closes the input, as Claude does, and waits for the program to end by itself.</summary>
    public async Task<int> CloseAsync()
    {
        _process.StandardInput.Close();
        while (await _process.StandardOutput.ReadLineAsync().WaitAsync(Patience) is { } line) Output.Add(line);
        await _process.WaitForExitAsync().WaitAsync(Patience);
        return _process.ExitCode;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(); // the one that this test started
            await _process.WaitForExitAsync();
        }
        _process.Dispose();
    }
}
