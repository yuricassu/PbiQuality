using PbiQuality.Assist;

namespace PbiQuality.App.Services;

/// <summary>The pipe of this window: only there while the person lets Claude read (CLAUDE.md rule 1). Use from the UI thread.</summary>
public sealed class ClaudeLink : IClaudeLink
{
    /// <summary>What was read of the reports of long ago leaves the list.</summary>
    private const int MaxReports = 10;

    private readonly Func<AssistLog, Func<bool>, AssistServer> _create;
    private readonly SynchronizationContext _ui;
    private readonly List<(ClaudeReport Report, AssistLog Log)> _logs = []; // of the whole session: what was read does not come back
    private AssistServer? _server;
    private bool _hasRead, _isClosed;
    private int _turnedOff; // counts, also what was not on yet

    /// <param name="create">A server that was turned off does not go on again: each time is another one. The function says, before each answer, whether it still may read.</param>
    public ClaudeLink(Func<AssistLog, Func<bool>, AssistServer> create, SynchronizationContext ui) => (_create, _ui) = (create, ui);

    public ClaudeLinkState State => _server is null ? ClaudeLinkState.Off : _hasRead ? ClaudeLinkState.Connected : ClaudeLinkState.Waiting;
    public IReadOnlyList<ClaudeReading> Readings => [.. _logs.AsEnumerable().Reverse().SelectMany(l => l.Log.Readings.Select(r => new ClaudeReading(r.At, r.What, l.Report)))];
    public event Action? Changed;
    public event Action? Refused;

    public async Task<string?> TurnOnAsync(ClaudeReport report, Func<bool> mayRead)
    {
        if (_server is not null || _isClosed) return null;
        _hasRead = false;
        var asked = _turnedOff;
        var server = _create(LogOf(report), mayRead);
        server.Refused += () => _ui.Post(_ => // it comes in a thread of the pipe
        {
            if (_server != server) return;
            _ = TurnOffAsync();
            Refused?.Invoke();
        }, null);
        if (await Task.Run(server.Start) is { } problem) return problem; // it may wait a second for the name
        if (_isClosed || _server is not null || _turnedOff != asked)
        {
            server.Stop();
            return null;
        }
        if (server.IsStopped) // refused before it was kept here
        {
            Refused?.Invoke();
            return null;
        }
        _server = server;
        Changed?.Invoke();
        return null;
    }

    private AssistLog LogOf(ClaudeReport report)
    {
        if (_logs.Count > 0 && _logs[^1].Report == report) return _logs[^1].Log;
        var log = new AssistLog();
        log.Added += () => _ui.Post(_ => // it comes in a thread of the pipe
        {
            if (_logs[^1].Log == log) _hasRead = true; // and not the last answer about the report of before
            Changed?.Invoke();
        }, null);
        _logs.Add((report, log));
        if (_logs.Count > MaxReports) _logs.RemoveAt(0);
        return log;
    }

    public async Task TurnOffAsync()
    {
        _turnedOff++;
        if (_server is not { } server) return;
        _server = null;
        server.Stop(); // at once: what follows only waits for what was being answered
        Changed?.Invoke();
        await server.DisposeAsync();
    }

    /// <summary>The window closed. Without waiting: what is being answered may be waiting for its thread.</summary>
    public void Close()
    {
        _isClosed = true;
        _server?.Stop();
        _server = null;
    }
}
