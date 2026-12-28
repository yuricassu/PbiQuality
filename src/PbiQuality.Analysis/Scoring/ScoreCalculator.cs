using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Scoring;

/// <summary>Turns a rule run into the 0-100 quality score (rule in <see cref="ScoreRules"/>).</summary>
public static class ScoreCalculator
{
    /// <summary>
    /// Scores a rule run. The model and the usage decide which categories can be evaluated: usage needs a report
    /// with visuals; DAX needs measures or calculated objects; model and documentation need at least one table.
    /// </summary>
    public static QualityScore Calculate(RuleRun run, ModelSnapshot model, UsageAnalysis? usage)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(model);

        // A failed rule is not in run.Evaluated, so its category comes from the catalog
        // (an unknown id, e.g. a rule injected by a test, marks nothing as partial).
        var catalog = RuleCatalog.All.ToDictionary(r => r.Info.Id, r => r.Info.Category, StringComparer.Ordinal);
        var failedCategories = run.Failures
            .Select(f => catalog.GetValueOrDefault(f.RuleId))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        // Without the Desktop, what was not looked at may hide problems. A report or the sizes missing are said elsewhere.
        failedCategories.UnionWith(run.NotEvaluated.Where(r => r.Reason == NotEvaluatedReason.NeedsDesktop).Select(r => r.Rule)
            .Concat(run.PartlyEvaluated).Where(r => r.Kind == FindingKind.Problem).Select(r => r.Category));
        var deductions = Deductions(run);
        // Decided before the 100-point trim: a critical finding holds the score even in a category already at 0.
        var errorCategories = deductions.Where(d => d.Severity == Severity.Error).Select(d => d.Category).ToHashSet(StringComparer.Ordinal);
        var ranCategories = run.Evaluated.Select(r => r.Category).ToHashSet(StringComparer.Ordinal);

        var categories = ScoreRules.Weights.Select(w =>
        {
            // Nothing to evaluate, or every rule of the category failed: no score rather than a perfect 100.
            if (!CanEvaluate(w.Category, model, usage) || !ranCategories.Contains(w.Category))
                return new CategoryScore(w.Category, w.Weight, null, null, CategoryStatus.NotEvaluated, []);

            var own = WithinCategory(deductions.Where(d => d.Category == w.Category));
            var score = 100 - own.Sum(d => d.Points);
            var status = failedCategories.Contains(w.Category) ? CategoryStatus.Partial : CategoryStatus.Evaluated;
            return new CategoryScore(w.Category, w.Weight, score, ScoreRules.BandOf(score), status, own);
        }).ToList();

        var evaluated = categories.Where(c => c.Score is not null).ToList();
        // Broken visuals of the reports that were read count even while another report leaves the usage without a score.
        List<RuleDeduction> holding = usage is { IsComplete: false }
            ? deductions.Where(d => d.Category == Categories.Usage && d.Severity == Severity.Error).ToList() : [];
        if (evaluated.Count == 0) return new QualityScore(null, null, false, categories, []) { CriticalWithoutScore = holding };

        var overall = WeightedAverage(evaluated.Select(c => (c.Weight, c.Score!.Value)));

        var hasError = holding.Count > 0 || evaluated.Any(c => errorCategories.Contains(c.Category));
        var capped = hasError && overall > ScoreRules.ErrorCap;
        if (capped) overall = ScoreRules.ErrorCap;

        var reasons = evaluated.SelectMany(c => c.Deductions).OrderBy(d => d, ReasonOrder).ToList();
        return new QualityScore(overall, ScoreRules.BandOf(overall), capped, categories, reasons) { CriticalWithoutScore = holding };
    }

    /// <summary>Whether a category has anything to evaluate in this model (otherwise it would read as a perfect 100).</summary>
    public static bool CanEvaluate(string category, ModelSnapshot model, UsageAnalysis? usage)
    {
        var tables = model.UserTables().ToList();
        return category switch
        {
            // A report made only of text boxes and images has visuals but no fields: everything would read as unused.
            // With a report of the list unread, what is unused is not known.
            Categories.Usage => usage is { IsComplete: true, VisualCount: > 0, FieldUseCount: > 0 },
            Categories.Dax => tables.Any(t => t.Measures.Count > 0
                || t.Kind is TableKind.Calculated or TableKind.CalculationGroup
                || t.CalculationItems.Count > 0
                || t.Columns.Any(c => c.Kind == ColumnKind.Calculated)),
            _ => tables.Count > 0,
        };
    }

    /// <summary>
    /// A category cannot lose more than 100 points: the largest deductions keep their points and the rest is trimmed,
    /// so "why this score" always adds up to what the category lost.
    /// </summary>
    private static List<RuleDeduction> WithinCategory(IEnumerable<RuleDeduction> deductions)
    {
        var left = 100;
        var result = new List<RuleDeduction>();
        foreach (var d in deductions)
        {
            var points = Math.Min(d.Points, left);
            left -= points;
            if (points > 0) result.Add(d with { Points = points, Capped = d.Capped && points == d.Points });
        }
        return result;
    }

    /// <summary>
    /// Weighted average rounded half away from zero. Computed in decimal: 0.30 and 0.15 are not exact in double,
    /// and an exact 49.5 must give 50, not 49 (which would change the band).
    /// </summary>
    internal static int WeightedAverage(IEnumerable<(double Weight, int Score)> scores)
    {
        var list = scores.Select(s => ((decimal)s.Weight, s.Score)).ToList();
        var average = list.Sum(s => s.Item1 * s.Score) / list.Sum(s => s.Item1);
        return (int)Math.Round(average, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// One deduction per Problem rule with findings, largest first. Built from the same summaries the app shows,
    /// so titles match and findings of a rule that failed never count.
    /// </summary>
    private static List<RuleDeduction> Deductions(RuleRun run) =>
        RuleSummary.From(run)
            .Where(s => s.Rule.Kind == FindingKind.Problem)
            .Select(s =>
            {
                var points = Points(s);
                return new RuleDeduction(s.Rule.Id, s.Rule.Category, s.Rule.Severity, s.Title, s.Count, points,
                    points >= ScoreRules.Deduction(s.Rule.Severity).Cap, Share(s));
            })
            .OrderBy(d => d, ReasonOrder)
            .ToList();

    /// <summary>Points a rule takes off its category (0 for improvements): what "most serious first" sorts by.</summary>
    public static int Points(RuleSummary s)
    {
        if (s.Rule.Kind != FindingKind.Problem) return 0;
        return IsWholeModel(s) ? ScoreRules.Deduction(s.Rule.Severity).Cap : ScoreRules.PointsFor(s.Rule.Severity, s.Count, s.Population);
    }

    private static double? Share(RuleSummary s) =>
        IsWholeModel(s) || s.Population is not int all ? null : (double)s.Count / Math.Max(all, s.Count);

    private static bool IsWholeModel(RuleSummary s) => s.Findings.Any(f => f.Target?.ObjectType == ObjectTypes.Model);

    private static readonly IComparer<RuleDeduction> ReasonOrder = Comparer<RuleDeduction>.Create((a, b) =>
    {
        var c = b.Points.CompareTo(a.Points);
        if (c != 0) return c;
        c = b.Severity.CompareTo(a.Severity);
        return c != 0 ? c : string.CompareOrdinal(a.RuleId, b.RuleId);
    });
}
