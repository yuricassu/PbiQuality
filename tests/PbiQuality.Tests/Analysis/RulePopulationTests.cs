using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Analysis;

/// <summary>Each rule declares what it examines; its "Ok" is a good point only when that is not empty (D8).</summary>
public class RulePopulationTests
{
    private static RuleInfo Info(string id) => RuleCatalog.All.Single(r => r.Info.Id == id).Info;

    private static UsageAnalysis Usage(ModelSnapshot model, params FieldRef[] fields) =>
        UsageAnalyzer.Analyze(model, new ReportUsage("x.pbix", ReportFormat.PbixLegacy, DateTime.Now,
            fields.Select(f => new FieldUse(f, new UsageLocation(UsageSource.Visual, "Home", "card"))).ToList()) { PageCount = 1, VisualCount = 3, Pages = fields.Length == 0 ? [] : [Page(model.Relationships.Count > 2 ? CrowdedPage.Limit + 1 : 1)] });

    /// <summary>Every field of the model, so nothing is unused.</summary>
    private static UsageAnalysis FullUsage(ModelSnapshot model) => Usage(model,
        [
            .. model.Tables.SelectMany(t => t.Columns).Select(c => new FieldRef(c.Table, c.Name, FieldKind.Column)),
            .. model.Tables.SelectMany(t => t.Measures).Select(m => new FieldRef(m.Table, m.Name, FieldKind.Measure)),
        ]);

    private static (RuleRun Run, OkRules Ok) Evaluate(ModelSnapshot model, UsageAnalysis? usage = null)
    {
        var run = RuleEngine.Run(new RuleContext(model, usage));
        return (run, QualityReportBuilder.SplitOk(run, model, usage));
    }

    private static IReadOnlyList<string> Good(ModelSnapshot model, UsageAnalysis? usage = null) =>
        Evaluate(model, usage).Ok.Good.Select(r => r.Id).ToList();

    // ---- Small models ----

    /// <summary>Only a calculated column: the DAX category is evaluated, but there is no measure nor calculation item.</summary>
    private static readonly ModelSnapshot OnlyCalculatedColumn = new()
    {
        DatabaseName = "db",
        DatabaseId = "id",
        Tables =
        [
            new()
            {
                Name = "vendas",
                Columns =
                [
                    M.Col("vendas", "valor", hidden: true), M.Col("vendas", "qtd", "Int64", hidden: true),
                    M.Col("vendas", "total", hidden: true) with { Kind = ColumnKind.Calculated, Expression = "vendas[valor] * vendas[qtd]" },
                ],
            },
        ],
    };

    /// <summary>One table, its measures only with SUM, no relationship (CA2).</summary>
    private static readonly ModelSnapshot OneTableSumOnly = new()
    {
        DatabaseName = "db",
        DatabaseId = "id",
        Tables =
        [
            new()
            {
                Name = "vendas",
                Columns = [M.Col("vendas", "valor"), M.Col("vendas", "qtd", "Int64"), M.Col("vendas", "produto", "String", summarize: "None")],
                Measures =
                [
                    M.Measure("total", "SUM ( vendas[valor] )") with { Table = "vendas" },
                    M.Measure("itens", "SUM ( vendas[qtd] )") with { Table = "vendas" },
                ],
            },
        ],
    };

    private static ModelSnapshot WithMeasures(params MeasureSnapshot[] measures) => M.Model([M.Measure("b", "1"), .. measures]);

    private static readonly TableSnapshot MarkedDates =
        new() { Name = "Datas", DataCategory = "Time", Columns = [M.Col("Datas", "data", "DateTime", summarize: "None")] };

    private static TableSnapshot ManyMeasures(bool inFolders) => new()
    {
        Name = "muitas",
        Measures = Enumerable.Range(1, MeasuresWithoutFolder.MinMeasures + 1)
            .Select(i => M.Measure($"m{i}", "1") with { Table = "muitas", DisplayFolder = inFolders ? "Pasta" : null })
            .ToList(),
    };

