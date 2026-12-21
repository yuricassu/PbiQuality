using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Analysis;

/// <summary>"Not used" is about every report of the user's list, read together.</summary>
public class SeveralReportsTests
{
    private static readonly ModelSnapshot Model = M.Model(
        [M.Measure("total", "SUM ( vendas[valor] )"), M.Measure("extra", "1")],
        extraTables: [new TableSnapshot { Name = "sobra", Columns = [M.Col("sobra", "x", "String")] }]);

    private static readonly FieldRef Total = new("medidas", "total", FieldKind.Measure);
    private static readonly FieldRef Extra = new("medidas", "extra", FieldKind.Measure);
    private static readonly FieldRef Gone = new("medidas", "apagada", FieldKind.Measure);

    private static ReportUsage Report(string path, params FieldRef[] fields) =>
        new(path, ReportFormat.PbixLegacy, new DateTime(2026, 12, 1),
            fields.Select((f, i) => new FieldUse(f, new UsageLocation(UsageSource.Visual, "Home", $"card {i + 1}"))).ToList())
        { PageCount = 1, VisualCount = fields.Length };

    [Theory]
    [InlineData(4, 1, false)] // too few to tell
    [InlineData(6, 3, false)] // exactly half
    [InlineData(6, 2, true)]
    public void A_report_with_most_fields_missing_looks_foreign(int fields, int known, bool foreign)
    {
        FieldRef[] exist = [Total, Extra, new("vendas", "valor", FieldKind.Column)];
        var report = Report("a.pbix", [.. exist.Take(known), .. Enumerable.Range(0, fields - known).Select(i => new FieldRef("x", $"y{i}", FieldKind.Column))]);

        Assert.Equal(foreign, Analyze(report).LooksForeign(report));
        Assert.Equal(foreign, Analyze(report, Report("b.pbix", Total)).LooksForeign(report));
        Assert.Equal(foreign, UsageAnalyzer.Analyze(Model, [report], [Unread]).LooksForeign(report));
    }

    private static UsageAnalysis Analyze(params ReportUsage[] reports) => UsageAnalyzer.Analyze(Model, reports, []);

    private static readonly ReportFailure Unread = new(@"C:\r\Financeiro.pbix", "o arquivo não está mais neste lugar.");

    private static RuleRun RunAll(UsageAnalysis usage) => RuleEngine.Run(new RuleContext(Model, usage));

    [Fact]
    public void An_object_used_in_any_of_the_reports_is_used()
    {
        var a = Report("a.pbix", Total);
        var b = Report("b.pbix", new FieldRef("sobra", "x", FieldKind.Column));

        Assert.True(Analyze(a).Find(ObjectTypes.Column, "sobra", "x")!.IsUnused);
        Assert.False(Analyze(a, b).Find(ObjectTypes.Column, "sobra", "x")!.IsUnused);
        Assert.False(Analyze(a, b).Find(ObjectTypes.Measure, null, "total")!.IsUnused);
    }

    [Fact]
    public void Places_say_the_report_only_when_there_are_several()
    {
        string[] Places(UsageAnalysis a) => a.Find(ObjectTypes.Measure, null, "total")!.Locations.Select(l => l.Describe()).ToArray();

        Assert.Equal(["Home › card 1"], Places(Analyze(Report(@"C:\r\a.pbix", Total))));
        Assert.Equal(["a.pbix: Home › card 1", "b.pbix: Home › card 1"], Places(Analyze(Report(@"C:\r\a.pbix", Total), Report(@"C:\r\b.pbix", Total))));
    }

    [Fact]
    public void A_measure_of_one_report_does_not_excuse_a_field_missing_in_another()
    {
        var owner = Report("a.pbix", Gone) with { Measures = [new ReportMeasure("medidas", "apagada", "[extra]")] };
        var unreadable = Report("c.pbix", Gone) with { MeasuresUnreadable = true };

        var a = Analyze(owner, Report("b.pbix", Gone), unreadable);

        Assert.Equal("b.pbix", Assert.Single(a.MissingFields).Location.Report);
        Assert.Equal("a.pbix: Medida do relatório apagada", Assert.Single(a.Find(ObjectTypes.Measure, null, "extra")!.Locations).Describe());
    }

    [Fact]
    public void USO005_is_one_finding_per_field_that_names_every_report()
    {
        var a = Report("a.pbix", Gone, Gone, Total);
        var reports = new[] { a, Report("b.pbix", Gone), Report("c.pbix", Gone), Report("d.pbix", Gone), Report("e.pbix", Extra) };

        var finding = Assert.Single(M.Run(new MissingReportField(), Model, Analyze(reports)));

        Assert.Equal("Usado em a.pbix: Home › card 1 e mais 1; b.pbix: Home › card 1; c.pbix: Home › card 1; d.pbix: Home › card 1.", finding.Detail);
        Assert.Equal("Usado em Home › card 1; Home › card 2.", Assert.Single(M.Run(new MissingReportField(), Model, Analyze(a))).Detail);
        Assert.Equal(3, RunAll(Analyze(reports)).Populations!["USO005"]); // distinct fields, not once for each report
    }

