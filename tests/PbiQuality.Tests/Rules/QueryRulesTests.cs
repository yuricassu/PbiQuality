using PbiQuality.Analysis.History;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Html;
using PbiQuality.PowerQuery;

namespace PbiQuality.Tests.Rules;

/// <summary>What each form of M gives is in QuerySetReaderTests; here, what the rules, the score and the decisions do with it.</summary>
public class QueryRulesTests
{
    private const string Meta = " meta [IsParameterQuery=true]";
    private const string Secret = "let Fonte = Odbc.DataSource(\"pwd=S3gredo\") in Fonte";

    private static ModelSnapshot Model(params QueryText[] queries) => M.Model() with { Queries = QuerySetReader.Read(queries) };
    private static QueryText Loaded(string name, string m, string? tag = null) => new(name, m) { IsLoaded = true, LineageTag = tag };
    private static RuleRun Run(ModelSnapshot model) => RuleEngine.Run(new RuleContext(model));
    private static IEnumerable<(string, string, string)> Found(ModelSnapshot model) =>
        Run(model).Findings.Where(f => f.RuleId.StartsWith("PQ", StringComparison.Ordinal)).Select(f => (f.RuleId, f.Target!.Name, f.Detail));

    [Fact]
    public void Each_rule_says_the_query_and_the_step()
    {
        var model = Model(
            Loaded("a", Secret), new("SenhaApi", "\"S3gredo\"" + Meta),
            Loaded("b", "let Fonte = Web.Contents(\"https://a/\" & x[id]) in Fonte"),
            Loaded("c", "let #\"C:\\dados\\_a\" = File.Contents(\"C:\\dados\\a.csv\") in 1"),
            new("Pasta", "\"C:\\dados\"" + Meta), Loaded("d", "File.Contents(Pasta)"),
            new("sobra", "let x = 1 in x"));

        Assert.Equal([
            ("PQ001", "a", "num texto de conexão na etapa \"Fonte\""),
            ("PQ001", "SenhaApi", "no valor do parâmetro"),
            ("PQ002", "b", "na etapa \"Fonte\""),
            ("PQ003", "c", "caminho escrito na etapa 1"),
            ("PQ004", "Pasta", "usado para ler arquivos"),
            ("PQ005", "sobra", "nenhuma consulta usa"),
        ], Found(model).Order());
    }

    [Theory]
    [InlineData("$3nh4Forte!", true)]
    [InlineData("@p", false)]
    public void A_password_that_starts_with_a_sign_is_found(string value, bool isFound) =>
        Assert.Equal(isFound, Found(Model(Loaded("a", $"let Fonte = Odbc.DataSource(\"dsn=x;pwd={value}\") in Fonte"))).Any(f => f.Item1 == "PQ001"));

    [Fact]
    public void A_clean_model_has_no_finding_and_is_praised_only_for_what_it_has()
    {
        var model = Model(Loaded("a", "let Fonte = Sql.Database(Servidor, \"b\") in Fonte"), new("Servidor", "\"s\"" + Meta));
        Assert.Empty(Found(model));
        var good = QualityReportBuilder.SplitOk(Run(model), model, null).Good.Select(r => r.Id).Where(id => id.StartsWith("PQ", StringComparison.Ordinal));
        Assert.Equal(["PQ001", "PQ004"], good);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("sobra", false)]
    [InlineData("Record.Field(#shared, \"x\")", false)]
    [InlineData("let a = (", false)]
    public void A_query_is_unused_only_when_every_use_can_be_seen(string other, bool unused) =>
        Assert.Equal(unused, Found(Model(Loaded("a", other), new("sobra", "1"))).Any(f => f.Item1 == "PQ005"));

    [Fact]
    public void Parameters_functions_and_the_source_of_direct_lake_are_not_leftovers() =>
        Assert.Empty(Found(Model(new("p", "1" + Meta), new("f", "(x) => x"), new("g", "h[i]") { IsKnownFunction = true }, new("Lago", "1") { IsUsedByTables = true })));

