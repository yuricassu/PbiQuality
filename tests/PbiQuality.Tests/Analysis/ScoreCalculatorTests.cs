using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;
using static PbiQuality.Tests.Analysis.ScoreFixtures;

namespace PbiQuality.Tests.Analysis;

public class ScoreCalculatorTests
{
    [Fact]
    public void Example_A_real_model_without_layout()
    {
        var score = ScoreCalculator.Calculate(
            Run(false, [.. F("DOC002", 7, ObjectTypes.Measure), .. F("MOD007", 1)]), WithMeasures, usage: null);

        Assert.Equal(80, score.Cat(Categories.Documentation).Score);
        Assert.Equal(99, score.Cat(Categories.Model).Score);
        Assert.Equal(100, score.Cat(Categories.Dax).Score);
        Assert.Equal(CategoryStatus.NotEvaluated, score.Cat(Categories.Usage).Status);
        Assert.Null(score.Cat(Categories.Usage).Score);
        Assert.Equal(96, score.Overall); // (0.30·100 + 0.30·99 + 0.15·80) / 0.75 = 95.6
        Assert.Equal(ScoreBand.Excellent, score.Band);

        var top = score.Reasons[0];
        Assert.Equal(("DOC002", 20, true, "7 medidas sem formato"), (top.RuleId, top.Points, top.Capped, top.Title));
    }

    [Fact]
    public void Example_B_large_model_is_not_zeroed_by_cosmetic_rules()
    {
        var findings = new[]
        {
            F("DAX003", 8), F("DAX001", 5), F("DAX004", 10), F("DAX007", 6),
            F("MOD001", 2), [WholeModel("MOD003")], F("MOD004", 30), F("MOD007", 25), F("MOD010", 40),
            F("USO001", 80), F("USO002", 30, ObjectTypes.Measure), F("USO003", 2, ObjectTypes.Table),
            F("DOC002", 40), F("DOC004", 12),
        }.SelectMany(f => f);

        var score = ScoreCalculator.Calculate(Run(true, findings), WithMeasures, Usage(visuals: 73));

        Assert.Equal(55, score.Cat(Categories.Dax).Score);
        Assert.Equal(59, score.Cat(Categories.Model).Score);
        Assert.Equal(69, score.Cat(Categories.Usage).Score);
        Assert.Equal(75, score.Cat(Categories.Documentation).Score);
        Assert.Equal(63, score.Overall); // 0.30·55 + 0.30·59 + 0.25·69 + 0.15·75 = 62.7
        Assert.Equal(ScoreBand.NeedsAttention, score.Band);
        Assert.False(score.CappedByError);

        // "Why this score" adds up to what each category lost, largest first.
        foreach (var c in score.Categories) Assert.Equal(100 - c.Score!.Value, c.Deductions.Sum(d => d.Points));
        Assert.Equal(score.Reasons.OrderByDescending(r => r.Points).Select(r => r.Points), score.Reasons.Select(r => r.Points));
        Assert.Equal(20, score.Reasons.Single(r => r.RuleId == "MOD003").Points); // whole model: the cap at once
    }

    [Fact]
    public void Example_C_one_critical_finding_holds_the_score_at_74()
    {
        var score = ScoreCalculator.Calculate(Run(false, F("DAX008", 1, ObjectTypes.Measure)), WithMeasures, usage: null);

        Assert.Equal(90, score.Cat(Categories.Dax).Score);
        Assert.Equal(74, score.Overall); // 96 without the cap
        Assert.True(score.CappedByError);
        Assert.Equal(ScoreBand.NeedsAttention, score.Band);
    }

    [Fact]
    public void The_cap_is_marked_only_when_it_lowers_the_score()
    {
        // DAX 60 (4 critical: cap 40), documentation 75, model 100: (18 + 11.25 + 30) / 0.75 = 79 → held at 74.
        var findings = F("DAX008", 4, ObjectTypes.Measure).Concat(F("DOC002", 7, ObjectTypes.Measure)).Concat(F("DOC004", 5));
        var capped = ScoreCalculator.Calculate(Run(false, findings), WithMeasures, null);

        Assert.Equal(74, capped.Overall);
        Assert.True(capped.CappedByError);

        // DAX 60, model 60 (two Warning rules at their cap of 20), documentation 100: (18 + 18 + 15) / 0.75 = 68, already below 74.
        var low = ScoreCalculator.Calculate(
            Run(false, F("DAX008", 4, ObjectTypes.Measure).Concat(F("MOD001", 7, ObjectTypes.Relationship)).Concat(F("MOD002", 7, ObjectTypes.Relationship))),
            WithMeasures, null);

        Assert.Equal(68, low.Overall);
        Assert.False(low.CappedByError);
    }

