namespace PbiQuality.Core.Proposals;

public enum ProposalStatus
{
    Waiting,
    Written,
    Refused,
    /// <summary>What it changes is not as it was when it was made. It cannot be written.</summary>
    Outdated,
    /// <summary>Written, and then taken back by the user.</summary>
    Undone,
}

/// <summary>What a proposal reaches, as "Não usados" finds it.</summary>
/// <param name="Measures">Measures that depend on it, directly or not: "Vendas[Margem]".</param>
/// <param name="Pages">Pages with a visual that shows it or one of those measures.</param>
/// <param name="Visuals">At least that many: two alike on a page, without a title, count as one.</param>
/// <param name="IsComplete">
/// False when there may be more, and the page says so: a report could not be read, or none was, or a calculation item cites the measure, which may change any
/// visual. That a filter of security uses it is not said here, since this goes to Claude.
/// </param>
public sealed record ProposalImpact(IReadOnlyList<string> Measures, IReadOnlyList<string> Pages, int Visuals, bool IsComplete);

/// <summary>What Claude asked for, checked by the window and kept in its memory only. It writes nothing by itself.</summary>
/// <param name="Id">The same when Claude sends another version of it.</param>
/// <param name="Revision">1, 2… A confirmation is good only for the revision that was on the screen.</param>
/// <param name="Reading">
/// The last reading of the model it was looked at with. The window reads again after every write, so a new reading alone does not end a proposal: it
/// goes on, with the impact and the warnings made again, while what it changes is as it was. That is, the value is still the Before of the text or of
/// the DAX, or the table of the new measure exists and its name is free. Otherwise it is <see cref="ProposalStatus.Outdated"/>.
/// </param>
/// <param name="Reason">Written by Claude and not checked: plain text, never inside a question of ours.</param>
public sealed record Proposal(
    string Id, int Revision, string DatabaseId, int Reading, ProposedChange Change, string Reason, DateTimeOffset ReceivedAt)
{
    public ProposalStatus Status { get; init; } = ProposalStatus.Waiting;
    public ProposalImpact? Impact { get; init; }

    /// <summary>Rules that would find something new with it (pt-BR).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// The only door from Claude to the window: it leaves a proposal and reads what became of the others. Nothing here approves, refuses or writes.
/// Called from the threads of the pipe.
/// </summary>
public interface IProposalInbox
{
    /// <summary>A proposal for the same thing that is waiting, or that is outdated, is replaced, with the next revision.</summary>
    /// <returns>Null when the model was read again after <paramref name="reading"/>: nothing was added.</returns>
    Proposal? Add(ProposedChange change, int reading, string reason, ProposalImpact? impact, IReadOnlyList<string> warnings);

    /// <summary>Those of this window, the ones already decided too.</summary>
    IReadOnlyList<Proposal> List();
}

public enum DaxProblemKind
{
    Syntax,
    /// <summary>A table, column, measure or function that does not exist.</summary>
    UnknownName,
    /// <summary>The measure would depend on itself.</summary>
    Circular,
    /// <summary>Refused for another reason. It is not said which: the message of the engine is all there is.</summary>
    Other,
    /// <summary>Power BI Desktop did not answer, or not in time: nothing is known about the DAX, and it does not become a proposal.</summary>
    NotChecked,
}

/// <summary>Why Power BI does not take a DAX. The message of the engine may have data of the tables, so there is no place for it here.</summary>
/// <param name="Line">In the DAX that was sent, from 1; null when not known.</param>
public sealed record DaxProblem(DaxProblemKind Kind, int? Line = null, int? Column = null);

/// <summary>
/// Asks Power BI whether it takes a DAX, without writing nor calculating it. It has no way to return a value. Asked when a proposal comes and again right
/// before it is written: two that are good alone may be circular together.
/// </summary>
public interface IDaxChecker
{
    /// <summary>
    /// Null when Power BI takes it. An error of the engine never comes out as an exception, since its message may have data of the tables: it is
    /// <see cref="DaxProblemKind.NotChecked"/>. Only a cancellation does.
    /// </summary>
    Task<DaxProblem?> CheckAsync(ProposedChange change, CancellationToken cancellationToken);
}
