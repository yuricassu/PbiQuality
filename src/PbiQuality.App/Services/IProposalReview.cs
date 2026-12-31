using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>A text that was not written, and why (pt-BR). It stays in the list.</summary>
public sealed record ProposalLeft(Proposal Proposal, string Problem);

/// <summary>What became of a write. Everything empty and no failure: the user cancelled.</summary>
/// <param name="Left">Only in a group of texts: the model has another value now. A failure writes none.</param>
public sealed record ProposalWriteResult(IReadOnlyList<Proposal> Written, IReadOnlyList<ProposalLeft> Left, WriteFailure? Failure)
{
    public static ProposalWriteResult Cancelled { get; } = new([], [], null);

    /// <summary>What had no error in the model before the write and has one now.</summary>
    public IReadOnlyList<ModelError> NewErrors { get; init; } = [];
}

/// <summary>What the page says of a proposal that is open, and that Claude is never told.</summary>
/// <param name="OutsideReports">
/// What uses the measure, or one that depends on it, outside of the visuals (pt-BR): "Filtro de segurança da tabela Vendas", "Item de cálculo …". Always in
/// the confirmation too: another DAX in a filter of security changes who sees what.
/// </param>
/// <param name="Problem">Why it could not be written now (pt-BR); null when it can. The write looks again.</param>
public sealed record ProposalLook(IReadOnlyList<string> OutsideReports, string? Problem);

/// <summary>
/// The proposals of Claude, for the page where the user decides: the only place where one is written or refused. All of it runs on the UI thread.
/// </summary>
/// <remarks>
/// The methods receive what is on the screen, and not ids: if Claude sent another revision meanwhile, nothing is written.
/// </remarks>
public interface IProposalReview
{
    /// <summary>The ones still to decide, and those that the model left behind (<see cref="ProposalStatus.Outdated"/>), in the order they came.</summary>
    IReadOnlyList<Proposal> Pending { get; }

    /// <summary>One came, was replaced, decided or left behind. The page keeps its selection and the focus.</summary>
    event Action? Changed;

    /// <summary>Asked when a proposal is opened. Writes nothing.</summary>
    Task<ProposalLook> LookAsync(Proposal shown, CancellationToken cancellationToken);

    /// <summary>Changes neither the model, nor the backups, nor any folder.</summary>
    void Refuse(IReadOnlyList<Proposal> shown);

    /// <summary>One DAX or one new measure: confirmation, backup and write (CLAUDE.md rule 2).</summary>
    Task<ProposalWriteResult> WriteAsync(Proposal shown, WriteConfirmation question);

    /// <summary>The marked descriptions, formats and folders, with one confirmation and one backup.</summary>
    /// <exception cref="ArgumentException">One of them changes numbers: nothing was written.</exception>
    Task<ProposalWriteResult> WriteTextsAsync(IReadOnlyList<Proposal> marked, WriteConfirmation question);

    /// <summary>Asks Power BI for the numbers before and after, without writing. Never for Claude.</summary>
    /// <param name="table">With <paramref name="column"/>, to see the parts too; null for the total only.</param>
    Task<MeasureComparison> CompareAsync(Proposal shown, string? table, string? column, CancellationToken cancellationToken);

    /// <summary>What <see cref="UndoAsync"/> would take back: the last write of proposals of this session. Empty when there is nothing to undo.</summary>
    IReadOnlyList<Proposal> LastWritten { get; }

    /// <summary>The texts that the last <see cref="UndoAsync"/> left as they are: somebody changed them after the write.</summary>
    IReadOnlyList<Proposal> NotUndone { get; }

    /// <returns>Null when it was undone or the user cancelled; otherwise why nothing changed.</returns>
    Task<WriteFailure?> UndoAsync(WriteConfirmation question);
}
