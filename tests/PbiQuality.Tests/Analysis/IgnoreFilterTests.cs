using System.Text.Json;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tests.Rules;
using static PbiQuality.Tests.Analysis.ScoreFixtures;

namespace PbiQuality.Tests.Analysis;

public class IgnoreFilterTests
{
    private static readonly DateTime When = new(2026, 12, 19, 10, 0, 0);
    private static readonly ReportMetadata Meta = new("projeto", When, "1.2.0");

    private static (RuleContext Context, RuleRun Run) Evaluate(params MeasureSnapshot[] measures)
    {
        var context = new RuleContext(M.Model(measures));
        return (context, RuleEngine.Run(context));
    }

    /// <summary>Decisions about every finding of a rule, as the Rules page would keep them.</summary>
    private static List<IgnoredFinding> IgnoreAll((RuleContext Context, RuleRun Run) x, string rule) =>
        IgnoreFilter.Create(x.Run.Findings.Where(f => f.RuleId == rule), x.Context, "de propósito", When).ToList();

    private static RuleRun Apply((RuleContext Context, RuleRun Run) x, IReadOnlyList<IgnoredFinding> entries) =>
        IgnoreFilter.Apply(x.Run, x.Context, entries);

    private static IEnumerable<string> Of(RuleRun run, string rule) => run.Findings.Where(f => f.RuleId == rule).Select(f => f.Target!.Name);

    [Fact]
    public void Without_decisions_the_run_is_the_same()
    {
        var x = Evaluate(M.Measure("a", "1", format: null));

        Assert.Same(x.Run, Apply(x, []));
        Assert.Same(x.Run, x.Run.IncludingIgnored());
        Assert.Null(QualityReportBuilder.Build(x.Context.Model, null, x.Run, 0, Meta).ScoreWithIgnored);
    }

    [Fact]
    public void An_ignored_finding_leaves_the_list_and_the_score_but_is_not_lost()
    {
        var x = Evaluate(M.Measure("a", "1", format: null), M.Measure("b", "2", format: null));
        var run = Apply(x, [IgnoreAll(x, "DOC002")[0]]);

        Assert.Equal(["b"], Of(run, "DOC002"));
        var hit = Assert.Single(run.Ignored);
        Assert.Equal(("a", "de propósito"), (hit.Finding.Target!.Name, hit.Entry.Reason));

        var report = QualityReportBuilder.Build(x.Context.Model, null, run, 0, Meta);
        var untouched = QualityReportBuilder.Build(x.Context.Model, null, x.Run, 0, Meta);
        Assert.Single(report.Ignored);
        Assert.True(report.Score.Cat(Categories.Documentation).Score > untouched.Score.Cat(Categories.Documentation).Score);
        Assert.Equal(untouched.Score.Cat(Categories.Documentation).Score, report.ScoreWithIgnored!.Cat(Categories.Documentation).Score);
        Assert.Equal(untouched.Score.Overall, report.ScoreWithIgnored!.Overall);
    }

    [Fact]
    public void A_rule_with_everything_ignored_is_never_a_good_point()
    {
        var x = Evaluate(M.Measure("a", "1", format: null), M.Measure("b", "2", format: null));
        var run = Apply(x, IgnoreAll(x, "DOC002"));

        var ok = QualityReportBuilder.SplitOk(run, x.Context.Model, null);

        Assert.DoesNotContain(ok.Good, r => r.Id == "DOC002");
        Assert.DoesNotContain(ok.NothingToEvaluate, r => r.Id == "DOC002");
        Assert.Equal(["DOC002"], ok.OnlyIgnored.Select(r => r.Id));
        // Every rule that ran is in exactly one place.
        Assert.Equal(run.Evaluated.Count,
            RuleSummary.From(run).Count + ok.Good.Count + ok.NothingToEvaluate.Count + ok.OnlyIgnored.Count);
        Assert.DoesNotContain(Info("DOC002").Ok, QualityReportBuilder.Build(x.Context.Model, null, run, 0, Meta).GoodPoints);
    }

