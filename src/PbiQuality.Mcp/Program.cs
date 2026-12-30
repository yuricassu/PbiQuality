using System.Text;
using ModelContextProtocol.Server;

namespace PbiQuality.Mcp;

/// <summary>pbiq-mcp.exe: Claude starts it, and it relays each request to the window of PbiQuality where the user allowed the reading.</summary>
internal static class Program
{
    private static async Task<int> Main()
    {
        // The output is only for the protocol, which writes to the stream itself: a stray Console.Write of any library goes to the error output.
        Console.SetOut(Console.Error);
        if (!Console.IsInputRedirected)
        {
            Warn("Este programa é aberto pelo Claude, e não faz nada sozinho. Para usar o PbiQuality, abra-o pelo Power BI Desktop.");
            return 1;
        }

        try
        {
            var options = ClaudeServer.Options(new Relay(new WindowClient(WindowClient.ListPipes)), Warn);
            // Without a logger: what the library would write may have the arguments of a request.
            await using var transport = new StdioServerTransport(options);
            await using var server = McpServer.Create(transport, options);
            // The library ends with the input, but only after what is being answered, and a window can take long: nobody is waiting for it any more.
            using var inputClosed = new CancellationTokenSource();
            var watch = transport.MessageReader.Completion.ContinueWith(_ => inputClosed.Cancel(), TaskScheduler.Default);
            try { await server.RunAsync(inputClosed.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (inputClosed.IsCancellationRequested) { }
            await watch.ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
        {
            Warn($"O pbiq-mcp parou por um erro inesperado ({ex.GetType().Name}).");
            return 1;
        }
    }

    /// <summary>In UTF-8, whatever the console uses: Claude keeps it in a log. Never a message of an exception, a name nor anything of a report.</summary>
    private static void Warn(string line)
    {
        try
        {
            using var error = Console.OpenStandardError();
            error.Write(Encoding.UTF8.GetBytes($"pbiq-mcp: {line}{Environment.NewLine}"));
        }
        catch (IOException) { } // nobody is reading it
    }
}
