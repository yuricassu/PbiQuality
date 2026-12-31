using PbiQuality.Assist;

namespace PbiQuality.App.Services;

/// <summary>The pipe of this window: only there while the person lets Claude read (CLAUDE.md rule 1). Use from the UI thread.</summary>
public sealed class ClaudeLink : IClaudeLink
{
    private readonly Func<AssistLog, AssistServer> _create;
    private readonly AssistLog _log = new(); // of the whole session: what was read does not come back
    private AssistServer? _server;
    private bool _hasRead, _isClosed;
    private int _turnedOff; // counts, also what was not on yet

    /// <param name="create">A server that was turned off does not go on again: each time is another one.</param>
    public ClaudeLink(Func<AssistLog, AssistServer> create, SynchronizationContext ui)
    {
        _create = create;
        _log.Added += () => ui.Post(_ => // it comes in a thread of the pipe
        {
            _hasRead = true;
            Changed?.Invoke();
        }, null);
    }

    public ClaudeLinkState State => _server is null ? ClaudeLinkState.Off : _hasRead ? ClaudeLinkState.Connected : ClaudeLinkState.Waiting;
    public IReadOnlyList<ClaudeReading> Readings => [.. _log.Readings.Select(r => new ClaudeReading(r.At, r.What))];
    public event Action? Changed;

    public async Task<string?> TurnOnAsync()
    {
        if (_server is not null || _isClosed) return null;
        _hasRead = false;
        var asked = _turnedOff;
        var server = _create(_log);
        if (await Task.Run(server.Start) is { } problem) return problem; // it may wait a second for the name
        if (_isClosed || _server is not null || _turnedOff != asked)
        {
            server.Stop();
            return null;
        }
        _server = server;
        Changed?.Invoke();
        return null;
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