    [Fact]
    public void Critical_findings_cannot_be_ignored_not_even_from_the_file()
    {
        var x = Evaluate(M.Measure("a", "1") with { ErrorMessage = "erro" });
        var finding = x.Run.Findings.Single(f => f.RuleId == "DAX008");

        Assert.False(IgnoreFilter.CanIgnore(finding));
        Assert.Throws<ArgumentException>(() => IgnoreFilter.Create([finding], x.Context, "motivo", When));

        var run = Apply(x, [new IgnoredFinding("DAX008", finding.Target!, "escrito à mão", When)]);
        Assert.Equal(["a"], Of(run, "DAX008"));
        Assert.Empty(run.NoLongerFound); // it is still there, only not acceptable
        Assert.Empty(run.Ignored);
        Assert.All(RuleCatalog.All.Where(r => r.Info.Severity == Severity.Error), r => Assert.Contains(r.Info.Id, new[] { "DAX008", "USO005" }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_reason_is_required(string reason)
    {
        var x = Evaluate(M.Measure("a", "1", format: null));
        var finding = x.Run.Findings.Single(f => f.RuleId == "DOC002");

        Assert.Throws<ArgumentException>(() => IgnoreFilter.Create([finding], x.Context, reason, When));
    }

    [Fact]
    public void A_new_object_with_the_same_problem_is_shown()
    {
        var before = Evaluate(M.Measure("a", "1", format: null));
        var after = Evaluate(M.Measure("a", "1", format: null), M.Measure("nova", "2", format: null));

        Assert.Equal(["nova"], Of(Apply(after, IgnoreAll(before, "DOC002")), "DOC002"));
    }

    [Fact]
    public void A_renamed_object_is_recognized_by_its_id()
    {
        var before = Evaluate(M.Measure("a", "1", format: null) with { LineageTag = "guid-1" });
        var renamed = Evaluate(M.Measure("outro nome", "1", format: null) with { LineageTag = "GUID-1" });
        var recreated = Evaluate(M.Measure("a", "1", format: null) with { LineageTag = "guid-2" });
        var entries = IgnoreAll(before, "DOC002");

        Assert.Empty(Of(Apply(renamed, entries), "DOC002"));
        Assert.Equal(["a"], Of(Apply(recreated, entries), "DOC002"));
    }

    [Fact]
    public void Without_an_id_on_both_sides_the_name_decides_whatever_the_case()
    {
        var before = Evaluate(M.Measure("a", "1", format: null));
        var gotAnId = Evaluate(M.Measure("A", "1", format: null) with { LineageTag = "guid-1" });
        var renamed = Evaluate(M.Measure("outro", "1", format: null));
        var entries = IgnoreAll(before, "DOC002");

        Assert.Empty(Of(Apply(gotAnId, entries), "DOC002"));
        Assert.Equal(["outro"], Of(Apply(renamed, entries), "DOC002"));
        Assert.Equal(entries, Apply(renamed, entries).NoLongerFound);
    }

    [Fact]
    public void A_relationship_survives_the_rename_of_its_column()
    {
        var before = new RuleContext(M.Model(relationships: [M.Rel(filter: "BothDirections") with { Name = "guid-r" }]));
        var after = new RuleContext(M.Model(relationships: [M.Rel(fromCol: "valor", filter: "BothDirections") with { Name = "guid-r" }]));
        var entries = IgnoreAll((before, RuleEngine.Run(before)), "MOD001");
        Assert.Single(entries);

        Assert.Empty(Of(IgnoreFilter.Apply(RuleEngine.Run(after), after, entries), "MOD001"));
    }

    [Fact]
    public void Changing_the_dax_brings_the_finding_back_with_the_old_reason_but_formatting_does_not()
    {
        const string dax = "iferror(sum(vendas[valor])/2,0) // nota";
        var entries = IgnoreAll(Evaluate(M.Measure("a", dax)), "DAX003");

        var formatted = DaxFormatter.Format(dax);
        Assert.Equal(DaxFormatStatus.Formatted, formatted.Status);
        Assert.Empty(Of(Apply(Evaluate(M.Measure("a", formatted.Text)), entries), "DAX003"));

        var changed = Apply(Evaluate(M.Measure("a", "IFERROR ( SUM ( vendas[valor] ) / 3, 0 )")), entries);
        Assert.Equal(["a"], Of(changed, "DAX003"));
        Assert.Empty(changed.Ignored);
        Assert.Equal("de propósito", Assert.Single(changed.Reopened).Entry.Reason);
        Assert.Empty(changed.NoLongerFound);
    }

    [Fact]
    public void A_text_that_changes_only_in_case_is_another_dax()
    {
        var entries = IgnoreAll(Evaluate(M.Measure("a", "IFERROR ( 1, \"x\" )")), "DAX003");

        Assert.Single(Apply(Evaluate(M.Measure("a", "IFERROR ( 1, \"X\" )")), entries).Reopened);
    }

    [Fact]
    public void Ignoring_again_a_finding_that_came_back_works()
    {
        var entries = IgnoreAll(Evaluate(M.Measure("a", "IFERROR ( 1, 0 )")), "DAX003");
        var changed = Evaluate(M.Measure("a", "IFERROR ( 2, 0 )"));
        var again = IgnoreAll(changed, "DAX003");

        var merged = IgnoreFilter.Merge(entries, again);
        Assert.Equal(again, merged);
        Assert.Empty(Of(Apply(changed, merged), "DAX003"));
        // Even a list with both, whatever wrote it.
        var both = Apply(changed, [.. entries, .. again]);
        Assert.Empty(Of(both, "DAX003"));
        Assert.Empty(both.NoLongerFound);
    }

    [Fact]
    public void Taking_a_decision_back_leaves_the_others()
    {
        var x = Evaluate(M.Measure("a", "1", format: null), M.Measure("b", "2", format: null));
        var entries = IgnoreAll(x, "DOC002");

        Assert.Equal([entries[1]], IgnoreFilter.Without(entries, [entries[0] with { Reason = "outro" }]));
    }

    [Fact]
    public void A_finding_about_several_objects_comes_back_when_another_one_joins()
    {
        // MOD008 points at the model: without this, new measures would be hidden for good.
        var ytd = M.Measure("ytd", "TOTALYTD ( 1, vendas[data] )");
        var other = M.Measure("mtd", "TOTALMTD ( 1, vendas[data] )");
        var entries = IgnoreAll(Evaluate(ytd, other), "MOD008");

        Assert.Single(entries);
        Assert.Empty(Of(Apply(Evaluate(ytd), entries), "MOD008")); // one less: still accepted
        var more = Apply(Evaluate(ytd, other, M.Measure("qtd", "TOTALQTD ( 1, vendas[data] )")), entries);
        Assert.Single(Of(more, "MOD008"));
        Assert.Single(more.Reopened);
    }

    [Fact]
    public void The_signature_covers_every_expression_of_the_object()
    {
        var measure = M.Measure("a", "1") with { FormatStringExpression = "IFERROR ( \"0\", \"\" )" };
        var entries = IgnoreAll(Evaluate(measure), "DAX003");

        Assert.Single(Apply(Evaluate(measure with { FormatStringExpression = "IFERROR ( \"0.0\", \"\" )" }), entries).Reopened);
        Assert.Single(Apply(Evaluate(measure with { Table = "medidas" }), entries).Ignored);
    }

    [Fact]
    public void Ignoring_thousands_of_findings_is_not_quadratic()
    {
        var x = Evaluate(Enumerable.Range(0, 5000).Select(i => M.Measure($"m{i}", $"IFERROR ( {i}, 0 )", format: null)).ToArray());

        var entries = IgnoreFilter.Create(x.Run.Findings.Where(f => f.RuleId is "DAX003" or "DOC002"), x.Context, "m", When);

        Assert.Equal(10000, Apply(x, IgnoreFilter.Merge(entries, entries)).Ignored.Count);
    }

    [Fact]
    public void Other_rules_do_not_care_about_the_dax()
    {
        var entries = IgnoreAll(Evaluate(M.Measure("a", "1", format: null)), "DOC002");

        Assert.Empty(Of(Apply(Evaluate(M.Measure("a", "2", format: null)), entries), "DOC002"));
    }

    [Fact]
    public void A_fixed_finding_is_listed_as_gone_only_when_its_rule_ran()
    {
        var fixedOne = new IgnoredFinding("DOC002", new ObjectRef(ObjectTypes.Measure, "medidas", "a"), "m", When);
        var needsReport = new IgnoredFinding("USO002", new ObjectRef(ObjectTypes.Measure, "medidas", "a"), "m", When);

        var run = Apply(Evaluate(M.Measure("a", "1")), [fixedOne, needsReport]);

        Assert.Equal([fixedOne], run.NoLongerFound);
    }

    [Fact]
    public void Ignored_findings_of_a_category_left_out_are_not_listed()
    {
        var run = Run(true, F("DOC002", 1, ObjectTypes.Measure)) with
        {
            Ignored = F("USO001", 2).Select(f => new IgnoredHit(f, new IgnoredFinding(f.RuleId, f.Target!, "m", When))).ToList(),
        };

        var left = QualityReportBuilder.Build(WithMeasures, Usage(visuals: 0), run, 0, Meta);
        Assert.Empty(left.Ignored);
        Assert.Null(left.ScoreWithIgnored);
        Assert.Equal(2, QualityReportBuilder.Build(WithMeasures, Usage(visuals: 1), run, 0, Meta).Ignored.Count);
    }

    [Fact]
    public void Old_snapshots_without_ids_are_still_read()
    {
        var json = JsonSerializer.Serialize(M.Model([M.Measure("a", "1")]), JsonFiles.Options);
        Assert.DoesNotContain("LineageTag", json);

        var read = JsonSerializer.Deserialize<ModelSnapshot>(json, JsonFiles.Options)!;
        Assert.Null(read.AllMeasures.Single().LineageTag);
    }
}
