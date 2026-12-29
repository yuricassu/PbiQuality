namespace PbiQuality.Analysis.Versions;

/// <summary>What a difference may do to who reads the report, worst first.</summary>
public enum ChangeImpact
{
    /// <summary>The numbers shown may be others.</summary>
    Numbers,
    /// <summary>A visual asks for something that is not there any more.</summary>
    Visuals,
    /// <summary>Something new, or gone, that nothing else shows as a problem.</summary>
    Structure,
    /// <summary>Names, descriptions, folders, looks.</summary>
    Organization,
}

public enum ChangeKind { New, Changed, Removed, Renamed, FormattingOnly }

public enum ComparedObject
{
    Measure, Column, Table, Relationship, Role, CalculationItem, Hierarchy, Query, ReportFilter, Page, Visual, ReportMeasure, Bookmark, Report, Model,
}

/// <param name="Name">What changed, in pt-BR: "Expressão", "Pasta".</param>
/// <param name="Before">Null when it was empty.</param>
/// <param name="IsDax">To be shown as code, side by side.</param>
public sealed record PropertyChange(string Name, string? Before, string? After, bool IsDax = false);

/// <param name="Name">The current one; the old one when it was removed.</param>
/// <param name="Where">Table of a column or measure, page of a visual; null for the others.</param>
public sealed record Difference(ChangeImpact Impact, ChangeKind Kind, ComparedObject Object, string Name, string? Where = null)
{
    /// <summary>Only when it was renamed.</summary>
    public string? OldName { get; init; }
    public IReadOnlyList<PropertyChange> Properties { get; init; } = [];

    /// <summary>Visuals that still ask for it: "Resumo › Receita (Cartão)".</summary>
    public IReadOnlyList<string> BrokenVisuals { get; init; } = [];

    /// <summary>Formulas that still ask for it: "medida Total", "coluna Vendas[Ano]".</summary>
    public IReadOnlyList<string> BrokenFormulas { get; init; } = [];

    /// <summary>A visual or a filter of it began to ask for a field that the later model does not have.</summary>
    public bool AsksForMissing { get; init; }

    /// <summary>It has no id of its own: a rename shows as one removed and one new.</summary>
    public bool HasNoId => Object is ComparedObject.Role or ComparedObject.Hierarchy or ComparedObject.CalculationItem or ComparedObject.ReportMeasure;
}

public sealed record VersionDiff(IReadOnlyList<Difference> Differences)
{
    /// <summary>What could not be compared, and why; whole sentences in pt-BR.</summary>
    public IReadOnlyList<string> NotCompared { get; init; } = [];

    /// <summary>Something that changes numbers may be in what was not compared: a filter of the report, a query.</summary>
    public bool MayMissNumbers { get; init; }

    /// <summary>The visuals of one side were not read, or not all of them, or lost something the files do not tell.</summary>
    public bool MayMissBrokenVisuals { get; init; }

    /// <summary>Both sides have tables and none is in both: probably two different projects.</summary>
    public bool SharesNoTable { get; init; }

    /// <summary>Expressions where only the name of a renamed object changed: Power BI updates them by itself.</summary>
    public int UpdatedByRename { get; init; }

    public bool IsSame => Differences.Count == 0;
}
