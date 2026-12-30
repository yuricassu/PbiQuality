using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core.Model;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

public class TomQueryReaderTests
{
    private static readonly ProjectDocument Database = new("database.tmdl", "database\n\tcompatibilityLevel: 1606\n");

    private const string Table = """
        table Vendas
        	lineageTag: t-1

        	column Valor
        		dataType: double
        		sourceColumn: Valor

        	partition Vendas-1 = m
        		mode: import
        		queryGroup: Base\Fatos
        		source =
        				let
        				    Fonte = Csv.Document(File.Contents(Pasta & "\a.csv")),
        				    Lida = Fonte
        				in
        				    Lida

        """;

    private const string Expressions = """
        expression Pasta = "C:\dados" meta [IsParameterQuery=true, Type="Text", IsParameterQueryRequired=true]
        	lineageTag: e-1

        expression Limpar = Funcoes[Limpar]
        	lineageTag: e-2

        	annotation PBI_ResultType = Function

        expression Vazia = ```

        	```
        	lineageTag: e-3

        """;

    private static ModelSnapshot FromFiles() => ProjectModelReader.FromTmdl([Database,
        new("model.tmdl", "model Model\n\tculture: pt-BR\n\nqueryGroup 'Base\\Fatos'\n"),
        new(@"tables\Vendas.tmdl", Table.ReplaceLineEndings("\n")), new("expressions.tmdl", Expressions.ReplaceLineEndings("\n"))]);

    [Fact]
    public void The_queries_of_a_project_come_with_the_model()
    {
        var queries = FromFiles().Queries!;

        Assert.Equal([(QueryKind.Table, "Vendas"), (QueryKind.Parameter, "Pasta"), (QueryKind.Function, "Limpar"), (QueryKind.Unloaded, "Vazia")], queries.Select(q => (q.Kind, q.Name)));
        var sales = queries[0];
        Assert.Equal(("t-1", @"Base\Fatos", "Import"), (sales.LineageTag, sales.Group, sales.Mode));
        Assert.Equal(["Fonte", "Lida"], sales.Steps.Select(s => s.Name));
        Assert.Equal(["Pasta"], sales.Uses);
        Assert.Equal(("e-1", QueryHitKind.LocalPathParameter), (queries[1].LineageTag, Assert.Single(queries[1].Hits).Kind));
        Assert.Equal([true, true, true, false], queries.Select(q => q.IsReadable));
    }

    [Fact]
    public void The_snapshot_that_is_kept_says_nothing_about_the_queries()
    {
        var model = FromFiles();
        var json = System.Text.Json.JsonSerializer.Serialize(model);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(model with { Queries = null }), json);
        Assert.DoesNotContain("dados", json);
        Assert.DoesNotContain("Pasta", json);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<ModelSnapshot>(json)!.Queries);
    }

    [Theory]
    [InlineData("let a = Odbc.DataSource(\"dsn=x;pwd=S3gredo\") in a", null, SecretPlace.ConnectionText, true)]
    [InlineData("let a = 1 in a", "let a = Odbc.DataSource(\"dsn=x;pwd=S3gredo\") in a", SecretPlace.ChangeDetection, true)]
    [InlineData(null, null, null, false)]
    public void A_table_whose_partitions_were_all_made_by_the_policy_is_read(string? source, string? polling, SecretPlace? place, bool readable)
    {
        var model = new Database("x") { CompatibilityLevel = 1606, Model = new Model() }.Model;
        var table = new Table { Name = "Fatos", Description = "Vendas por dia" };
        table.Partitions.Add(new Partition { Name = "2026", Source = new PolicyRangePartitionSource { Start = new DateTime(2026, 1, 1), End = new DateTime(2027, 1, 1), Granularity = RefreshGranularityType.Year } });
        table.RefreshPolicy = new BasicRefreshPolicy { SourceExpression = source, PollingExpression = polling };
        model.Tables.Add(table);

        var query = Assert.Single(TomQueryReader.Read(model)!);
        Assert.Equal((readable, true, "Import"), (query.IsReadable, query.IsIncremental, query.Mode));
        Assert.Equal(place, query.Hits.SingleOrDefault()?.Place);
    }

    [Fact]
    public void Only_tables_with_a_query_and_the_query_of_the_incremental_refresh()
    {
        var model = new Database("x") { CompatibilityLevel = 1606, Model = new Model { DefaultMode = ModeType.DirectQuery } }.Model;
        var dax = new Table { Name = "Dax" };
        dax.Partitions.Add(new Partition { Name = "p", Source = new CalculatedPartitionSource { Expression = "{1}" } });
        model.Tables.Add(dax);
        var facts = new Table { Name = "Fatos" };
        facts.Partitions.Add(new Partition { Name = "p1", Source = new MPartitionSource { Expression = "let a = 1 in a" } });
        facts.RefreshPolicy = new BasicRefreshPolicy { SourceExpression = "let a = File.Contents(\"C:\\x.csv\") in a" };
        model.Tables.Add(facts);
        model.Expressions.Add(new NamedExpression { Name = "Lago", Kind = ExpressionKind.M, Expression = "let a = Sql.Database(\"s\", \"b\") in a" });
        var lake = new Table { Name = "Direto" };
        lake.Partitions.Add(new Partition { Name = "p", Mode = ModeType.DirectLake, Source = new EntityPartitionSource { EntityName = "e", ExpressionSource = model.Expressions["Lago"] } });
        model.Tables.Add(lake);

        var queries = TomQueryReader.Read(model)!;
        Assert.Equal(["Fatos", "Lago"], queries.Select(q => q.Name));
        Assert.Equal(("DirectQuery", QueryHitKind.LocalFile), (queries[0].Mode, Assert.Single(queries[0].Hits).Kind));
        Assert.True(queries[1].IsUsedByTables);
    }
}
