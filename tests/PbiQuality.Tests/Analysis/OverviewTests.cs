using PbiQuality.Analysis.Overview;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Tests.Analysis;

public class OverviewTests
{
    private static MeasureSnapshot Measure(string name, string? format = "#,0", string? description = "d", string? error = null) =>
        new() { Table = "Medidas", Name = name, Expression = "1", FormatString = format, Description = description, ErrorMessage = error };

    private static RelationshipSnapshot Rel(string from, string to, string filter = "OneDirection", string fromCard = "Many", bool active = true) =>
        new()
        {
            Name = $"{from}-{to}",
            FromTable = from, FromColumn = "id",
            ToTable = to, ToColumn = "id",
            FromCardinality = fromCard, ToCardinality = fromCard == "Many" && filter == "M2M" ? "Many" : "One",
            CrossFilteringBehavior = filter == "M2M" ? "OneDirection" : filter,
            IsActive = active,
        };

    private static ModelSnapshot Model(
        IReadOnlyList<MeasureSnapshot>? measures = null,
        IReadOnlyList<RelationshipSnapshot>? relationships = null,
        bool autoDate = false)
    {
        var col = (string table, string name, ColumnKind kind) =>
            new ColumnSnapshot { Table = table, Name = name, DataType = "Int64", Kind = kind, IsHidden = name == "id", SummarizeBy = "None", Description = "d" };

        var tables = new List<TableSnapshot>
        {
            new() { Name = "vendas", Description = "d", Kind = TableKind.Query, Columns = [col("vendas", "id", ColumnKind.Data), col("vendas", "margem", ColumnKind.Calculated)] },
            new() { Name = "produto", Kind = TableKind.Query, Columns = [col("produto", "id", ColumnKind.Data)] },
            // A date column: what automatic date/time creates its hidden tables for.
            new() { Name = "Calendário", Description = "d", Kind = TableKind.Calculated, Columns = [col("Calendário", "Data", ColumnKind.CalculatedTableColumn) with { DataType = "DateTime" }] },
            new() { Name = "Parâmetro", Kind = TableKind.FieldParameter },
            new() { Name = "Medidas", Kind = TableKind.Query, Measures = measures ?? [] },
        };
        if (autoDate)
            tables.Add(new() { Name = "LocalDateTable_1", Kind = TableKind.AutoDate, Columns = [col("LocalDateTable_1", "Date", ColumnKind.Data)] });

        return new ModelSnapshot
        {
            DatabaseName = "db",
            DatabaseId = "id",
            AutoDateTimeEnabled = autoDate,
            Tables = tables,
            // Every data table related by default, so the rules about isolated tables stay quiet.
            Relationships = relationships ?? [Rel("vendas", "produto"), Rel("vendas", "Calendário")],
        };
    }

    [Fact]
    public void Overview_counts_user_objects_only()
    {
        var model = Model(
            measures: [Measure("a"), Measure("b")],
            relationships: [Rel("vendas", "produto"), Rel("vendas", "LocalDateTable_1")],
            autoDate: true);

        var o = ModelOverview.From(model);

        Assert.Equal(5, o.Tables);
        Assert.Equal(3, o.QueryTables);
        Assert.Equal(1, o.CalculatedTables);
        Assert.Equal(1, o.FieldParameters);
        Assert.Equal(1, o.AutoDateTables);
        Assert.Equal(4, o.Columns);
        Assert.Equal(1, o.CalculatedColumns);
        Assert.Equal(2, o.Measures);
        Assert.Equal(1, o.Relationships);
    }

    [Fact]
    public void Clean_model_has_no_observations()
    {
        var model = Model(measures: [Measure("a")]);
        Assert.Empty(Observations.From(model));
    }

    [Fact]
    public void Measure_with_error_is_an_error()
    {
        var model = Model(measures: [Measure("ok"), Measure("quebrada", error: "Coluna não existe")]);

        var o = Assert.Single(Observations.From(model));

        Assert.Equal(Severity.Error, o.Severity);
        Assert.Equal("1 medida com erro", o.Title);
        Assert.Contains("[quebrada]", o.Detail);
        Assert.Equal(ObservationArea.Measures, o.Area);
    }

    [Fact]
    public void Relationship_facts()
    {
        var model = Model(relationships:
        [
            Rel("vendas", "produto", filter: "BothDirections"),
            Rel("vendas", "Calendário", active: false),
            Rel("vendas", "Parâmetro", filter: "M2M"),
        ]);

        var titles = Observations.From(model).Select(o => o.Title).ToList();

        Assert.Contains("1 relacionamento bidirecional", titles);
        Assert.Contains("1 relacionamento inativo sem USERELATIONSHIP", titles);
        Assert.Contains("1 relacionamento muitos-para-muitos", titles);
    }

    [Fact]
    public void Auto_date_relationships_are_ignored()
    {
        var model = Model(relationships: [Rel("vendas", "produto"), Rel("vendas", "Calendário"), Rel("vendas", "LocalDateTable_1", active: false)], autoDate: true);

        var obs = Observations.From(model);

        Assert.DoesNotContain(obs, o => o.Area == ObservationArea.Relationships);
        var auto = Assert.Single(obs);
        Assert.Equal("Data/hora automática ligada", auto.Title);
        Assert.Contains("1 tabela de data oculta", auto.Detail);
    }

    [Fact]
    public void Measures_without_format_and_description_are_counted()
    {
        var model = Model(measures:
        [
            Measure("a", format: null, description: null),
            Measure("b", format: null),
            Measure("c"),
        ]);

        var titles = Observations.From(model).Select(o => o.Title).ToList();

        Assert.Contains("2 medidas sem formato", titles);
        Assert.Contains("1 medida sem descrição útil", titles);
    }

    [Fact]
    public void Dynamic_format_counts_as_formatted()
    {
        var m = Measure("a", format: null) with { FormatStringExpression = "\"0%\"" };
        Assert.Empty(Observations.From(Model(measures: [m])));
    }

    [Fact]
    public void Errors_come_first_and_long_lists_are_shortened()
    {
        var measures = Enumerable.Range(1, 5).Select(i => Measure($"m{i}", error: "x")).ToList();
        var model = Model(measures: measures, relationships: [Rel("vendas", "produto", filter: "BothDirections")]);

        var obs = Observations.From(model);

        Assert.Equal(Severity.Error, obs[0].Severity);
        Assert.EndsWith("e mais 2", obs[0].Detail);
    }
}
