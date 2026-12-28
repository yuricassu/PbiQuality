using System.IO;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Rules;

/// <summary>Small model: vendas (fact) → produto (dimension), measures in "medidas". Keys hidden, clean by default.</summary>
internal static class M
{
    public static ColumnSnapshot Col(string table, string name, string type = "Double", bool hidden = false, string summarize = "Default", bool key = false,
        string? description = "d") =>
        new() { Table = table, Name = name, DataType = type, IsHidden = hidden, SummarizeBy = summarize, IsKey = key, Description = description };

    public static MeasureSnapshot Measure(string name, string dax, string? format = "#,0", string? description = "d", bool hidden = false, string? type = "Double") =>
        new() { Table = "medidas", Name = name, Expression = dax, FormatString = format, Description = description, IsHidden = hidden, DataType = type };

    public static RelationshipSnapshot Rel(string fromTable = "vendas", string fromCol = "id produto", string toTable = "produto", string toCol = "id",
        string filter = "OneDirection", bool active = true, string toCard = "One") => new()
    {
        Name = $"{fromTable}-{toTable}-{fromCol}",
        FromTable = fromTable, FromColumn = fromCol, ToTable = toTable, ToColumn = toCol,
        FromCardinality = "Many", ToCardinality = toCard, CrossFilteringBehavior = filter, IsActive = active,
    };

    public static ModelSnapshot Model(
        IReadOnlyList<MeasureSnapshot>? measures = null,
        IReadOnlyList<RelationshipSnapshot>? relationships = null,
        IReadOnlyList<ColumnSnapshot>? extraVendas = null,
        IReadOnlyList<TableSnapshot>? extraTables = null,
        bool autoDate = false) => new()
    {
        DatabaseName = "db",
        DatabaseId = "id",
        AutoDateTimeEnabled = autoDate,
        Tables =
        [
            new()
            {
                Name = "vendas",
                Description = "d",
                Columns =
                [
                    Col("vendas", "valor", hidden: true), Col("vendas", "qtd", "Int64", hidden: true),
                    Col("vendas", "id produto", "Int64", hidden: true, summarize: "None"),
                    Col("vendas", "data", "DateTime", hidden: true, summarize: "None"),
                    .. extraVendas ?? [],
                ],
            },
            new() { Name = "produto", Description = "d", Columns = [Col("produto", "id", "Int64", hidden: true, summarize: "None"), Col("produto", "nome", "String", summarize: "None")] },
            new() { Name = "medidas", Measures = measures ?? [] },
            .. extraTables ?? [],
        ],
        Relationships = relationships ?? [Rel()],
    };

    /// <summary>Also checks, in every scenario, that the rule never points at more objects than it says it examines: the score divides one by the other.</summary>
    public static IReadOnlyList<Finding> Run(IRule rule, ModelSnapshot model, UsageAnalysis? usage = null)
    {
        var context = new RuleContext(model, usage);
        var findings = rule.Evaluate(context).ToList();
        if (rule.Info.Population != RulePopulation.Unspecified && findings.All(f => f.Target?.ObjectType != ObjectTypes.Model))
            Assert.True(findings.Count <= PopulationCounter.Count(rule.Info.Population, context), $"{rule.Info.Id}: more findings than objects examined");
        return findings;
    }

    public static IReadOnlyList<string> Names(IEnumerable<Finding> findings) => findings.Select(f => f.Target!.Name).ToList();
}

public class DaxRuleTests
{
    [Fact]
    public void DAX008_measure_with_error()
    {
        var bad = M.Measure("quebrada", "SUM ( x[y] )") with { ErrorMessage = "Coluna x[y] não existe" };
        var findings = M.Run(new MeasureWithError(), M.Model([M.Measure("ok", "1"), bad]));

        var f = Assert.Single(findings);
        Assert.Equal(("DAX008", Severity.Error, "quebrada"), (f.RuleId, f.Severity, f.Target!.Name));
        Assert.Equal("Coluna x[y] não existe", f.Detail);
    }

    [Fact]
    public void DAX003_iferror_fires_but_not_in_comments_or_strings()
    {
        var model = M.Model(
        [
            M.Measure("a", "IFERROR ( [b] / [c], 0 )"),
            M.Measure("b", "1 -- IFERROR ( x )\n & \"ISERROR(\""),
            M.Measure("c", "2"),
        ]);

        Assert.Equal(["a"], M.Names(M.Run(new IfErrorUsed(), model)));
    }

    [Fact]
    public void DAX003_reports_a_measure_once_even_with_several_hits()
    {
        var model = M.Model([M.Measure("a", "IFERROR ( 1, 0 ) + ISERROR ( 2 )") with { FormatStringExpression = "IFERROR ( \"0\", \"0\" )" }]);

        var f = Assert.Single(M.Run(new IfErrorUsed(), model));
        Assert.Equal("Usa IFERROR e ISERROR.", f.Detail);
    }

    [Fact]
    public void DAX004_unused_variable()
    {
        var model = M.Model(
        [
            M.Measure("a", "VAR _usada = 1 VAR _sobra = 2 RETURN _usada"),
            M.Measure("b", "VAR _x = 1 RETURN _x + 1"),
            M.Measure("c", "VAR _y = 1 RETURN \"_y\""), // only in a string: unused
        ]);

        var findings = M.Run(new UnusedVariable(), model);

        Assert.Equal(["a", "c"], M.Names(findings));
        Assert.Equal("Variável sem uso: _sobra.", findings[0].Detail);
    }

