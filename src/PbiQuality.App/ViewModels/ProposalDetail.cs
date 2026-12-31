using PbiQuality.Core;
using PbiQuality.Core.Proposals;

namespace PbiQuality.App.ViewModels;

/// <summary>One value before and after, for Views/Controls/PropertyComparison. A DAX has beside it the number of each line and a mark on those that change.</summary>
public sealed class ProposalLine
{
    internal ProposalLine(string name, string? before, string after, DaxLines? lines = null)
    {
        (Name, IsDax, HasBefore) = (name, lines is not null, before is not null);
        Before = lines is null ? before ?? "" : Display.Dax(before);
        After = lines is null ? after : Display.Dax(after);
        (BeforeMarks, AfterMarks) = (lines?.BeforeMarks, lines?.AfterMarks);
    }

    public string Name { get; }
    public bool IsDax { get; }
    public bool IsPlain => !IsDax;
    public bool HasBefore { get; }
    public bool HasAfter => true;

    /// <summary>Of a measure that does not exist yet: there is nothing to say of before.</summary>
    public bool HidesBefore => !HasBefore;
    public string Before { get; }
    public string After { get; }
    public string? BeforeMarks { get; }
    public string? AfterMarks { get; }
    public string BeforeName => $"{Name}, antes";
    public string AfterName => HasBefore ? $"{Name}, depois" : Name;
    public override string ToString() => HasBefore ? $"{Name}: antes, {Before}; depois, {After}" : $"{Name}: {After}";
}

/// <summary>What the page shows of the proposal that is open. Made of one revision, and never changed: another one is another detail.</summary>
public sealed class ProposalDetail
{
    internal ProposalDetail(Proposal shown)
    {
        Shown = shown;
        var (change, impact) = (shown.Change, shown.Impact);
        Lines = change switch
        {
            ProposedChange.Dax dax => new(dax.Edit.Before, dax.Edit.After),
            ProposedChange.Measure created => new(null, created.Created.Expression),
            _ => null,
        };
        Values = change switch
        {
            ProposedChange.Dax dax => [new("DAX", dax.Edit.Before, dax.Edit.After, Lines)],
            ProposedChange.Measure { Created: var created } =>
                [new("DAX", null, created.Expression, Lines), .. ProposalText.NewValues(created).Select(v => new ProposalLine(ChangeText.Property(v.Property), null, Value(v.Property, v.Value)))],
            ProposedChange.Text { Change: var text } => [new(ChangeText.Property(text.Property), Value(text.Property, text.Before), Value(text.Property, text.After))],
            _ => [],
        };
        Effect = ProposalText.Effect(shown);
        LinesText = Lines is null ? null : change is ProposedChange.Measure ? $"DAX de {Lines.Summary}" : Lines.InDax;
        IsCalculation = change.ChangesNumbers;
        CheckedText = IsCalculation ? "Quando a proposta chegou, o Power BI aceitou este DAX, e tudo o que ele cita existia no modelo." : null;
        NoWarningsText = shown.Warnings.Count > 0 ? null : "As regras não acharam nada de novo.";
        LimitText = IsCalculation ? "Isto não diz se o cálculo está certo." : "O PbiQuality não confere se o texto está certo.";
        HasUses = IsCalculation || impact is not null;
        PagesText = impact is { Pages.Count: > 0 } ? ProposalText.Places(impact.Pages) : null;
        MeasuresText = impact is { Measures.Count: > 0 } ? ProposalText.Places(impact.Measures) : null;
        NoUsesText = !HasUses || PagesText is not null || MeasuresText is not null || impact is { Visuals: > 0 } ? null
            : impact is null ? "Não se sabe onde a medida é usada." : "Nenhum uso foi encontrado nos relatórios lidos nem em outras medidas.";
        MoreUsesText = impact is { IsComplete: false } ? ProposalText.MoreUses : null;
        Reason = shown.Reason.Trim();
    }

    public Proposal Shown { get; }
    public string Effect { get; }
    public bool IsCalculation { get; }

    internal DaxLines? Lines { get; }

    /// <summary>"Mudam as linhas 4 e 7, de 9."</summary>
    public string? LinesText { get; }
    public IReadOnlyList<ProposalLine> Values { get; }

    public string? CheckedText { get; }
    public IReadOnlyList<string> Warnings => Shown.Warnings;
    public string? NoWarningsText { get; }
    public string LimitText { get; }

    /// <summary>A description or a folder has no uses to tell.</summary>
    public bool HasUses { get; }
    public string? PagesText { get; }
    public string? MeasuresText { get; }
    public string? NoUsesText { get; }
    public string? MoreUsesText { get; }

    /// <summary>Written by Claude, not checked, and only shown as plain text.</summary>
    public string Reason { get; }

    public string WriteText => Shown.Change switch
    {
        ProposedChange.Dax => "Gravar este DAX…",
        ProposedChange.Measure => "Criar esta medida…",
        _ => "Gravar este texto…",
    };

    /// <summary>The name of a format says little: what is written is its text.</summary>
    private static string Value(ModelProperty property, string value)
    {
        var shown = ChangeText.Value(property, value);
        return property == ModelProperty.FormatString && value.Length > 0 && shown != value ? $"{shown} ({value})" : shown;
    }
}
