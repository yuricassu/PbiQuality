using System.IO;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Analysis.Versions;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

/// <summary>Project files read from their texts, with no server and no file touched by the reader.</summary>
public class ProjectModelReaderTests
{
    private static readonly ProjectDocument Database = new("database.tmdl", "database\n\tcompatibilityLevel: 1606\n");

    private static readonly ProjectDocument Model = new("model.tmdl",
        "model Model\n\tculture: pt-BR\n\tdefaultPowerBIDataSourceVersion: powerBI_V3\n\nannotation __PBI_TimeIntelligenceEnabled = 1\n\nref table Vendas\nref table 'Calendário'\n");

    private static readonly ProjectDocument Sales = new(@"tables\Vendas.tmdl", """
        /// O que foi vendido
        table Vendas

        	measure 'Total vendido' = SUM ( Vendas[Valor] )
        		formatString: #,0

        	measure Nome = "a"

        	column Valor
        		dataType: double
        		summarizeBy: sum
        		sourceColumn: Valor

        	column Data
        		dataType: dateTime
        		sourceColumn: Data

        	column Dobro = Vendas[Valor] * 2
        		summarizeBy: sum

        	partition Vendas = m
        		mode: import
        		source = let x = 1 in x

        """);

    private static readonly ProjectDocument Calendar = new(@"tables\Calendário.tmdl", """
        table 'Calendário'

        	column Date
        		isNameInferred
        		sourceColumn: [Date]

        	partition 'Calendário' = calculated
        		mode: import
        		source = CALENDARAUTO()

        """);

    private static readonly ProjectDocument Relationships = new("relationships.tmdl",
        "relationship r1\n\tfromColumn: Vendas.Data\n\ttoColumn: 'Calendário'.Date\n");

    private static readonly ProjectDocument Role = new(@"roles\Sul.tmdl", "role Sul\n\tmodelPermission: read\n\n\ttablePermission Vendas = Vendas[Valor] > 0\n");

    private static readonly ProjectDocument[] All = [Database, Model, Sales, Calendar, Relationships, Role];

    private static Model Rich(Action<Model>? change = null)
    {
        var database = new Database("d") { CompatibilityLevel = 1606, CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI, Model = new Model { Name = "Model", DefaultPowerBIDataSourceVersion = PowerBIDataSourceVersion.PowerBI_V3 } };
        var model = database.Model;
        Table Add(string name, PartitionSource source)
        {
            var table = new Table { Name = name, LineageTag = name };
            table.Columns.Add(new DataColumn { Name = "Id", DataType = DataType.Int64, SourceColumn = "Id", LineageTag = name + "1" });
            table.Partitions.Add(new Partition { Name = name, Mode = ModeType.Import, Source = source });
            model.Tables.Add(table);
            return table;
        }
        model.DataSources.Add(new ProviderDataSource { Name = "Antiga", ConnectionString = "Data Source=srv1;Initial Catalog=vendas;User ID=ana", Provider = "System.Data.SqlClient" });
        Add("Sql", new QueryPartitionSource { DataSource = model.DataSources[0], Query = "select 1  \r\nfrom t\r\n" });
        model.Expressions.Add(new NamedExpression { Name = "Lago", Kind = ExpressionKind.M, Expression = "let a = 1 in a", LineageTag = "e1" });
        var policy = Add("Parcial", new MPartitionSource { Expression = "let a = 1 in a" });
        policy.RefreshPolicy = new BasicRefreshPolicy
        {
            IncrementalPeriods = 1, IncrementalGranularity = RefreshGranularityType.Day, RollingWindowPeriods = 1, RollingWindowGranularity = RefreshGranularityType.Year,
            SourceExpression = "let\r\n    a = 1  \r\nin\r\n    a", PollingExpression = "let\r\n    b = 2  \r\nin\r\n    b\r\n",
        };
        var group = new Table { Name = "Grupo", LineageTag = "g", CalculationGroup = new CalculationGroup { Precedence = 1 } };
        group.CalculationGroup.CalculationItems.Add(new CalculationItem { Name = "i", Expression = "SELECTEDMEASURE ( )" });
        group.Columns.Add(new DataColumn { Name = "Nome", DataType = DataType.String, SourceColumn = "Name", LineageTag = "g1" });
        group.Partitions.Add(new Partition { Name = "Grupo", Source = new CalculationGroupSource() });
        model.Tables.Add(group);
        model.DiscourageImplicitMeasures = true;
        model.Relationships.Add(new SingleColumnRelationship { Name = "r1", FromColumn = model.Tables["Sql"].Columns["Id"], ToColumn = policy.Columns["Id"] });
        change?.Invoke(model);
        return model;
    }