    [Fact]
    public void A_query_that_cannot_be_read_is_neither_accused_nor_praised()
    {
        var model = Model(Loaded("a", "let a = \"S3gredo"), Loaded("b", "1"));
        var run = Run(model);
        Assert.Equal(1, run.UnreadableQueries);
        Assert.DoesNotContain(QualityReportBuilder.SplitOk(run, model, null).Good, r => r.Id.StartsWith("PQ", StringComparison.Ordinal));
        Assert.Equal(CategoryStatus.Partial, ScoreCalculator.Calculate(run, model, null).Categories.Single(c => c.Category == Categories.Model).Status);

        var html = Html(model);
        Assert.Contains("1 consulta do Power Query não pôde ser lida: os problemas dela não foram verificados.", html);
        Assert.Contains("(veja Observações)", html);
    }

    [Fact]
    public void Without_the_queries_the_rules_do_not_run()
    {
        var run = Run(M.Model());
        Assert.Equal(["PQ001", "PQ002", "PQ003", "PQ004", "PQ005"], run.NotEvaluated.Where(n => n.Reason == NotEvaluatedReason.NoQueries).Select(n => n.Rule.Id));
    }

    [Fact]
    public void Only_a_model_with_a_problem_loses_points()
    {
        int Score(ModelSnapshot m) => ScoreCalculator.Calculate(Run(m), m, null).Categories.Single(c => c.Category == Categories.Model).Score!.Value;
        Assert.Equal(Score(M.Model()), Score(Model(Loaded("a", "1"), new("sobra", "1")))); // an improvement takes nothing
        Assert.True(Score(Model(Loaded("a", Secret))) < Score(M.Model()));
    }

    private static string Html(ModelSnapshot model, IReadOnlyList<IgnoredFinding>? ignored = null)
    {
        var context = new RuleContext(model);
        return HtmlReportWriter.Write(QualityEvaluation.Of(context, ignored ?? [], new ReportMetadata("Vendas", new DateTime(2026, 12, 28), "2")).Report);
    }

    [Fact]
    public void The_html_has_the_queries_by_name_and_source()
    {
        var html = Html(Model(Loaded("Minha consulta", Secret), Loaded("b", "Csv.Document(File.Contents(\"x\"))"), Loaded("c", "Csv.Document(1)")));
        Assert.Contains("Minha consulta", html);
        Assert.Contains("Origem das consultas: CSV ou texto (2), ODBC (1).", html);
    }

    private static IReadOnlyList<IgnoredFinding> Ignore(ModelSnapshot model)
    {
        var context = new RuleContext(model);
        return IgnoreFilter.Create(RuleEngine.Run(context).Findings.Where(f => f.RuleId.StartsWith("PQ", StringComparison.Ordinal)), context, "motivo", new DateTime(2026, 12, 28));
    }

    private static RuleRun Filter(ModelSnapshot model, IReadOnlyList<IgnoredFinding> ignored)
    {
        var context = new RuleContext(model);
        return IgnoreFilter.Apply(RuleEngine.Run(context), context, ignored);
    }

    [Theory]
    [InlineData("a", "Odbc.DataSource(\"pwd=0utra\")", "Fonte", true)]   // another password: still written there
    [InlineData("renomeada", "Odbc.DataSource(\"pwd=S3gredo\")", "Fonte", true)]
    [InlineData("a", "Odbc.DataSource(\"pwd=S3gredo\")", "Outra", false)] // another step
    [InlineData("a", "OleDb.DataSource(\"pwd=S3gredo\")", "Fonte", false)] // another source
    public void A_decision_holds_until_the_step_or_the_source_changes(string name, string source, string step, bool holds)
    {
        var ignored = Ignore(Model(Loaded("a", Secret, "t-1")));
        var run = Filter(Model(Loaded(name, $"let {step} = {source} in {step}", "t-1")), ignored);
        Assert.Equal(holds ? (1, 0) : (0, 1), (run.Ignored.Count, run.Reopened.Count));
    }

