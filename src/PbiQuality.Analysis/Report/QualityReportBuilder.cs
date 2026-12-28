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
        // What holds the score without a score of its own must be in "fix first": the score points to that list.
        var critical = score.CriticalWithoutScore.Select(d => d.RuleId).ToHashSet(StringComparer.Ordinal);
        var summaries = RuleSummary.From(run).Where(s => evaluatedCategories.Contains(s.Rule.Category) || critical.Contains(s.Rule.Id)).ToList();

        var problems = InDisplayOrder(summaries.Where(s => s.Rule.Kind == FindingKind.Problem)).ToList();
        var improvements = InDisplayOrder(summaries.Where(s => s.Rule.Kind == FindingKind.Improvement)).ToList();

        var ok = SplitOk(run, model, usage);
        var goodPoints = ok.Good.Select(r => r.Ok).ToList();

        var ignored = IgnoredPart(run, model, usage);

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
            measuresToFormat)
        {
            RulesNotApplicable = ok.NothingToEvaluate.Count,
            Uncounted = run.Uncounted,
            Ignored = ignored.Hits,
            ScoreWithIgnored = ignored.Score,
            RulesOnlyIgnored = ok.OnlyIgnored.Count,
            RulesPartlyClean = ok.Partly.Count,
            Coverage = MetadataCoverage.From(run),
            WithoutDesktop = WithoutDesktop.From(run, model),
            Queries = QuerySummary.From(model),
        };
    }

    /// <summary>
    /// What the user ignored, in categories that were evaluated, and the score without ignoring anything (null when
    /// there is nothing to say). The app and the HTML report both use this, so they always show the same two scores.
    /// </summary>
    public static (IReadOnlyList<IgnoredHit> Hits, QualityScore? Score) IgnoredPart(RuleRun run, ModelSnapshot model, UsageAnalysis? usage)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(model);
        var can = run.Ignored.Select(i => i.Finding.Category).Distinct().Where(c => ScoreCalculator.CanEvaluate(c, model, usage)).ToHashSet(StringComparer.Ordinal);
        var hits = run.Ignored.Where(i => can.Contains(i.Finding.Category)).ToList();
        return (hits, hits.Count == 0 ? null : ScoreCalculator.Calculate(run.IncludingIgnored(), model, usage));
    }

    private static LayoutSummary? Layout(UsageAnalysis? usage) => usage is not { Reports: [var first, ..] }
        ? null
        : new LayoutSummary(first.Path, first.Format.ToString(), first.SavedAt,
            usage.PageCount, usage.VisualCount, usage.FieldUseCount, usage.UnreadableParts, usage.MissingFields.Count)
        {
            Reports = usage.Reports.Count + usage.Failed.Count == 1 ? []
                : usage.Reports.Select(r => new LayoutReport(usage.NameOf(r.Path), r.Format.ToString(), r.SavedAt, r.PageCount, r.VisualCount)).ToList(),
            NotRead = usage.Failed.Count == 0 ? [] : usage.Failed.Select(f => usage.NameOf(f.Path)).ToList(),
        };

    /// <summary>
    /// The rules that ran and found nothing, split in two. A rule is a good point only when it examined something
    /// (its population is above zero) and its category had something to evaluate: "Todas as medidas têm formato" means
    /// nothing in a model without measures. The others had nothing to evaluate in this model. A rule whose findings were
    /// all ignored is neither: the problem is there, the user only accepted it.
    /// The app (page Regras) and the HTML report both use this, so they show the same good points, in the same order.
    /// </summary>
    public static OkRules SplitOk(RuleRun run, ModelSnapshot model, UsageAnalysis? usage)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(model);

        var withFindings = run.Findings.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        var ignored = run.Ignored.Select(i => i.Finding.RuleId).ToHashSet(StringComparer.Ordinal);
        var evaluable = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool CanEvaluate(string category) =>
            evaluable.TryGetValue(category, out var can) ? can : evaluable[category] = ScoreCalculator.CanEvaluate(category, model, usage);

        var partly = run.PartlyEvaluated.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var all = run.Evaluated.Where(r => !withFindings.Contains(r.Id) && !ignored.Contains(r.Id)).ToLookup(r => partly.Contains(r.Id));
        var clean = all[false]
            .OrderBy(r => Rank(r.Category))
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();
        var split = clean.ToLookup(r => run.HasSomethingToEvaluate(r.Id) && CanEvaluate(r.Category));
        return new OkRules(split[true].ToList(), split[false].ToList())
        {
            Partly = all[true].ToList(),
            OnlyIgnored = run.Evaluated.Where(r => ignored.Contains(r.Id) && !withFindings.Contains(r.Id)).ToList(),
        };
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

/// <summary>Rules with nothing left to show: good points, and rules that had nothing to evaluate in this model.</summary>
public sealed record OkRules(IReadOnlyList<RuleInfo> Good, IReadOnlyList<RuleInfo> NothingToEvaluate)
{
    /// <summary>Rules that found nothing, but did not look at every column: never praised.</summary>
    public IReadOnlyList<RuleInfo> Partly { get; init; } = [];

    /// <summary>Rules whose findings were all accepted by the user: never praised.</summary>
    public IReadOnlyList<RuleInfo> OnlyIgnored { get; init; } = [];
}
