namespace PbiQuality.Core;

/// <summary>
/// A finding the user decided to accept, with the reason. Kept outside the model: nothing is written to it.
/// One object of one rule: a new object with the same problem is always shown.
/// </summary>
public sealed record IgnoredFinding(string RuleId, ObjectRef Target, string Reason, DateTime IgnoredAt)
{
    /// <summary>The object's own id, which survives a rename; null when the model has none (then the name is used).</summary>
    public string? ObjectId { get; init; }

    /// <summary>DAX rules only: what the expression was, as a hash. When it changes, the finding has to be looked at again.</summary>
    public string? DaxSignature { get; init; }

    /// <summary>Findings about several objects at once: the ones accepted (<see cref="Finding.Members"/>). Another one brings it back.</summary>
    public IReadOnlyList<string>? Members { get; init; }
}
