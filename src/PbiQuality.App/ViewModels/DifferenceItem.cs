using PbiQuality.Analysis.Versions;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>One property of a difference: a value before and after, or only what changed when there is nothing to show.</summary>
public sealed class PropertyLine
{
    public PropertyLine(PropertyChange change)
    {
        (Name, IsDax) = (change.Name, change.IsDax);
        HasBefore = change.Before is not null;
        HasAfter = change.After is not null;
        Before = DifferenceTexts.Value(change, change.Before);
        After = DifferenceTexts.Value(change, change.After);
    }

    public string Name { get; }
    public bool IsDax { get; }
    public bool HasBefore { get; }

    /// <summary>The control is also the one of the proposals of Claude, which marks the lines; here, there is always a "Antes".</summary>
    public bool HidesBefore => false;
    public string? BeforeMarks => null;
    public string? AfterMarks => null;
    public bool HasAfter { get; }
    public string Before { get; }
    public string After { get; }

    /// <summary>"Filtro alterado: Vendas[Ano]" has no values: the tool never shows them.</summary>
    public bool HasValues => HasBefore || HasAfter;
    public bool IsPlain => HasValues && !IsDax;
    public string BeforeName => $"{Name}, antes";
    public string AfterName => $"{Name}, depois";
    public override string ToString() => HasValues ? $"{Name}: antes, {Before}; depois, {After}" : Name;
}

/// <summary>One difference in the list of a comparison. Each is itself: two equal lines must not share the same place on screen.</summary>
public sealed class DifferenceItem(Difference difference)
{
    public Difference Difference { get; } = difference;
    public ChangeImpact Impact => Difference.Impact;
    public ChangeKind Kind => Difference.Kind;

    /// <summary>Title of the group it is in.</summary>
    public string Group => DifferenceTexts.Group(Impact);

    public string Name => Difference.Name;

    public string KindText => DifferenceTexts.Kind(Difference);

    public string Caption => Difference.Where is { } where ? $"{KindText} · {where}" : KindText;

    public SymbolRegular Icon => Kind switch
    {
        ChangeKind.New => SymbolRegular.AddCircle16,
        ChangeKind.Removed => SymbolRegular.SubtractCircle16,
        ChangeKind.Renamed => SymbolRegular.Rename16,
        _ => SymbolRegular.Edit16,
    };

    public string? OldNameText => DifferenceTexts.OldName(Difference);
    public IReadOnlyList<PropertyLine> Properties { get; } = difference.Properties.Select(p => new PropertyLine(p)).ToList();
    public bool IsRemoved => Kind == ChangeKind.Removed;

    /// <summary>What still asks for something that is gone, or that the user must check.</summary>
    public string? BrokenText => DifferenceTexts.StillUsed(Difference) is { Count: > 0 } parts ? string.Join("\n", parts) : null;

    /// <summary>A rename of what has no id cannot be told.</summary>
    public string? NoIdText => DifferenceTexts.MayBeRenamed(Difference) ? DifferenceTexts.NoId : null;

    public string? NothingMoreText => Properties.Count == 0 && BrokenText is null && NoIdText is null && OldNameText is null
        ? "Não há outros detalhes para mostrar." : null;

    public bool Matches(string term) => Name.ContainsText(term) || Caption.ContainsText(term) || Difference.OldName?.ContainsText(term) == true
        || Properties.Any(p => p.Name.ContainsText(term) || p.Before.ContainsText(term) || p.After.ContainsText(term));

    public string AccessibleName => $"{Name}, {Caption}, {Group}";
    public override string ToString() => AccessibleName;
}