    [Fact]
    public void DAX005_column_without_table_and_measure_with_table()
    {
        var model = M.Model(
        [
            M.Measure("total", "SUM ( vendas[valor] )"),
            M.Measure("sem tabela", "SUMX ( vendas, [valor] )"),
            M.Measure("com tabela", "'medidas'[total] * 2"),
            M.Measure("virtual", "SUMX ( ADDCOLUMNS ( vendas, \"@x\", 1 ), [@x] )"), // virtual column: no finding
            M.Measure("certa", "[total] + SUM ( vendas[qtd] )"),
        ]);

        var findings = M.Run(new AmbiguousReference(), model);

        Assert.Equal(["sem tabela", "com tabela"], M.Names(findings));
        Assert.Equal("[valor] é coluna: escreva vendas[valor].", findings[0].Detail);
        Assert.Equal("medidas[total] é medida: escreva [total].", findings[1].Detail);
    }

    [Fact]
    public void DAX005_ignores_calculated_columns()
    {
        var model = M.Model(extraVendas: [M.Col("vendas", "margem", hidden: true) with { Expression = "[valor] * 0.1", Kind = ColumnKind.Calculated }]);

        Assert.Empty(M.Run(new AmbiguousReference(), model));
    }

    [Fact]
    public void DAX001_filter_over_whole_table_inside_calculate()
    {
        var model = M.Model(
        [
            M.Measure("v", "SUM ( vendas[valor] )"),
            M.Measure("ruim", "CALCULATE ( [v], FILTER ( vendas, vendas[qtd] > 1 ) )"),
            M.Measure("coluna", "CALCULATE ( [v], FILTER ( ALL ( vendas[qtd] ), vendas[qtd] > 1 ) )"),
            M.Measure("com medida", "CALCULATE ( [v], FILTER ( vendas, [v] > 1 ) )"),
            M.Measure("outra tabela", "CALCULATE ( [v], FILTER ( vendas, RELATED ( produto[nome] ) = \"a\" ) )"),
            M.Measure("fora", "SUMX ( FILTER ( vendas, vendas[qtd] > 1 ), vendas[valor] )"),
            M.Measure("comentario", "[v] -- CALCULATE ( [v], FILTER ( vendas, vendas[qtd] > 1 ) )"),
        ]);

        var f = Assert.Single(M.Run(new FilterWholeTable(), model));
        Assert.Equal("ruim", f.Target!.Name);
        Assert.Equal("FILTER ( vendas, … ) dentro de CALCULATE.", f.Detail);
    }

    [Fact]
    public void DAX001_ignores_unbalanced_expressions()
    {
        var model = M.Model([M.Measure("x", "CALCULATE ( [v], FILTER ( vendas, vendas[qtd] > 1 )")]);

        Assert.Empty(M.Run(new FilterWholeTable(), model));
    }
}

public class ModelRuleTests
{
    [Fact]
    public void MOD001_and_MOD002_relationships()
    {
        var model = M.Model(relationships: [M.Rel(filter: "BothDirections"), M.Rel(fromCol: "qtd", toCard: "Many")]);

        Assert.Single(M.Run(new BidirectionalRelationship(), model));
        var m2m = Assert.Single(M.Run(new ManyToManyRelationship(), model));
        Assert.Equal("vendas[qtd] → produto[id]", m2m.Target!.Name);
        Assert.Empty(M.Run(new BidirectionalRelationship(), M.Model()));
    }

    [Fact]
    public void MOD003_auto_date_is_one_model_finding()
    {
        var auto = new TableSnapshot { Name = "LocalDateTable_1", Kind = TableKind.AutoDate };
        var f = Assert.Single(M.Run(new AutoDateTime(), M.Model(extraTables: [auto], autoDate: true)));

        Assert.Equal(ObjectTypes.Model, f.Target!.ObjectType);
        Assert.Contains("1 tabela de data oculta", f.Detail);
        Assert.Empty(M.Run(new AutoDateTime(), M.Model()));
    }

    [Fact]
    public void MOD008_time_intelligence_needs_a_marked_date_table()
    {
        var ytd = M.Measure("ytd", "TOTALYTD ( [v], vendas[data] )");
        Assert.Single(M.Run(new TimeIntelligenceWithoutDateTable(), M.Model([ytd])));

        // Marked date table, a relationship on a date column, or no time intelligence: no finding.
        var datas = new TableSnapshot { Name = "Datas", DataCategory = "Time", Columns = [M.Col("Datas", "data", "DateTime")] };
        Assert.Empty(M.Run(new TimeIntelligenceWithoutDateTable(), M.Model([ytd], extraTables: [datas])));

        var unmarked = datas with { DataCategory = null };
        var byDate = M.Model([ytd], relationships: [M.Rel(fromCol: "data", toTable: "Datas", toCol: "data")], extraTables: [unmarked]);
        Assert.Empty(M.Run(new TimeIntelligenceWithoutDateTable(), byDate));

        Assert.Empty(M.Run(new TimeIntelligenceWithoutDateTable(), M.Model([M.Measure("x", "-- TOTALYTD ( )\n1")])));
    }

    [Fact]
    public void MOD009_inactive_relationship_without_userelationship()
    {
        var inactive = M.Rel(fromCol: "data", toTable: "produto", toCol: "id", active: false);

        Assert.Single(M.Run(new InactiveRelationshipNotUsed(), M.Model(relationships: [M.Rel(), inactive])));

        var activated = M.Model([M.Measure("x", "CALCULATE ( 1, USERELATIONSHIP ( vendas[data], produto[id] ) )")], [M.Rel(), inactive]);
        Assert.Empty(M.Run(new InactiveRelationshipNotUsed(), activated));
    }

    [Fact]
    public void MOD010_visible_foreign_key_only_on_many_side()
    {
        var model = M.Model() with
        {
            Tables = M.Model().Tables.Select(t => t with { Columns = t.Columns.Select(c => c with { IsHidden = false }).ToList() }).ToList(),
        };

        var f = Assert.Single(M.Run(new VisibleForeignKey(), model));
        Assert.Equal(("vendas", "id produto"), (f.Target!.Table, f.Target.Name));
    }

