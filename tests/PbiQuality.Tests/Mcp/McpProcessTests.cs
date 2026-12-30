using System.Diagnostics;
using System.Text.Json;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Tests.Mcp;

/// <summary>The compiled program, talked to as Claude talks. They ask only for the windows of the test: list_reports would read the ones that the user has open.</summary>
public class McpProcessTests
{
    private static string Of(FakeWindow window) => $$"""{"report":"{{window.Report}}"}""";

    [Fact]
    public async Task A_whole_conversation_has_only_the_protocol_in_the_output_and_ends_with_the_input()
    {
        await using var window = FakeWindow.Answers(r => new AssistResponse(AssistPipe.Version, "{\"tool\":\"" + r.Tool + "\",\"nome\":\"Ação €\"}\n"));
        await using var mcp = new McpProcess();

        var start = await mcp.StartAsync();
        Assert.Equal("PbiQuality", start.GetProperty("serverInfo").GetProperty("title").GetString());
        Assert.Equal(["logging", "tools"], start.GetProperty("capabilities").EnumerateObject().Select(c => c.Name).Order()); // the library always says logging

        var tools = (await mcp.AskAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal(AssistTools.All.Select(t => t.Name), tools.Select(t => t.GetProperty("name").GetString()));
        foreach (var (tool, offered) in AssistTools.All.Zip(tools))
        {
            Assert.Equal(tool.Title, offered.GetProperty("title").GetString());
            Assert.Equal(tool.Description, offered.GetProperty("description").GetString());
            Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(tool.InputSchema).RootElement, offered.GetProperty("inputSchema")), tool.Name);
            Assert.Equal(tool.IsReadOnly, offered.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        }

        Assert.Equal(("{\"tool\":\"read_model\",\"nome\":\"Ação €\"}\n", false), await mcp.CallAsync(AssistTools.ReadModel, Of(window)));

        Assert.Equal(0, await mcp.CloseAsync());
        Assert.All(mcp.Output, line => Assert.Equal("2.0", JsonDocument.Parse(line).RootElement.GetProperty("jsonrpc").GetString()));
        Assert.Equal("", await mcp.Errors);
    }

    [Fact]
    public async Task An_error_is_an_answer_of_the_tool_and_leaves_no_text_of_the_report_in_the_error_output()
    {
        await using var window = FakeWindow.Error("A medida MARCA mudou.");
        await using var mcp = new McpProcess();
        await mcp.StartAsync();

        Assert.Equal(("A medida MARCA mudou.", true), await mcp.CallAsync(AssistTools.ReadMeasures, Of(window)));
        var closed = await mcp.CallAsync(AssistTools.ReadModel, $$"""{"report":"{{FakeWindow.NewId()}}","MARCA":1}""");
        Assert.True(closed.IsError);

        var unknown = await mcp.AskAsync("tools/call", """{"name":"MARCA","arguments":{}}""");
        Assert.Equal("Ferramenta desconhecida.", unknown.GetProperty("error").GetProperty("message").GetString());

        Assert.Equal(0, await mcp.CloseAsync());
        var errors = await mcp.Errors;
        Assert.Contains("pbiq-mcp: read_measures: Refused", errors);
        Assert.DoesNotContain("MARCA", errors);
    }

    [Fact]
    public async Task A_line_that_is_not_of_the_protocol_does_not_stop_it()
    {
        await using var window = FakeWindow.With("Vendas.pbix");
        await using var mcp = new McpProcess();
        await mcp.StartAsync();
        await mcp.SendAsync("isto não é JSON MARCA");
        await mcp.SendAsync("");
        Assert.False((await mcp.CallAsync(AssistTools.ReadModel, Of(window))).IsError);
        Assert.Equal(0, await mcp.CloseAsync());
        Assert.All(mcp.Output, line => Assert.Equal("2.0", JsonDocument.Parse(line).RootElement.GetProperty("jsonrpc").GetString()));
        Assert.DoesNotContain("MARCA", await mcp.Errors);
    }

