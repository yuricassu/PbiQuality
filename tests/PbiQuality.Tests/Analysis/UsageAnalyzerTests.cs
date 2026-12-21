using PbiQuality.Analysis.Usage;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Analysis;

public class UsageAnalyzerTests
{
    private static ColumnSnapshot Col(string table, string name, string? sortBy = null, bool hidden = false, string? expression = null) =>
        new() { Table = table, Name = name, DataType = "String", SortByColumn = sortBy, IsHidden = hidden, Expression = expression, Kind = expression is null ? ColumnKind.Data : ColumnKind.Calculated };

    private static MeasureSnapshot M(string name, string dax) => new() { Table = "medidas", Name = name, Expression = dax };

    private static ModelSnapshot Model(
        IReadOnlyList<MeasureSnapshot>? measures = null,
        IReadOnlyList<RoleSnapshot>? roles = null,
        IReadOnlyList<TableSnapshot>? extraTables = null) => new()
    {
        DatabaseName = "db",
        DatabaseId = "id",
        Tables =
        [
            new()
            {
                Name = "vendas", Kind = TableKind.Query,
                Columns = [Col("vendas", "valor"), Col("vendas", "id produto"), Col("vendas", "obs"), Col("vendas", "margem", expression: "vendas[valor] * 0.1")],
            },
            new()
            {
                Name = "produto", Kind = TableKind.Query,
                Columns = [Col("produto", "id"), Col("produto", "mes", sortBy: "mes num"), Col("produto", "mes num"), Col("produto", "fornecedor")],
            },
            new() { Name = "medidas", Kind = TableKind.Query, Measures = measures ?? [] },
            new() { Name = "sobra", Kind = TableKind.Query, Columns = [Col("sobra", "x")] },
            .. extraTables ?? [],
        ],
        Relationships =
        [
            new() { Name = "r", FromTable = "vendas", FromColumn = "id produto", ToTable = "produto", ToColumn = "id", FromCardinality = "Many", ToCardinality = "One", CrossFilteringBehavior = "OneDirection" },
        ],
        Roles = roles ?? [],
    };

    private static ReportUsage Report(params FieldRef[] fields) =>
        new("x.pbix", ReportFormat.PbixLegacy, DateTime.Now,
            fields.Select(f => new FieldUse(f, new UsageLocation(UsageSource.Visual, "Home", "card"))).ToList());

    private static UsageStatus StatusOf(UsageAnalysis a, string type, string? table, string name) =>
        a.Find(type, table, name)?.Status ?? throw new InvalidOperationException($"{table}[{name}] não está na análise");

    [Fact]
    public void Measure_in_visual_pulls_its_dax_dependencies()
    {
        var model = Model([M("Total", "SUM ( vendas[valor] )"), M("Dobro", "[Total] * 2")]);
        var a = UsageAnalyzer.Analyze(model, Report(new FieldRef("medidas", "Dobro", FieldKind.Measure)));

        Assert.Equal(UsageStatus.InReport, StatusOf(a, ObjectTypes.Measure, "medidas", "Dobro"));
        Assert.Equal(UsageStatus.Indirect, StatusOf(a, ObjectTypes.Measure, "medidas", "Total"));
        Assert.Equal(UsageStatus.Indirect, StatusOf(a, ObjectTypes.Column, "vendas", "valor"));
        Assert.Equal("Usado por [Dobro].", a.Find(ObjectTypes.Measure, null, "Total")!.Reason);
    }