    [Fact]
    public void MOD004_keys_and_date_parts_summed_by_default()
    {
        var model = M.Model(
            extraVendas: [M.Col("vendas", "Ano", "Int64"), M.Col("vendas", "preço", "Double"), M.Col("vendas", "mes", "Int64", summarize: "None")],
            extraTables: [new TableSnapshot { Name = "cliente", Columns = [M.Col("cliente", "codigo", "Int64", key: true)] }]);

        Assert.Equal(["Ano", "codigo"], M.Names(M.Run(new KeyColumnSummarized(), model)).Order());
    }

    [Fact]
    public void MOD007_visible_numeric_column_already_aggregated_by_a_measure()
    {
        var model = M.Model(
            [M.Measure("soma", "SUM ( vendas[preço] )")],
            extraVendas: [M.Col("vendas", "preço"), M.Col("vendas", "custo")]);

        var f = Assert.Single(M.Run(new ColumnWithMeasureVisible(), model));
        Assert.Equal("preço", f.Target!.Name);
        Assert.Equal("Usada em [soma].", f.Detail);
    }

    [Fact]
    public void MOD004_and_MOD007_do_not_apply_when_implicit_measures_are_discouraged()
    {
        var model = M.Model([M.Measure("soma", "SUM ( vendas[preço] )")], extraVendas: [M.Col("vendas", "Ano", "Int64"), M.Col("vendas", "preço")]);
        static (int, int, int, int) Of(ModelSnapshot m)
        {
            var run = RuleEngine.Run(new RuleContext(m));
            return (run.Findings.Count(f => f.RuleId == "MOD004"), run.Findings.Count(f => f.RuleId == "MOD007"),
                run.Populations!["MOD004"], run.Populations["MOD007"]);
        }

        var before = Of(model);
        Assert.Equal((1, 1), (before.Item1, before.Item2));
        Assert.Equal((0, 0, 0, 0), Of(model with { DiscourageImplicitMeasures = true }));
    }
}

public class DocAndUsageRuleTests
{
    [Fact]
    public void DOC002_visible_measure_without_format_except_text_and_dynamic()
    {
        var model = M.Model(
        [
            M.Measure("sem", "1", format: null),
            M.Measure("texto", "\"a\"", format: null, type: "String"),
            M.Measure("dinamico", "1", format: null) with { FormatStringExpression = "\"0%\"" },
            M.Measure("oculta", "1", format: null, hidden: true),
            M.Measure("com", "1"),
        ]);

        Assert.Equal(["sem"], M.Names(M.Run(new MeasureWithoutFormat(), model)));
    }

    [Theory]
    [InlineData("Double", true)]
    [InlineData("DateTime", true)]
    [InlineData("Variant", true)] // pending, but never gets a suggestion
    [InlineData(null, true)]
    [InlineData("String", false)]
    [InlineData("Boolean", false)]
    public void DOC002_type_decides_whether_a_format_is_needed(string? type, bool pending)
    {
        var m = M.Measure("m", "1", format: null, type: type);
        Assert.Equal(pending, MeasureWithoutFormat.IsPending(m));
        Assert.Equal(pending, MeasureWithoutFormat.IsPending(m with { ErrorMessage = "x" }));
    }

    [Fact]
    public void DOC001_visible_measure_without_description()
    {
        var f = Assert.Single(M.Run(new MeasureWithoutDescription(), M.Model([M.Measure("a", "1", description: null), M.Measure("b", "1"), M.Measure("c", "1", description: null, hidden: true)])));

        Assert.Equal(("a", FindingKind.Problem, Severity.Warning), (f.Target!.Name, f.Kind, f.Severity));
    }

    /// <summary>One table of the model, with the columns given (none of them has a description).</summary>
    private static ModelSnapshot WithTable(TableSnapshot table, params string[] columns) => M.Model([M.Measure("total", "SUM ( vendas[valor] )")],
        extraTables: [table with { Columns = columns.Select(c => M.Col(table.Name, c, "String", description: null)).ToList() }]);

    [Fact]
    public void DOC005_table_without_a_useful_description()
    {
        var sales = new TableSnapshot { Name = "Vendas anuais" };
        var f = Assert.Single(M.Run(new TableWithoutDescription(), WithTable(sales, "x")));
        Assert.Equal(("Vendas anuais", "Sem descrição.", Severity.Warning), (f.Target!.Name, f.Detail, f.Severity));

        Assert.Equal("A descrição só repete o nome da tabela.", Assert.Single(M.Run(new TableWithoutDescription(), WithTable(sales with { Description = "vendas ANUAIS." }, "x"))).Detail);
        Assert.Equal("A descrição só repete o DAX da tabela.", Assert.Single(M.Run(new TableWithoutDescription(),
            WithTable(sales with { Kind = TableKind.Calculated, Expression = "FILTER ( vendas, TRUE () )", Description = "FILTER(vendas, TRUE())" }, "x"))).Detail);
        Assert.Empty(M.Run(new TableWithoutDescription(), WithTable(sales with { Description = "Uma linha por ano." }, "x")));
    }

