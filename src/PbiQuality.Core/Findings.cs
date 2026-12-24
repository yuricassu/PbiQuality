namespace PbiQuality.Core;

public enum Severity
{
    Info,
    Warning,
    Error,
}

/// <summary>Whether a finding is something done well, a problem, or a suggested improvement.</summary>
public enum FindingKind
{
    Good,
    Problem,
    Improvement,
}

/// <summary>Where a finding points: e.g. ObjectType "Measure", Table "Sales", Name "Total Sales".</summary>
public sealed record ObjectRef(string ObjectType, string? Table, string Name)
{
    public override string ToString() => Table is null ? $"{ObjectType} {Name}" : $"{ObjectType} '{Table}'[{Name}]";
}

/// <summary>One result produced by an analyzer or rule.</summary>
public sealed record Finding(
    string RuleId,
    string Category,
    FindingKind Kind,
    Severity Severity,
    string Title,
    string Detail,
    ObjectRef? Target = null,
    string? Recommendation = null)
{
    /// <summary>Names of every object behind a finding about several of them at once; null when the target says it all.</summary>
    public IReadOnlyList<string>? Members { get; init; }

    /// <summary>What the number of the detail is made of: "Cartão: 8", "Gráfico de linhas: 3".</summary>
    public IReadOnlyList<string>? Breakdown { get; init; }

    /// <summary>The formula that every measure of <see cref="Members"/> has, for a finding about a group of equal measures.</summary>
    public string? Dax { get; init; }
}