    [Fact]
    public void A_critical_finding_in_a_category_not_evaluated_does_not_cap()
    {
        // A model-only report: a missing field (USO005) cannot hold a score that leaves usage out.
        var score = ScoreCalculator.Calculate(Run(true, F("USO005", 1)), WithMeasures, Usage(visuals: 0));

        Assert.Equal(100, score.Overall);
        Assert.False(score.CappedByError);
    }

    [Theory]
    [InlineData("DAX008", 3, 30)]   // Error: 10 each
    [InlineData("DAX008", 9, 40)]   // Error cap
    [InlineData("DAX003", 4, 12)]   // Warning: 3 each
    [InlineData("DAX003", 200, 20)] // Warning cap
    [InlineData("DAX004", 3, 3)]    // Info: 1 each
    [InlineData("DAX004", 99, 5)]   // Info cap
    public void Deduction_per_finding_and_cap_follow_the_severity(string rule, int n, int points)
    {
        var score = ScoreCalculator.Calculate(Run(false, F(rule, n, ObjectTypes.Measure)), WithMeasures, null);

        var d = Assert.Single(score.Cat(Categories.Dax).Deductions);
        Assert.Equal(points, d.Points);
        Assert.Equal(100 - points, score.Cat(Categories.Dax).Score);
    }

    [Theory]
    [InlineData(1, 1, 3)]
    [InlineData(6, 6, 18)]
    [InlineData(4, 8, 12)]
    [InlineData(10, 100, 6)]
    [InlineData(100, 1000, 6)]
    [InlineData(500, 1000, 14)]
    [InlineData(10, 1000, 2)]
    [InlineData(1, 100_000, 1)] // never disappears from "why this score"
    [InlineData(9, 3, 20)]      // a population smaller than the findings never gives a share above 1
    public void Attention_points_depend_on_the_part_of_the_model_with_the_problem(int findings, int population, int points) =>
        Assert.Equal(points, ScoreRules.PointsFor(Severity.Warning, findings, population));

    [Fact]
    public void No_rule_loses_more_than_by_counting_and_more_findings_never_cost_less()
    {
        foreach (var severity in Enum.GetValues<Severity>())
            foreach (var population in new[] { 1, 2, 7, 10, 60, 100, 1000 })
            {
                var before = 0;
                for (var n = 1; n <= population; n++)
                {
                    var points = ScoreRules.PointsFor(severity, n, population);
                    Assert.InRange(points, Math.Max(1, before), ScoreRules.PointsFor(severity, n, null));
                    before = points;
                }
            }
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(3, 30)]
    [InlineData(9, 40)]
    public void Critical_findings_only_count_whatever_the_size(int findings, int points) =>
        Assert.Equal(points, ScoreRules.PointsFor(Severity.Error, findings, 100_000));

    [Theory] // the table of docs/fases/fase-9.md: 10% in five rules and 50% of the visible keys
    [InlineData(10, 10, 94)]
    [InlineData(100, 20, 89)]
    [InlineData(1000, 50, 89)]
    public void Same_problems_in_a_larger_model_give_a_similar_score(int measures, int relationships, int expected)
    {
        var tenth = measures / 10;
        var run = Run(false, new[]
        {
            F("DAX003", tenth), F("DAX005", tenth), F("DAX004", tenth), F("DOC002", tenth), F("MOD001", relationships / 10), F("MOD010", relationships / 2),
        }.SelectMany(f => f)) with
        {
            Populations = new Dictionary<string, int>
            {
                ["DAX003"] = measures, ["DAX005"] = measures, ["DAX004"] = measures, ["DOC002"] = measures, ["MOD001"] = relationships, ["MOD010"] = relationships,
            },
        };
        Assert.Equal(expected, ScoreCalculator.Calculate(run, WithMeasures, null).Overall);
    }

