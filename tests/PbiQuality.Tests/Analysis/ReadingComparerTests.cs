using System.Text.Json;
using PbiQuality.Analysis.History;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Analysis;

public class ReadingComparerTests
{
    private static readonly DateTime Day = new(2026, 12, 12, 14, 32, 0);

    private static MeasureSnapshot NoFormat(string name, string? tag = null, string dax = "1") => M.Measure(name, dax, format: null) with { LineageTag = tag };
    private static MeasureSnapshot Fine(string name, string? tag = null, string dax = "1") => M.Measure(name, dax) with { LineageTag = tag };

    private static (Reading Reading, RuleContext Context) Read(ModelSnapshot model, UsageAnalysis? usage = null, IReadOnlyList<string>? ignore = null, RuleRun? run = null)
    {
        var context = new RuleContext(model, usage);
        run ??= RuleEngine.Run(context);
        if (ignore is not null)
            run = IgnoreFilter.Apply(run, context, IgnoreFilter.Create(run.Findings.Where(f => f.RuleId == "DOC002" && ignore.Contains(f.Target!.Name)), context, "intencional", Day));
        return (ReadingBuilder.Build(run, context, "1.3.0", "janela", Day), context);
    }

    private static ReadingComparison Compare((Reading Reading, RuleContext Context) before, (Reading Reading, RuleContext Context) after) =>
        ReadingComparer.Compare(before.Reading, after.Reading, after.Context);

    private static string Names(IEnumerable<FindingKey> keys) => string.Join(", ", keys.Select(k => k.Target.Name).Order());

    [Fact]
    public void Fixed_ignored_deleted_and_new_are_told_apart()
    {
        var before = Read(M.Model([NoFormat("corrigida", "1"), NoFormat("ignorada", "2"), NoFormat("apagada", "3"), NoFormat("igual", "4")]));
        var after = Read(M.Model([Fine("corrigida", "1"), NoFormat("ignorada", "2"), NoFormat("igual", "4"), NoFormat("nova", "5")]), ignore: ["ignorada"]);
        var c = Compare(before, after);

        Assert.Equal("corrigida", Names(c.Resolved));
        Assert.Equal("ignorada", Names(c.Ignored));
        Assert.Equal("apagada", Names(c.Removed));
        Assert.Equal("nova", Names(c.New));
        Assert.Empty(c.Restored);
        Assert.Empty(c.NotCompared);
        Assert.Equal(ScoreGap.None, c.Gap);
        Assert.Equal(after.Reading.Score - before.Reading.Score, c.ScoreChange);
        Assert.False(c.SameFindings);
    }

    [Fact]
    public void Renaming_changes_nothing_with_an_id_and_is_removed_plus_new_without_one()
    {
        Assert.True(Compare(Read(M.Model([NoFormat("antes", "a")])), Read(M.Model([NoFormat("depois", "A")]))).SameFindings);

        var c = Compare(Read(M.Model([NoFormat("antes")])), Read(M.Model([NoFormat("depois")])));
        Assert.Equal(("antes", "depois"), (Names(c.Removed), Names(c.New)));
    }

    [Fact]
    public void Two_measures_that_swap_names_are_followed_by_their_ids()
    {
        var c = Compare(Read(M.Model([NoFormat("x", "1"), Fine("y", "2")])), Read(M.Model([NoFormat("y", "1"), Fine("x", "2")])));
        Assert.True(c.SameFindings);
        c = Compare(Read(M.Model([NoFormat("x", "1"), Fine("y", "2")])), Read(M.Model([Fine("y", "1"), NoFormat("x", "2")])));
        Assert.Equal(("x", "x"), (Names(c.Resolved), Names(c.New)));
    }

    [Fact]
    public void Deleting_and_creating_it_again_with_the_same_problem_resolves_nothing() =>
        Assert.True(Compare(Read(M.Model([NoFormat("m", "1")])), Read(M.Model([NoFormat("m", "2")]))).SameFindings);

    [Fact]
    public void Objects_that_share_an_id_are_told_apart_by_name()
    {
        var c = Compare(Read(M.Model([NoFormat("a", "1"), NoFormat("cópia", "1")])), Read(M.Model([Fine("a", "1"), NoFormat("cópia", "1")])));
        Assert.Equal("a", Names(c.Resolved));
        Assert.Empty(c.New);
    }

    [Fact]
    public void Evaluating_again_what_was_ignored_is_not_new()
    {
        var model = M.Model([NoFormat("m")]);
        var c = Compare(Read(model, ignore: ["m"]), Read(model));
        Assert.Equal("m", Names(c.Restored));
        Assert.Empty(c.New);
        Assert.Empty(c.Resolved);
    }