    /// <summary>A model where every rule of the catalog fires, with the report that exposes the report rules.</summary>
    private static (ModelSnapshot Model, UsageAnalysis Usage) Dirty()
    {
        var model = M.Model(
            [
                M.Measure("b", "1"),
                M.Measure("c", "2"),
                M.Measure("erro", "SUM ( x[y] )") with { ErrorMessage = "Coluna x[y] não existe" },                         // DAX008
                M.Measure("seguro", "IFERROR ( [b] / [c], 0 )"),                                                         // DAX003, DAX002
                M.Measure("var", "VAR _x = 1 VAR _y = 2 RETURN _x"),                                                     // DAX004
                M.Measure("ambigua", "COUNTROWS ( vendas ) + [preço]"),                                                  // DAX005
                M.Measure("filtro", "CALCULATE ( [b], FILTER ( vendas, vendas[qtd] > 1 ) )"),                             // DAX001
                M.Measure("iterador", "SUMX ( vendas, vendas[valor] )"),                                                  // DAX007
                M.Measure("calc", "CALCULATE ( [b] )"),                                                                   // DAX009
                M.Measure("ytd", "TOTALYTD ( [b], vendas[data] )"),                                                       // MOD008
                M.Measure("soma", "SUM ( vendas[preço] )"),                                                               // MOD007
                M.Measure("soma de novo", "SUM ( vendas[preço] )"),                                                       // DAX011
                M.Measure("sem formato", "1", format: null),                                                              // DOC002
                M.Measure("sem descricao", "1", description: null),                                                       // DOC001
                M.Measure("espaco ", "1"),                                                                                // DOC004
            ],
            relationships:
            [
                M.Rel(filter: "BothDirections"),                                                                          // MOD001
                M.Rel(fromCol: "qtd", toCard: "Many"),                                                                    // MOD002
                M.Rel(fromCol: "valor", active: false),                                                                   // MOD009
            ],
            extraVendas: [M.Col("vendas", "preço"), M.Col("vendas", "Ano", "Int64")],                                     // MOD007, MOD004
            extraTables:
            [
                ManyMeasures(inFolders: false),                                                                           // DOC003
                new() { Name = "solta", Columns = [M.Col("solta", "x", "String", summarize: "None", description: null)] }, // MOD006, USO003, DOC005, DOC006
            ],
            autoDate: true);                                                                                              // MOD003

        // MOD010: the foreign key visible.
        model = model with
        {
            Tables = model.Tables.Select(t => t.Name != "vendas" ? t : t with
            {
                Columns = t.Columns.Select(c => c.Name == "id produto" ? c with { IsHidden = false } : c).ToList(),
            }).ToList(),
        };

        // USO001–USO003 (most objects unused) and USO005 (a field the model does not have).
        var usage = Usage(model, new FieldRef("medidas", "b", FieldKind.Measure), new FieldRef("vendas", "apagada", FieldKind.Column));
        return (model, usage);
    }

    private static readonly ModelSnapshot SummedColumn = M.Model([M.Measure("t", "SUM ( vendas[total] )")],
        extraVendas: [M.Col("vendas", "total", hidden: true) with { Kind = ColumnKind.Calculated, Expression = "vendas[valor] * vendas[qtd]" }]);

    private static UsageAnalysis FullUsageOfMeasures(ModelSnapshot model) =>
        Usage(model, [.. model.Tables.SelectMany(t => t.Measures).Select(m => new FieldRef(m.Table, m.Name, FieldKind.Measure))]);

    /// <summary>Every table with rows enough for the rules that look at the size.</summary>
    private static RuleContext Context(ModelSnapshot model, UsageAnalysis? usage) => new RuleContext(model, usage)
        .WithStorage(new StorageSnapshot(model.Tables.Select(t => new TableSize(t.Name, 2_000_000, 1)).ToList(), []));

    private static PageInfo Page(int visuals) => new("Home", false, false, Enumerable.Repeat("Cartão", visuals).ToList());

    private static readonly CalculationItemSnapshot YtdItem =
        new() { Table = "Tempo", Name = "YTD", Expression = "CALCULATE ( SELECTEDMEASURE (), DATESYTD ( vendas[data] ) ) / [b]" };

