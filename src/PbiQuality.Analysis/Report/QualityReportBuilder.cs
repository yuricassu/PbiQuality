using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Report;

/// <summary>Builds everything the HTML report shows from the same rule run the app shows.</summary>
public static class QualityReportBuilder
{
    public static QualityReport Build(ModelSnapshot model, UsageAnalysis? usage, RuleRun run, int measuresToFormat, ReportMetadata meta)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(meta);

        var score = ScoreCalculator.Calculate(run, model, usage);

        // A category left out of the score is left out of the lists too (e.g. "unused" in a file with no visuals):
        // the score and "fix first" must never contradict each other.
        var evaluatedCategories = score.Categories.Where(c => c.Status != CategoryStatus.NotEvaluated)
            .Select(c => c.Category).ToHashSet(StringComparer.Ordinal);
        var summaries = RuleSummary.From(run).Where(s => evaluatedCategories.Contains(s.Rule.Category)).ToList();
        var categoryOrder = ScoreRules.Weights.Select(w => w.Category).ToList();
        int Rank(string category) => categoryOrder.IndexOf(category) is var i and >= 0 ? i : int.MaxValue;

        var problems = summaries.Where(s => s.Rule.Kind == FindingKind.Problem)
            .OrderByDescending(s => s.Rule.Severity)
            .ThenBy(s => Rank(s.Rule.Category))
            .ThenByDescending(s => s.Count)
            .ThenBy(s => s.Rule.Id, StringComparer.Ordinal)
            .ToList();
        var improvements = summaries.Where(s => s.Rule.Kind == FindingKind.Improvement)
            .OrderBy(s => Rank(s.Rule.Category))
            .ThenByDescending(s => s.Count)
            .ThenBy(s => s.Rule.Id, StringComparer.Ordinal)
            .ToList();

        // A rule that found nothing is a good point only where its category had something to evaluate:
        // "all measures have a format" means nothing in a model without measures.
        var withFindings = run.Findings.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        var goodPoints = run.Evaluated
            .Where(r => !withFindings.Contains(r.Id) && evaluatedCategories.Contains(r.Category) && HasSubject(r, model))
            .OrderBy(r => Rank(r.Category))
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .Select(r => r.Ok)
            .ToList();

        return new QualityReport(
            meta,
            ModelOverview.From(model),
            Layout(usage),
            score,
            problems,
            improvements,
            goodPoints,
            run.Failures,
            run.Evaluated.Count,
            RuleCatalog.All.Count,
            measuresToFormat);
    }

    private static LayoutSummary? Layout(UsageAnalysis? usage) => usage is null
        ? null
        : new LayoutSummary(usage.Report.Path, usage.Report.Format.ToString(), usage.Report.SavedAt,
            usage.Report.PageCount, usage.Report.VisualCount, usage.Report.Uses.Count, usage.Report.UnreadableParts, usage.MissingFields.Count);

    /// <summary>A rule about measures (or relationships) says nothing good in a model without them.</summary>
    private static bool HasSubject(RuleInfo rule, ModelSnapshot model) => rule.Subject switch
    {
        ObjectTypes.Measure => model.UserTables().Any(t => t.Measures.Count > 0),
        ObjectTypes.Relationship => model.UserRelationships().Any(),
        _ => true,
    };
}