    private static IReadOnlyList<Difference> Changes(ModelSnapshot before, ModelSnapshot after) =>
        VersionComparer.Compare(VersionContent.Of(Print, before, null), VersionContent.Of(Print, after, null)).Differences;

    private static readonly Fingerprint Print = Fingerprint.Temporary();

    private static ModelSnapshot Open(Model model) => TomSnapshotMapper.Map(model, Print) with { Queries = TomQueryReader.Read(model, Print) };

    [Fact]
    public void The_open_model_and_its_own_files_have_no_change_between_them()
    {
        var model = Rich();
        var folder = Directory.CreateTempSubdirectory("pbiq-tmdl-").FullName;
        try
        {
            TmdlSerializer.SerializeDatabaseToFolder((Database)model.Database, folder);
            var files = Directory.GetFiles(folder, "*.tmdl", SearchOption.AllDirectories).Select(f => new ProjectDocument(Path.GetRelativePath(folder, f), File.ReadAllText(f)));
            Assert.Empty(Changes(Open(model), ProjectModelReader.FromTmdl(files, Print)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("precedence", "Precedência")]
    [InlineData("sql", "Origem dos dados")]
    [InlineData("server", "Origem dos dados")]
    [InlineData("refresh", "Atualização incremental")]
    [InlineData("relationship", "Integridade referencial, junção por data ou filtro de segurança")]
    public void What_changes_numbers_beside_the_queries_is_seen(string what, string expected)
    {
        var after = Open(Rich(m =>
        {
            switch (what)
            {
                case "precedence": m.Tables["Grupo"].CalculationGroup.Precedence = 5; break;
                case "sql": ((QueryPartitionSource)m.Tables["Sql"].Partitions[0].Source).Query = "select 2"; break;
                case "server": ((ProviderDataSource)m.DataSources[0]).ConnectionString = "Data Source=srv2;Initial Catalog=vendas"; break;
                case "refresh": ((BasicRefreshPolicy)m.Tables["Parcial"].RefreshPolicy).RollingWindowPeriods = 2; break;
                default: m.Relationships[0].RelyOnReferentialIntegrity = true; break;
            }
        }));
        var change = Assert.Single(Changes(Open(Rich()), after));
        Assert.Equal((ChangeImpact.Numbers, expected), (change.Impact, Assert.Single(change.Properties).Name));
        Assert.DoesNotContain("srv", System.Text.Json.JsonSerializer.Serialize(after));
        // A fingerprint, of the same size whatever it was made of.
        var print = after.FindTable("Sql")!.SourcePrint!;
        Assert.DoesNotContain("srv", print);
        Assert.Equal(Print.Of("x").Length, print.Length);
    }

    [Fact]
    public void Tmdl_gives_the_snapshot_and_says_it_came_from_files()
    {
        var model = ProjectModelReader.FromTmdl(All);

        Assert.Equal((ModelSource.ProjectFiles, 1606, "pt-BR", true), (model.Source, model.CompatibilityLevel, model.Culture, model.AutoDateTimeEnabled));
        var sales = model.FindTable("vendas")!;
        Assert.Equal("O que foi vendido", sales.Description);
        Assert.Equal(["Total vendido", "Nome"], sales.Measures.Select(m => m.Name));
        Assert.Equal(("SUM ( Vendas[Valor] )", "#,0", null), (sales.Measures[0].Expression, sales.Measures[0].FormatString, sales.Measures[0].ErrorMessage));
        Assert.Equal("Vendas[Valor] * 2", sales.Columns.Single(c => c.Name == "Dobro").Expression);
        Assert.Equal((TableKind.Calculated, "CALENDARAUTO()"), (model.FindTable("Calendário")!.Kind, model.FindTable("Calendário")!.Expression));
        Assert.Equal(("Vendas", "Data", "Calendário", "Date"), Assert.Single(model.Relationships) is var r ? (r.FromTable, r.FromColumn, r.ToTable, r.ToColumn) : default);
        Assert.Equal("Vendas[Valor] > 0", Assert.Single(Assert.Single(model.Roles).TablePermissions).FilterExpression);
    }

    [Fact]
    public void What_the_files_do_not_say_is_unknown_and_not_an_error()
    {
        var model = ProjectModelReader.FromTmdl(All);

        Assert.Equal("Unknown", model.AllMeasures.First().DataType);
        Assert.Equal(["Date", "Dobro"], model.AllColumns.Where(c => c.DataType == "Unknown").Select(c => c.Name).Order());
        Assert.Equal("Double", model.AllColumns.Single(c => c.Name == "Valor").DataType);
    }

    [Fact]
    public void The_older_format_gives_the_same_snapshot()
    {
        var folder = Directory.CreateTempSubdirectory("pbiq-tmdl").FullName;
        try
        {
            foreach (var d in All)
            {
                var path = Path.Combine(folder, d.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, d.Text);
            }
            var database = TmdlSerializer.DeserializeDatabaseFromFolder(folder);
            (database.Name, database.ID) = ("a", "a"); // the library only reads back what has a name
            var bim = Microsoft.AnalysisServices.Tabular.JsonSerializer.SerializeDatabase(database);
            Assert.Contains("\"name\": \"a\",", bim);
            var unnamed = System.Text.RegularExpressions.Regex.Replace(bim, "\"(name|id)\": \"a\",\\s*", ""); // Power BI Desktop leaves the name out
            Assert.Equal(Json(ProjectModelReader.FromBim(bim)), Json(ProjectModelReader.FromBim(unnamed)));

            static string Json(ModelSnapshot m) => System.Text.Json.JsonSerializer.Serialize(m with { DatabaseId = "", DatabaseName = "" });
            Assert.Equal(Json(ProjectModelReader.FromTmdl(All)), Json(ProjectModelReader.FromBim(bim)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_broken_file_is_named_with_the_line()
    {
        var broken = Sales with { Text = Sales.Text + "\n\tcoisaerrada xyz\n" };
        var ex = Assert.Throws<ProjectModelException>(() => ProjectModelReader.FromTmdl([Database, Model, broken]));

        Assert.Equal(@"tables\Vendas.tmdl", ex.Document);
        Assert.Equal(broken.Text.Split('\n').ToList().FindIndex(l => l.Contains("coisaerrada")) + 1, ex.Line);
        Assert.Equal($"tables\\Vendas.tmdl, linha {ex.Line}: esta linha não pôde ser entendida.", ex.Message);
    }

    [Theory]
    [InlineData("expression Api = \"S3gredo\"", "expresion Api = \"S3gredo\"")]
    [InlineData("\t\t\tBanco = \"pwd=S3gredo\"", "Banco = \"pwd=S3gredo\"")]
    [InlineData("\tlineageTag: 1", "\tlineageTag: 1\n\tkind: S3gredo")]
    public void The_text_of_a_broken_file_never_reaches_the_error(string right, string wrong)
    {
        const string queries = "expression Api = \"S3gredo\"\n\tlineageTag: 1\n\nexpression Base =\n\t\tlet\n\t\t\tBanco = \"pwd=S3gredo\"\n\t\tin\n\t\t\tBanco\n\tlineageTag: 2\n";
        Assert.NotEmpty(ProjectModelReader.FromTmdl([Database, Model, Sales, new("expressions.tmdl", queries)]).Tables);

        var ex = Assert.Throws<ProjectModelException>(() => ProjectModelReader.FromTmdl([Database, Model, Sales, new("expressions.tmdl", queries.Replace(right, wrong))]));
        Assert.DoesNotContain("S3gredo", ex.ToString());
        Assert.StartsWith("expressions.tmdl, linha ", ex.Message);
    }

    [Theory]
    [InlineData("{\"model\":{\"expressions\":[{\"name\":\"a\",\"kind\":\"S3gredo\",\"expression\":\"S3gredo\"}]}}")]
    [InlineData("{\"model\":{\"S3gredo\":1}}")]
    [InlineData("{\"model\":{\"expressions\":\"S3gredo\n")]
    public void The_text_of_a_broken_model_bim_never_reaches_the_error(string json) =>
        Assert.DoesNotContain("S3gredo", Assert.Throws<ProjectModelException>(() => ProjectModelReader.FromBim(json)).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("{ isto não é json")]
    [InlineData("{ }")]
    [InlineData("[1]")]
    public void Another_text_in_model_bim_is_explained(string json) =>
        Assert.NotEmpty(Assert.Throws<ProjectModelException>(() => ProjectModelReader.FromBim(json)).Message);

    [Fact]
    public void An_error_in_the_json_says_the_line()
    {
        var ex = Assert.Throws<ProjectModelException>(() => ProjectModelReader.FromBim("{\n  \"model\": {\n    oops\n"));
        Assert.Equal("model.bim, linha 3: o arquivo não é um JSON válido.", ex.Message);
        Assert.Equal(3, ex.Line);
    }

    [Fact]
    public void A_relationship_with_a_table_that_is_not_there_or_no_file_at_all_is_explained()
    {
        Assert.NotEmpty(Assert.Throws<ProjectModelException>(() => ProjectModelReader.FromTmdl([])).Message);
        Assert.NotEmpty(Assert.Throws<ProjectModelException>(() => ProjectModelReader.FromTmdl([Database, Model, Relationships])).Message);
    }
}