    [Theory] // the user's own model, as it is and 10 or 50 times larger
    [InlineData(1, 97)]
    [InlineData(10, 95)]
    [InlineData(50, 95)]
    public void Real_model_keeps_its_score(int times, int expected)
    {
        var run = Run(false, [.. F("DOC002", 4 * times), .. F("MOD007", times), .. F("MOD010", times)]) with
        {
            Populations = new Dictionary<string, int> { ["DOC002"] = 8 * times, ["MOD007"] = 3 * times, ["MOD010"] = 3 * times },
        };
        var score = ScoreCalculator.Calculate(run, WithMeasures, null);
        Assert.Equal(expected, score.Overall);
        Assert.Equal(0.5, score.Reasons.Single(r => r.RuleId == "DOC002").Share);
        foreach (var c in score.Categories.Where(c => c.Score is not null)) Assert.Equal(100 - c.Score!.Value, c.Deductions.Sum(d => d.Points));
    }

    [Fact]
    public void Ignored_findings_stay_in_the_population()
    {
        var all = F("DOC002", 100, ObjectTypes.Measure);
        var run = Run(false, all.Take(25)) with { Populations = new Dictionary<string, int> { ["DOC002"] = 100 } };
        Assert.Equal(10, ScoreCalculator.Calculate(run, WithMeasures, null).Reasons.Single().Points); // 20 × √0.25
    }

    [Fact]
    public void A_whole_model_finding_of_any_severity_takes_its_cap()
    {
        var score = ScoreCalculator.Calculate(Run(false, [WholeModel("MOD007")]), WithMeasures, null);

        Assert.Equal(95, score.Cat(Categories.Model).Score); // Info cap 5
    }

    [Theory]
    [InlineData(0, 62, 100, 6, 50)]     // exactly 49.5: half away from zero gives 50; double gave 49
    [InlineData(67, 96, 97, 99, 90)]    // exactly 89.5: Excellent, not Good
    [InlineData(100, 100, 100, 10, 87)] // 86.5 → 87
    [InlineData(55, 59, 69, 75, 63)]
    public void Weighted_average_rounds_half_away_from_zero(int usage, int dax, int model, int doc, int expected) =>
        Assert.Equal(expected, ScoreCalculator.WeightedAverage([(0.25, usage), (0.30, dax), (0.30, model), (0.15, doc)]));

    [Fact]
    public void Missing_descriptions_deduct_from_documentation()
    {
        // The test project: 1 of 8 measures, 4 tables and 9 columns without description.
        int Doc(int measures, int tables, int columnsEach)
        {
            var model = new ModelSnapshot
            {
                DatabaseName = "db", DatabaseId = "id",
                Tables =
                [
                    new() { Name = "medidas", Measures = Enumerable.Range(1, 8).Select(i => M.Measure($"m{i}", "1", description: i <= measures ? null : "d")).ToList() },
                    .. Enumerable.Range(1, tables).Select(t => new TableSnapshot
                    {
                        Name = $"t{t}",
                        Columns = Enumerable.Range(1, columnsEach).Select(c => M.Col($"t{t}", $"c{c}", "String", description: null)).ToList(),
                    }),
                ],
            };
            return ScoreCalculator.Calculate(RuleEngine.Run(new RuleContext(model)), model, null).Cat(Categories.Documentation).Score!.Value;
        }

        Assert.Equal(100 - 3 - 12 - 5, Doc(measures: 1, tables: 4, columnsEach: 2));
        Assert.Equal(100 - 20 - 20 - 5, Doc(measures: 8, tables: 40, columnsEach: 30)); // never more, however large the model
    }

    [Fact]
    public void Improvements_never_deduct()
    {
        var score = ScoreCalculator.Calculate(
            Run(false, [.. F("DAX002", 50, ObjectTypes.Measure), .. F("DOC003", 50, ObjectTypes.Table)]), WithMeasures, null);

        Assert.Equal(100, score.Overall);
        Assert.Empty(score.Reasons);
    }

    [Fact]
    public void Findings_of_a_rule_that_failed_do_not_count()
    {
        // The engine keeps no findings of a failed rule; even if a run had some, the score must not use them.
        var score = ScoreCalculator.Calculate(
            Run(false, F("DAX003", 5), [new RuleFailure("DAX003", "falhou")]), WithMeasures, null);

        Assert.Equal(100, score.Cat(Categories.Dax).Score);
        Assert.Equal(CategoryStatus.Partial, score.Cat(Categories.Dax).Status);
    }