    [Fact]
    public void Measure_created_in_the_report_is_not_missing_and_keeps_what_it_refers_to()
    {
        var model = Model([M("Total", "SUM ( vendas[valor] )"), M("Solta", "1")]);
        var report = Report(
            new FieldRef("vendas", "Margem %", FieldKind.Measure),
            new FieldRef("vendas", "apagada", FieldKind.Measure),
            new FieldRef("vendas", "Margem %", FieldKind.Column)) with
        {
            Measures = [new("vendas", "Margem %", "DIVIDE ( [Total], [Outra do relatório] )"), new("vendas", "Outra do relatório", "COUNTROWS ( produto ) + MAX ( vendas[obs] )")],
        };

        var a = UsageAnalyzer.Analyze(model, report);

        // Only what really does not exist: a measure nobody has, and a column that only shares the name.
        Assert.Equal([("apagada", FieldKind.Measure), ("Margem %", FieldKind.Column)], a.MissingFields.Select(f => (f.Field.Name, f.Field.Kind)));
        Assert.Equal(UsageStatus.InReport, StatusOf(a, ObjectTypes.Measure, "medidas", "Total"));
        Assert.Equal("Medida do relatório Margem %", Assert.Single(a.Find(ObjectTypes.Measure, null, "Total")!.Locations).Describe());
        Assert.Equal(UsageStatus.Indirect, StatusOf(a, ObjectTypes.Column, "vendas", "valor"));
        Assert.Equal(UsageStatus.InReport, StatusOf(a, ObjectTypes.Column, "vendas", "obs"));
        Assert.Equal(UsageStatus.InReport, StatusOf(a, ObjectTypes.Table, null, "produto"));
        Assert.Equal(UsageStatus.Unused, StatusOf(a, ObjectTypes.Measure, "medidas", "Solta"));
    }

    [Fact]
    public void Measure_used_only_by_an_unused_measure_is_an_unused_chain()
    {
        var model = Model([M("Base", "SUM ( vendas[valor] )"), M("Antiga", "[Base] + 1")]);
        var a = UsageAnalyzer.Analyze(model, Report());

        Assert.Equal(UsageStatus.Unused, StatusOf(a, ObjectTypes.Measure, "medidas", "Antiga"));
        Assert.Equal(UsageStatus.UnusedChain, StatusOf(a, ObjectTypes.Measure, "medidas", "Base"));
        Assert.Equal(UsageStatus.UnusedChain, StatusOf(a, ObjectTypes.Column, "vendas", "valor"));
    }

    [Fact]
    public void Reason_names_a_used_referrer_not_an_unused_one()
    {
        // [Antiga] (unused) and [Dobro] (in the report) both use [Total].
        var model = Model([M("Antiga", "[Total] + 1"), M("Dobro", "[Total] * 2"), M("Total", "1")]);
        var a = UsageAnalyzer.Analyze(model, Report(new FieldRef("medidas", "Dobro", FieldKind.Measure)));

        Assert.Equal("Usado por [Dobro].", a.Find(ObjectTypes.Measure, null, "Total")!.Reason);
    }

    [Fact]
    public void Sort_by_column_of_a_used_column_is_used()
    {
        var a = UsageAnalyzer.Analyze(Model(), Report(new FieldRef("produto", "mes", FieldKind.Column)));

        Assert.Equal(UsageStatus.Indirect, StatusOf(a, ObjectTypes.Column, "produto", "mes num"));
    }

    [Fact]
    public void Relationship_and_rls_columns_are_used_by_the_model()
    {
        var roles = new[] { new RoleSnapshot { Name = "r", TablePermissions = [new TablePermissionSnapshot("produto", "produto[fornecedor] = \"A\"")] } };
        var a = UsageAnalyzer.Analyze(Model(roles: roles), Report());

        Assert.Equal(UsageStatus.ByModel, StatusOf(a, ObjectTypes.Column, "vendas", "id produto"));
        Assert.Equal(UsageStatus.ByModel, StatusOf(a, ObjectTypes.Column, "produto", "fornecedor"));
        Assert.Contains("RLS", a.Find(ObjectTypes.Column, "produto", "fornecedor")!.Reason);
    }

    [Fact]
    public void Unused_column_and_table_are_reported_but_not_the_measures_table()
    {
        var a = UsageAnalyzer.Analyze(Model([M("Total", "1")]), Report(new FieldRef("medidas", "Total", FieldKind.Measure)));

        Assert.Equal(UsageStatus.Unused, StatusOf(a, ObjectTypes.Column, "vendas", "obs"));
        Assert.Equal(UsageStatus.Unused, StatusOf(a, ObjectTypes.Table, null, "sobra"));
        Assert.Null(a.Find(ObjectTypes.Table, null, "medidas"));
    }

