using System.Reflection;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Mcp;

/// <summary>What Claude sees: exactly <see cref="AssistTools.All"/>, and nothing else of the protocol (no resource, no prompt).</summary>
internal static class ClaudeServer
{
    /// <param name="warn">Gets the tool and what went wrong, in fixed words.</param>
    public static McpServerOptions Options(Relay relay, Action<string> warn)
    {
        var tools = AssistTools.All.Select(ToolOf).ToList();
        return new()
        {
            ServerInfo = new() { Name = "pbiquality", Title = "PbiQuality", Version = Version },
            Handlers = new()
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = tools }),
                CallToolHandler = (request, cancellationToken) => CallAsync(relay, warn, request.Params, cancellationToken),
            },
        };
    }

    private static string Version =>
        typeof(ClaudeServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    private static Tool ToolOf(AssistTool tool)
    {
        using var schema = JsonDocument.Parse(tool.InputSchema);
        return new()
        {
            Name = tool.Name,
            Title = tool.Title,
            Description = tool.Description,
            InputSchema = schema.RootElement.Clone(),
            Annotations = new() { Title = tool.Title, ReadOnlyHint = tool.IsReadOnly }, // the title also here, for a client that only reads this one
        };
    }

    private static async ValueTask<CallToolResult> CallAsync(Relay relay, Action<string> warn, CallToolRequestParams? call, CancellationToken cancellationToken)
    {
        // The name of an unknown one is not repeated: it is a text from outside.
        if (AssistTools.All.FirstOrDefault(t => t.Name == call?.Name) is not { } tool)
            throw new McpProtocolException("Ferramenta desconhecida.", McpErrorCode.InvalidParams);

        var arguments = JsonSerializer.SerializeToElement(call!.Arguments ?? new Dictionary<string, JsonElement>(), McpJsonUtilities.DefaultOptions);
        var answer = await relay.CallAsync(tool.Name, arguments, cancellationToken).ConfigureAwait(false);
        if (answer.IsError) warn($"{tool.Name}: {answer.Status}");
        return new() { Content = [new TextContentBlock { Text = answer.Text }], IsError = answer.IsError };
    }
}