    [Fact]
    public void Usage_is_not_evaluated_when_no_visual_uses_a_field()
    {
        // Text boxes and images only: visuals, but nothing that could show a column or measure as used.
        var textOnly = new UsageAnalysis([new ReportUsage("x.pbix", ReportFormat.PbixLegacy, new DateTime(2026, 12, 1), []) { PageCount = 1, VisualCount = 5 }], [], [], []);
        var score = ScoreCalculator.Calculate(Run(true, F("USO001", 80)), WithMeasures, textOnly);

        Assert.Equal(CategoryStatus.NotEvaluated, score.Cat(Categories.Usage).Status);
        Assert.False(ScoreCalculator.CanEvaluate(Categories.Usage, WithMeasures, textOnly));
        Assert.True(ScoreCalculator.CanEvaluate(Categories.Usage, WithMeasures, Usage(visuals: 5)));
    }

    [Fact]
    public void Usage_is_not_evaluated_when_the_report_has_no_visuals()
    {
        // A model-only file: every column looks unused, but that says nothing about this model.
        var score = ScoreCalculator.Calculate(Run(true, F("USO001", 80)), WithMeasures, Usage(visuals: 0));

        Assert.Equal(CategoryStatus.NotEvaluated, score.Cat(Categories.Usage).Status);
        Assert.Equal(100, score.Overall);
        Assert.DoesNotContain(score.Reasons, r => r.Category == Categories.Usage);
    }

    [Fact]
    public void Dax_is_not_evaluated_without_measures_or_calculations()
    {
        var score = ScoreCalculator.Calculate(Run(false, F("DOC002", 2)), M.Model(), null);

        Assert.Equal(CategoryStatus.NotEvaluated, score.Cat(Categories.Dax).Status);
        Assert.Equal(94, score.Cat(Categories.Documentation).Score);
        Assert.Equal(98, score.Overall); // (0.30·100 + 0.15·94) / 0.45 = 98
    }

    [Fact]
    public void Dax_is_evaluated_with_only_a_calculated_table()
    {
        var model = M.Model(extraTables: [new TableSnapshot { Name = "calc", Kind = TableKind.Calculated, Expression = "{1}" }]);

        Assert.True(ScoreCalculator.CanEvaluate(Categories.Dax, model, null));
    }

    [Fact]
    public void A_failed_rule_marks_its_category_as_partial()
    {
        var score = ScoreCalculator.Calculate(Run(false, [], [new RuleFailure("DAX003", "falhou")]), WithMeasures, null);

        Assert.Equal(CategoryStatus.Partial, score.Cat(Categories.Dax).Status);
        Assert.Equal(100, score.Cat(Categories.Dax).Score);
        Assert.Equal(CategoryStatus.Evaluated, score.Cat(Categories.Model).Status);
    }

    [Fact]
    public void A_failed_rule_in_a_category_with_nothing_to_evaluate_stays_not_evaluated()
    {
        var score = ScoreCalculator.Calculate(Run(false, [], [new RuleFailure("DAX003", "falhou")]), M.Model(), null);

        Assert.Equal(CategoryStatus.NotEvaluated, score.Cat(Categories.Dax).Status);
    }

    [Fact]
    public void A_category_whose_rules_all_failed_is_not_evaluated()
    {
        var daxRules = RuleCatalog.All.Where(r => r.Info.Category == Categories.Dax).Select(r => new RuleFailure(r.Info.Id, "falhou")).ToList();

        var score = ScoreCalculator.Calculate(Run(false, [], daxRules), WithMeasures, null);

        Assert.Equal(CategoryStatus.NotEvaluated, score.Cat(Categories.Dax).Status);
        Assert.Null(score.Cat(Categories.Dax).Score);
    }

    [Fact]
    public void A_category_never_loses_more_than_100_and_the_reasons_add_up()
    {
        // 40 + 20 + 20 + 20 + 5 + 5 = 110 points of DAX deductions.
        var findings = new[]
        {
            F("DAX008", 4, ObjectTypes.Measure), F("DAX003", 7), F("DAX001", 7), F("DAX005", 7, ObjectTypes.Measure),
            F("DAX004", 5), F("DAX007", 5),
        }.SelectMany(f => f);

        var score = ScoreCalculator.Calculate(Run(false, findings), WithMeasures, null);

        Assert.Equal(0, score.Cat(Categories.Dax).Score);
        Assert.Equal(100, score.Cat(Categories.Dax).Deductions.Sum(d => d.Points));
        Assert.Equal(100, score.Reasons.Where(r => r.Category == Categories.Dax).Sum(r => r.Points));
    }

