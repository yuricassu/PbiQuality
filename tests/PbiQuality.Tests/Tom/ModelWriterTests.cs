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
}