    [Fact]
    public void Only_ignoring_resolves_nothing_although_the_score_goes_up()
    {
        var model = M.Model([NoFormat("a"), NoFormat("b"), Fine("c")]);
        var c = Compare(Read(model), Read(model, ignore: ["a", "b"]));
        Assert.True(c.ScoreChange > 0);
        Assert.Equal((0, 2), (c.Resolved.Count, c.Ignored.Count));
        Assert.NotNull(c.Current.ScoreWithIgnored);
    }

    [Theory]
    [InlineData(true, false, ScoreGap.ReportNotReadNow)]
    [InlineData(false, true, ScoreGap.ReportNotReadThen)]
    public void Without_the_report_nothing_of_the_usage_is_resolved_or_new(bool then, bool now, ScoreGap gap)
    {
        var model = M.Model([Fine("não usada")]);
        var c = Compare(Read(model, then ? Used(model) : null), Read(model, now ? Used(model) : null));
        Assert.True(c.SameFindings);
        Assert.Contains("USO002", c.NotCompared);
        Assert.Equal(gap, c.Gap);
        Assert.Null(c.ScoreChange);
    }

    [Fact]
    public void Another_report_compares_only_the_rules_of_the_model()
    {
        var before = M.Model([Fine("a"), NoFormat("b")]);
        var after = M.Model([Fine("a"), Fine("b")]);
        var c = Compare(Read(before, Used(before)), Read(after, Used(after, "outro.pbix")));
        Assert.Equal("b", Names(c.Resolved));
        Assert.Equal(ScoreGap.OtherReport, c.Gap);
        Assert.Equal(ScoreGap.None, Compare(Read(before, Used(before)), Read(after, Used(after, "X.PBIX"))).Gap);
    }

    [Fact]
    public void A_rule_that_failed_or_changed_is_not_compared()
    {
        var before = Read(M.Model([NoFormat("m")]));
        var model = M.Model([NoFormat("m")]);
        var run = RuleEngine.Run(new RuleContext(model));
        var failed = Read(model, run: run with { Findings = [], Evaluated = run.Evaluated.Where(r => r.Id != "DOC002").ToList(), Failures = [new RuleFailure("DOC002", "x")] });
        var c = Compare(before, failed);
        Assert.Equal(("DOC002", ScoreGap.OtherRules, true), (string.Join(", ", c.NotCompared), c.Gap, c.SameFindings));

        var revised = before.Reading with { Findings = [], Rules = before.Reading.Rules.Select(r => r.Id == "DOC002" ? r with { Revision = 0 } : r).ToList() };
        c = ReadingComparer.Compare(revised, before.Reading, before.Context);
        Assert.Equal(("DOC002", ScoreGap.OtherRules, true), (string.Join(", ", c.NotCompared), c.Gap, c.SameFindings));
    }

    [Fact]
    public void A_reading_of_1_6_1_is_compared_unless_the_model_discourages_implicit_measures()
    {
        // Years summed by default (MOD004) and a visible column that has a measure (MOD007).
        ModelSnapshot Year(bool summed) => M.Model([NoFormat("m"), M.Measure("s", "SUM ( vendas[preço] )")],
            extraVendas: [M.Col("vendas", "ano", "Int64", summarize: summed ? "Sum" : "None"), M.Col("vendas", "preço")]);
        Reading Old(Reading r) => r with { ScoreVersion = 3, Rules = r.Rules.Select(x => x.Id is "MOD004" or "MOD007" ? x with { Revision = 1 } : x).ToList() };
        var old = Read(Year(summed: true));
        Assert.Subset(old.Reading.Findings.Select(f => f.RuleId).ToHashSet(), new HashSet<string> { "MOD004", "MOD007" });

        var same = ReadingComparer.Compare(Old(old.Reading), old.Reading, old.Context);
        Assert.Equal((ScoreGap.None, 0, true), (same.Gap, same.ScoreChange, same.SameFindings));
        Assert.Empty(same.NotCompared);

        var after = Read(Year(summed: false));
        var fixedYear = ReadingComparer.Compare(Old(old.Reading), after.Reading, after.Context);
        Assert.Equal("MOD004", Assert.Single(fixedYear.Resolved).RuleId);
        Assert.Equal(ScoreGap.None, fixedYear.Gap);

        var discouraged = Read(Year(summed: true) with { DiscourageImplicitMeasures = true });
        var c = ReadingComparer.Compare(Old(old.Reading), discouraged.Reading, discouraged.Context);
        Assert.Equal((ScoreGap.CalculationChanged, 0), (c.Gap, c.Resolved.Count));
        Assert.Equal(["MOD004", "MOD007"], c.NotCompared);
    }