    [Fact]
    public void DOC006_column_without_a_useful_description()
    {
        var sales = new TableSnapshot { Name = "t" };
        var model = WithTable(sales, "Preço", "Código", "escrita", "oculta", "UF", "Mês");
        model = model with
        {
            Tables = model.Tables.Select(t => t.Name != "t" ? t : t with
            {
                Columns = t.Columns.Select(c => c.Name switch
                {
                    "Código" => c with { Description = "CODIGO" },
                    "escrita" => c with { Description = "Preço com imposto, em reais." },
                    "oculta" => c with { IsHidden = true },
                    "UF" => c with { Description = "T UF" }, // the table before the name says nothing more
                    "Mês" => c with { Description = "t Mês de 1 a 12" },
                    _ => c,
                }).ToList(),
            }).ToList(),
        };

        var findings = M.Run(new ColumnWithoutDescription(), model);

        Assert.Equal([("Preço", "Sem descrição."), ("Código", "A descrição só repete o nome da coluna."), ("UF", "A descrição só repete o nome da tabela e da coluna.")], findings.Select(f => (f.Target!.Name, f.Detail)));
        Assert.All(findings, f => Assert.Equal((Severity.Info, FindingKind.Problem), (f.Severity, f.Kind)));
    }

    public static TheoryData<string> NothingToDescribe() => new() { "oculta", "parâmetro de campo", "e se", "opções", "data automática", "só medidas", "fato com colunas ocultas e medidas" };

    [Theory]
    [MemberData(nameof(NothingToDescribe))]
    public void DOC005_and_DOC006_leave_out_what_explains_itself(string kind)
    {
        var table = new TableSnapshot { Name = "t" };
        var model = kind switch
        {
            "oculta" => WithTable(table with { IsHidden = true }, "x"),
            "parâmetro de campo" => WithTable(table with { Kind = TableKind.FieldParameter }, "x"),
            "e se" => WithTable(table with { Kind = TableKind.Calculated, Expression = "GENERATESERIES ( 0, 10, 1 )" }, "x"),
            "opções" => WithTable(table with { Kind = TableKind.Calculated, Expression = "{ \"Mil\", \"Milhão\" }" }, "x"),
            "data automática" => WithTable(table with { Kind = TableKind.AutoDate }, "x"),
            "fato com colunas ocultas e medidas" => M.Model([], extraTables:
                [table with { Columns = [M.Col("t", "x", hidden: true, description: null)], Measures = [M.Measure("total", "1") with { Table = "t" }] }]),
            _ => M.Model([M.Measure("total", "1")]), // "medidas" has no description
        };

        Assert.Empty(M.Run(new TableWithoutDescription(), model));
        Assert.Empty(M.Run(new ColumnWithoutDescription(), model));
    }

    [Fact]
    public void DOC006_leaves_out_keys_calculation_groups_and_the_obvious_names_of_the_date_table()
    {
        // The foreign key visible: MOD010 asks to hide it.
        var keys = M.Model([M.Measure("total", "1")], [M.Rel(fromCol: "chave")], extraVendas: [M.Col("vendas", "chave", "Int64", description: null)]);
        Assert.Empty(M.Run(new ColumnWithoutDescription(), keys));
        Assert.Equal(["chave"], M.Names(M.Run(new VisibleForeignKey(), keys)));

        var group = WithTable(new() { Name = "Tempo", Kind = TableKind.CalculationGroup }, "Cálculo");
        Assert.Empty(M.Run(new ColumnWithoutDescription(), group));
        Assert.Equal(["Tempo"], M.Names(M.Run(new TableWithoutDescription(), group))); // its items need the explanation

        // Only in the table marked as the date table, and it still needs a description of its own, however it was built.
        var dates = new TableSnapshot { Name = "Calendário", Kind = TableKind.Calculated, Expression = "ADDCOLUMNS ( GENERATESERIES ( 1, 9 ), \"Ano\", 1 )", DataCategory = "Time" };
        Assert.Equal(["Ano fiscal"], M.Names(M.Run(new ColumnWithoutDescription(), WithTable(dates, "Data", "Ano", "Mês", "Ano fiscal"))));
        Assert.Equal(["Calendário"], M.Names(M.Run(new TableWithoutDescription(), WithTable(dates, "Data"))));
        Assert.Equal(["Ano"], M.Names(M.Run(new ColumnWithoutDescription(), WithTable(new() { Name = "Metas" }, "Ano"))));

        // A dimension typed in DAX has data as soon as it filters another table.
        var status = WithTable(new() { Name = "Status", Kind = TableKind.Calculated, Expression = "DATATABLE ( \"código\", STRING, { { \"A\" } } )" }, "código");
        Assert.Empty(M.Run(new TableWithoutDescription(), status));
        Assert.Equal(["Status"], M.Names(M.Run(new TableWithoutDescription(), status with { Relationships = [M.Rel(fromCol: "qtd", toTable: "Status", toCol: "código")] })));
    }

    [Fact]
    public void DOC001_ignored_while_it_was_an_improvement_stays_ignored()
    {
        var context = new RuleContext(M.Model([M.Measure("a", "1", description: null)]));
        var run = RuleEngine.Run(context);
        var ignored = IgnoreFilter.Create(run.Findings.Where(f => f.RuleId == "DOC001").Select(f => f with { Kind = FindingKind.Improvement, Severity = Severity.Info }), context, "motivo", DateTime.Now);

        Assert.DoesNotContain(IgnoreFilter.Apply(run, context, ignored).Findings, f => f.RuleId == "DOC001");
    }

    private static UsageAnalysis Usage(ModelSnapshot model, params FieldRef[] fields) =>
        UsageAnalyzer.Analyze(model, new ReportUsage("x.pbix", ReportFormat.PbixLegacy, DateTime.Now,
            fields.Select(f => new FieldUse(f, new UsageLocation(UsageSource.Visual, "Home", "card"))).ToList()));

    [Fact]
    public void USO_rules_translate_the_usage_analysis()
    {
        var model = M.Model([M.Measure("total", "SUM ( vendas[valor] )"), M.Measure("velha", "1")]);
        var usage = Usage(model, new FieldRef("medidas", "total", FieldKind.Measure));

        var measures = M.Run(RuleCatalog.All.Single(r => r.Info.Id == "USO002"), model, usage);

        Assert.Equal(["velha"], M.Names(measures));
    }

