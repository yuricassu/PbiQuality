namespace PbiQuality.App.Services;

public enum ClaudeLinkState
{
    /// <summary>There is no pipe, and Claude cannot read anything.</summary>
    Off,
    /// <summary>On, and Claude has not asked for anything yet.</summary>
    Waiting,
    /// <summary>Claude has read something in this session.</summary>
    Connected,
}

/// <summary>One report from when it was opened in this window until another one took its place. Two with the same name are not the same one.</summary>
public sealed class ClaudeReport(string name)
{
    public string Name { get; } = name;
    public override string ToString() => Name;
}

/// <summary>One request that was answered.</summary>
/// <param name="What">The title of the tool (pt-BR).</param>
public sealed record ClaudeReading(DateTimeOffset At, string What, ClaudeReport Report);

/// <summary>Lets Claude read the report of this window. It ends when the window closes. All of it runs on the UI thread.</summary>
public interface IClaudeLink
{
    ClaudeLinkState State { get; }

    /// <summary>What was read in this session, the newest first.</summary>
    IReadOnlyList<ClaudeReading> Readings { get; }

    event Action? Changed;

    /// <summary>Another window took back the permission, and Claude asked for something: it is already off.</summary>
    event Action? Refused;

    /// <summary>Only after the user saw what goes and what does not, and allowed it in this account of Windows (CLAUDE.md rule 1).</summary>
    /// <param name="mayRead">Asked before each answer, on another thread.</param>
    /// <returns>Null when it is on, or was turned off meanwhile; otherwise why it could not be (pt-BR).</returns>
    Task<string?> TurnOnAsync(ClaudeReport report, Func<bool> mayRead);

    /// <summary>When it ends there is no pipe any more. The proposals already here stay.</summary>
    /// <remarks>Also stops one that is still turning on.</remarks>
    Task TurnOffAsync();

    /// <summary>The window closed: it ends without waiting, and does not go on again.</summary>
    void Close();
}
