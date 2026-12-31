namespace PbiQuality.Assist;

/// <summary>One request that was answered: when, and the title of the tool (pt-BR). Nothing of what was answered is kept.</summary>
public sealed record AssistReading(DateTimeOffset At, string What);

/// <summary>What Claude read in this session, for the page to show. Only in memory. Used from the threads of the pipe.</summary>
public sealed class AssistLog
{
    /// <summary>A long conversation reads a lot: the oldest ones go.</summary>
    public const int Limit = 500;

    private readonly object _lock = new();
    private readonly LinkedList<AssistReading> _readings = new();

    /// <summary>Raised on a thread of the pipe, never on the one of the window.</summary>
    public event Action? Added;

    /// <summary>The newest first.</summary>
    public IReadOnlyList<AssistReading> Readings
    {
        get { lock (_lock) return [.. _readings]; }
    }

    internal void Add(AssistReading reading)
    {
        lock (_lock)
        {
            _readings.AddFirst(reading);
            if (_readings.Count > Limit) _readings.RemoveLast();
        }
        try { Added?.Invoke(); }
        catch (Exception) { } // a page that is closing does not take the answer with it
    }
}