    /// <summary>The models the invariant runs on, by name (xUnit shows and runs each name on its own).</summary>
    private static readonly Lazy<Dictionary<string, (ModelSnapshot Model, UsageAnalysis? Usage)>> InvariantModels = new(() =>
    {
        var (dirty, dirtyUsage) = Dirty();
        return new()
        {
            ["vazio"] = (new ModelSnapshot { DatabaseName = "db", DatabaseId = "id" }, null),
            ["padrão"] = (M.Model(), null),
            ["padrão com relatório"] = (M.Model(), FullUsage(M.Model())),
            ["sujo"] = (dirty, null),
            ["sujo com relatório"] = (dirty, dirtyUsage),
            ["coluna calculada grande"] = (SummedColumn, FullUsageOfMeasures(SummedColumn)),                          // MOD011
            ["consultas"] = (Queried, null), // PQ001 to PQ005
            ["só coluna calculada"] = (OnlyCalculatedColumn, null),
            ["uma tabela só com SUM"] = (OneTableSumOnly, null),
            ["grupo de cálculo"] = (M.Model([M.Measure("b", "1")],
                extraTables: [new() { Name = "Tempo", Kind = TableKind.CalculationGroup, CalculationItems = [YtdItem] }]), null),
            ["data automática sem coluna de data"] = (NoDateColumn(autoDate: true), null),
            ["data automática cobre a inteligência de tempo"] = (CoveredByAutoDate(), null),
        };
    });

    private static ModelSnapshot Queried => M.Model() with
    {
        Queries = PbiQuality.PowerQuery.QuerySetReader.Read([
            new("vendas", "let a = Web.Contents(\"https://a/\" & Date.ToText(DateTime.LocalNow()), [Headers=[token=\"S3gredo\"]]) in a") { IsLoaded = true },
            new("produto", "File.Contents(\"C:\\a.csv\") & File.Contents(Pasta)") { IsLoaded = true },
            new("Pasta", "\"C:\\a\" meta [IsParameterQuery=true]"),
            new("sobra", "1"),
        ]),
    };

    public static TheoryData<string> Models() => Names(InvariantModels.Value.Keys);

    private static TheoryData<string> Names(IEnumerable<string> names)
    {
        var data = new TheoryData<string>();
        foreach (var n in names) data.Add(n);
        return data;
    }

    /// <summary>Automatic date/time with its hidden tables, time intelligence, and no date table of the model.</summary>
    private static ModelSnapshot CoveredByAutoDate() => M.Model([M.Measure("b", "1"), M.Measure("ytd", "TOTALYTD ( [b], vendas[data] )")],
        extraTables: [new() { Name = "LocalDateTable_1", Kind = TableKind.AutoDate }], autoDate: true);

    private static ModelSnapshot NoDateColumn(bool autoDate)
    {
        var model = M.Model([M.Measure("b", "1")], autoDate: autoDate);
        return model with
        {
            Tables = model.Tables.Select(t => t with { Columns = t.Columns.Where(c => c.DataType != "DateTime").ToList() }).ToList(),
        };
    }

    // ---- Protection tests (CA1) ----

    [Fact]
    public void Every_rule_of_the_catalog_declares_its_population()
    {
        Assert.Empty(RuleCatalog.All.Where(r => r.Info.Population == RulePopulation.Unspecified).Select(r => r.Info.Id));
    }

