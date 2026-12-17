using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tests.Rules;
using static PbiQuality.Tests.Analysis.ScoreFixtures;

namespace PbiQuality.Tests.Analysis;

public class QualityReportBuilderTests
{
    private static readonly ReportMetadata Meta = new("projeto", new DateTime(2026, 12, 16, 14, 30, 0), "1.0.0");

    private static QualityReport Build(ModelSnapshot model, UsageAnalysis? usage = null) =>
        QualityReportBuilder.Build(model, usage, RuleEngine.Run(new RuleContext(model, usage)), 0, Meta);

    [Fact]
    public void Problems_come_most_severe_first_then_by_category_and_improvements_apart()
    {
        var run = Run(false,
        [
            .. F("DOC004", 2), .. F("MOD001", 1), .. F("DAX003", 1), .. F("DAX008", 1, ObjectTypes.Measure),
            .. F("DOC001", 3, ObjectTypes.Measure),
        ]);

        var report = QualityReportBuilder.Build(WithMeasures, null, run, measuresToFormat: 4, Meta);

        Assert.Equal(["DAX008", "DAX003", "MOD001", "DOC004"], report.Problems.Select(p => p.Rule.Id));
        Assert.Equal(["DOC001"], report.Improvements.Select(p => p.Rule.Id));
        Assert.Equal(4, report.MeasuresToFormat);
        Assert.Same(Meta, report.Meta);
    }

    [Fact]
    public void Why_this_score_adds_up_to_what_each_category_lost()
    {
        var run = Run(false, [.. F("DOC002", 7, ObjectTypes.Measure), .. F("DOC004", 2), .. F("MOD007", 3), .. F("DAX003", 2)]);

        var report = QualityReportBuilder.Build(WithMeasures, null, run, 0, Meta);

        foreach (var c in report.Score.Categories.Where(c => c.Score is not null))
            Assert.Equal(100 - c.Score!.Value, report.Score.Reasons.Where(r => r.Category == c.Category).Sum(r => r.Points));
        Assert.Equal(["DOC002", "DAX003", "MOD007", "DOC004"], report.Score.Reasons.Select(r => r.RuleId));
    }

    [Fact]
    public void Real_run_without_report_has_no_layout_and_counts_rules()
    {
        var model = M.Model([M.Measure("a", "SUM ( vendas[valor] )")]);

        var report = Build(model);

        Assert.Null(report.Layout);
        Assert.Equal(RuleCatalog.All.Count, report.RulesTotal);
        Assert.Equal(RuleCatalog.All.Count(r => !r.Info.NeedsReport), report.RulesEvaluated);
        Assert.Contains("Nenhuma medida com erro", report.GoodPoints);
        Assert.DoesNotContain(report.GoodPoints, g => g.Contains("relatório"));
    }

    [Fact]
    public void Good_points_about_measures_need_measures()
    {
        var model = M.Model();
        var run = RuleEngine.Run(new RuleContext(model));
        var report = QualityReportBuilder.Build(model, null, run, 0, Meta);

        // Every rule with nothing to examine in a model without measures stays out, whatever its population is called.
        var nothing = run.Evaluated.Where(r => run.Populations![r.Id] == 0).Select(r => r.Ok).ToList();
        Assert.Contains(Info("DOC002").Ok, nothing);
        Assert.Contains(Info("DAX008").Ok, nothing);
        Assert.Empty(report.GoodPoints.Intersect(nothing));
        Assert.NotEmpty(report.GoodPoints);
    }

    [Fact]
    public void Good_points_about_relationships_need_relationships()
    {
        var report = Build(M.Model([M.Measure("a", "1")], relationships: []));

        Assert.DoesNotContain("Todo relacionamento inativo é usado por alguma medida", report.GoodPoints);
        Assert.DoesNotContain("Todos os relacionamentos filtram em uma direção", report.GoodPoints);
        Assert.Contains("Todas as medidas têm formato", report.GoodPoints);
    }

    [Fact]
    public void A_rule_with_findings_is_never_a_good_point()
    {
        var run = Run(false, F("DOC001", 2, ObjectTypes.Measure)); // an Improvement is still a finding

        var report = QualityReportBuilder.Build(WithMeasures, null, run, 0, Meta);

        Assert.DoesNotContain(Info("DOC001").Ok, report.GoodPoints);
        Assert.Contains(Info("DOC002").Ok, report.GoodPoints);
    }

    [Fact]
    public void Layout_comes_from_the_report_that_was_read()
    {
        var report = Build(WithMeasures, Usage(visuals: 12));

        Assert.Equal(new LayoutSummary("x.pbix", "PbixLegacy", new DateTime(2026, 12, 1), 2, 12, 1, 0, 0), report.Layout);
        Assert.Equal(RuleCatalog.All.Count, report.RulesEvaluated);
        Assert.Equal(CategoryStatus.Evaluated, report.Score.Cat(Categories.Usage).Status);
    }

    [Fact]
    public void Findings_of_a_category_not_evaluated_are_not_listed()
    {
        // A model-only file: every column looks unused and a page filter points to a missing field.
        var run = Run(true, [.. F("USO001", 40), .. F("USO005", 1), .. F("DOC002", 2, ObjectTypes.Measure)]);

        var report = QualityReportBuilder.Build(WithMeasures, Usage(visuals: 0), run, 0, Meta);

        Assert.Equal(["DOC002"], report.Problems.Select(p => p.Rule.Id));
        Assert.NotNull(report.Layout);
        Assert.Equal(CategoryStatus.NotEvaluated, report.Score.Cat(Categories.Usage).Status);
        Assert.DoesNotContain(report.GoodPoints, g => g.Contains("relatório"));
    }

    [Fact]
    public void Good_points_follow_the_population_of_a_real_run()
    {
        // One measure "1": nothing divides, aggregates, uses CALCULATE or time intelligence, no inactive relationship.
        var report = Build(WithMeasures);

        foreach (var id in new[] { "DAX001", "DAX002", "DAX004", "DAX007", "DAX009", "MOD007", "MOD008", "MOD009", "DOC003" })
            Assert.DoesNotContain(Info(id).Ok, report.GoodPoints);
        foreach (var id in new[] { "DAX003", "DAX005", "DAX008", "MOD001", "MOD003", "DOC001", "DOC002", "DOC004" })
            Assert.Contains(Info(id).Ok, report.GoodPoints);
    }

    [Fact]
    public void Good_points_are_the_ones_the_app_shows()
    {
        var model = M.Model([M.Measure("a", "SUM ( vendas[valor] )")]);
        var run = RuleEngine.Run(new RuleContext(model));

        var report = QualityReportBuilder.Build(model, null, run, 0, Meta);

        Assert.Equal(QualityReportBuilder.SplitOk(run, model, null).Good.Select(r => r.Ok), report.GoodPoints);
    }
}
