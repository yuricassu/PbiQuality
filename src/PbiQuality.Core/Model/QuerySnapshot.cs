namespace PbiQuality.Core.Model;

/// <summary>What is kept of a query to compare it later: names already filtered and fingerprints, never its text.</summary>
/// <param name="Name">For a loaded query, the name of its table.</param>
public sealed record QuerySnapshot(QueryKind Kind, string Name, string? Print)
{
    public string? LineageTag { get; init; }
    public string? Group { get; init; }
    public IReadOnlyList<QueryStep> Steps { get; init; } = [];

    public static QuerySnapshot Of(QueryFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new QuerySnapshot(facts.Kind, facts.Name, facts.Print) { LineageTag = facts.LineageTag, Group = facts.Group, Steps = facts.Steps };
    }
}