    [Fact]
    public void USO005_field_missing_from_the_model()
    {
        var model = M.Model();
        var usage = Usage(model, new FieldRef("vendas", "apagada", FieldKind.Column));

        var f = Assert.Single(M.Run(new MissingReportField(), model, usage));
        Assert.Equal((Severity.Error, "apagada"), (f.Severity, f.Target!.Name));
        Assert.Equal("Usado em Home › card.", f.Detail);
    }

    [Fact]
    public void Report_rules_are_skipped_without_usage()
    {
        var run = RuleEngine.Run(new RuleContext(M.Model()));

        Assert.DoesNotContain(run.Evaluated, r => r.NeedsReport);
    }
}

public class RuleEngineTests
{
    private sealed class Boom : Rule
    {
        public override RuleInfo Info { get; } = new("TST001", "TST", Severity.Info, "x", "x", "ok", "w", "f");
        public override IEnumerable<Finding> Evaluate(RuleContext context) => throw new InvalidOperationException("quebrou");
    }

    [Fact]
    public void A_failing_rule_does_not_stop_the_others()
    {
        var model = M.Model([M.Measure("q", "1") with { ErrorMessage = "x" }]);

        var run = RuleEngine.Run(new RuleContext(model), [new Boom(), new MeasureWithError()]);

        Assert.Equal("TST001", Assert.Single(run.Failures).RuleId);
        Assert.Single(run.Findings);
    }

    [Fact]
    public void Same_expression_is_tokenized_once()
    {
        var model = M.Model([M.Measure("a", "SUM ( vendas[valor] )"), M.Measure("b", "SUM ( vendas[valor] )")]);
        var ctx = new RuleContext(model);

        RuleEngine.Run(ctx);

        Assert.Equal(1, ctx.ParseCount);
    }

    [Fact]
    public void Summaries_group_by_rule_with_problems_first()
    {
        var model = M.Model([M.Measure("a", "1", format: null, description: null), M.Measure("b", "1", format: null)]);

        var summaries = RuleSummary.From(RuleEngine.Run(new RuleContext(model)));

        Assert.Equal(["DOC002", "DOC001"], summaries.Select(s => s.Rule.Id));
        Assert.Equal("2 medidas sem formato", summaries[0].Title);
        Assert.Equal("1 medida sem descrição útil", summaries[1].Title);
    }

    [Fact]
    public void Clean_model_has_no_findings()
    {
        var model = M.Model([M.Measure("total", "SUM ( vendas[valor] )")]);

        Assert.Empty(RuleEngine.Run(new RuleContext(model)).Findings);
    }

    [Fact]
    public void Catalog_ids_are_unique_and_documented_in_the_skill()
    {
        var ids = RuleCatalog.All.Select(r => r.Info.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Matches("^[A-Z]{2,3}[0-9]{3}$", id));

        var skill = File.ReadAllText(Path.Combine(RepoRoot(), ".claude", "skills", "dax-quality-rules", "SKILL.md"));
        Assert.All(ids, id => Assert.Contains($"| {id} |", skill));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}

public class ReviewCaseTests
{
    [Fact]
    public void MOD007_column_used_only_as_filter_or_date_part_does_not_fire()
    {
        var model = M.Model(
            [
                M.Measure("filtro", "CALCULATE ( [x], vendas[preço] > 10 )"),
                M.Measure("selecionado", "SELECTEDVALUE ( vendas[custo] )"),
                M.Measure("ano", "MAX ( vendas[Ano] )"),
                M.Measure("x", "1"),
            ],
            extraVendas: [M.Col("vendas", "preço"), M.Col("vendas", "custo"), M.Col("vendas", "Ano", "Int64")]);

        Assert.Empty(M.Run(new ColumnWithMeasureVisible(), model));
    }

    [Fact]
    public void DAX005_virtual_column_with_the_name_of_a_real_column_does_not_fire()
    {
        var model = M.Model(
        [
            M.Measure("total", "SUM ( vendas[valor] )"),
            M.Measure("virtual", "SUMX ( ADDCOLUMNS ( VALUES ( produto[nome] ), \"valor\", [total] ), [valor] )"),
        ]);

        Assert.Empty(M.Run(new AmbiguousReference(), model));
    }

    [Fact]
    public void DAX005_column_name_in_several_tables_gets_a_generic_hint()
    {
        var model = M.Model(
            [M.Measure("m", "SUMX ( vendas, [codigo] )")],
            extraVendas: [M.Col("vendas", "codigo", hidden: true)],
            extraTables: [new TableSnapshot { Name = "cliente", Columns = [M.Col("cliente", "codigo")] }]);

        var f = Assert.Single(M.Run(new AmbiguousReference(), model));
        Assert.Equal("[codigo] é coluna: escreva com o nome da tabela.", f.Detail);
    }

    [Fact]
    public void MOD008_does_not_fire_with_automatic_date_time()
    {
        var auto = new TableSnapshot { Name = "LocalDateTable_1", Kind = TableKind.AutoDate };
        var model = M.Model([M.Measure("ytd", "TOTALYTD ( [v], vendas[data].[Date] )")], extraTables: [auto], autoDate: true);

        Assert.Empty(M.Run(new TimeIntelligenceWithoutDateTable(), model));
    }

    [Fact]
    public void DAX001_calculatetable_fires_and_keepfilters_does_not()
    {
        var model = M.Model(
        [
            M.Measure("tabela", "COUNTROWS ( CALCULATETABLE ( vendas, FILTER ( vendas, vendas[qtd] > 1 ) ) )"),
            M.Measure("keep", "CALCULATE ( [v], KEEPFILTERS ( FILTER ( vendas, vendas[qtd] > 1 ) ) )"),
        ]);

        Assert.Equal(["tabela"], M.Names(M.Run(new FilterWholeTable(), model)));
    }