    [Fact]
    public void The_skill_documents_the_population_of_every_rule()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "CLAUDE.md"))) dir = dir.Parent;
        Assert.True(dir is not null, "Raiz do repositório (CLAUDE.md) não encontrada.");
        var skill = System.IO.File.ReadAllLines(System.IO.Path.Combine(dir!.FullName, ".claude", "skills", "dax-quality-rules", "SKILL.md"));

        var missing = RuleCatalog.All.Select(r => r.Info)
            .Where(r => !skill.Any(line => line.StartsWith($"| {r.Id} |", StringComparison.Ordinal) && line.Contains($"`{r.Population}`", StringComparison.Ordinal)))
            .Select(r => r.Id);
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_rule_of_the_catalog_fires_in_some_model_of_the_invariant()
    {
        // Otherwise the invariant below would say nothing about that rule.
        var fired = InvariantModels.Value.Values.SelectMany(m => RuleEngine.Run(Context(m.Model, m.Usage)).Findings)
            .Select(f => f.RuleId).ToHashSet();

        Assert.Empty(RuleCatalog.All.Select(r => r.Info.Id).Where(id => !fired.Contains(id)));
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void A_finding_implies_a_population_above_zero(string name)
    {
        var (model, usage) = InvariantModels.Value[name];
        var run = RuleEngine.Run(Context(model, usage));

        Assert.NotNull(run.Populations);
        var wrong = run.Findings.Select(f => f.RuleId).Distinct()
            .Where(id => run.Populations!.GetValueOrDefault(id) <= 0)
            .Select(id => $"{id} ({name})");
        Assert.Empty(wrong);
        Assert.Equal(run.Evaluated.Select(r => r.Id).Order(), run.Populations!.Keys.Order());
    }

    // ---- Per population: 0 hides the "Ok", above 0 without findings shows it ----

    /// <summary>By case name: the rule, a model where it has nothing to examine and (optionally) a clean model where it has something.</summary>
    private static readonly Lazy<Dictionary<string, (string Rule, ModelSnapshot Nothing, ModelSnapshot? Something)>> PopulationCases = new(() =>
        BuildCases().ToDictionary(c => c.Name, c => (c.Rule, c.Nothing, c.Something)));

    public static TheoryData<string> Cases() => Names(PopulationCases.Value.Keys);

    private static IEnumerable<(string Name, string Rule, ModelSnapshot Nothing, ModelSnapshot? Something)> BuildCases()
    {
        foreach (var c in BaseCases()) yield return ((string)c[0], (string)c[0], (ModelSnapshot)c[1], (ModelSnapshot)c[2]);

        // Nothing the rule judges, even though something similar is there.
        yield return ("DAX005 só conta linhas", "DAX005", WithMeasures(M.Measure("s", "COUNTROWS ( vendas )")), WithMeasures(M.Measure("s", "[b] + 1")));
        yield return ("DAX005 só coluna virtual", "DAX005", WithMeasures(M.Measure("s", "SUMX ( ADDCOLUMNS ( vendas, \"@x\", 1 ), [@x] )")), null);
        yield return ("DAX002 só divide por número", "DAX002", WithMeasures(M.Measure("p", "[b] / 100"), M.Measure("q", "VAR n = 12 RETURN [b] / n")), null);
        yield return ("MOD007 só soma a chave estrangeira", "MOD007", VisibleForeignKey(M.Measure("s", "SUM ( vendas[id produto] )")), null);
        yield return ("MOD007 coluna visível sem resumo", "MOD007",
            M.Model([M.Measure("s", "SUM ( vendas[preço] )")], extraVendas: [M.Col("vendas", "preço", summarize: "None")]), null);
        yield return ("MOD004 só chave estrangeira numérica", "MOD004", M.Model([M.Measure("b", "1")], [M.Rel(toCol: "nome")]), null);
        yield return ("MOD004 medidas implícitas desencorajadas", "MOD004", WithMeasures() with { DiscourageImplicitMeasures = true }, null);
        yield return ("MOD007 medidas implícitas desencorajadas", "MOD007",
            WithMeasures(M.Measure("s", "SUM ( vendas[valor] )")) with { DiscourageImplicitMeasures = true }, null);
        yield return ("MOD008 coberto pela data automática", "MOD008", CoveredByAutoDate(), null);
    }

    private static ModelSnapshot VisibleForeignKey(params MeasureSnapshot[] measures)
    {
        var model = M.Model(measures);
        return model with
        {
            Tables = model.Tables.Select(t => t with
            {
                Columns = t.Columns.Select(c => c.Name == "id produto" ? c with { IsHidden = false, SummarizeBy = "Default" } : c).ToList(),
            }).ToList(),
        };
    }

    private static IEnumerable<object[]> BaseCases()
    {
        var calc = M.Measure("calc", "CALCULATE ( [b], vendas[qtd] > 1 )");
        var noRelationships = M.Model([M.Measure("b", "1")], relationships: []);
        var usedInactive = M.Model([M.Measure("b", "CALCULATE ( 1, USERELATIONSHIP ( vendas[valor], produto[id] ) )")],
            [M.Rel(), M.Rel(fromCol: "valor", active: false)]);
        var hiddenOnly = M.Model([M.Measure("oculta", "1", format: null, description: null, hidden: true)]);
        var textOnly = M.Model([M.Measure("rótulo", "\"a\"", format: null, type: "String")]);
        var dateTable = M.Model([M.Measure("b", "1"), M.Measure("ytd", "TOTALYTD ( [b], Datas[data] )")],
            [M.Rel(), M.Rel(fromCol: "data", toTable: "Datas", toCol: "data")], extraTables: [MarkedDates]);

        yield return ["DAX008", OnlyCalculatedColumn, WithMeasures()];
        yield return ["DAX003", M.Model([M.Measure("vazia", "")]), WithMeasures()];
        yield return ["DAX004", WithMeasures(), WithMeasures(M.Measure("v", "VAR _x = 1 RETURN _x"))];
        yield return ["DAX005", OnlyCalculatedColumn, WithMeasures(M.Measure("s", "SUM ( vendas[valor] )"))];
        yield return ["DAX001", WithMeasures(M.Measure("s", "CALCULATE ( [b] )")), WithMeasures(calc)];
        yield return ["DAX002", WithMeasures(), WithMeasures(M.Measure("d", "DIVIDE ( [b], 2 )"))];
        yield return ["DAX007", WithMeasures(), WithMeasures(M.Measure("s", "SUM ( vendas[valor] )"))];
        yield return ["DAX011", WithMeasures(M.Measure("s", "[b]")), WithMeasures(M.Measure("s", "SUM ( vendas[valor] )"))];
        yield return ["DAX009", WithMeasures(M.Measure("s", "SUM ( vendas[valor] )")), WithMeasures(calc)];
        yield return ["MOD001", noRelationships, WithMeasures()];
        yield return ["MOD002", noRelationships, WithMeasures()];
        yield return ["MOD010", noRelationships, WithMeasures()];
        yield return ["MOD009", WithMeasures(), usedInactive];
        yield return ["MOD008", WithMeasures(M.Measure("s", "SUM ( vendas[valor] )")), dateTable];
        yield return ["MOD007", WithMeasures(), WithMeasures(M.Measure("s", "SUM ( vendas[valor] )"))]; // vendas[valor] is hidden
        yield return ["MOD006", WithMeasures(), WithMeasures(M.Measure("s", "SUM ( vendas[valor] )"))]; // aggregated: vendas holds data
        yield return ["MOD004", noRelationships, WithMeasures()];
        yield return ["MOD003", NoDateColumn(autoDate: false), WithMeasures()];
        yield return ["DOC001", hiddenOnly, WithMeasures()];
        yield return ["DOC005", OnlyCalculatedColumn, WithMeasures()]; // every column hidden
        yield return ["DOC006", OnlyCalculatedColumn, WithMeasures()];
        yield return ["DOC002", textOnly, WithMeasures()];
        yield return ["DOC003", WithMeasures(), M.Model([M.Measure("b", "1")], extraTables: [ManyMeasures(inFolders: true)])];
        yield return ["DOC004", new ModelSnapshot { DatabaseName = "db", DatabaseId = "id" }, WithMeasures()];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Ok_is_a_good_point_only_with_something_to_evaluate(string name)
    {
        var (id, nothing, something) = PopulationCases.Value[name];

        var (emptyRun, emptyOk) = Evaluate(nothing);
        var population = emptyRun.Populations!.GetValueOrDefault(id);
        Assert.True(population == 0, $"{id}: população {population}");
        Assert.DoesNotContain(emptyOk.Good, r => r.Id == id);

        if (something is null) return;
        Assert.DoesNotContain(emptyRun.Findings, f => f.RuleId == id);
        var (run, ok) = Evaluate(something);
        Assert.True(run.Populations![id] > 0, $"{id}: população {run.Populations[id]}");
        Assert.DoesNotContain(run.Findings, f => f.RuleId == id);
        Assert.Contains(ok.Good, r => r.Id == id);
    }

    [Theory]
    [InlineData("USO001")]
    [InlineData("USO002")]
    [InlineData("USO003")]
    [InlineData("USO005")]
    [InlineData("USO006")]
    public void Report_rules_count_their_population_too(string id)
    {
        var nothing = new ModelSnapshot { DatabaseName = "db", DatabaseId = "id" };
        var (emptyRun, emptyOk) = Evaluate(nothing, Usage(nothing));
        Assert.Equal(0, emptyRun.Populations!.GetValueOrDefault(id));
        Assert.DoesNotContain(emptyOk.Good, r => r.Id == id);
        Assert.Contains(emptyOk.NothingToEvaluate, r => r.Id == id);

        var model = WithMeasures();
        var (run, ok) = Evaluate(model, FullUsage(model));
        Assert.True(run.Populations![id] > 0);
        Assert.Contains(ok.Good, r => r.Id == id);
    }

    [Fact]
    public void DOC003_is_praised_only_with_a_table_of_many_measures()
    {
        Assert.DoesNotContain("DOC003", Good(WithMeasures())); // 1 measure: nothing to organize
        Assert.Contains("DOC003", Good(M.Model([M.Measure("b", "1")], extraTables: [ManyMeasures(inFolders: true)])));
        Assert.DoesNotContain("DOC003", Good(M.Model([M.Measure("b", "1")], extraTables: [ManyMeasures(inFolders: false)]))); // finding

        // Exactly MinMeasures visible measures, or many hidden ones: still nothing to organize.
        var limit = ManyMeasures(inFolders: true) with { Measures = ManyMeasures(inFolders: true).Measures.Skip(1).ToList() };
        Assert.DoesNotContain("DOC003", Good(M.Model([M.Measure("b", "1")], extraTables: [limit])));
        var hidden = ManyMeasures(inFolders: false) with { Measures = ManyMeasures(inFolders: false).Measures.Select(m => m with { IsHidden = true }).ToList() };
        Assert.DoesNotContain("DOC003", Good(M.Model([M.Measure("b", "1")], extraTables: [hidden])));
    }

    [Fact]
    public void MOD008_is_praised_only_where_time_intelligence_is_used()
    {
        Assert.Equal("A inteligência de tempo usa uma tabela de datas válida", Info("MOD008").Ok);

        Assert.DoesNotContain("MOD008", Good(WithMeasures(M.Measure("s", "SUM ( vendas[valor] )"))));
        var withDates = M.Model([M.Measure("b", "1"), M.Measure("ytd", "TOTALYTD ( [b], Datas[data] )")], extraTables: [MarkedDates]);
        Assert.Contains("MOD008", Good(withDates));
        Assert.DoesNotContain("MOD008", Good(withDates with { Tables = [.. withDates.Tables.SkipLast(1), MarkedDates with { DataCategory = null }] })); // finding

        // A calculation item counts as time intelligence use too; a name in a comment does not.
        var group = new TableSnapshot { Name = "Tempo", Kind = TableKind.CalculationGroup, CalculationItems = [YtdItem] };
        Assert.Contains("MOD008", Good(M.Model([M.Measure("b", "1")], extraTables: [group, MarkedDates])));
        Assert.DoesNotContain("MOD008", Good(WithMeasures(M.Measure("c", "-- TOTALYTD ( )\n1"))));
    }

    [Fact]
    public void MOD003_without_a_date_column_gives_neither_finding_nor_good_point()
    {
        var (run, ok) = Evaluate(NoDateColumn(autoDate: true));

        Assert.DoesNotContain(run.Findings, f => f.RuleId == "MOD003");
        Assert.DoesNotContain(ok.Good, r => r.Id == "MOD003");
        Assert.Contains(ok.NothingToEvaluate, r => r.Id == "MOD003");

        // With a date column the option still counts.
        Assert.Contains(RuleEngine.Run(new RuleContext(M.Model(autoDate: true))).Findings, f => f.RuleId == "MOD003");
    }

    // ---- CA2 ----

    [Fact]
    public void One_table_with_sum_only_and_no_relationship_praises_nothing_it_did_not_evaluate()
    {
        var good = Good(OneTableSumOnly);

        Assert.Empty(good.Intersect(["MOD008", "MOD009", "DOC003", "MOD007", "DAX009", "MOD001", "MOD002", "MOD010", "MOD006"]));
        Assert.Contains("DAX008", good); // the measures were evaluated
        Assert.Contains("DOC002", good);
    }

    [Fact]
    public void Only_a_calculated_column_praises_no_measure_rule()
    {
        var (run, ok) = Evaluate(OnlyCalculatedColumn);
        var good = ok.Good.Select(r => r.Id).ToList();

        Assert.Empty(good.Intersect(["DAX001", "DAX007", "DAX002", "DAX005", "DAX008", "DAX009", "MOD007", "MOD008", "DOC001", "DOC002"]));
        Assert.Contains("DAX003", good); // the calculated column is DAX the rule examined
        Assert.Equal(run.Evaluated.Count, ok.Good.Count + ok.NothingToEvaluate.Count + run.Findings.Select(f => f.RuleId).Distinct().Count());
    }

    // ---- Engine ----

    /// <summary>A rule with one finding whose population count throws (a report field that is null).</summary>
    private sealed class CountFails : Rule
    {
        public override RuleInfo Info { get; } = new("TST002", Categories.Dax, Severity.Info, "x", "x", "ok", "w", "f",
            Population: RulePopulation.ReportFields);

        public override IEnumerable<Finding> Evaluate(RuleContext context) => [Hit(null, "d")];
    }

    private sealed class Undeclared : Rule
    {
        public override RuleInfo Info { get; } = new("TST003", Categories.Dax, Severity.Info, "x", "x", "ok", "w", "f");
        public override IEnumerable<Finding> Evaluate(RuleContext context) => [];
    }

    [Fact]
    public void A_population_that_fails_to_count_is_unknown_and_the_rule_still_reports()
    {
        var model = WithMeasures();
        // A null field use makes the ReportFields count throw (it reads u.Field): the simplest way to break one counter.
        var usage = new UsageAnalysis([new ReportUsage("x.pbix", ReportFormat.PbixLegacy, DateTime.Now, [null!])], [], [], []);

        var run = RuleEngine.Run(new RuleContext(model, usage), [new CountFails(), new Undeclared()]);

        Assert.Empty(run.Failures);
        Assert.Single(run.Findings);
        Assert.False(run.Populations!.ContainsKey("TST002"));
        Assert.False(run.HasSomethingToEvaluate("TST002"));
        Assert.False(run.HasSomethingToEvaluate("TST003")); // not declared: unknown, no good point
        Assert.Contains(QualityReportBuilder.SplitOk(run, model, usage).NothingToEvaluate, r => r.Id == "TST003");
    }

    [Fact]
    public void A_run_built_by_hand_treats_every_rule_as_applicable()
    {
        Assert.True(new RuleRun([], [], [Info("DOC003")]).HasSomethingToEvaluate("DOC003"));
    }

    [Fact]
    public void Counting_reuses_the_dax_cache()
    {
        var model = WithMeasures(M.Measure("s", "SUM ( vendas[valor] )"), M.Measure("t", "SUM ( vendas[valor] )"));
        var ctx = new RuleContext(model);

        RuleEngine.Run(ctx);

        Assert.Equal(2, ctx.ParseCount); // "1" and "SUM ( vendas[valor] )"
    }

    [Fact]
    public void A_count_that_fails_is_recorded_and_the_rule_is_not_praised()
    {
        var info = RuleFakes.CountedOnReportFields();
        var model = M.Model([M.Measure("a", "1")]);
        var usage = RuleFakes.BrokenUsage();

        var run = RuleEngine.Run(new RuleContext(model, usage), [new RuleFakes.Silent(info)]);

        Assert.Equal([info.Id], run.Uncounted.Select(f => f.RuleId));
        Assert.Empty(run.Failures);
        Assert.Contains(run.Evaluated, r => r.Id == info.Id);
        Assert.False(run.HasSomethingToEvaluate(info.Id));
        Assert.Contains(QualityReportBuilder.SplitOk(run, model, usage).NothingToEvaluate, r => r.Id == info.Id);
    }

    [Fact]
    public void A_rule_with_findings_is_not_listed_when_its_count_fails()
    {
        var info = RuleFakes.CountedOnReportFields();
        var run = RuleEngine.Run(new RuleContext(M.Model([M.Measure("a", "1")]), RuleFakes.BrokenUsage()), [new RuleFakes.Hits(info)]);

        Assert.Empty(run.Uncounted);
        Assert.Single(run.Findings);
    }

    [Fact]
    public void A_count_that_works_records_nothing()
    {
        var run = RuleEngine.Run(new RuleContext(M.Model([M.Measure("a", "1")]), null));
        Assert.Empty(run.Uncounted);
    }
}