    [Fact]
    public void Another_calculation_still_compares_the_findings()
    {
        var after = Read(M.Model([Fine("m")]));
        var c = ReadingComparer.Compare(Read(M.Model([NoFormat("m")])).Reading with { ScoreVersion = 1 }, after.Reading, after.Context);
        Assert.Equal((ScoreGap.CalculationChanged, 1), (c.Gap, c.Resolved.Count));
        Assert.Null(c.ScoreChange);
    }

    [Fact]
    public void Missing_descriptions_are_not_new_in_the_first_reading_that_counts_them()
    {
        // 1.4.0 kept no reading of DOC001 (an improvement then) and had no rule for tables and columns.
        var after = Read(M.Model([M.Measure("m", "1", description: null)], extraTables: [new() { Name = "t", Columns = [M.Col("t", "c", "String", description: null)] }]));
        string[] descriptions = ["DOC001", "DOC005", "DOC006"];
        Assert.All(descriptions, id => Assert.Contains(after.Reading.Findings, f => f.RuleId == id));
        var before = after.Reading with
        {
            ScoreVersion = 2,
            Findings = after.Reading.Findings.Where(f => !descriptions.Contains(f.RuleId)).ToList(),
            Rules = after.Reading.Rules.Where(r => !descriptions.Contains(r.Id)).ToList(),
        };

        var c = ReadingComparer.Compare(before, after.Reading, after.Context);

        Assert.Equal((ScoreGap.CalculationChanged, true), (c.Gap, c.SameFindings));
        Assert.Empty(c.New);
        Assert.Null(c.ScoreChange);
    }

    [Fact]
    public void Improvements_stay_out_of_the_numbers()
    {
        var c = Compare(Read(M.Model([Fine("m"), Fine("n")])), Read(M.Model([Fine("m", dax: "1 / [n]"), Fine("n")])));
        Assert.DoesNotContain(c.Current.Findings, f => f.RuleId == "DAX002");
        Assert.Empty(c.NotCompared);
        Assert.True(c.SameFindings);
    }

