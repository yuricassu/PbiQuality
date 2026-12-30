using System.IO.Pipes;
using System.Text.Json;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Mcp;

/// <summary>Asks one window for one thing, in a connection of its own. Everything that can go wrong comes back as an answer.</summary>
/// <param name="pipes">The names of all the pipes of this computer.</param>
internal sealed class WindowClient(Func<IReadOnlyList<string>> pipes)
{
    private const string PipeFolder = @"\\.\pipe\";

    /// <summary>How long to look for a pipe before checking that it still exists. A window with a free place takes milliseconds.</summary>
    public TimeSpan ConnectLimit { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The names are read from the system: no pipe is opened.</summary>
    public static IReadOnlyList<string> ListPipes() => [.. Directory.GetFiles(PipeFolder).Select(path => path[PipeFolder.Length..])];

    /// <summary>The windows where the user allowed the reading, by their process.</summary>
    public IReadOnlyList<int> Windows() => [.. pipes().Select(AssistPipe.ProcessOf).OfType<int>().Distinct().Order()];

    /// <param name="limit">From the connection to the end of the answer.</param>
    /// <exception cref="OperationCanceledException">Only when <paramref name="cancellationToken"/> asked for it.</exception>
    public async Task<WindowAnswer> AskAsync(string pipeName, string tool, JsonElement arguments, TimeSpan limit, CancellationToken cancellationToken)
    {
        using var clock = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        clock.CancelAfter(limit);
        var connected = false;
        try
        {
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            await using (pipe.ConfigureAwait(false))
            {
                while (!connected)
                {
                    try
                    {
                        await pipe.ConnectAsync(ConnectLimit, clock.Token).ConfigureAwait(false);
                        connected = true;
                    }
                    catch (TimeoutException) // not there, or answering others in all its places: only the first one ends here
                    {
                        var windows = Windows();
                        if (!windows.Any(w => AssistPipe.NameFor(w) == pipeName)) return Failed(windows.Count > 0 ? WindowStatus.ThisOneClosed : WindowStatus.Closed);
                    }
                }

                try { await AssistPipe.WriteAsync(pipe, new AssistRequest(AssistPipe.Version, tool, arguments), clock.Token).ConfigureAwait(false); }
                catch (InvalidDataException) { return Failed(WindowStatus.TooBig); }

                var response = await AssistPipe.ReadAsync<AssistResponse>(pipe, clock.Token).ConfigureAwait(false);
                return response.Version < AssistPipe.Version ? Failed(WindowStatus.WindowIsOlder)
                    : response.Version > AssistPipe.Version ? Failed(WindowStatus.WindowIsNewer)
                    : new(response.IsError ? WindowStatus.Refused : WindowStatus.Answered, response.Text);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return Failed(connected ? WindowStatus.TimedOut : WindowStatus.Busy); }
        catch (UnauthorizedAccessException) { return Failed(WindowStatus.OtherUser); }
        catch (InvalidDataException) { return Failed(WindowStatus.NotUnderstood); }
        catch (IOException) { return Failed(WindowStatus.Dropped); } // the end of the stream is one too

        WindowAnswer Failed(WindowStatus status) => WindowAnswer.Failed(status, tool);
    }
}