    [Fact]
    public void DAX004_table_variable_used_as_table_column_is_used()
    {
        var model = M.Model([M.Measure("t", "VAR _t = FILTER ( vendas, vendas[qtd] > 1 ) RETURN SUMX ( _t, _t[valor] )")]);

        Assert.Empty(M.Run(new UnusedVariable(), model));
    }

    [Fact]
    public async Task Overlapping_runs_share_the_cache_safely()
    {
        var measures = Enumerable.Range(0, 300).Select(i => M.Measure($"m{i}", $"SUM ( vendas[valor] ) + {i}")).ToList();
        var ctx = new RuleContext(M.Model(measures));

        var runs = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => RuleEngine.Run(ctx.WithUsage(null)))));

        Assert.All(runs, r => Assert.Empty(r.Failures));
        Assert.All(runs, r => Assert.Equal(runs[0].Findings.Count, r.Findings.Count));
    }
}

public class UsageRuleTests
{
    private static UsageAnalysis Usage(ModelSnapshot model, params FieldRef[] fields) =>
        UsageAnalyzer.Analyze(model, new ReportUsage("x.pbix", ReportFormat.PbixLegacy, DateTime.Now,
            fields.Select(f => new FieldUse(f, new UsageLocation(UsageSource.Visual, "Home", "card"))).ToList()));

    private static IRule Rule(string id) => RuleCatalog.All.Single(r => r.Info.Id == id);

    private static readonly ModelSnapshot Model = M.Model(
        [M.Measure("total", "SUM ( vendas[valor] )")],
        extraTables: [new TableSnapshot { Name = "sobra", Columns = [M.Col("sobra", "x", "String")] }]);

    [Fact]
    public void USO001_and_USO003_unused_column_and_table()
    {
        var usage = Usage(Model, new FieldRef("medidas", "total", FieldKind.Measure), new FieldRef("produto", "nome", FieldKind.Column));

        Assert.Contains("x", M.Names(M.Run(Rule("USO001"), Model, usage)));
        Assert.Equal(["sobra"], M.Names(M.Run(Rule("USO003"), Model, usage)));
    }

    [Fact]
    public void USO_rules_do_not_fire_when_everything_is_used()
    {
        var usage = Usage(Model,
            new FieldRef("medidas", "total", FieldKind.Measure), new FieldRef("produto", "nome", FieldKind.Column),
            new FieldRef("sobra", "x", FieldKind.Column));

        Assert.DoesNotContain("x", M.Names(M.Run(Rule("USO001"), Model, usage)));
        Assert.Empty(M.Run(Rule("USO002"), Model, usage));
        Assert.Empty(M.Run(Rule("USO003"), Model, usage));
        Assert.Empty(M.Run(new MissingReportField(), Model, usage));
    }

    [Fact]
    public void MOD007_and_MOD009_ignore_comments_and_strings()
    {
        var model = M.Model(
            [M.Measure("c", "1 -- SUM ( vendas[preço] )\n& \"CALCULATE ( 1, USERELATIONSHIP ( vendas[data], produto[id] ) )\"")],
            relationships: [M.Rel(), M.Rel(fromCol: "data", active: false)],
            extraVendas: [M.Col("vendas", "preço")]);

        Assert.Empty(M.Run(new ColumnWithMeasureVisible(), model));
        Assert.Single(M.Run(new InactiveRelationshipNotUsed(), model));
    }
}

public class SecondWaveRuleTests
{
    [Fact]
    public void DAX002_division_by_measure_column_or_expression_but_not_by_literal()
    {
        var model = M.Model(
        [
            M.Measure("v", "SUM ( vendas[valor] )"),
            M.Measure("medida", "[v] / [v]"),
            M.Measure("coluna", "SUMX ( vendas, vendas[valor] / vendas[qtd] )"),
            M.Measure("funcao", "[v] / COUNTROWS ( vendas )"),
            M.Measure("literal", "[v] / 1000 + [v] / -2"),
            M.Measure("divide", "DIVIDE ( [v], [v] )"),
            M.Measure("texto", "\"a / b\" & [v] -- [v] / [v]"),
        ]);

        var findings = M.Run(new DivisionOperator(), model);

        Assert.Equal(["medida", "coluna", "funcao"], M.Names(findings));
        Assert.Equal("Divide por [v].", findings[0].Detail);
        Assert.Equal("Divide por vendas[qtd].", findings[1].Detail);
        Assert.Equal("Divide por COUNTROWS ( … ).", findings[2].Detail);
        Assert.All(findings, f => Assert.Equal(FindingKind.Improvement, f.Kind));
    }

    [Fact]
    public void DAX007_iterator_over_one_column_of_the_same_table()
    {
        var model = M.Model(
        [
            M.Measure("simples", "SUMX ( vendas, vendas[valor] )"),
            M.Measure("conta", "SUMX ( vendas, vendas[valor] * vendas[qtd] )"),
            M.Measure("outra", "SUMX ( produto, vendas[valor] )"),
            M.Measure("filtro", "SUMX ( FILTER ( vendas, vendas[qtd] > 1 ), vendas[valor] )"),
            M.Measure("comentario", "1 -- SUMX ( vendas, vendas[valor] )"),
        ]);

        var f = Assert.Single(M.Run(new IteratorOverSingleColumn(), model));
        Assert.Equal("simples", f.Target!.Name);
        Assert.Equal("SUMX ( vendas, … ) pode ser SUM ( vendas[valor] ).", f.Detail);
    }