    [Fact]
    public void Text_in_comments_and_strings_does_not_count_as_use()
    {
        var model = Model([M("Total", "1 -- [Velha]\n & \"[Velha]\""), M("Velha", "2")]);
        var a = UsageAnalyzer.Analyze(model, Report(new FieldRef("medidas", "Total", FieldKind.Measure)));

        Assert.Equal(UsageStatus.Unused, StatusOf(a, ObjectTypes.Measure, "medidas", "Velha"));
    }

    [Fact]
    public void Field_parameter_uses_what_its_nameof_points_to()
    {
        var parameter = new TableSnapshot
        {
            Name = "Parâmetro", Kind = TableKind.FieldParameter,
            Expression = "{ (\"Valor\", NAMEOF ( 'medidas'[Total] ), 0), (\"Fornecedor\", NAMEOF ( produto[fornecedor] ), 1) }",
            Columns = [Col("Parâmetro", "Parâmetro")],
        };
        var a = UsageAnalyzer.Analyze(Model([M("Total", "1")], extraTables: [parameter]), Report(new FieldRef("Parâmetro", "Parâmetro", FieldKind.Column)));

        Assert.Equal(UsageStatus.Indirect, StatusOf(a, ObjectTypes.Measure, "medidas", "Total"));
        Assert.Equal(UsageStatus.Indirect, StatusOf(a, ObjectTypes.Column, "produto", "fornecedor"));
    }

    [Fact]
    public void Field_parameter_keeps_all_its_columns_when_one_is_used()
    {
        var parameter = new TableSnapshot
        {
            Name = "P", Kind = TableKind.FieldParameter,
            Expression = "{ (\"Valor\", NAMEOF ( vendas[valor] ), 0) }",
            Columns = [Col("P", "P", sortBy: "P Pedido"), Col("P", "P Campos", hidden: true), Col("P", "P Pedido", hidden: true)],
        };
        var a = UsageAnalyzer.Analyze(Model(extraTables: [parameter]), Report(new FieldRef("P", "P", FieldKind.Column)));

        Assert.False(a.Find(ObjectTypes.Column, "P", "P Campos")!.IsUnused);
        Assert.False(a.Find(ObjectTypes.Column, "P", "P Pedido")!.IsUnused);
    }

    [Fact]
    public void Field_with_unknown_table_counts_for_every_object_with_that_name()
    {
        var model = Model([M("obs", "1")]);
        var a = UsageAnalyzer.Analyze(model, Report(new FieldRef(FieldRef.UnknownTable, "obs", FieldKind.Column)));

        Assert.Equal(UsageStatus.InReport, StatusOf(a, ObjectTypes.Column, "vendas", "obs"));
        Assert.Equal(UsageStatus.InReport, StatusOf(a, ObjectTypes.Measure, "medidas", "obs"));
        Assert.Empty(a.MissingFields);
    }

    [Fact]
    public void Calculated_column_used_in_report_pulls_its_inputs()
    {
        var a = UsageAnalyzer.Analyze(Model(), Report(new FieldRef("vendas", "margem", FieldKind.Column)));

        Assert.Equal(UsageStatus.Indirect, StatusOf(a, ObjectTypes.Column, "vendas", "valor"));
    }

    [Fact]
    public void When_the_report_measures_cannot_be_read_a_missing_measure_is_not_accused()
    {
        var report = Report(new FieldRef("medidas", "Margem %", FieldKind.Measure), new FieldRef("vendas", "apagada", FieldKind.Column));

        Assert.Equal(2, UsageAnalyzer.Analyze(Model(), report).MissingFields.Count);
        Assert.Equal("apagada", Assert.Single(UsageAnalyzer.Analyze(Model(), report with { MeasuresUnreadable = true }).MissingFields).Field.Name);
    }

    [Fact]
    public void Report_fields_missing_from_the_model_are_listed()
    {
        var a = UsageAnalyzer.Analyze(Model(), Report(new FieldRef("vendas", "coluna apagada", FieldKind.Column)));

        Assert.Single(a.MissingFields);
    }

    [Fact]
    public void Locations_are_kept_for_objects_in_the_report()
    {
        var a = UsageAnalyzer.Analyze(Model(), Report(new FieldRef("produto", "fornecedor", FieldKind.Column)));

        Assert.Equal("Home › card", a.Find(ObjectTypes.Column, "produto", "fornecedor")!.Locations.Single().Describe());
    }
}