    [Fact]
    public void A_partly_trimmed_deduction_keeps_the_rest_and_is_no_longer_at_its_cap()
    {
        // 40 + 20 + 20 + 18 = 98, so the first Info rule at its cap of 5 keeps only 2 and the next one nothing.
        var findings = new[]
        {
            F("DAX008", 4, ObjectTypes.Measure), F("DAX003", 7), F("DAX001", 7), F("DAX005", 6, ObjectTypes.Measure),
            F("DAX004", 5), F("DAX007", 5),
        }.SelectMany(f => f);

        var dax = ScoreCalculator.Calculate(Run(false, findings), WithMeasures, null).Cat(Categories.Dax);

        Assert.Equal(0, dax.Score);
        var trimmed = dax.Deductions.Last();
        Assert.Equal(("DAX004", 2, false), (trimmed.RuleId, trimmed.Points, trimmed.Capped));
        Assert.DoesNotContain(dax.Deductions, d => d.RuleId == "DAX007");
    }

    [Fact]
    public void The_cap_ignores_critical_findings_that_do_not_count()
    {
        // Findings of a failed rule never deduct, so they cannot hold the score either.
        var score = ScoreCalculator.Calculate(
            Run(false, F("DAX008", 1, ObjectTypes.Measure), [new RuleFailure("DAX008", "falhou")]), WithMeasures, null);

        Assert.Equal(100, score.Overall);
        Assert.False(score.CappedByError);
    }

    [Fact]
    public void Dax_is_evaluated_with_only_a_calculated_column_or_a_calculation_item()
    {
        var column = M.Model(extraVendas: [M.Col("vendas", "margem") with { Kind = ColumnKind.Calculated, Expression = "1" }]);
        var item = M.Model(extraTables: [new TableSnapshot
        {
            Name = "calc", Kind = TableKind.Query,
            CalculationItems = [new CalculationItemSnapshot { Table = "calc", Name = "YTD", Expression = "SELECTEDMEASURE ()" }],
        }]);

        Assert.True(ScoreCalculator.CanEvaluate(Categories.Dax, column, null));
        Assert.True(ScoreCalculator.CanEvaluate(Categories.Dax, item, null));
    }

    [Fact]
    public void An_empty_model_has_no_score()
    {
        var score = ScoreCalculator.Calculate(Run(false, []), new ModelSnapshot { DatabaseName = "db", DatabaseId = "id" }, null);

        Assert.Null(score.Overall);
        Assert.Null(score.Band);
        Assert.All(score.Categories, c => Assert.Equal(CategoryStatus.NotEvaluated, c.Status));
    }

    [Theory]
    [InlineData(100, ScoreBand.Excellent)]
    [InlineData(90, ScoreBand.Excellent)]
    [InlineData(89, ScoreBand.Good)]
    [InlineData(75, ScoreBand.Good)]
    [InlineData(74, ScoreBand.NeedsAttention)]
    [InlineData(50, ScoreBand.NeedsAttention)]
    [InlineData(49, ScoreBand.Insufficient)]
    [InlineData(0, ScoreBand.Insufficient)]
    public void Band_limits(int score, ScoreBand band) => Assert.Equal(band, ScoreRules.BandOf(score));

    [Fact]
    public void Unused_measure_is_now_a_suggestion() => Assert.Equal(Severity.Info, Info("USO002").Severity);
}

public class RuleEngineFailureTests
{
    private sealed class FailsHalfway : Rule
    {
        public override RuleInfo Info { get; } = new("X001", Categories.Dax, Severity.Warning, "x", "xs", "ok", "why", "fix");

        public override IEnumerable<Finding> Evaluate(RuleContext context)
        {
            yield return Hit(null, "primeiro");
            throw new InvalidOperationException("quebrou");
        }
    }

    [Fact]
    public void A_rule_that_throws_halfway_leaves_no_findings()
    {
        var run = RuleEngine.Run(new RuleContext(M.Model()), [new FailsHalfway()]);

        Assert.Empty(run.Findings);
        Assert.Equal("X001", Assert.Single(run.Failures).RuleId);
    }
}
