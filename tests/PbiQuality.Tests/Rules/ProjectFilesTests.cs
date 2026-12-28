using System.Text.Json;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Core.Model;
using PbiQuality.Html;

namespace PbiQuality.Tests.Rules;

/// <summary>A model read from project files knows less: what is not known is neither a problem nor a good point.</summary>
public class ProjectFilesTests
{
    private static ModelSnapshot FromFiles(ModelSnapshot model) => model with { Source = ModelSource.ProjectFiles };

    private static RuleRun Run(ModelSnapshot model) => RuleEngine.Run(new RuleContext(model));

    private static MeasureSnapshot Untyped(string name, string dax, string? format = "#,0") => M.Measure(name, dax, format, type: "Unknown");

    private static QualityReport Report(ModelSnapshot model) =>
        QualityReportBuilder.Build(model, null, Run(model), 0, new ReportMetadata("Vendas", new DateTime(2026, 12, 28), "1"));

    [Fact]
    public void An_old_snapshot_came_from_the_desktop()
    {
        var old = JsonSerializer.Deserialize<ModelSnapshot>("""{ "DatabaseName": "a", "DatabaseId": "b" }""")!;
        Assert.Equal(ModelSource.Desktop, old.Source);
    }

    [Fact]
    public void Errors_and_formats_of_measures_are_neither_accused_nor_praised()
    {
        var model = M.Model([Untyped("Nome", "\"a\"", format: null)], extraVendas: [M.Col("vendas", "x", "Double") with { Kind = ColumnKind.Calculated }]);

        Assert.Contains(Run(model).Findings, f => f.RuleId == "DOC002"); // what would be accused without knowing the source
        var run = Run(FromFiles(model));
        Assert.DoesNotContain(run.Findings, f => f.RuleId is "DOC002" or "DAX008");
        Assert.DoesNotContain(run.Evaluated, r => r.Id is "DOC002" or "DAX008");
        Assert.Equal(["DAX008", "DOC002", "MOD011"],
            run.NotEvaluated.Where(n => n.Reason == NotEvaluatedReason.NeedsDesktop).Select(n => n.Rule.Id).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Nenhuma medida com erro", Report(FromFiles(model)).GoodPoints);
        Assert.Contains("Nenhuma medida com erro", Report(model).GoodPoints);
    }

    [Fact]
    public void Every_rule_that_did_not_run_says_why()
    {
        var run = Run(M.Model());
        Assert.Equal(RuleCatalog.All.Count, run.Evaluated.Count + run.NotEvaluated.Count);
        Assert.Contains(run.NotEvaluated, n => n is { Rule.Id: "USO001", Reason: NotEvaluatedReason.NoReport });
        Assert.DoesNotContain(run.NotEvaluated, n => n.Reason == NotEvaluatedReason.NeedsDesktop);
        Assert.Empty(run.PartlyEvaluated);
    }

    [Fact]
    public void Only_the_missing_desktop_makes_a_category_partial()
    {
        CategoryStatus Status(ModelSnapshot m, string category) =>
            ScoreCalculator.Calculate(Run(m), m, null).Categories.Single(c => c.Category == category).Status;

        var model = M.Model([Untyped("a", "1", format: null)]);
        Assert.Equal(CategoryStatus.Evaluated, Status(model, Categories.Dax)); // no report and no sizes
        Assert.Equal(CategoryStatus.Evaluated, Status(model, Categories.Model));
        Assert.Equal(CategoryStatus.Partial, Status(FromFiles(model), Categories.Dax));
        Assert.Equal(CategoryStatus.Partial, Status(FromFiles(model), Categories.Documentation));
        Assert.Equal(CategoryStatus.Evaluated, Status(FromFiles(model), Categories.Model)); // MOD011 never takes points
        var untyped = FromFiles(M.Model(extraVendas: [M.Col("vendas", "ano", "Unknown")]));
        Assert.Equal(CategoryStatus.Partial, Status(untyped, Categories.Model));
    }

    [Fact]
    public void Columns_without_a_type_are_counted_and_the_rules_that_need_it_are_not_praised()
    {
        var hiddenNumber = M.Col("vendas", "ano", "Int64", hidden: true);
        var typed = FromFiles(M.Model(extraVendas: [hiddenNumber]));
        Assert.Contains("Nenhuma coluna de código é somada por padrão", Report(typed).GoodPoints);
        Assert.Empty(Run(typed).PartlyEvaluated);

        var model = FromFiles(M.Model(extraVendas: [hiddenNumber, M.Col("vendas", "mês", "Unknown")]));
        var run = Run(model);
        Assert.Equal(1, run.UntypedColumns);
        Assert.Equal(["MOD003", "MOD004", "MOD007", "MOD008"], run.PartlyEvaluated.Select(r => r.Id).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Nenhuma coluna de código é somada por padrão", Report(model).GoodPoints);
        Assert.Contains("1 coluna sem tipo", WithoutDesktop.From(run, model)!.Short);
    }

    [Fact]
    public void A_rule_that_ran_in_part_still_accuses_what_it_knows()
    {
        var run = Run(FromFiles(M.Model(extraVendas: [M.Col("vendas", "ano", "Int64"), M.Col("vendas", "mês", "Unknown")])));
        Assert.Equal("ano", Assert.Single(run.Findings, f => f.RuleId == "MOD004").Target!.Name);
    }

    [Theory]
    [InlineData("Unknown", ModelSource.ProjectFiles, false)] // CALENDAR ( … ): the files do not say it is a date
    [InlineData("Unknown", ModelSource.Desktop, true)]
    [InlineData("Int64", ModelSource.ProjectFiles, true)]
    [InlineData("DateTime", ModelSource.ProjectFiles, false)]
    public void MOD008_does_not_accuse_a_calendar_of_unknown_type(string type, ModelSource source, bool fires)
    {
        var calendar = new TableSnapshot { Name = "Calendário", Kind = TableKind.Calculated, Columns = [M.Col("Calendário", "Date", type)] };
        var model = M.Model([Untyped("ano", "TOTALYTD ( [x], 'Calendário'[Date] )")],
            [M.Rel(), M.Rel("vendas", "id produto", "Calendário", "Date")], extraTables: [calendar]) with { Source = source };

        Assert.Equal(fires, Run(model).Findings.Any(f => f.RuleId == "MOD008"));
    }

    [Fact]
    public void MOD003_knows_by_the_hidden_tables_that_there_is_a_date_column()
    {
        var hidden = new TableSnapshot { Name = "LocalDateTable_1", Kind = TableKind.AutoDate };
        var calendar = new TableSnapshot { Name = "c", Columns = [M.Col("c", "Date", "Unknown")] };
        var model = new ModelSnapshot { DatabaseName = "a", DatabaseId = "b", AutoDateTimeEnabled = true, Tables = [calendar, hidden], Source = ModelSource.ProjectFiles };

        Assert.Contains(Run(model).Findings, f => f.RuleId == "MOD003");
        Assert.DoesNotContain(Run(model with { Tables = [calendar] }).Findings, f => f.RuleId == "MOD003");
    }

    [Fact]
    public void Counting_a_column_of_unknown_type_suggests_what_works_for_any()
    {
        var model = M.Model([Untyped("n", "COUNTX ( vendas, vendas[ok] )")], extraVendas: [M.Col("vendas", "ok", "Unknown")]);
        string Detail(ModelSnapshot m) => Run(m).Findings.First(f => f.Detail.Contains("COUNTX", StringComparison.Ordinal)).Detail;
        Assert.Contains("COUNTA (", Detail(FromFiles(model)));
        Assert.Contains("COUNT (", Detail(model));
    }

    [Fact]
    public void A_model_with_nothing_for_the_desktop_to_say_hides_nothing()
    {
        var model = FromFiles(M.Model());
        Assert.DoesNotContain(Run(model).NotEvaluated, n => n.Reason == NotEvaluatedReason.NeedsDesktop);
        Assert.DoesNotContain(ScoreCalculator.Calculate(Run(model), model, null).Categories, c => c.Status == CategoryStatus.Partial);
        var html = HtmlReportWriter.Write(Report(model));
        Assert.Contains(WithoutDesktop.ReadFrom, html);
        Assert.DoesNotContain("sem-desktop", html);

        var formatted = Run(FromFiles(M.Model([Untyped("a", "1")])));
        Assert.Equal("DAX008", Assert.Single(formatted.NotEvaluated, n => n.Reason == NotEvaluatedReason.NeedsDesktop).Rule.Id);
    }

    [Fact]
    public void The_rules_in_the_html_add_up_to_the_ones_evaluated()
    {
        var model = FromFiles(M.Model([Untyped("a", "1", format: null)], extraVendas: [M.Col("vendas", "margem", "Unknown"), M.Col("vendas", "ano", "Int64")]));
        var report = Report(model);

        Assert.Equal(3, report.RulesPartlyClean); // MOD004 accuses "ano"
        Assert.Equal(report.RulesEvaluated, report.Problems.Count + report.Improvements.Count + report.GoodPoints.Count
            + report.RulesNotApplicable + report.RulesOnlyIgnored + report.RulesPartlyClean);
        Assert.Contains("3 regras não acharam nada, mas só olharam parte das colunas: não contam como ponto bom.", HtmlReportWriter.Write(report));
    }

    [Fact]
    public void A_rule_that_failed_points_at_both_sections()
    {
        var model = FromFiles(M.Model([Untyped("a", "1", format: null)]));
        var run = Run(model) with { Failures = [new RuleFailure("DAX001", "x")] };
        var html = HtmlReportWriter.Write(QualityReportBuilder.Build(model, null, run, 0, new ReportMetadata("a", default, "1")));
        Assert.Contains("&quot; e Observações).", html);
    }

    [Fact]
    public void The_html_says_where_the_model_was_read_and_what_was_left_out()
    {
        var model = M.Model([Untyped("a", "1", format: null)], extraVendas: [M.Col("vendas", "margem", "Unknown")]);
        var html = HtmlReportWriter.Write(Report(FromFiles(model)));

        Assert.Contains(WithoutDesktop.ReadFrom, html);
        Assert.Contains("href=\"#sem-desktop\"", html);
        Assert.Contains("id=\"sem-desktop\"", html);
        Assert.Contains("Erros nas medidas (DAX008): os arquivos não dizem se uma medida dá erro.", html);
        Assert.Contains("1 coluna sem tipo nos arquivos, em geral calculada: as regras que dependem de saber se a coluna é número ou data "
            + "(MOD003, MOD004, MOD007, MOD008) não olharam para ela.", html);
        Assert.Contains($"(veja &quot;{WithoutDesktop.Heading}&quot;).", html);
        Assert.DoesNotContain("sem-desktop", HtmlReportWriter.Write(Report(model)));
        Assert.Null(Report(model).WithoutDesktop);
    }
}