    [Fact]
    public void With_a_report_unread_the_unused_rules_neither_accuse_nor_praise()
    {
        var usage = UsageAnalyzer.Analyze(Model, [Report("a.pbix", Total, Gone)], [Unread]);
        var run = RunAll(usage);

        Assert.DoesNotContain(run.Evaluated, r => r.Id is "USO001" or "USO002" or "USO003");
        Assert.Contains(run.Findings, f => f.RuleId == "USO005"); // the report that was read has a broken visual anyway
        Assert.Contains(RunAll(Analyze(Report("a.pbix", Total))).Evaluated, r => r.Id == "USO001");
        Assert.True(usage.Find(ObjectTypes.Column, "sobra", "x")!.IsUnused); // still listed, for the page to warn about
    }

    [Fact]
    public void The_only_report_read_is_named_when_another_of_the_list_failed()
    {
        var usage = UsageAnalyzer.Analyze(Model, [Report(@"C:\2026\Vendas.pbix", Gone)], [new ReportFailure(@"C:\2025\Vendas.pbix", "x")]);

        Assert.Equal("Usado em Vendas.pbix (2026): Home › card 1.", Assert.Single(M.Run(new MissingReportField(), Model, usage)).Detail);
        Assert.Equal("Vendas.pbix (2025)", usage.NameOf(@"C:\2025\Vendas.pbix"));
    }

    [Fact]
    public void With_a_report_unread_the_usage_has_no_score_but_a_broken_visual_still_holds_the_overall_one()
    {
        var healthy = UsageAnalyzer.Analyze(Model, [Report("a.pbix", Total)], [Unread]);
        var broken = UsageAnalyzer.Analyze(Model, [Report("a.pbix", Total, Gone)], [Unread]);

        var score = ScoreCalculator.Calculate(RunAll(healthy), Model, healthy);
        var held = ScoreCalculator.Calculate(RunAll(broken), Model, broken);

        Assert.Equal(CategoryStatus.NotEvaluated, score.Cat(Categories.Usage).Status);
        Assert.False(score.CappedByError);
        Assert.True(score.Overall > ScoreRules.ErrorCap);
        Assert.Equal(CategoryStatus.NotEvaluated, held.Cat(Categories.Usage).Status);
        Assert.True(held.CappedByError);
        Assert.Equal(ScoreRules.ErrorCap, held.Overall);

        // The score says "they are in fix first": there they must be.
        QualityReport Html(UsageAnalysis usage) => QualityReportBuilder.Build(Model, usage, RunAll(usage), 0, new ReportMetadata("x", new DateTime(2026, 12, 21), "1"));
        Assert.Equal("USO005", Html(broken).Problems[0].Rule.Id);
        Assert.DoesNotContain(Html(healthy).Problems, p => p.Rule.Category == Categories.Usage);
        Assert.Equal(["Financeiro.pbix"], Html(broken).Layout!.NotRead);
        Assert.Equal("a.pbix", Assert.Single(Html(broken).Layout!.Reports).Name);
    }

    [Fact]
    public void Without_reports_nothing_is_said_about_usage()
    {
        var nothing = UsageAnalyzer.Analyze(Model, [], []);

        Assert.False(nothing.IsComplete);
        Assert.DoesNotContain(RunAll(nothing).Findings, f => f.Category == Categories.Usage);
        Assert.False(ScoreCalculator.CanEvaluate(Categories.Usage, Model, nothing));
    }

    [Fact]
    public void A_report_without_visuals_does_not_stop_the_others_from_being_scored()
    {
        // The file of a model kept apart from its reports.
        Assert.False(ScoreCalculator.CanEvaluate(Categories.Usage, Model, Analyze(Report("modelo.pbix"))));
        Assert.True(ScoreCalculator.CanEvaluate(Categories.Usage, Model, Analyze(Report("modelo.pbix"), Report("a.pbix", Total))));
    }

    [Theory]
    [InlineData(new[] { @"C:\r\Vendas.pbix", @"C:\r\Diretoria.Report\" }, new[] { "Vendas.pbix", "Diretoria" })]
    [InlineData(new[] { @"C:\2025\Vendas.pbix", @"C:\2026\vendas.pbix", @"C:\2026\Outro.pbix" }, new[] { "Vendas.pbix (2025)", "vendas.pbix (2026)", "Outro.pbix" })]
    [InlineData(new[] { @"C:\a\x\Vendas.pbix", @"C:\b\x\Vendas.pbix" }, new[] { "Vendas.pbix (x) #1", "Vendas.pbix (x) #2" })]
    [InlineData(new[] { @"C:\2025\Vendas.pbix", @"C:\2026\Vendas.pbix", "Vendas.pbix (2025)" }, new[] { "Vendas.pbix (2025) #1", "Vendas.pbix (2026)", "Vendas.pbix (2025) #2" })]
    [InlineData(new[] { "Vendas.pbix", "Vendas.pbix" }, new[] { "Vendas.pbix #1", "Vendas.pbix #2" })]
    public void Reports_read_together_have_different_names(string[] paths, string[] names) =>
        Assert.Equal(names, ReportNames.Of(paths));
}
