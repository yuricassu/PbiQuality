using System.Text.Json.Nodes;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tom;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tests.Tom;

/// <summary>The second exception of CLAUDE.md rule 2: a column from a query goes with one step at the end of that query, and comes back without it.</summary>
public class QueryColumnWriterTests
{
    private const string Secret = "SEGREDO-NA-CONSULTA";
    private const string Query = "let\n    Fonte = Web.Contents(\"" + Secret + "\"),\n    Tipos = Table.Skip(Fonte, 1)\nin\n    Tipos";
    private static readonly Fingerprint Print = Fingerprint.Temporary();

    private static Model NewModel()
    {
        var model = new Model { Name = "Model", Culture = "pt-BR", DefaultMode = ModeType.Import };
        _ = new Database { Name = "db", ID = "db", CompatibilityLevel = 1606, CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI, Model = model };
        var sales = AddTable(model, "Vendas", Query);
        // "Obs" was renamed in the model: the query still says "obs_origem".
        sales.Columns.Add(new DataColumn { Name = "Obs", DataType = DataType.String, SourceColumn = "obs_origem", LineageTag = "tag-obs", Description = "nota", DisplayFolder = "Extra", IsHidden = true });
        sales.Columns.Add(new DataColumn { Name = "Cor", DataType = DataType.String, SourceColumn = "cor \"x\"", LineageTag = "tag-cor" });
        sales.Columns.Add(new CalculatedColumn { Name = "Calc", Expression = "1", LineageTag = "tag-calc" });
        AddTable(model, "Outra", "let Fonte = Y in Fonte");
        return model;
    }

    private static Table AddTable(Model model, string name, string m)
    {
        var table = new Table { Name = name };
        table.Columns.Add(new DataColumn { Name = "Id", DataType = DataType.Int64, SourceColumn = "Id" });
        table.Partitions.Add(new Partition { Name = name, Mode = ModeType.Import, Source = new MPartitionSource { Expression = m } });
        model.Tables.Add(table);
        return table;
    }

    private static readonly ColumnToRemove Obs = new("Vendas", "Obs", "") { SourceColumn = "obs_origem" };
    private static readonly ColumnToRemove Cor = new("Vendas", "Cor", "") { SourceColumn = "cor \"x\"" };
    private static readonly ColumnToRemove Calc = new("Vendas", "Calc", "1");

    private static MPartitionSource Source(Model model, string table = "Vendas") => (MPartitionSource)model.Tables[table].Partitions[0].Source;
    private static string Text(Model model) => TomJson.SerializeDatabase((Database)model.Database, new SerializeOptions { IgnoreTimestamps = true });

    private static (IReadOnlyList<RemovedColumn> Columns, IReadOnlyList<AddedStep> Steps) Plan(Model model, params ColumnToRemove[] wanted)
    {
        var checks = ColumnStager.Check(model, wanted);
        Assert.All(checks, c => Assert.Empty(c.Blocks));
        var columns = checks.Select(c => c.Definition!).ToList();
        return (columns, ColumnStager.PlanSteps(model, columns, Print));
    }