    [Fact]
    public void A_query_that_cannot_be_read_now_did_not_lose_its_problem()
    {
        var before = Model(Loaded("a", Secret, "t-1"));
        var broken = Model(Loaded("a", "let a = (", "t-1"));
        Assert.Empty(Filter(broken, Ignore(before)).NoLongerFound);
        Assert.Single(Filter(Model(Loaded("a", "1", "t-1")), Ignore(before)).NoLongerFound);

        Assert.Empty(Compare(before, broken).Resolved);
        Assert.Equal(ScoreGap.OtherRules, Compare(before, broken).Gap); // the points of that problem are unknown, not gained
        Assert.Equal("PQ001", Assert.Single(Compare(before, Model(Loaded("a", "1", "t-1"))).Resolved).RuleId);
        Assert.Equal("PQ001", Assert.Single(Compare(before, Model(Loaded("b", "1", "t-2"))).Removed).RuleId);
    }

    [Fact]
    public void Passwords_that_an_older_version_did_not_look_for_are_not_new()
    {
        var plain = Model(Loaded("a", Secret, "t-1"));
        var described = Model(new QueryText("a", "1") { IsLoaded = true, LineageTag = "t-1", Description = "api_key=S3gredo" });
        ReadingComparison With(ModelSnapshot now)
        {
            var before = Read(plain);
            var after = Read(now);
            return ReadingComparer.Compare(before with { Rules = before.Rules.Select(r => r.Id == "PQ001" ? r with { Revision = 1 } : r).ToList() }, after, new RuleContext(now));
        }
        Assert.Equal(["PQ001"], With(plain).NotCompared); // nothing tells whether the older one had found it
        Assert.Equal("PQ001", Assert.Single(With(Model(Loaded("a", "1", "t-1"))).Resolved).RuleId);
        Assert.Equal(["PQ001"], With(described).NotCompared);
        Assert.Contains("na descrição da tabela ou da consulta", Assert.Single(Run(described).Findings, f => f.RuleId == "PQ001").ToString());
    }

    [Fact]
    public void An_old_parameter_that_is_only_a_text_counts_among_the_parameters()
    {
        var run = Run(Model(new("Pasta", "\"C:\\dados\""), Loaded("d", "File.Contents(Pasta)")));
        Assert.Contains(run.Findings, f => f.RuleId == "PQ004");
        Assert.Equal(1, run.Populations!["PQ004"]);
    }

    private static Reading Read(ModelSnapshot model)
    {
        var run = Run(model);
        return ReadingBuilder.Build(run, new RuleContext(model), "2", "s", new DateTime(2026, 12, 28));
    }

    private static ReadingComparison Compare(ModelSnapshot before, ModelSnapshot now) => ReadingComparer.Compare(Read(before), Read(now), new RuleContext(now));

    [Fact]
    public void Nothing_written_in_a_query_reaches_what_is_kept_or_sent()
    {
        const string canary = "CANARIO7";
        var model = Model(
            Loaded("a", $"let #\"C:\\{canary}\\x\" = File.Contents(\"C:\\{canary}\\a.xlsx\"), b = Odbc.DataSource(\"server={canary};pwd={canary}\"), c = Web.Contents(\"https://{canary}/\" & x[y]) in b // senha={canary}"),
            new("SenhaApi", $"\"{canary}\"" + Meta), new("Pasta", $"\"C:\\{canary}\"" + Meta), Loaded("b", "File.Contents(Pasta)"), Loaded("c", $"let a = \"{canary}"));
        var run = Run(model);
        Assert.Equal(5, run.Findings.Count(f => f.RuleId.StartsWith("PQ", StringComparison.Ordinal)));

        static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o);
        Assert.DoesNotContain(canary, Html(model) + Html(model, Ignore(model)) + Json(model) + Json(run.Findings) + Json(Ignore(model)) + Json(Read(model))
            + string.Concat(run.Findings) + model + string.Concat(model.Queries!));
    }
}