    [Fact]
    public void DAX009_calculate_around_a_measure_without_filters()
    {
        var model = M.Model(
        [
            M.Measure("v", "SUM ( vendas[valor] )"),
            M.Measure("inutil", "CALCULATE ( [v] )"),
            M.Measure("com filtro", "CALCULATE ( [v], vendas[qtd] > 1 )"),
            M.Measure("transicao", "SUMX ( produto, CALCULATE ( SUM ( vendas[valor] ) ) )"),
            M.Measure("texto", "\"CALCULATE ( [v] )\""),
        ]);

        var f = Assert.Single(M.Run(new CalculateWithoutFilter(), model));
        Assert.Equal(("inutil", "CALCULATE ( [v] ) sem filtro."), (f.Target!.Name, f.Detail));
    }

    [Fact]
    public void MOD006_isolated_data_table_but_not_legit_standalone_tables()
    {
        var model = M.Model(
            [M.Measure("sel", "SELECTEDVALUE ( Cenario[Nome] )")],
            extraTables:
            [
                new TableSnapshot { Name = "Metas", Columns = [M.Col("Metas", "valor")] },
                new TableSnapshot { Name = "Calendario", Kind = TableKind.Calculated, Expression = "CALENDARAUTO ( )", Columns = [M.Col("Calendario", "Data", "DateTime")] },
                new TableSnapshot { Name = "Desconto", Kind = TableKind.Calculated, Expression = "GENERATESERIES ( 0, 1, 0.05 )", Columns = [M.Col("Desconto", "Valor")] },
                new TableSnapshot { Name = "Opcoes", Kind = TableKind.Calculated, Expression = "{ \"A\", \"B\" }", Columns = [M.Col("Opcoes", "Value", "String")] },
                new TableSnapshot { Name = "Cenario", Columns = [M.Col("Cenario", "Nome", "String")] },
                new TableSnapshot { Name = "Parametro", Kind = TableKind.FieldParameter, Columns = [M.Col("Parametro", "Parametro", "String")] },
                new TableSnapshot { Name = "Auxiliar", Columns = [M.Col("Auxiliar", "x", hidden: true)] },
            ]);

        Assert.Equal(["Calendario", "Metas"], M.Names(M.Run(new TableWithoutRelationship(), model)).Order());
    }

    [Fact]
    public void MOD006_single_data_table_has_nothing_to_relate_to()
    {
        var model = new ModelSnapshot
        {
            DatabaseName = "db", DatabaseId = "id",
            Tables = [new TableSnapshot { Name = "vendas", Columns = [M.Col("vendas", "valor")] }, new TableSnapshot { Name = "medidas", Measures = [M.Measure("v", "1")] }],
        };

        Assert.Empty(M.Run(new TableWithoutRelationship(), model));
    }

    [Fact]
    public void DOC003_many_loose_measures_in_one_table()
    {
        var many = Enumerable.Range(1, 21).Select(i => M.Measure($"m{i}", "1") with { DisplayFolder = i <= 5 ? null : "Vendas" }).ToList();
        var f = Assert.Single(M.Run(new MeasuresWithoutFolder(), M.Model(many)));
        Assert.Equal(("medidas", "5 de 21 medidas sem pasta."), (f.Target!.Name, f.Detail));
        Assert.Equal(FindingKind.Improvement, f.Kind);

        // 20 loose measures, or 21 all in folders, or loose ones hidden: no finding.
        Assert.Empty(M.Run(new MeasuresWithoutFolder(), M.Model(many.Take(20).ToList())));
        Assert.Empty(M.Run(new MeasuresWithoutFolder(), M.Model(many.Select(m => m with { DisplayFolder = "x" }).ToList())));
        Assert.Empty(M.Run(new MeasuresWithoutFolder(), M.Model(many.Select(m => m.DisplayFolder is null ? m with { IsHidden = true } : m).ToList())));
    }

    [Fact]
    public void DOC004_outer_spaces_in_names_only()
    {
        var model = M.Model(
            [M.Measure("Vendas ", "1"), M.Measure(" Meta", "1"), M.Measure("Lucro bruto", "1")],
            extraVendas: [M.Col("vendas", " preço ", hidden: true)]);

        var findings = M.Run(new NameWithOuterSpaces(), model);

        Assert.Equal([" preço ", "Vendas ", " Meta"], M.Names(findings));
        Assert.Equal("Espaço no começo e no fim do nome.", findings[0].Detail);
        Assert.Equal("Espaço no fim do nome.", findings[1].Detail);
        Assert.Equal("Espaço no começo do nome.", findings[2].Detail);
    }
}

public class SecondWaveReviewTests
{
    private static TableSnapshot Fato(string name, bool hidden = true) =>
        new() { Name = name, Columns = [M.Col(name, "valor", hidden: hidden), M.Col(name, "Cliente", "String", hidden: hidden)] };

    [Fact]
    public void MOD006_isolated_fact_with_hidden_columns_still_fires_when_aggregated()
    {
        var model = M.Model([M.Measure("m", "SUM ( Metas[valor] )")], extraTables: [Fato("Metas")]);

        Assert.Equal(["Metas"], M.Names(M.Run(new TableWithoutRelationship(), model)));
    }

    [Fact]
    public void MOD006_fact_read_by_values_and_aggregated_is_not_a_slicer()
    {
        var model = M.Model(
            [M.Measure("clientes", "COUNTROWS ( VALUES ( Metas[Cliente] ) )"), M.Measure("filtro", "ISFILTERED ( Metas[Cliente] )"), M.Measure("s", "SUMX ( Metas, Metas[valor] * 2 )")],
            extraTables: [Fato("Metas", hidden: false)]);

        Assert.Equal(["Metas"], M.Names(M.Run(new TableWithoutRelationship(), model)));
    }