    [Fact]
    public void The_column_and_the_end_of_its_query_are_all_that_changes_and_both_come_back()
    {
        var model = NewModel();
        var before = Text(model);
        var (columns, steps) = Plan(model, Obs, Cor, Calc);
        Assert.Equal(before, Text(model)); // planning writes nothing
        var step = Assert.Single(steps);
        Assert.Equal(("Vendas", AddedStep.BaseName), (step.Table, step.Name));
        Assert.Equal(["obs_origem", "cor \"x\""], step.Columns);
        Assert.DoesNotContain(Secret, System.Text.Json.JsonSerializer.Serialize(steps) + System.Text.Json.JsonSerializer.Serialize(columns));

        Assert.Empty(ColumnStager.StageRemoval(model, columns, steps, Print));
        Assert.Equal(Query.Replace("\nin\n    Tipos", ",\n    #\"Colunas Removidas (PbiQuality)\" = Table.RemoveColumns(Tipos, {\"obs_origem\", \"cor \"\"x\"\"\"}, MissingField.Ignore)\nin\n    #\"Colunas Removidas (PbiQuality)\""), Source(model).Expression);
        Assert.Equal(["Id"], model.Tables["Vendas"].Columns.Select(c => c.Name));
        Assert.True(ColumnStager.HasSteps(model, steps, Print));

        var result = ColumnStager.StageRecreation(model, columns, steps, Print);
        Assert.Equal((3, 0, 0, 1), (result.Recreated.Count, result.Skipped.Count, result.Notes.Count, result.RemovedSteps.Count));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(Text(model))), Text(model));
        Assert.False(ColumnStager.HasSteps(model, steps, Print));
    }

    [Fact]
    public void Nothing_is_staged_when_the_query_or_the_step_is_not_the_planned_one()
    {
        var model = NewModel();
        var (columns, steps) = Plan(model, Obs, Calc);
        void Refused(IReadOnlyList<AddedStep>? with, Fingerprint? print)
        {
            var before = Text(model);
            Assert.Equal("A consulta mudou no Power BI desde a conferência.", Assert.Single(Assert.Single(ColumnStager.StageRemoval(model, columns, with, print)).Blocks));
            Assert.Equal(before, Text(model));
        }
        Refused(null, Print);
        Refused([], Print);
        Refused(steps, null);
        Refused([steps[0] with { Columns = ["Id"] }], Print);
        Refused(steps, Fingerprint.Temporary());
        Source(model).Expression = Query.Replace("Skip(Fonte, 1)", "Skip(Fonte, 2)");
        Refused(steps, Print);
    }

    public static TheoryData<string, string> Blocked => new()
    {
        { "used", "A consulta Outra usa esta consulta" },
        { "used by one that is not loaded", "A consulta Base usa esta consulta" },
        { "used by a step with its name", "A consulta Outra usa esta consulta" },
        { "any", "A consulta Outra escolhe outras por um nome montado na hora" },
        { "unread", "A consulta Outra não pôde ser lida e pode usar esta." },
        { "broken", "O texto da consulta desta tabela não pôde ser entendido." },
        { "expression", "A consulta não termina em uma etapa" },
        { "no steps", "A consulta não termina em uma etapa" },
        { "partitions", "A tabela tem mais de uma partição." },
        { "direct query", "Só dá para tirar pela ferramenta de tabelas importadas." },
        { "default mode", "Só dá para tirar pela ferramenta de tabelas importadas." },
        { "incremental", "A tabela usa atualização incremental." },
        { "sql", "A consulta desta tabela não pôde ser lida." },
        { "twice", "Outra coluna da tabela vem da mesma coluna da consulta." },
        { "source", "A origem da coluna mudou no Power BI desde a leitura." },
        { "dax", "Usada no DAX da medida [Usa]." },
    };

    [Theory, MemberData(nameof(Blocked))]
    public void What_could_break_the_refresh_blocks(string use, string reason)
    {
        var model = NewModel();
        var (columns, steps) = Plan(model, Obs);
        var sales = model.Tables["Vendas"];
        switch (use)
        {
            case "used": Source(model, "Outra").Expression = "let Fonte = Table.Skip(Vendas) in Fonte"; break;
            case "used by one that is not loaded": model.Expressions.Add(new NamedExpression { Name = "Base", Kind = ExpressionKind.M, Expression = "#\"Vendas\"" }); break;
            case "used by a step with its name": Source(model, "Outra").Expression = "let Vendas = Table.Skip(Vendas) in Vendas"; break;
            case "any": Source(model, "Outra").Expression = "Record.Field(#shared, \"Ven\" & \"das\")"; break;
            case "unread": Source(model, "Outra").Expression = "let a = \""; break;
            case "broken": Source(model).Expression = "let a = \""; break;
            case "expression": Source(model).Expression = "let a = X in Table.Buffer(a)"; break;
            case "no steps": Source(model).Expression = "Table.Buffer(X)"; break;
            case "partitions": sales.Partitions.Add(new Partition { Name = "p2", Mode = ModeType.Import, Source = new MPartitionSource { Expression = Query } }); break;
            case "direct query": sales.Partitions[0].Mode = ModeType.DirectQuery; break;
            case "default mode": sales.Partitions[0].Mode = ModeType.Default; model.DefaultMode = ModeType.DirectQuery; break;
            case "incremental": sales.RefreshPolicy = new BasicRefreshPolicy { IncrementalPeriods = 1, IncrementalGranularity = RefreshGranularityType.Day, RollingWindowPeriods = 1, RollingWindowGranularity = RefreshGranularityType.Year }; break;
            case "sql": sales.Partitions[0].Source = new QueryPartitionSource { Query = "select 1", DataSource = Provider(model) }; break;
            case "twice": sales.Columns.Add(new DataColumn { Name = "Obs2", DataType = DataType.String, SourceColumn = "obs_origem" }); break;
            case "source": ((DataColumn)sales.Columns["Obs"]).SourceColumn = "outra"; break;
            case "dax": sales.Measures.Add(new Measure { Name = "Usa", Expression = "COUNTROWS ( DISTINCT ( Vendas[Obs] ) )" }); break;
        }
        var check = Assert.Single(ColumnStager.Check(model, [Obs]));
        Assert.Null(check.Definition);
        Assert.Contains(check.Blocks, b => b.StartsWith(reason, StringComparison.Ordinal));
        Assert.DoesNotContain(check.Blocks, b => b.Contains(Secret));
        var before = Text(model);
        Assert.NotEmpty(ColumnStager.StageRemoval(model, columns, steps, Print));
        Assert.Equal(before, Text(model));

        static DataSource Provider(Model model)
        {
            var source = new ProviderDataSource { Name = "ds", ConnectionString = "x" };
            model.DataSources.Add(source);
            return source;
        }
    }

    [Theory]
    [InlineData("let\n    Fonte = Folder.Files(\"x\"),\n    #\"Invocar Função\" = Table.AddColumn(Fonte, \"T\", each #\"Transformar Arquivo\"([Content]))\nin\n    #\"Invocar Função\"")] // combine files
    [InlineData("let\n    Fonte = Sql.Database(\"s\", \"d\", [Query=\"select 1\"])\nin\n    Fonte")]
    [InlineData("let\n    Fonte = Table.FromRows(Json.Document(Binary.Decompress(Binary.FromText(\"i45W\", BinaryEncoding.Base64), Compression.Deflate)), let _t = ((type nullable text) meta [Serialized.Text = true]) in type table [a = _t])\nin\n    Fonte")] // typed in
    public void The_usual_sources_are_free(string m)
    {
        var model = NewModel();
        Source(model).Expression = m;
        var (columns, steps) = Plan(model, Obs);
        Assert.Empty(ColumnStager.StageRemoval(model, columns, steps, Print));
        Assert.Single(ColumnStager.StageRecreation(model, columns, steps, Print).Recreated);
        Assert.Equal(m, Source(model).Expression);
    }

    [Fact]
    public void One_column_of_the_query_always_stays()
    {
        var model = NewModel();
        var id = new ColumnToRemove("Vendas", "Id", "") { SourceColumn = "Id" };
        // Calculated ones do not count: Power BI would stop loading the table all the same.
        var checks = ColumnStager.Check(model, [Obs, id, Calc, Cor]);
        Assert.Equal([true, true, true, false], checks.Select(c => c.IsFree));
        Assert.Equal([QueryBlock.LastColumn], checks[3].Blocks);
        Assert.All(ColumnStager.Check(model, [Obs, id]), c => Assert.True(c.IsFree));
        Assert.False(Assert.Single(ColumnStager.Check(model, [new("Outra", "Id", "") { SourceColumn = "Id" }])).IsFree);

        // The model changed after the plan: nothing is written.
        var (columns, steps) = Plan(model, Obs, id);
        model.Tables["Vendas"].Columns.Remove("Cor");
        var before = Text(model);
        Assert.Contains(ColumnStager.StageRemoval(model, columns, steps, Print), c => c.Blocks.Contains(QueryBlock.LastColumn));
        Assert.Equal(before, Text(model));
    }

    [Fact]
    public void What_the_person_did_to_the_step_is_respected()
    {
        var model = NewModel();
        var (columns, steps) = Plan(model, Obs, Calc);
        ColumnStager.StageRemoval(model, columns, steps, Print);
        var written = Source(model).Expression;

        // Changed: the query stays, that column does not come back, and the calculated one does.
        Source(model).Expression = written.Replace("\"obs_origem\"", "\"obs_origem\", \"Id\"");
        var changed = Source(model).Expression;
        var result = ColumnStager.StageRecreation(model, columns, steps, Print);
        Assert.Equal(["Calc"], result.Recreated.Select(c => c.Name));
        Assert.Equal(["Obs"], result.Skipped.Select(c => c.Column.Name));
        Assert.Contains("foi mudada", result.Skipped[0].Problem);
        Assert.Contains("Transformar dados", result.Skipped[0].Problem);
        Assert.Equal(changed, Source(model).Expression);

        // Taken out in the editor: only the column comes back.
        Source(model).Expression = Query;
        result = ColumnStager.StageRecreation(model, [columns[0]], steps, Print);
        Assert.Single(result.Recreated);
        Assert.Empty(result.RemovedSteps);
        Assert.Contains("já não estava na consulta", Assert.Single(result.Notes));
        Assert.Equal(Query, Source(model).Expression);

        // Something before it was changed: that stays.
        model.Tables["Vendas"].Columns.Remove("Obs");
        Source(model).Expression = written.Replace("Skip(Fonte, 1)", "Skip(Fonte, 2)");
        result = ColumnStager.StageRecreation(model, [columns[0]], steps, Print);
        Assert.Contains("teve outras mudanças", Assert.Single(result.Notes));
        Assert.Equal(Query.Replace("Skip(Fonte, 1)", "Skip(Fonte, 2)"), Source(model).Expression);
    }

    [Fact]
    public void Columns_of_one_step_only_come_back_together_and_the_newest_step_first()
    {
        var model = NewModel();
        var (both, step) = Plan(model, Obs, Cor);
        ColumnStager.StageRemoval(model, both, step, Print);
        var before = Text(model);
        Assert.Equal("As colunas que saíram pela mesma etapa só voltam juntas.", Assert.Single(ColumnStager.StageRecreation(model, [both[0]], step, Print).Skipped).Problem);
        Assert.Equal(before, Text(model));
        Assert.Equal(2, ColumnStager.StageRecreation(model, both, step, Print).Recreated.Count);

        var (first, firstStep) = Plan(model, Obs);
        ColumnStager.StageRemoval(model, first, firstStep, Print);
        var (second, secondStep) = Plan(model, Cor);
        ColumnStager.StageRemoval(model, second, secondStep, Print);
        Assert.StartsWith("Outra exclusão desta tabela veio depois.", Assert.Single(ColumnStager.StageRecreation(model, first, firstStep, Print).Skipped).Problem);
        Assert.Single(ColumnStager.StageRecreation(model, second, secondStep, Print).Recreated);
        Assert.Single(ColumnStager.StageRecreation(model, first, firstStep, Print).Recreated);
        Assert.Equal(Query, Source(model).Expression);
    }

    [Fact]
    public void A_column_that_Power_BI_brought_back_is_not_replaced()
    {
        var model = NewModel();
        var (columns, steps) = Plan(model, Obs);
        ColumnStager.StageRemoval(model, columns, steps, Print);
        model.Tables["Vendas"].Columns.Add(new DataColumn { Name = "obs_origem", DataType = DataType.String, SourceColumn = "obs_origem" });
        var before = Text(model);
        Assert.Equal("A coluna já existe com outro nome.", Assert.Single(ColumnStager.StageRecreation(model, columns, steps, Print).Skipped).Problem);
        Assert.Equal(before, Text(model));
    }
}