    /// <summary>The application of Claude opens two for each server.</summary>
    [Fact]
    public async Task Two_copies_talk_to_the_same_window()
    {
        var both = new TaskCompletionSource();
        var arrived = 0;
        await using var window = FakeWindow.Answers(async _ =>
        {
            if (Interlocked.Increment(ref arrived) == 2) both.SetResult();
            await both.Task;
            return new AssistResponse(AssistPipe.Version, "ok");
        });
        await using var first = new McpProcess();
        await using var second = new McpProcess();
        await Task.WhenAll(first.StartAsync(), second.StartAsync());
        var answers = await Task.WhenAll(first.CallAsync(AssistTools.ReadModel, Of(window)), second.CallAsync(AssistTools.ReadModel, Of(window)));
        Assert.All(answers, a => Assert.Equal(("ok", false), a));
        Assert.Equal([0, 0], await Task.WhenAll(first.CloseAsync(), second.CloseAsync()));
    }

    [Fact]
    public async Task It_ends_with_the_input_even_with_a_request_waiting()
    {
        await using var window = FakeWindow.Hangs();
        await using var mcp = new McpProcess();
        await mcp.StartAsync();
        await mcp.RequestAsync("tools/call", $$"""{"name":"read_model","arguments":{{Of(window)}}}""");
        await window.Taken;

        var clock = Stopwatch.StartNew();
        Assert.Equal(0, await mcp.CloseAsync());
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 15); // and not the limit of the answer
        Assert.All(mcp.Output, line => Assert.Equal("2.0", JsonDocument.Parse(line).RootElement.GetProperty("jsonrpc").GetString()));
    }

    [Fact]
    public async Task A_request_that_Claude_cancels_lets_the_window_go_and_the_next_one_works()
    {
        await using var hangs = FakeWindow.Hangs(places: 1);
        await using var window = FakeWindow.With("Vendas.pbix");
        await using var mcp = new McpProcess();
        await mcp.StartAsync();
        var id = await mcp.RequestAsync("tools/call", $$"""{"name":"read_model","arguments":{{Of(hangs)}}}""");
        await hangs.Taken;
        await mcp.SendAsync($$"""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":{{id}},"reason":"MARCA"} }""");
        await hangs.Left;
        Assert.False((await mcp.CallAsync(AssistTools.ReadModel, Of(window))).IsError);
        await mcp.CloseAsync();
        Assert.Equal("", await mcp.Errors);
    }

    /// <summary>What the library accepts today, so that another version of it does not leave a client out in silence.</summary>
    [Fact]
    public async Task The_newest_protocol_works_without_the_first_words()
    {
        const string meta = """
            "_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"teste","version":"1"},"io.modelcontextprotocol/clientCapabilities":{}}
            """;
        await using var window = FakeWindow.Answers(_ => new AssistResponse(AssistPipe.Version, "ok"));
        await using var mcp = new McpProcess();
        var tools = (await mcp.AskAsync("tools/list", $$"""{ {{meta}} }""")).GetProperty("result").GetProperty("tools");
        Assert.Equal(AssistTools.All.Count, tools.GetArrayLength());
        var answer = await mcp.AskAsync("tools/call", $$"""{ "name":"read_model", "arguments":{{Of(window)}} , {{meta}} }""");
        Assert.Equal("ok", answer.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
    }

    /// <summary>The library refuses them before us, in its words: what matters is that nothing of them comes back and the next one works.</summary>
    [Theory]
    [InlineData("""["MARCA"]""")]
    [InlineData("5")]
    [InlineData("""{"report":"1","value":"MARCA \ud83d"}""")]
    public async Task Arguments_that_are_not_an_object_or_a_text_are_refused(string arguments)
    {
        await using var window = FakeWindow.With("Vendas.pbix");
        await using var mcp = new McpProcess();
        await mcp.StartAsync();
        var answer = await mcp.AskAsync("tools/call", $$"""{"name":"propose_changes","arguments":{{arguments}}}""");
        Assert.True(answer.TryGetProperty("error", out var error), answer.ToString());
        Assert.DoesNotContain("MARCA", answer.ToString());
        Assert.False((await mcp.CallAsync(AssistTools.ReadModel, Of(window))).IsError);
        await mcp.CloseAsync();
        Assert.DoesNotContain("MARCA", await mcp.Errors);
    }
}
