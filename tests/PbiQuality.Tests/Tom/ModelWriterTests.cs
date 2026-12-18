using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

public class ModelWriterTests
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
        t.Columns.Add(new DataColumn { Name = "valor", DataType = DataType.Decimal, SourceColumn = "valor" });
        t.Measures.Add(new Measure { Name = "total", Expression = "sum(vendas[valor])", FormatString = "#,0", Description = "d" });
        t.Measures.Add(new Measure { Name = "dobro", Expression = "[total]*2" });
        db.Model.Tables.Add(t);
        return db.Model;
    }

    [Fact]
    public void Stage_sets_only_the_expression_of_unchanged_measures()
    {
        var model = BuildModel();
        var changes = new[]
        {
            new MeasureChange("vendas", "total", "sum(vendas[valor])", "SUM ( vendas[valor] )"),
            new MeasureChange("vendas", "dobro", "[total] * 3", "[total] * 2"),
            new MeasureChange("vendas", "sumiu", "1", "1"),
        };

        var result = MeasureChangeApplier.Stage(model, changes);

        Assert.Equal([changes[0]], result.Applied);
        Assert.Equal([(changes[1], SkipReason.ChangedSinceRead), (changes[2], SkipReason.NotFound)],
            result.Skipped.Select(s => (s.Change, s.Reason)));

        var total = model.Tables["vendas"].Measures["total"];
        Assert.Equal(("SUM ( vendas[valor] )", "#,0", "d"), (total.Expression, total.FormatString, total.Description));
        Assert.Equal("[total]*2", model.Tables["vendas"].Measures["dobro"].Expression);
    }

    [Fact]
    public void Reverse_restores_the_original()
    {
        var model = BuildModel();
        var change = new MeasureChange("vendas", "total", "sum(vendas[valor])", "SUM ( vendas[valor] )");

        MeasureChangeApplier.Stage(model, [change]);
        var undo = MeasureChangeApplier.Stage(model, [change.Reverse()]);

        Assert.Single(undo.Applied);
        Assert.Equal("sum(vendas[valor])", model.Tables["vendas"].Measures["total"].Expression);
    }

    [Fact]
    public void Empty_list_applies_nothing()
    {
        var result = MeasureChangeApplier.Stage(BuildModel(), []);
        Assert.Empty(result.Applied);
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public void Missing_table_is_not_found()
    {
        var change = new MeasureChange("nao existe", "total", "a", "b");
        Assert.Equal(SkipReason.NotFound, Assert.Single(MeasureChangeApplier.Stage(BuildModel(), [change]).Skipped).Reason);
    }

    [Fact]
    public void Only_localhost_is_accepted() =>
        Assert.Throws<ArgumentException>(() => ModelWriter.Apply("servidor.empresa.com:1234", "db", []));

    private static Measure Dobro(Model model) => model.Tables["vendas"].Measures["dobro"];

    private static string Serialize(Model model) => JsonSerializer.SerializeDatabase((Database)model.Database);

    [Theory]
    [InlineData(MeasureProperty.Expression, "[total]*2", "[total] * 2")]
    [InlineData(MeasureProperty.FormatString, "", "\"R$\"\\ #,0.00;-\"R$\"\\ #,0.00;\"R$\"\\ #,0.00")]
    [InlineData(MeasureProperty.Description, "", "Média de preço,\nsem devoluções")]
    public void Only_the_requested_property_changes_in_the_whole_model(MeasureProperty property, string before, string after)
    {
        var model = BuildModel();
        var expected = BuildModel();
        switch (property)
        {
            case MeasureProperty.Expression: Dobro(expected).Expression = after; break;
            case MeasureProperty.FormatString: Dobro(expected).FormatString = after; break;
            default: Dobro(expected).Description = after; break;
        }
        var original = Serialize(model);

        var result = MeasureChangeApplier.Stage(model, [new MeasureChange("vendas", "dobro", before, after, property)]);

        Assert.Single(result.Applied);
        Assert.NotEqual(original, Serialize(model));
        Assert.Equal(Serialize(expected), Serialize(model));
    }

    [Theory]
    [InlineData(MeasureProperty.FormatString, "#,0.00")]
    [InlineData(MeasureProperty.Description, "texto")]
    public void Undo_brings_back_a_measure_without_format_or_description(MeasureProperty property, string after)
    {
        var model = BuildModel();
        var original = Serialize(model);
        var change = new MeasureChange("vendas", "dobro", "", after, property);

        MeasureChangeApplier.Stage(model, [change]);
        Assert.Single(MeasureChangeApplier.Stage(model, [change.Reverse()]).Applied);

        Assert.Equal(original, Serialize(model));
    }

    [Theory]
    [InlineData(MeasureProperty.FormatString)]
    [InlineData(MeasureProperty.Description)]
    public void A_value_set_since_the_read_is_never_overwritten(MeasureProperty property)
    {
        var model = BuildModel(); // "total" has a format and a description; the preview believed it had none
        var result = MeasureChangeApplier.Stage(model, [new MeasureChange("vendas", "total", "", "novo", property)]);

        Assert.Equal(SkipReason.ChangedSinceRead, Assert.Single(result.Skipped).Reason);
        var total = model.Tables["vendas"].Measures["total"];
        Assert.Equal(("#,0", "d"), (total.FormatString, total.Description));
    }

    [Fact]
    public void Each_property_is_checked_on_its_own_and_both_can_go_together()
    {
        var model = BuildModel();
        Dobro(model).Expression = "[total]*3"; // edited in the Desktop after the read

        var result = MeasureChangeApplier.Stage(model,
        [
            new MeasureChange("vendas", "dobro", "", "#,0", MeasureProperty.FormatString),
            new MeasureChange("vendas", "dobro", "", "texto", MeasureProperty.Description),
            new MeasureChange("vendas", "dobro", "[total]*2", "[total] * 2"),
        ]);

        Assert.Equal([MeasureProperty.FormatString, MeasureProperty.Description], result.Applied.Select(c => c.Property));
        Assert.Equal(SkipReason.ChangedSinceRead, Assert.Single(result.Skipped).Reason);
        Assert.Equal(("[total]*3", "#,0", "texto"), (Dobro(model).Expression, Dobro(model).FormatString, Dobro(model).Description));
    }

    [Fact]
    public void A_dynamic_format_is_never_replaced_but_the_description_can_be_written()
    {
        var model = BuildModel();
        Dobro(model).FormatStringDefinition = new FormatStringDefinition { Expression = "\"0\"" };

        var result = MeasureChangeApplier.Stage(model,
        [
            new MeasureChange("vendas", "dobro", "", "#,0", MeasureProperty.FormatString),
            new MeasureChange("vendas", "dobro", "", "texto", MeasureProperty.Description),
        ]);

        Assert.Equal(SkipReason.DynamicFormat, Assert.Single(result.Skipped).Reason);
        Assert.Equal("\"0\"", Dobro(model).FormatStringDefinition.Expression);
        Assert.True(string.IsNullOrEmpty(Dobro(model).FormatString));
        Assert.Equal("texto", Dobro(model).Description);
    }

    [Fact]
    public void Blank_counts_as_no_value_for_format_and_description_but_not_for_the_expression()
    {
        var model = BuildModel();
        Dobro(model).Description = "  "; // the snapshot reads both as null
        Dobro(model).FormatString = " ";
        Dobro(model).Expression = " ";

        var result = MeasureChangeApplier.Stage(model,
        [
            new MeasureChange("vendas", "dobro", "", "texto", MeasureProperty.Description),
            new MeasureChange("vendas", "dobro", "", "#,0", MeasureProperty.FormatString),
            new MeasureChange("vendas", "dobro", "", "1"),
        ]);

        Assert.Equal([MeasureProperty.Description, MeasureProperty.FormatString], result.Applied.Select(c => c.Property));
        Assert.Equal(MeasureProperty.Expression, Assert.Single(result.Skipped).Change.Property);
    }

    [Fact]
    public void An_unknown_property_is_refused_and_nothing_is_staged()
    {
        var model = BuildModel();
        var original = Serialize(model);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MeasureChangeApplier.Stage(model,
            [
                new MeasureChange("vendas", "dobro", "", "texto", MeasureProperty.Description),
                new MeasureChange("vendas", "dobro", "", "x", (MeasureProperty)99),
            ]));
        Assert.Equal(original, Serialize(model));
    }

    [Fact]
    public void The_factories_take_the_value_read_and_the_right_property()
    {
        var m = new PbiQuality.Core.Model.MeasureSnapshot { Table = "vendas", Name = "dobro", Expression = "1", Description = "antes" };
        Assert.Equal(new MeasureChange("vendas", "dobro", "", "#,0", MeasureProperty.FormatString), MeasureChange.ForFormat(m, "#,0"));
        Assert.Equal(new MeasureChange("vendas", "dobro", "antes", "depois", MeasureProperty.Description), MeasureChange.ForDescription(m, "depois"));
    }
}
