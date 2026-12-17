using PbiQuality.Analysis.Rules;
using PbiQuality.Core;

namespace PbiQuality.Analysis.Scoring;

/// <summary>Bands of a 0-100 score: 90+ Excellent, 75-89 Good, 50-74 NeedsAttention, below 50 Insufficient (named so it is never confused with the Error severity, shown as "Crítico").</summary>
public enum ScoreBand
{
    Excellent,
    Good,
    NeedsAttention,
    Insufficient,
}

public enum CategoryStatus
{
    /// <summary>Every rule of the category ran.</summary>
    Evaluated,

    /// <summary>At least one rule of the category failed: the score may be too high.</summary>
    Partial,

    /// <summary>Nothing to evaluate (e.g. usage without the report's visuals): no score, left out of the average.</summary>
    NotEvaluated,
}

/// <summary>Points one rule took from its category ("−20: 7 medidas sem formato").</summary>
/// <param name="Title">Same title as the UI: "7 medidas sem formato".</param>
/// <param name="Capped">The rule reached the ceiling of its severity.</param>
public sealed record RuleDeduction(string RuleId, string Category, Severity Severity, string Title, int Findings, int Points, bool Capped);

/// <param name="Category">Category code (<see cref="Categories"/>).</param>
/// <param name="Weight">Nominal weight (0-1), before redistribution among evaluated categories.</param>
/// <param name="Score">0-100; null when <see cref="Status"/> is NotEvaluated.</param>
/// <param name="Deductions">Largest first.</param>
public sealed record CategoryScore(
    string Category,
    double Weight,
    int? Score,
    ScoreBand? Band,
    CategoryStatus Status,
    IReadOnlyList<RuleDeduction> Deductions);

/// <param name="Overall">Weighted average of the evaluated categories (0-100); null when no category could be evaluated.</param>
/// <param name="CappedByError">A Critical (Error) finding held the overall score at <see cref="ScoreRules.ErrorCap"/>.</param>
/// <param name="Categories">Usage, DAX, Model, Documentation, in this order.</param>
/// <param name="Reasons">"Why this score": every deduction of evaluated categories, largest first.</param>
public sealed record QualityScore(
    int? Overall,
    ScoreBand? Band,
    bool CappedByError,
    IReadOnlyList<CategoryScore> Categories,
    IReadOnlyList<RuleDeduction> Reasons);

/// <summary>
/// The scoring rule, as data (documented in the skill quality-report-html). Only Problem findings deduct points;
/// Improvement and Good never do. A rule deducts min(cap, perFinding × findings), and a finding about the whole model
/// (ObjectType Model) deducts the whole cap of its severity at once.
/// </summary>
public static class ScoreRules
{
    /// <summary>Category weights; the weights of categories not evaluated are spread over the others.</summary>
    public static readonly IReadOnlyList<(string Category, double Weight)> Weights =
    [
        (Categories.Usage, 0.25),
        (Categories.Dax, 0.30),
        (Categories.Model, 0.30),
        (Categories.Documentation, 0.15),
    ];

    /// <summary>Points per finding and maximum points one rule can take, by severity.</summary>
    public static (int PerFinding, int Cap) Deduction(Severity severity) => severity switch
    {
        Severity.Error => (10, 40),
        Severity.Warning => (3, 20),
        _ => (1, 5),
    };

    /// <summary>Highest overall score while any Error (Critical) finding exists.</summary>
    public const int ErrorCap = 74;

    public static ScoreBand BandOf(int score) => score switch
    {
        >= 90 => ScoreBand.Excellent,
        >= 75 => ScoreBand.Good,
        >= 50 => ScoreBand.NeedsAttention,
        _ => ScoreBand.Insufficient,
    };
}
