using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;

namespace PbiQuality.Analysis.History;

/// <summary>Turns the final rule run of a reading into what is kept of it.</summary>
public static class ReadingBuilder
{
    /// <param name="run">The run on screen, with the ignored findings already apart.</param>
    /// <param name="context">The model and the report usage the run came from.</param>
    public static Reading Build(RuleRun run, RuleContext context, string toolVersion, string session, DateTime readAt)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(context);

        var score = ScoreCalculator.Calculate(run, context.Model, context.Usage);
        var scored = score.Categories.Where(c => c.Score is not null).Select(c => c.Category).ToHashSet(StringComparer.Ordinal);
        // A report without fields makes everything look unused: the score leaves that out, and so does the comparison.
        // Except the broken visuals while another report could not be read: they hold the score, so they must explain it.
        var broken = context.Usage is { IsComplete: false, Reports.Count: > 0 };
        var rules = run.Evaluated.Where(r => r.Kind == FindingKind.Problem
            && (scored.Contains(r.Category) || (broken && r is { Category: Categories.Usage, Severity: Severity.Error }))).ToList();
        var kept = rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var objects = new ModelObjects(context);
        return new Reading
        {
            ReadAt = readAt,
            Session = session,
            ToolVersion = toolVersion,
            ScoreVersion = ScoreRules.Version,
            Score = score.Overall,
            ScoreWithIgnored = QualityReportBuilder.IgnoredPart(run, context.Model, context.Usage).Score?.Overall,
            Categories = score.Categories.Select(c => new CategoryReading(c.Category, c.Score)).ToList(),
            Rules = rules.Select(r => new RuleReading(r.Id, r.Revision,
                run.Populations?.TryGetValue(r.Id, out var count) == true ? count : null)).ToList(),
            ReportPath = ReportSet.KeyOf(context.Usage),
            ReportUnreadableParts = context.Usage?.Reports.Sum(r => r.UnreadableParts + (r.MeasuresUnreadable ? 1 : 0)) ?? 0,
            Findings = Keys(run.Findings),
            Ignored = Keys(run.Ignored.Select(i => i.Finding)),
        };

        List<FindingKey> Keys(IEnumerable<Finding> findings) => findings.Where(f => kept.Contains(f.RuleId))
            .Select(f => (f.RuleId, Target: f.Target ?? new ObjectRef(ObjectTypes.Model, null, "Modelo")))
            .Select(f => new FindingKey(f.RuleId, f.Target, objects.IdOf(f.Target)))
            .Distinct().ToList();
    }
}
