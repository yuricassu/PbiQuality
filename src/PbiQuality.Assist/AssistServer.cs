using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Assist;

/// <summary>
/// The end of the pipe in the window. It exists only between <see cref="Start"/> and <see cref="Stop"/>: before and after, there is nowhere to read from.
/// Each connection is one request and one answer. A fixed number of them is open all the time, so the name never gets free for another program, and one that is
/// slow or broken takes only its own place.
/// On the thread of the window, call <see cref="Stop"/>, or await <see cref="DisposeAsync"/>; never block on it: what is being answered may be waiting for that thread.
/// </summary>
/// <param name="mayRead">Asked before each request and again before its answer leaves, on a thread of the pipe: the user may have said no in another window.</param>
public sealed class AssistServer(AssistAnswers answers, Func<bool>? mayRead = null) : IAsyncDisposable
{
    /// <summary>Claude opens two copies of pbiq-mcp.exe, and each one may ask for several things at the same time. The next one waits for a free place.</summary>
    internal const int Places = 16;

    /// <summary>It may not read any more, and is already off. Once, on a thread of the pipe.</summary>
    public event Action? Refused;

    private readonly CancellationTokenSource _stop = new();
    private readonly object _lock = new();
    private readonly List<NamedPipeServerStream> _pipes = [];
    private Task _work = Task.CompletedTask;
    private bool _isStarted;

    internal string PipeName { get; init; } = AssistPipe.NameFor(Environment.ProcessId);

    /// <summary>To receive the whole request, to deliver the answer, and to wait for the other side to close.</summary>
    internal TimeSpan TransferLimit { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long the name may still be taken by the server that was just turned off: Windows closes a pipe only when what was using it ends (up to 16 ms, when it was seen).</summary>
    private static readonly TimeSpan NameLimit = TimeSpan.FromSeconds(1);

    /// <summary>Only after the user allowed the reading (CLAUDE.md rule 1). It may take <see cref="NameLimit"/> when another program has the name.</summary>
    /// <returns>Null when it is on; otherwise why it could not be (pt-BR).</returns>
    public string? Start()
    {
        ObjectDisposedException.ThrowIf(_stop.IsCancellationRequested, this);
        if (_isStarted) throw new InvalidOperationException("The server has already started.");
        try
        {
            // The first one refuses a name that already exists: another program could be waiting there for Claude.
            _pipes.Add(OpenFirst());
            while (_pipes.Count < Places) _pipes.Add(Open(isFirst: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var pipe in _pipes) pipe.Dispose();
            _pipes.Clear();
            return "Não foi possível ligar: outro programa já usa o nome desta conexão. Feche esta janela, abra o PbiQuality de novo pelo Power BI e tente outra vez.";
        }
        _isStarted = true;
        _work = Task.WhenAll(Enumerable.Range(0, Places).Select(place => Task.Run(() => ServeAsync(place))));
        return null;
    }

    /// <summary>Closes the pipe at once, and with it whoever is connected: what was being answered does not leave. It does not wait for the work to end.</summary>
    public void Stop()
    {
        if (_stop.IsCancellationRequested) return;
        _ = _stop.CancelAsync(); // from here on it is off; who is waiting is told on another thread
        lock (_lock) foreach (var pipe in _pipes) pipe.Dispose();
    }

    /// <summary><see cref="Stop"/>, and then waits for the work to end.</summary>
    public async ValueTask DisposeAsync()
    {
        Stop();
        await _work.ConfigureAwait(false);
    }

    /// <summary>Each try refuses a name that exists: waiting never makes it share one.</summary>
    private NamedPipeServerStream OpenFirst()
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try { return Open(isFirst: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && clock.Elapsed < NameLimit) { Thread.Sleep(10); }
        }
    }

    private NamedPipeServerStream Open(bool isFirst) => new NamedPipeServerStream(PipeName, PipeDirection.InOut, Places, PipeTransmissionMode.Byte,
        PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous | (isFirst ? PipeOptions.FirstPipeInstance : PipeOptions.None));

    /// <summary>One place: a connection after the other, until it is turned off. Nothing that a connection does ends it.</summary>
    private async Task ServeAsync(int place)
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            lock (_lock) pipe = _pipes[place];
            try
            {
                await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                if (IsFromThisComputer(pipe)) await AnswerAsync(pipe).ConfigureAwait(false);
            }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (Exception) { } // it closed, did not end in time or is not of this protocol: only this connection is lost

            try { pipe.Disconnect(); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException) // who came left before it was waited for, and this one takes nobody else
            {
                if (!OpenAgain(place)) await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    private bool OpenAgain(int place)
    {
        lock (_lock)
        {
            if (_stop.IsCancellationRequested) return true;
            _pipes[place].Dispose();
            try { _pipes[place] = Open(isFirst: false); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } // tried again soon
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe)
    {
        AssistRequest request;
        using (var clock = Clock()) request = await AssistPipe.ReadAsync<AssistRequest>(pipe, clock.Token).ConfigureAwait(false);
        if (IsRefused()) return;
        var response = await answers.AnswerAsync(request, _stop.Token).ConfigureAwait(false);
        if (IsRefused()) return;
        using (var clock = Clock())
        {
            await AssistPipe.WriteAsync(pipe, response, clock.Token).ConfigureAwait(false);
            // Disconnecting throws away what the other side did not read yet: it is the one that closes.
            await pipe.ReadAsync(new byte[1], clock.Token).ConfigureAwait(false);
        }
    }

    /// <summary>What cannot be asked counts as a no.</summary>
    private bool IsRefused()
    {
        bool isAllowed;
        try { isAllowed = mayRead?.Invoke() ?? true; }
        catch (Exception) { isAllowed = false; }
        if (isAllowed) return false;
        Stop();
        if (Interlocked.Exchange(ref _isRefused, 1) == 0) Refused?.Invoke();
        return true;
    }

    private int _isRefused;
    public bool IsStopped => _stop.IsCancellationRequested;

    private CancellationTokenSource Clock()
    {
        var clock = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        clock.CancelAfter(TransferLimit);
        return clock;
    }

    /// <summary>
    /// The same user may reach a pipe from another computer of the network, and the pipe is only for this one. Windows says who is there only for a remote client:
    /// for a local one, it answers that it is local.
    /// </summary>
    private static bool IsFromThisComputer(NamedPipeServerStream pipe)
    {
        const int pipeLocal = 229;
        return !GetNamedPipeClientComputerName(pipe.SafePipeHandle, new char[256], 512) && Marshal.GetLastPInvokeError() == pipeLocal;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetNamedPipeClientComputerNameW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientComputerName(SafeHandle pipe, [Out] char[] name, uint bytes);
}
