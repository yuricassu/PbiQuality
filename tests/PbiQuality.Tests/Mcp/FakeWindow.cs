using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Tests.Mcp;

/// <summary>A window of PbiQuality, only on the side of the pipe. Its id is odd, and a process of Windows never has one: it cannot be taken for a real window.</summary>
internal sealed class FakeWindow : IAsyncDisposable
{
    private readonly CancellationTokenSource _closed = new();
    private readonly Func<NamedPipeServerStream, CancellationToken, Task> _talk;
    private readonly PipeSecurity? _security;
    private readonly Task[] _places;
    private readonly TaskCompletionSource _taken = new(TaskCreationOptions.RunContinuationsAsynchronously), _left = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _connections;

    private FakeWindow(Func<NamedPipeServerStream, CancellationToken, Task> talk, int places = 4, PipeSecurity? security = null)
    {
        (_talk, _security) = (talk, security);
        // Each place is open before the constructor returns: the test does not have to wait for them.
        _places = [.. Enumerable.Range(0, places).Select(_ => ServeAsync(Open(places), places))];
    }

    public int Id { get; } = NewId();
    public string Report => ListedReport.IdOf(Id);
    public string Pipe => AssistPipe.NameFor(Id);
    public int Connections => _connections;
    public ConcurrentQueue<AssistRequest> Requests { get; } = [];

    /// <summary>Until the first request is read, in a window that <see cref="Hangs"/>.</summary>
    public Task Taken => _taken.Task.WaitAsync(TimeSpan.FromSeconds(30));

    /// <summary>Until who asked closes the connection, in a window that <see cref="Hangs"/>.</summary>
    public Task Left => _left.Task.WaitAsync(TimeSpan.FromSeconds(30));

    public static int NewId() => Random.Shared.Next(100_000_000, 1_000_000_000) * 2 + 1;

    /// <summary>One that reads the request and answers.</summary>
    public static FakeWindow Answers(Func<AssistRequest, AssistResponse> answer) => Answers(request => Task.FromResult(answer(request)));

    public static FakeWindow Answers(Func<AssistRequest, Task<AssistResponse>> answer, int places = 4)
    {
        FakeWindow? window = null;
        return window = new(async (pipe, closed) =>
        {
            var request = await AssistPipe.ReadAsync<AssistRequest>(pipe, closed);
            window!.Requests.Enqueue(request);
            await AssistPipe.WriteAsync(pipe, await answer(request).WaitAsync(closed), closed);
        }, places);
    }

    /// <summary>One that has this file open.</summary>
    public static FakeWindow With(string? fileName, bool isReady = true) => Answers(_ =>
        new AssistResponse(AssistPipe.Version, System.Text.Json.JsonSerializer.Serialize(new ListedReport("de outra", fileName, isReady), AssistJson.Options)));

    public static FakeWindow Error(string text, int version = AssistPipe.Version) => Answers(_ => new AssistResponse(version, text, true));

    /// <summary>One that takes the request and never answers.</summary>
    public static FakeWindow Hangs(int places = 4)
    {
        FakeWindow? window = null;
        return window = new(async (pipe, closed) =>
        {
            await AssistPipe.ReadAsync<AssistRequest>(pipe, closed);
            window!._taken.TrySetResult();
            try { await pipe.ReadExactlyAsync(new byte[1], closed); } // nothing more comes: it ends when the other side closes
            catch (IOException) { }
            window._left.TrySetResult();
        }, places);
    }

    /// <summary>One that answers with these bytes and closes the connection.</summary>
    public static FakeWindow Sends(params byte[] bytes) => new(async (pipe, closed) =>
    {
        await AssistPipe.ReadAsync<AssistRequest>(pipe, closed);
        await pipe.WriteAsync(bytes, closed);
        await pipe.FlushAsync(closed);
    });

    /// <summary>One that this user may not open, as the window of another user.</summary>
    public static FakeWindow OfAnotherUser()
    {
        var me = WindowsIdentity.GetCurrent().User!;
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.CreateNewInstance, AccessControlType.Allow)); // for the test to open its places
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.ReadWrite, AccessControlType.Deny));
        return new((_, _) => Task.CompletedTask, places: 1, security);
    }

    private NamedPipeServerStream Open(int places) => _security is { } security
        ? NamedPipeServerStreamAcl.Create(Pipe, PipeDirection.InOut, places, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security)
        : new(Pipe, PipeDirection.InOut, places, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task ServeAsync(NamedPipeServerStream pipe, int places)
    {
        try
        {
            while (true)
            {
                await using (pipe)
                {
                    await pipe.WaitForConnectionAsync(_closed.Token);
                    Interlocked.Increment(ref _connections);
                    try { await _talk(pipe, _closed.Token); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException) { } // the other side gave up
                }
                pipe = Open(places);
            }
        }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        await _closed.CancelAsync();
        await Task.WhenAll(_places);
        _closed.Dispose();
    }
}