    [Fact]
    public void A_name_taken_by_an_object_that_already_existed_is_not_the_deleted_one()
    {
        var c = Compare(Read(M.Model([NoFormat("x", "1"), NoFormat("y", "2")])), Read(M.Model([NoFormat("x", "2")])));
        Assert.Equal(("x", ""), (Names(c.Removed), Names(c.New)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_numbers_add_up_whatever_happens_to_the_names(bool withIds)
    {
        var random = new Random(9);
        for (var i = 0; i < 300; i++)
        {
            (Reading, RuleContext) Any()
            {
                var names = Enumerable.Range(0, 6).Select(n => $"m{n}").OrderBy(_ => random.Next()).Take(random.Next(1, 7)).ToList();
                var ids = Enumerable.Range(0, 7).OrderBy(_ => random.Next()).ToList();
                var measures = names.Select((n, at) => random.Next(3) == 0 ? Fine(n, withIds ? $"{ids[at]}" : null) : NoFormat(n, withIds ? $"{ids[at]}" : null)).ToList();
                return Read(M.Model(measures), ignore: names.Where(_ => random.Next(4) == 0).ToList());
            }
            var c = Compare(Any(), Any());
            Assert.Equal(c.Current.Findings.Count(f => f.RuleId == "DOC002"),
                c.Previous.Findings.Count(f => f.RuleId == "DOC002") - c.Resolved.Count - c.Removed.Count - c.Ignored.Count + c.New.Count + c.Restored.Count);
        }
    }

    [Fact]
    public void A_population_counted_in_only_one_reading_is_not_the_same_score()
    {
        var a = Read(M.Model([NoFormat("a")]));
        var uncounted = a.Reading with { Rules = a.Reading.Rules.Select(r => r.Id == "DOC002" ? r with { Population = null } : r).ToList() };
        var c = ReadingComparer.Compare(uncounted, a.Reading, a.Context);
        Assert.Equal(("DOC002", ScoreGap.OtherRules), (string.Join(", ", c.NotCompared), c.Gap));
    }

    [Fact]
    public void An_ignored_finding_that_went_away_was_not_counting_and_changes_nothing() =>
        Assert.True(Compare(Read(M.Model([NoFormat("a"), Fine("b")]), ignore: ["a"]), Read(M.Model([Fine("a"), Fine("b")]))).SameFindings);

    [Fact]
    public void A_report_that_had_no_fields_yet_resolves_nothing()
    {
        var model = M.Model([Fine("m")]);
        var empty = UsageAnalyzer.Analyze(model, ScoreFixtures.Usage(1).Reports[0] with { Path = "x.pbix", Uses = [] });
        var before = Read(model, empty);
        Assert.DoesNotContain(before.Reading.Rules, r => r.Id.StartsWith("USO"));
        Assert.DoesNotContain(before.Reading.Findings, r => r.RuleId.StartsWith("USO"));
        var c = Compare(before, Read(model, Used(model)));
        Assert.Equal((true, ScoreGap.OtherRules), (c.SameFindings, c.Gap));
    }

    [Fact]
    public void A_report_read_only_in_part_resolves_nothing()
    {
        var model = M.Model([Fine("m")]);
        var part = UsageAnalyzer.Analyze(model, ScoreFixtures.Usage(1).Reports[0] with { Path = "x.pbix", UnreadableParts = 2 });
        var c = Compare(Read(model, part), Read(model, Used(model)));
        Assert.Equal((true, ScoreGap.ReportPartlyRead), (c.SameFindings, c.Gap));
        Assert.Contains("USO002", c.NotCompared);
        Assert.Equal(ScoreGap.None, Compare(Read(model, part), Read(model, part)).Gap); // always the same parts: still useful
    }

    [Fact]
    public void The_baseline_is_the_last_different_reading_that_can_be_compared()
    {
        var bad = M.Model([NoFormat("a"), NoFormat("b")]);
        var good = M.Model([NoFormat("a"), Fine("b")]);
        var first = Read(bad, Used(bad)).Reading;
        var same = Read(good, Used(good));
        var withoutReport = Read(good).Reading;
        Reading? Baseline(params Reading[] readings) => ReadingComparer.Baseline(readings, same.Reading, same.Context);

        Assert.Null(Baseline());
        Assert.Same(first, Baseline(first));
        Assert.Same(first, Baseline(first, same.Reading));                  // opened again without changes: same comparison
        Assert.Same(first, Baseline(first, same.Reading, withoutReport));   // one incomplete reading hides nothing
        Assert.Same(same.Reading, Baseline(same.Reading, withoutReport));   // "sem mudança desde"
        Assert.Same(withoutReport, Baseline(withoutReport));                // says why there is no comparison

        // A new measure without problems changes the size of the model, not the comparison.
        var smaller = same.Reading with { Rules = same.Reading.Rules.Select(r => r with { Population = r.Population - 1 }).ToList() };
        Assert.Same(first, Baseline(first, smaller));
    }

    [Fact]
    public void A_missing_field_that_left_the_report_is_resolved_not_removed()
    {
        var after = Read(M.Model([Fine("m")]), Used(M.Model([Fine("m")])));
        var gone = new FindingKey("USO005", new ObjectRef(ObjectTypes.Measure, "medidas", "sumiu"));
        var c = ReadingComparer.Compare(after.Reading with { Findings = [.. after.Reading.Findings, gone] }, after.Reading, after.Context);
        Assert.Equal((1, 0), (c.Resolved.Count, c.Removed.Count));
    }

    [Fact]
    public void Same_content_ignores_the_date_and_the_order_and_sees_the_rest()
    {
        var a = Read(M.Model([NoFormat("a"), NoFormat("b"), Fine("c")])).Reading;
        Assert.True(ReadingComparer.SameContent(a, a with { ReadAt = Day.AddDays(3), ToolVersion = "9", Findings = a.Findings.Reverse().ToList() }));
        Assert.False(ReadingComparer.SameContent(a, Read(M.Model([NoFormat("a"), Fine("b"), Fine("c")])).Reading));
        Assert.False(ReadingComparer.SameContent(a, Read(M.Model([NoFormat("a"), NoFormat("b"), Fine("c")]), ignore: ["a"]).Reading));
        Assert.False(ReadingComparer.SameContent(a, Read(M.Model([NoFormat("a"), NoFormat("b"), Fine("c"), Fine("d")])).Reading)); // the model grew
        Assert.False(ReadingComparer.SameContent(a, a with { ScoreVersion = ScoreRules.Version + 1 }));
        Assert.False(ReadingComparer.SameContent(a, a with { ReportPath = "x.pbix" }));
    }

    [Fact]
    public void What_is_kept_has_no_dax_and_no_reason_and_survives_the_file()
    {
        var reading = Read(M.Model([NoFormat("a", dax: "SEGREDO ( 1 )"), NoFormat("b", "tag")]), ignore: ["a"]).Reading;
        var json = JsonSerializer.Serialize(reading, JsonFiles.Options);
        Assert.DoesNotContain("SEGREDO", json);
        Assert.DoesNotContain("intencional", json);
        Assert.True(ReadingComparer.SameContent(reading, JsonSerializer.Deserialize<Reading>(json, JsonFiles.Options)!));
    }

    /// <summary>Reading of a model with these reports, one of them maybe not readable.</summary>
    private static (Reading Reading, RuleContext Context) ReadSet(ModelSnapshot model, ReportUsage[] reports, params string[] failed)
    {
        var context = new RuleContext(model, UsageAnalyzer.Analyze(model, reports, failed.Select(f => new ReportFailure(f, "x")).ToList()));
        return (ReadingBuilder.Build(RuleEngine.Run(context), context, "1.4.0", "s", new DateTime(2026, 12, 21)), context);
    }

    private static ReportUsage Visual(string path, string measure) => new(path, ReportFormat.PbixLegacy, new DateTime(2026, 12, 1),
        [new FieldUse(new FieldRef("medidas", measure, FieldKind.Measure), new UsageLocation(UsageSource.Visual, "Home", "card"))]) { VisualCount = 1 };

    private static readonly ModelSnapshot TwoMeasures = M.Model([M.Measure("a", "1"), M.Measure("b", "2")]);

    [Fact]
    public void One_report_keeps_the_key_of_earlier_versions_and_the_order_of_several_does_not_matter()
    {
        string? Key(ReportUsage[] reports, params string[] failed) => ReadSet(TwoMeasures, reports, failed).Reading.ReportPath;
        var (a, b) = (Visual(@"C:\r\A.pbix", "a"), Visual(@"C:\r\B.pbix", "b"));

        Assert.Equal(@"C:\r\A.pbix", Key([a]));
        Assert.Equal(Key([a, b]), Key([b, a]));
        Assert.NotEqual(Key([a, b]), Key([a], @"C:\r\B.pbix"));
        Assert.Null(Key([], @"C:\r\B.pbix"));
    }

    [Fact]
    public void Another_list_of_reports_neither_resolves_nor_creates_findings()
    {
        var one = ReadSet(TwoMeasures, [Visual("A.pbix", "a")]);
        var two = ReadSet(TwoMeasures, [Visual("A.pbix", "a"), Visual("B.pbix", "b")]);
        Assert.NotEqual(one.Reading.Findings.Count, two.Reading.Findings.Count); // b is unused only without its report

        foreach (var (before, after) in new[] { (one, two), (two, one) })
        {
            var c = ReadingComparer.Compare(before.Reading, after.Reading, after.Context);
            Assert.Equal((0, 0, 0), (c.New.Count, c.Resolved.Count, c.Removed.Count));
            Assert.Equal(ScoreGap.OtherReport, c.Gap);
            Assert.Contains("USO001", c.NotCompared);
        }
    }

    [Fact]
    public void A_broken_visual_that_holds_the_score_is_in_the_reading_even_with_another_report_unread()
    {
        var before = ReadSet(TwoMeasures, [Visual("A.pbix", "a")], "B.pbix");
        var after = ReadSet(TwoMeasures, [Visual("A.pbix", "apagada")], "B.pbix");

        var c = ReadingComparer.Compare(before.Reading, after.Reading, after.Context);

        Assert.Equal(ScoreGap.None, c.Gap);
        Assert.True(c.ScoreChange < 0);
        Assert.Equal("USO005", Assert.Single(c.New).RuleId); // and not "the findings are the same"
        Assert.DoesNotContain(after.Reading.Rules, r => r.Id is "USO001" or "USO002" or "USO003");
    }

    [Fact]
    public void A_report_that_stops_being_readable_does_not_resolve_its_broken_visuals()
    {
        var before = ReadSet(TwoMeasures, [Visual("A.pbix", "a"), Visual("B.pbix", "apagada")]);
        var after = ReadSet(TwoMeasures, [Visual("A.pbix", "a")], "B.pbix");

        Assert.Empty(ReadingComparer.Compare(before.Reading, after.Reading, after.Context).Resolved);
    }

    /// <summary>A report with one visual, over a field that exists, read from this path.</summary>
    private static UsageAnalysis Used(ModelSnapshot model, string path = "x.pbix") =>
        UsageAnalyzer.Analyze(model, ScoreFixtures.Usage(1).Reports[0] with { Path = path });
}
