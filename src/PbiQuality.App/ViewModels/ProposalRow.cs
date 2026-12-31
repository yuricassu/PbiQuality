using CommunityToolkit.Mvvm.ComponentModel;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// One proposal in the list. The row stays when Claude sends another revision, and so do the selection and the focus; what it shows only changes when the
/// user asks, if it is the open one.
/// </summary>
public sealed partial class ProposalRow : ObservableObject
{
    public const string CalculationGroup = "Mudam cálculo", TextGroup = "Textos e aparência";

    private readonly Action<ProposalRow> _markChanged;

    internal ProposalRow(Proposal proposal, Action<ProposalRow> markChanged)
    {
        (Shown, _markChanged) = (proposal, markChanged);
    }

    public string Id => Shown.Id;

    /// <summary>What is on the screen, and so the only one that may be written.</summary>
    public Proposal Shown { get; private set; }

    /// <summary>Another revision that came while this one was open.</summary>
    public Proposal? Newer { get; private set; }

    /// <summary>Claude sent another revision since the user last saw this one.</summary>
    public bool IsRenewed { get; private set; }

    /// <summary>Why the last write left it out.</summary>
    public string? LeftProblem { get; private set; }

    /// <summary>Why it cannot be written now, as found when it was opened.</summary>
    public string? Problem { get; private set; }

    public bool IsText => !Shown.Change.ChangesNumbers;
    public string Group => IsText ? TextGroup : CalculationGroup;
    public string Name => ProposalText.Name(Shown.Change);
    public string Kind => ProposalText.Kind(Shown.Change);
    public string Where => ProposalText.Where(Shown.Change);
    public string Caption => $"{Kind} · {Where}";

    /// <summary>What Claude wrote, in one line: a text can be marked in the list. Null for a DAX, which is only read when it is open.</summary>
    public string? NewValue => ProposalText.NewValue(Shown.Change);

    public bool IsOutdated => (Newer ?? Shown).Status == ProposalStatus.Outdated;

    /// <summary>Short: the reason is beside it, when it is opened.</summary>
    public string? StateText => Newer is not null ? "Tem outra versão" : IsOutdated ? "Vencida" : LeftProblem is not null ? "Não gravada" : Problem is not null ? "Não dá para gravar"
        : IsRenewed ? "Refeita pelo Claude" : null;

    public bool IsWarning => Newer is not null || IsOutdated || LeftProblem is not null || Problem is not null;

    public SymbolRegular Icon => Shown.Change switch
    {
        ProposedChange.Dax => SymbolRegular.Code20,
        ProposedChange.Measure => SymbolRegular.AddCircle20,
        ProposedChange.Text { Change.Property: ModelProperty.FormatString } => SymbolRegular.TextNumberFormat20,
        ProposedChange.Text { Change.Property: ModelProperty.MeasureDisplayFolder } => SymbolRegular.Folder20,
        _ => SymbolRegular.TextDescription20,
    };

    /// <summary>Only a text: what changes a number is written one at a time (CLAUDE.md rule 2).</summary>
    public bool CanMark => IsText && Newer is null && Problem is null && Shown.Status == ProposalStatus.Waiting;

    private bool _isMarked;

    /// <summary>Of the revision on the screen, and never born true.</summary>
    public bool IsMarked
    {
        get => _isMarked;
        set
        {
            if (value && !CanMark || value == _isMarked) return;
            _isMarked = value;
            OnPropertyChanged(string.Empty);
            _markChanged(this);
        }
    }

    public string AccessibleName => $"{Name}, {Kind}, {Where}, {(NewValue is { } value ? $"{value}, " : "")}" + (IsText ? IsMarked ? "marcada" : "não marcada" : "muda cálculo") + (StateText is { } state ? $", {state.ToLowerInvariant()}" : "");
    public override string ToString() => AccessibleName;

    /// <returns>True when a marked text is not marked any more: the mark was for what the user saw.</returns>
    internal bool Update(Proposal latest, bool isOpen)
    {
        if (latest.Revision == Shown.Revision && latest.Change == Shown.Change)
        {
            // The same, after another reading of the model.
            if (latest == Shown && Newer is null) return false;
            if (latest.Reading != Shown.Reading || latest.Status != Shown.Status) Problem = null;
            (Shown, Newer) = (latest, null);
        }
        else
        {
            if (isOpen) Newer = latest;
            else Renew(latest);
            return Unmark(always: true);
        }
        return Unmark();
    }

    /// <summary>The user asked to see the other revision, or went to another proposal.</summary>
    internal void TakeNewer(bool isOpen)
    {
        if (Newer is null) return;
        Renew(Newer);
        if (isOpen) IsRenewed = false;
        OnPropertyChanged(string.Empty);
    }

    internal void Open()
    {
        if (!IsRenewed) return;
        IsRenewed = false;
        OnPropertyChanged(string.Empty);
    }

    internal void SetProblem(string? problem)
    {
        if (Problem == problem) return;
        Problem = problem;
        Unmark();
    }

    internal void SetLeft(string? problem)
    {
        if (LeftProblem == problem) return;
        LeftProblem = problem;
        Unmark(always: problem is not null);
    }

    private void Renew(Proposal latest) => (Shown, Newer, IsRenewed, Problem, LeftProblem) = (latest, null, true, null, null);

    /// <param name="always">What the user marked is not what is on the screen any more.</param>
    private bool Unmark(bool always = false)
    {
        var ends = IsMarked && (always || !CanMark);
        if (ends) _isMarked = false;
        OnPropertyChanged(string.Empty);
        if (ends) _markChanged(this);
        return ends;
    }
}
