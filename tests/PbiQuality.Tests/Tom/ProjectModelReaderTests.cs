using System.IO;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core.Model;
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
