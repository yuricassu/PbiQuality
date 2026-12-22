using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

/// <summary>Columns and tables: the part of rule 2 approved for version 1.6.0.</summary>
public class ModelWriterColumnTests
{
    private static Model BuildModel()
    {
        var db = new Database
        {
            Name = "db", ID = "db-id", CompatibilityLevel = 1601,
            CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI,
        };
        db.Model = new Model { Name = "Model" };
        var t = new Table { Name = "vendas" };
        t.Partitions.Add(new Partition { Name = "p", Source = new MPartitionSource { Expression = "let x = 1 in x" } });
        var year = new DataColumn { Name = "ano", DataType = DataType.Int64, SourceColumn = "ano", SummarizeBy = AggregateFunction.Sum, FormatString = "0" };
        year.Annotations.Add(new Annotation { Name = "SummarizationSetBy", Value = "Automatic" });
        t.Columns.Add(year);
        t.Columns.Add(new CalculatedColumn { Name = "dobro", Expression = "[ano] * 2", SummarizeBy = AggregateFunction.Sum });
        t.Measures.Add(new Measure { Name = "ano total", Expression = "1" });
        db.Model.Tables.Add(t);
        return db.Model;
    }

    private static string Serialize(Model model) => JsonSerializer.SerializeDatabase((Database)model.Database);

    [Fact]
    public void Rule_2_lists_every_property_that_can_be_written() =>
        // A new value here means a new rule 2 in CLAUDE.md, approved by the user before the code.
        Assert.Equal(
            ["Expression", "FormatString", "Description", "ColumnIsHidden", "ColumnSummarizeBy", "ColumnDescription", "TableDescription",
                "MeasureDisplayFolder", "ColumnFormatString"], // the last two approved for 1.6.1
            Enum.GetNames<ModelProperty>());

    [Theory]
    [InlineData("ano", ModelProperty.ColumnIsHidden, "false", "true")]
    [InlineData("ano", ModelProperty.ColumnSummarizeBy, "Sum", "None")]
    [InlineData("ano", ModelProperty.ColumnDescription, "", "Ano da venda.\nDo pedido.")]
    [InlineData("dobro", ModelProperty.ColumnIsHidden, "false", "true")]
    [InlineData("dobro", ModelProperty.ColumnSummarizeBy, "Sum", "None")]
    [InlineData("dobro", ModelProperty.ColumnDescription, "", "O dobro.")]
    [InlineData("", ModelProperty.TableDescription, "", "Uma linha por venda.")]
    [InlineData("ano", ModelProperty.ColumnFormatString, "0", "#,0")]
    [InlineData("dobro", ModelProperty.ColumnFormatString, "", "#,0.00")]
    [InlineData("ano total", ModelProperty.MeasureDisplayFolder, "", @"Vendas\YTD")]
    public void Only_the_requested_property_changes_in_the_whole_model_and_undo_brings_it_back(string name, ModelProperty property, string before, string after)
    {
        var (model, expected) = (BuildModel(), BuildModel());
        var table = expected.Tables["vendas"];
        switch (property)
        {
            case ModelProperty.ColumnIsHidden: table.Columns[name].IsHidden = true; break;
            case ModelProperty.ColumnSummarizeBy: table.Columns[name].SummarizeBy = AggregateFunction.None; break;
            case ModelProperty.ColumnDescription: table.Columns[name].Description = after; break;
            case ModelProperty.ColumnFormatString: table.Columns[name].FormatString = after; break;
            case ModelProperty.MeasureDisplayFolder: table.Measures[name].DisplayFolder = after; break;
            default: table.Description = after; break;
        }
        var original = Serialize(model);
        var change = new ModelChange("vendas", name, before, after, property);

        Assert.Single(ModelChangeApplier.Stage(model, [change]).Applied);
        Assert.NotEqual(original, Serialize(model));
        Assert.Equal(Serialize(expected), Serialize(model)); // annotations included: SummarizationSetBy stays as it was

        Assert.Single(ModelChangeApplier.Stage(model, [change.Reverse()]).Applied);
        Assert.Equal(original, Serialize(model));
    }

    [Theory]
    [InlineData(ModelProperty.ColumnIsHidden, "true", "false")]
    [InlineData(ModelProperty.ColumnSummarizeBy, "Count", "None")]
    [InlineData(ModelProperty.ColumnDescription, "outra", "nova")]
    [InlineData(ModelProperty.ColumnFormatString, "0.00", "#,0")]
    public void What_changed_since_the_read_is_left_alone(ModelProperty property, string before, string after)
    {
        var model = BuildModel();
        var original = Serialize(model);
        var result = ModelChangeApplier.Stage(model, [new("vendas", "ano", before, after, property), new("vendas", "sumiu", before, after, property)]);
        Assert.Equal([SkipReason.ChangedSinceRead, SkipReason.NotFound], result.Skipped.Select(s => s.Reason));
        Assert.Equal(original, Serialize(model));
    }

    [Fact]
    public void A_folder_changed_since_the_read_is_left_alone()
    {
        var model = BuildModel();
        var measure = model.Tables.SelectMany(t => t.Measures).First();
        measure.DisplayFolder = "Outra";
        var original = Serialize(model);
        var result = ModelChangeApplier.Stage(model, [new(measure.Table.Name, measure.Name, "Vendas", "Margem", ModelProperty.MeasureDisplayFolder)]);
        Assert.Equal([SkipReason.ChangedSinceRead], result.Skipped.Select(s => s.Reason));
        Assert.Equal(original, Serialize(model));
    }

