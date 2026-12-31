namespace PbiQuality.App.Services;

public enum ClaudeLinkState
{
    /// <summary>How every window opens: there is no pipe, and Claude cannot read anything.</summary>
    Off,
    /// <summary>On, and Claude has not asked for anything yet.</summary>
    Waiting,
    /// <summary>Claude has read something in this session.</summary>
    Connected,
}

/// <summary>One request that was answered.</summary>
/// <param name="What">The title of the tool (pt-BR).</param>
public sealed record ClaudeReading(DateTimeOffset At, string What);

/// <summary>Lets Claude read the report of this window. Nothing about it is saved: it ends when the window closes. All of it runs on the UI thread.</summary>
public interface IClaudeLink
{
    ClaudeLinkState State { get; }

    /// <summary>What was read in this session, the newest first.</summary>
    IReadOnlyList<ClaudeReading> Readings { get; }

    event Action? Changed;

    /// <summary>Only after the user saw what goes and what does not, and confirmed (CLAUDE.md rule 1).</summary>
    /// <returns>Null when it is on; otherwise why it could not be (pt-BR).</returns>
    Task<string?> TurnOnAsync();

    /// <summary>When it ends there is no pipe any more. The proposals already here stay.</summary>
    /// <remarks>Also stops one that is still turning on.</remarks>
    Task TurnOffAsync();

    /// <summary>The window closed: it ends without waiting, and does not go on again.</summary>
    void Close();
}
