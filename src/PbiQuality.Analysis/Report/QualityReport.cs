using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Report;

/// <param name="FileName">Power BI file name without folder ("Vendas"), shown in the title.</param>
/// <param name="GeneratedAt">Local time; the HTML never reads the clock itself, so its output is deterministic.</param>
public sealed record ReportMetadata(string FileName, DateTime GeneratedAt, string ToolVersion);

/// <summary>The report layout that was read; null in <see cref="QualityReport.Layout"/> when visuals were not analysed.</summary>
public sealed record LayoutSummary(string Path, string Format, DateTime SavedAt, int Pages, int Visuals, int UnreadableParts, int MissingFields);

/// <summary>
/// Everything the HTML report shows, already decided and ordered. The HTML writer gets only this (never the model
/// snapshot), so no expression or security filter leaks into the file by accident.
/// </summary>
/// <param name="Problems">Problem rules with findings, most severe first, then by category.</param>
/// <param name="Improvements">Improvement rules with findings.</param>
/// <param name="GoodPoints">"Ok" texts of rules that found nothing, only in evaluated categories.</param>
/// <param name="RulesEvaluated">Rules that ran (excludes failures and rules that need the report when it was not read).</param>
/// <param name="RulesTotal">Rules in the catalog.</param>
/// <param name="MeasuresToFormat">Measures the formatter would change (shown as one line, not as before/after).</param>
public sealed record QualityReport(
    ReportMetadata Meta,
    ModelOverview Overview,
    LayoutSummary? Layout,
    QualityScore Score,
    IReadOnlyList<RuleSummary> Problems,
    IReadOnlyList<RuleSummary> Improvements,
    IReadOnlyList<string> GoodPoints,
    IReadOnlyList<RuleFailure> Failures,
    int RulesEvaluated,
    int RulesTotal,
    int MeasuresToFormat);

/// <summary>pt-BR names shared by the app and the HTML report.</summary>
public static class Labels
{
    public static string Category(string code) => code switch
    {
        Categories.Usage => "Uso no relatório",
        Categories.Dax => "DAX",
        Categories.Model => "Modelo",
        Categories.Documentation => "Documentação",
        _ => code,
    };

    public static string Severity(Core.Severity severity) => severity switch
    {
        Core.Severity.Error => "Crítico",
        Core.Severity.Warning => "Atenção",
        _ => "Sugestão",
    };

    public static string Band(ScoreBand band) => band switch
    {
        ScoreBand.Excellent => "Excelente",
        ScoreBand.Good => "Bom",
        ScoreBand.NeedsAttention => "Precisa de atenção",
        _ => "Crítico",
    };
}

/// <summary>Builds the score (T1 of phase 5).</summary>
public static class ScoreCalculator
{
    /// <summary>
    /// Scores a rule run. The model and the usage decide which categories can be evaluated
    /// (usage needs a report with visuals; DAX needs expressions; documentation needs objects).
    /// </summary>
    public static QualityScore Calculate(RuleRun run, ModelSnapshot model, UsageAnalysis? usage) =>
        throw new NotImplementedException("Fase 5, T1.");
}

/// <summary>Builds the report input (T1 of phase 5).</summary>
public static class QualityReportBuilder
{
    public static QualityReport Build(ModelSnapshot model, UsageAnalysis? usage, RuleRun run, int measuresToFormat, ReportMetadata meta) =>
        throw new NotImplementedException("Fase 5, T1.");
}