    [Fact]
    public void Tables_that_power_bi_keeps_are_protected()
    {
        var model = BuildModel();
        var group = new Table { Name = "grupo", CalculationGroup = new CalculationGroup() };
        group.Columns.Add(new DataColumn { Name = "c", DataType = DataType.String, SourceColumn = "c" });
        var parameter = new Table { Name = "parametro" };
        var field = new DataColumn { Name = "c", DataType = DataType.String, SourceColumn = "c" };
        field.ExtendedProperties.Add(new JsonExtendedProperty { Name = "ParameterMetadata", Value = "{\"version\":3}" });
        parameter.Columns.Add(field);
        var date = new Table { Name = "LocalDateTable_1", ShowAsVariationsOnly = true };
        date.Columns.Add(new DataColumn { Name = "c", DataType = DataType.String, SourceColumn = "c" });
        foreach (var t in new[] { group, parameter, date }) model.Tables.Add(t);
        var before = Serialize(model);

        var changes = new[] { "grupo", "parametro", "LocalDateTable_1" }.SelectMany(t => new ModelChange[]
        {
            new(t, "c", "false", "true", ModelProperty.ColumnIsHidden), new(t, "", "", "texto", ModelProperty.TableDescription),
        }).ToList();
        var result = ModelChangeApplier.Stage(model, changes);

        Assert.Empty(result.Applied);
        Assert.All(result.Skipped, s => Assert.Equal(SkipReason.Protected, s.Reason));
        Assert.Equal(before, Serialize(model));
        // The page asks the snapshot, the writer asks the model: both must say the same.
        var snapshot = TomSnapshotMapper.Map(model);
        Assert.Equal(["grupo", "parametro", "LocalDateTable_1"], snapshot.Tables.Where(ModelValues.IsProtected).Select(t => t.Name));
    }

    [Theory]
    [InlineData("ano", ModelProperty.ColumnIsHidden, "false", "sim")]
    [InlineData("ano", ModelProperty.ColumnSummarizeBy, "Sum", "Soma")]
    [InlineData("ano", ModelProperty.ColumnSummarizeBy, "Sum", "2")]
    [InlineData("ano", ModelProperty.TableDescription, "", "de quem?")]
    [InlineData("", ModelProperty.ColumnDescription, "", "de quem?")]
    [InlineData("", ModelProperty.Description, "", "de quem?")]
    public void A_wrong_value_or_object_refuses_all_of_it(string name, ModelProperty property, string before, string after)
    {
        var model = BuildModel();
        var original = Serialize(model);
        Assert.Throws<ArgumentOutOfRangeException>(() => ModelChangeApplier.Stage(model,
            [new("vendas", "ano", "false", "true", ModelProperty.ColumnIsHidden), new("vendas", name, before, after, property)]));
        Assert.Equal(original, Serialize(model));
    }

    [Fact]
    public void Every_summarization_of_the_engine_can_be_restored() =>
        Assert.All(Enum.GetNames<AggregateFunction>(), f => Assert.True(new ModelChange("t", "c", f, "None", ModelProperty.ColumnSummarizeBy).IsValid, f));

    [Theory]
    [InlineData("", @"A\B", true)]
    [InlineData("A", "", true)]        // out of the folder
    [InlineData("A;B", "C;B", true)]   // renaming one of its two folders
    [InlineData("A", "A;B", false)]    // the tool never puts a measure in two folders
    [InlineData("A", "A\nB", false)]
    public void A_folder_is_offered_without_adding_a_second_one(string before, string after, bool offered)
    {
        var change = new ModelChange("t", "m", before, after, ModelProperty.MeasureDisplayFolder);
        Assert.Equal((offered, true, true), (change.IsOffered, change.IsValid, change.Reverse().IsValid)); // whatever the model had can come back
    }

    [Fact]
    public void The_factories_take_the_value_read()
    {
        var c = new Core.Model.ColumnSnapshot { Table = "vendas", Name = "ano", DataType = "Int64", SummarizeBy = "Sum" };
        Assert.Equal(new ModelChange("vendas", "ano", "false", "true", ModelProperty.ColumnIsHidden), ModelChange.Hide(c));
        Assert.Equal(new ModelChange("vendas", "ano", "Sum", "None", ModelProperty.ColumnSummarizeBy), ModelChange.DoNotSummarize(c));
        Assert.Equal(new ModelChange("vendas", "ano", "", "x", ModelProperty.ColumnDescription), ModelChange.ForDescription(c, "x"));
        Assert.Equal(new ModelChange("vendas", "", "", "x", ModelProperty.TableDescription), ModelChange.ForDescription(new Core.Model.TableSnapshot { Name = "vendas" }, "x"));
        Assert.Equal(new ModelChange("vendas", "ano", "", "0", ModelProperty.ColumnFormatString), ModelChange.ForFormat(c, "0"));
        var m = new Core.Model.MeasureSnapshot { Table = "vendas", Name = "a", Expression = "1", DisplayFolder = "A" };
        Assert.Equal(new ModelChange("vendas", "a", "A", "B", ModelProperty.MeasureDisplayFolder), ModelChange.ForFolder(m, "B"));
        Assert.All(new[] { ModelChange.Hide(c), ModelChange.DoNotSummarize(c) }, change => Assert.Equal((true, false), (change.IsOffered, change.Reverse().IsOffered)));
    }
}