    [Fact]
    public void MOD006_counts_data_tables_after_the_exceptions()
    {
        var model = new ModelSnapshot
        {
            DatabaseName = "db", DatabaseId = "id",
            Tables =
            [
                new TableSnapshot { Name = "vendas", Columns = [M.Col("vendas", "valor")] },
                new TableSnapshot { Name = "Desconto", Kind = TableKind.Calculated, Expression = "GENERATESERIES ( 0, 1, 0.1 )", Columns = [M.Col("Desconto", "Valor")] },
                new TableSnapshot { Name = "medidas", Measures = [M.Measure("v", "SUM ( vendas[valor] ) * SELECTEDVALUE ( Desconto[Valor] )")] },
            ],
        };

        Assert.Empty(M.Run(new TableWithoutRelationship(), model));
    }

    [Fact]
    public void MOD006_treatas_target_is_a_virtual_relationship()
    {
        var model = M.Model(
            [M.Measure("meta", "CALCULATE ( SUM ( Metas[valor] ), TREATAS ( VALUES ( produto[nome] ), Metas[Cliente] ) )")],
            extraTables: [Fato("Metas", hidden: false)]);

        Assert.Empty(M.Run(new TableWithoutRelationship(), model));
    }

    [Fact]
    public void DAX002_signed_denominator_and_constant_variable()
    {
        var model = M.Model(
        [
            M.Measure("v", "1"),
            M.Measure("sinal", "[v] / -[v]"),
            M.Measure("constante", "VAR meses = 12 RETURN [v] / meses"),
            M.Measure("variavel", "VAR total = [v] RETURN [v] / total"),
        ]);

        var findings = M.Run(new DivisionOperator(), model);

        Assert.Equal(["sinal", "variavel"], M.Names(findings));
        Assert.Equal("Divide por -[v].", findings[0].Detail);
        Assert.Equal("Divide por total.", findings[1].Detail);
    }

    [Fact]
    public void DAX007_quoted_table_names_and_countx()
    {
        var model = M.Model(
            [
                M.Measure("aspas", "SUMX ( 'Itens venda', 'Itens venda'[valor] )"),
                M.Measure("misto", "MAXX ( vendas, 'vendas'[valor] )"),
                M.Measure("conta", "COUNTX ( vendas, vendas[qtd] )"),
            ],
            extraTables: [new TableSnapshot { Name = "Itens venda", Columns = [M.Col("Itens venda", "valor")] }]);

        var findings = M.Run(new IteratorOverSingleColumn(), model);

        Assert.Equal(["aspas", "misto", "conta"], M.Names(findings));
        Assert.Equal("SUMX ( 'Itens venda', … ) pode ser SUM ( 'Itens venda'[valor] ).", findings[0].Detail);
        Assert.Equal("COUNTX ( vendas, … ) pode ser COUNT ( vendas[qtd] ).", findings[2].Detail);
    }
}

public class SecondWaveFollowUpTests
{
    [Fact]
    public void MOD006_slicer_and_treatas_only_in_comment_or_string_do_not_exempt()
    {
        var model = M.Model(
            [M.Measure("m", "1 -- SELECTEDVALUE ( Metas[Cliente] ) TREATAS ( VALUES ( produto[id] ), Metas[Cliente] )\n& \"ISFILTERED ( Metas[Cliente] )\"")],
            extraTables: [new TableSnapshot { Name = "Metas", Columns = [M.Col("Metas", "Cliente", "String")] }]);

        Assert.Equal(["Metas"], M.Names(M.Run(new TableWithoutRelationship(), model)));
    }

    [Fact]
    public void DAX002_negative_constant_variable_is_a_literal()
    {
        var model = M.Model([M.Measure("v", "1"), M.Measure("neg", "VAR x = -12 VAR y = +3 RETURN [v] / x + [v] / y")]);

        Assert.Empty(M.Run(new DivisionOperator(), model));
    }

    [Fact]
    public void DAX007_countx_over_boolean_column_suggests_counta()
    {
        var model = M.Model([M.Measure("ativos", "COUNTX ( vendas, vendas[ativo] )")], extraVendas: [M.Col("vendas", "ativo", "Boolean")]);

        var f = Assert.Single(M.Run(new IteratorOverSingleColumn(), model));
        Assert.Equal("COUNTX ( vendas, … ) pode ser COUNTA ( vendas[ativo] ).", f.Detail);
    }

    [Fact]
    public void DOC004_table_name_with_outer_space()
    {
        var model = M.Model([M.Measure("a", "1")], extraTables: [new TableSnapshot { Name = "Metas ", Columns = [M.Col("Metas ", "valor")] }]);

        var f = Assert.Single(M.Run(new NameWithOuterSpaces(), model));
        Assert.Equal(("Metas ", "Espaço no fim do nome."), (f.Target!.Name, f.Detail));
    }

    /// <summary>Rules whose population used to count something else than what they point at.</summary>
    [Fact]
    public void Populations_count_the_same_objects_the_rules_point_at()
    {
        // One measure over two columns, two relationships over the same key, and spaces in three names of one table.
        var model = M.Model(
            [M.Measure(" total ", "SUM ( vendas[a ] ) + SUM ( vendas[ b] )")],
            [M.Rel(), M.Rel(toTable: "outra", active: false)],
            [M.Col("vendas", "a "), M.Col("vendas", " b")],
            [new TableSnapshot { Name = "outra", Columns = [M.Col("outra", "id", "Int64", hidden: true, summarize: "None")] }]);
        var run = RuleEngine.Run(new RuleContext(model));

        Assert.Equal((2, 2), (run.Findings.Count(f => f.RuleId == "MOD007"), run.Populations!["MOD007"]));
        Assert.Equal(1, run.Populations["MOD010"]);
        Assert.Equal((3, 4 + 9 + 1), (run.Findings.Count(f => f.RuleId == "DOC004"), run.Populations["DOC004"]));
    }
}
