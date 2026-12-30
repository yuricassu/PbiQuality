using PbiQuality.Analysis.Rules;
using PbiQuality.Core;
using PbiQuality.Core.Model;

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
/// <param name="Share">Part (0-1) of what the rule examined that has the problem; null when it is not known or does not apply.</param>
public sealed record RuleDeduction(
    string RuleId, string Category, Severity Severity, string Title, int Findings, int Points, bool Capped, double? Share = null);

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
    IReadOnlyList<RuleDeduction> Reasons)
{
    /// <summary>
    /// Critical rules of a category left without a score (usage, while a report of the list cannot be read): they hold the
    /// overall score too, although they take no points of a category. Not in <see cref="Reasons"/>.
    /// </summary>
    public IReadOnlyList<RuleDeduction> CriticalWithoutScore { get; init; } = [];
}

/// <summary>
/// The scoring rule, as data (documented in the skill quality-report-html). Only Problem findings deduct points;
/// Improvement and Good never do. A rule deducts min(perFinding × findings, cap × √(findings ÷ population)): a large model
/// is judged by how much of it has the problem, and never loses more than by counting. A Critical rule only counts, and a
/// finding about the whole model (ObjectType Model) deducts the whole cap of its severity at once.
/// </summary>
public static class ScoreRules
{
    /// <summary>
    /// Version of the calculation: scores of different versions cannot be compared. Raise it when the formula, the weights
    /// or a population changes. 1: by count only (up to 1.2.0). 2: proportional to the size of the model (1.3.0).
    /// 3: missing descriptions of measures, tables and columns count (1.5.0).
    /// 4: MOD004 and MOD007 do not apply when implicit measures are discouraged (1.7.0).
    /// 5: the Power Query rules count in the Model category (2.0.0).
    /// </summary>
    public const int Version = 5;

    /// <summary>
    /// A rule of a reading kept by 1.6.1 or before looked at the same things in this model: 1.7.0 changed MOD004 and MOD007 only
    /// for models that discourage implicit measures. The same for 2.2.2 and PQ001, which 2.3.0 looks for in more places.
    /// </summary>
    internal static bool IsSameRule(RuleReading then, RuleReading now, ModelSnapshot model) =>
        then.Revision == now.Revision
        || now.Id is "MOD004" or "MOD007" && (then.Revision, now.Revision) == (1, 2) && !model.DiscourageImplicitMeasures
        || now.Id is "PQ001" && (then.Revision, now.Revision) == (1, 2) && model.Queries?.Any(HasNewSecret) != true;

    /// <summary>A password where 2.2.2 and before did not look for one.</summary>
    private static bool HasNewSecret(QueryFacts query) => query.Hits.Any(h => h.Kind == QueryHitKind.Secret
        && (query.IsIncremental || h.Place is SecretPlace.Comment or SecretPlace.ParameterOptions or SecretPlace.Description or SecretPlace.ChangeDetection));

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

    /// <summary>Points a rule takes for these findings, before the 100 points of its category.</summary>
    /// <param name="population">What the rule examined; null when not known (then only the count matters).</param>
    /// <returns>At least 1 for any finding: a problem never disappears from "why this score".</returns>
    public static int PointsFor(Severity severity, int findings, int? population)
    {
        if (findings <= 0) return 0;
        var (perFinding, cap) = Deduction(severity);
        var byCount = (int)Math.Min((long)perFinding * findings, cap);
        if (severity == Severity.Error || population is not int all) return byCount;
        // Never a share above 1, whatever the count of the population says.
        var share = (double)findings / Math.Max(all, findings);
        var byShare = (int)Math.Round(cap * Math.Sqrt(share), MidpointRounding.AwayFromZero);
        return Math.Max(1, Math.Min(byCount, byShare));
    }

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
