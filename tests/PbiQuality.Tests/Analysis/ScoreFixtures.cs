using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Analysis;

/// <summary>Findings, runs and usages for the score and report tests, using the real rule catalog.</summary>
internal static class ScoreFixtures
{
    public static RuleInfo Info(string id) => RuleCatalog.All.Single(r => r.Info.Id == id).Info;

    /// <summary>n findings of a rule, each on its own object.</summary>
    public static Finding[] F(string id, int n, string type = ObjectTypes.Column)
    {
        var info = Info(id);
        return Enumerable.Range(1, n)
            .Select(i => new Finding(id, info.Category, info.Kind, info.Severity, info.Singular, "d", new ObjectRef(type, "t", $"o{i}")))
            .ToArray();
    }

    public static Finding WholeModel(string id)
    {
        var info = Info(id);
        return new Finding(id, info.Category, info.Kind, info.Severity, info.Singular, "d", new ObjectRef(ObjectTypes.Model, null, "Modelo"));
    }

    /// <summary>A run of the whole catalog (rules that need the report only with usage), minus the failed rules.</summary>
    public static RuleRun Run(bool withUsage, IEnumerable<Finding> findings, IReadOnlyList<RuleFailure>? failures = null) => new(
        findings.ToList(),
        failures ?? [],
        RuleCatalog.All.Select(r => r.Info)
            .Where(r => withUsage || !r.NeedsReport)
            .Where(r => failures is null || failures.All(f => f.RuleId != r.Id))
            .ToList());

    /// <summary>A read report with this many visuals; with visuals, one of them uses a field (Usage needs fields to be evaluated).</summary>
    public static UsageAnalysis Usage(int visuals) =>
        new([new ReportUsage("x.pbix", ReportFormat.PbixLegacy, new DateTime(2026, 12, 1), visuals == 0 ? [] :
            [new FieldUse(new FieldRef("medidas", "a", FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Home", "card"))])
        { PageCount = 2, VisualCount = visuals }], [], [], []);

    public static readonly ModelSnapshot WithMeasures = M.Model([M.Measure("a", "1")]);

    public static CategoryScore Cat(this QualityScore s, string category) => s.Categories.Single(c => c.Category == category);
}
