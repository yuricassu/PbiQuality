using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Rules;

/// <summary>Rules and inputs that make the engine hit its edge cases, shared by the analysis and the app tests.</summary>
internal static class RuleFakes
{
    /// <summary>Finds nothing: its "Ok" is shown only if its population could be counted.</summary>
    internal sealed class Silent(RuleInfo info) : Rule
    {
        public override RuleInfo Info { get; } = info;
        public override IEnumerable<Finding> Evaluate(RuleContext context) => [];
    }

    /// <summary>Finds one object, whatever the model.</summary>
    internal sealed class Hits(RuleInfo info) : Rule
    {
        public override RuleInfo Info { get; } = info;
        public override IEnumerable<Finding> Evaluate(RuleContext context) => [Hit(null, "x")];
    }

    /// <summary>
    /// A report whose list of uses is null: counting the report fields throws (NullReferenceException in
    /// <c>PopulationCounter</c>), while the fake rules above never touch it. If the counter ever handles null,
    /// pick another broken input: the tests that use this need the count to throw.
    /// </summary>
    internal static UsageAnalysis BrokenUsage() =>
        new([new ReportUsage("x.pbix", ReportFormat.PbixLegacy, new DateTime(2026, 12, 1), null!) { PageCount = 1, VisualCount = 1 }], [], [], []);

    /// <summary>A catalog rule whose population is the report fields, the one <see cref="BrokenUsage"/> breaks.</summary>
    internal static RuleInfo CountedOnReportFields() =>
        RuleCatalog.All.Select(r => r.Info).First(r => r.Population == RulePopulation.ReportFields);
}
