using PbiQuality.Analysis.Rules;
using PbiQuality.Core;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Report;

/// <param name="Run">The rules, already without what the user accepted.</param>
public sealed record QualityEvaluation(RuleRun Run, QualityReport Report)
{
    /// <summary>
    /// From a model to its report in one go, for the command. The window takes the same steps one by one, as the reports and the
    /// sizes arrive; a test keeps both writing the same HTML.
    /// </summary>
    public static QualityEvaluation Of(RuleContext context, IReadOnlyList<IgnoredFinding> ignored, ReportMetadata meta)
    {
        ArgumentNullException.ThrowIfNull(context);
        var run = IgnoreFilter.Apply(RuleEngine.Run(context), context, ignored);
        var toFormat = context.Model.AllMeasures.Count(m => DaxFormatter.Format(m.Expression).Status == DaxFormatStatus.Formatted);
        return new QualityEvaluation(run, QualityReportBuilder.Build(context.Model, context.Usage, run, toFormat, meta));
    }
}
