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

        var problems = InDisplayOrder(summaries.Where(s => s.Rule.Kind == FindingKind.Problem)).ToList();
        var improvements = InDisplayOrder(summaries.Where(s => s.Rule.Kind == FindingKind.Improvement)).ToList();

        var ok = SplitOk(run, model, usage);
        var goodPoints = ok.Good.Select(r => r.Ok).ToList();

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
            measuresToFormat) { RulesNotApplicable = ok.NothingToEvaluate.Count, Uncounted = run.Uncounted };
    }

    private static LayoutSummary? Layout(UsageAnalysis? usage) => usage is null
        ? null
        : new LayoutSummary(usage.Report.Path, usage.Report.Format.ToString(), usage.Report.SavedAt,
            usage.Report.PageCount, usage.Report.VisualCount, usage.Report.Uses.Count, usage.Report.UnreadableParts, usage.MissingFields.Count);

    /// <summary>
    /// The rules that ran and found nothing, split in two. A rule is a good point only when it examined something
    /// (its population is above zero) and its category had something to evaluate: "Todas as medidas têm formato" means
    /// nothing in a model without measures. The others had nothing to evaluate in this model.
    /// The app (page Regras) and the HTML report both use this, so they show the same good points, in the same order.
    /// </summary>
    public static OkRules SplitOk(RuleRun run, ModelSnapshot model, UsageAnalysis? usage)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(model);

        var withFindings = run.Findings.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        var evaluable = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool CanEvaluate(string category) =>
            evaluable.TryGetValue(category, out var can) ? can : evaluable[category] = ScoreCalculator.CanEvaluate(category, model, usage);

        var clean = run.Evaluated.Where(r => !withFindings.Contains(r.Id))
            .OrderBy(r => Rank(r.Category))
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();
        var split = clean.ToLookup(r => run.HasSomethingToEvaluate(r.Id) && CanEvaluate(r.Category));
        return new OkRules(split[true].ToList(), split[false].ToList());
    }

    /// <summary>
    /// The one order of rules with findings, on the Rules page and in the HTML: most serious group first (Crítico,
    /// Atenção, Leve, Melhoria), then the rule that takes more off the score, then more objects, category and id.
    /// </summary>
    public static IEnumerable<RuleSummary> InDisplayOrder(IEnumerable<RuleSummary> rules) => rules
        .OrderByDescending(s => Labels.GroupRank(s.Rule.Kind, s.Rule.Severity))
        .ThenByDescending(ScoreCalculator.Points)
        .ThenByDescending(s => s.Count)
        .ThenBy(s => Rank(s.Rule.Category))
        .ThenBy(s => s.Rule.Id, StringComparer.Ordinal);

    /// <summary>Position of a category in the score (DAX, model, usage, documentation), for every list of the report.</summary>
    private static int Rank(string category) =>
        ScoreRules.Weights.Select(w => w.Category).ToList().IndexOf(category) is var i and >= 0 ? i : int.MaxValue;
}

/// <summary>Rules that found nothing: good points, and rules that had nothing to evaluate in this model.</summary>
public sealed record OkRules(IReadOnlyList<RuleInfo> Good, IReadOnlyList<RuleInfo> NothingToEvaluate);
