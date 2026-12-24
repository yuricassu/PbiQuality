using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core.Model;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

/// <summary>Builds TOM models in memory (no server) and checks the snapshot.</summary>
public class TomSnapshotMapperTests
{
    // Power BI Desktop names its database with a GUID, not the .pbix name.
    private const string DesktopDbName = "7c1f4e0a-2b8d-4f6e-9a35-1d2c3b4a5f60";

    private static Model BuildModel(int compatibilityLevel = 1601)
    {
        var db = new Database
        {
            Name = DesktopDbName,
            ID = "db-guid",
            CompatibilityLevel = compatibilityLevel,
            CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI,
        };
        var model = new Model { Name = "Model", Culture = "pt-BR" };
        db.Model = model;

        var sales = new Table { Name = "Sales", LineageTag = "tag-sales" };
        sales.Partitions.Add(new Partition { Name = "p", Mode = ModeType.Import, Source = new MPartitionSource { Expression = "let x = 1 in x" } });
        var amount = new DataColumn { Name = "Amount", DataType = DataType.Decimal, SourceColumn = "Amount", SummarizeBy = AggregateFunction.Sum, FormatString = "#,0.00" };
        var dateKey = new DataColumn { Name = "DateKey", DataType = DataType.Int64, SourceColumn = "DateKey", IsHidden = true, LineageTag = "tag-key" };
        var margin = new CalculatedColumn { Name = "Margin", DataType = DataType.Decimal, Expression = "Sales[Amount] * 0.1" };
        sales.Columns.Add(amount);
        sales.Columns.Add(dateKey);
        sales.Columns.Add(margin);
        sales.Measures.Add(new Measure
        {
            Name = "Total Sales",
            LineageTag = "tag-total",
            Expression = "SUM ( Sales[Amount] )",
            FormatString = "#,0",
            DisplayFolder = "Base",
            Description = "Soma das vendas",
        });
        sales.Measures.Add(new Measure { Name = "Dynamic", Expression = "1", FormatStringDefinition = new FormatStringDefinition { Expression = "\"0%\"" } });
        model.Tables.Add(sales);

        var date = new Table { Name = "Date" };
        date.Partitions.Add(new Partition { Name = "p", Source = new CalculatedPartitionSource { Expression = "CALENDARAUTO()" } });
        var dDate = new CalculatedTableColumn { Name = "Date", DataType = DataType.DateTime, SourceColumn = "[Date]", IsKey = true };
        var dKey = new CalculatedTableColumn { Name = "DateKey", DataType = DataType.Int64, SourceColumn = "[DateKey]" };
        var monthName = new CalculatedTableColumn { Name = "Month", DataType = DataType.String, SourceColumn = "[Month]" };
        var monthNo = new CalculatedTableColumn { Name = "MonthNo", DataType = DataType.Int64, SourceColumn = "[MonthNo]" };
        date.Columns.Add(dDate);
        date.Columns.Add(dKey);
        date.Columns.Add(monthName);
        date.Columns.Add(monthNo);
        monthName.SortByColumn = monthNo;
        var h = new Hierarchy { Name = "Calendar" };
        h.Levels.Add(new Level { Name = "Month", Ordinal = 1, Column = monthName });
        h.Levels.Add(new Level { Name = "Date", Ordinal = 2, Column = dDate });
        date.Hierarchies.Add(h);
        model.Tables.Add(date);

        model.Tables.Add(new Table { Name = "LocalDateTable_1234", IsHidden = true, ShowAsVariationsOnly = true });

        model.Relationships.Add(new SingleColumnRelationship
        {
            Name = "r1",
            FromColumn = dateKey,
            FromCardinality = RelationshipEndCardinality.Many,
            ToColumn = dKey,
            ToCardinality = RelationshipEndCardinality.One,
            CrossFilteringBehavior = CrossFilteringBehavior.BothDirections,
        });

        var role = new ModelRole { Name = "Brasil", ModelPermission = ModelPermission.Read };
        model.Roles.Add(role);
        role.TablePermissions.Add(new TablePermission { Table = sales, FilterExpression = "Sales[Amount] > 0" });

        return model;
    }

    [Fact]
    public void Objects_keep_the_id_that_survives_a_rename()
    {
        var sales = TomSnapshotMapper.Map(BuildModel()).FindTable("Sales")!;

        Assert.Equal("tag-sales", sales.LineageTag);
        Assert.Equal("tag-key", sales.Columns.Single(c => c.Name == "DateKey").LineageTag);
        Assert.Null(sales.Columns.Single(c => c.Name == "Amount").LineageTag);
        Assert.Equal("tag-total", sales.Measures.Single(m => m.Name == "Total Sales").LineageTag);
    }

    [Fact]
    public void Maps_database_and_model()
    {
        var s = TomSnapshotMapper.Map(BuildModel());

        Assert.Equal(DesktopDbName, s.DatabaseName);
        Assert.Equal("db-guid", s.DatabaseId);
        Assert.Equal(1601, s.CompatibilityLevel);
        Assert.Equal("pt-BR", s.Culture);
        Assert.True(s.AutoDateTimeEnabled);
        Assert.Equal(["Sales", "Date", "LocalDateTable_1234"], s.Tables.Select(t => t.Name));
    }

    [Fact]
    public void Classifies_tables()
    {
        var s = TomSnapshotMapper.Map(BuildModel());

        var sales = s.FindTable("sales")!;
        Assert.Equal(TableKind.Query, sales.Kind);
        Assert.Equal("Import", sales.StorageMode);

        var date = s.FindTable("Date")!;
        Assert.Equal(TableKind.Calculated, date.Kind);
        Assert.Null(date.StorageMode);
        Assert.Equal("CALENDARAUTO()", date.Expression);

        Assert.Equal(TableKind.AutoDate, s.FindTable("LocalDateTable_1234")!.Kind);
    }

    [Fact]
    public void Maps_columns()
    {
        var s = TomSnapshotMapper.Map(BuildModel());
        var cols = s.FindTable("Sales")!.Columns.ToDictionary(c => c.Name);

        Assert.Equal(ColumnKind.Data, cols["Amount"].Kind);
        Assert.Equal("Decimal", cols["Amount"].DataType);
        Assert.Equal("Sum", cols["Amount"].SummarizeBy);
        Assert.Equal("#,0.00", cols["Amount"].FormatString);
        Assert.True(cols["DateKey"].IsHidden);
        Assert.Equal(ColumnKind.Calculated, cols["Margin"].Kind);
        Assert.Equal("Sales[Amount] * 0.1", cols["Margin"].Expression);
        Assert.All(cols.Values, c => Assert.Equal("Sales", c.Table));

        var date = s.FindTable("Date")!.Columns.ToDictionary(c => c.Name);
        Assert.Equal(ColumnKind.CalculatedTableColumn, date["Month"].Kind);
        Assert.Equal("MonthNo", date["Month"].SortByColumn);
        Assert.True(date["Date"].IsKey);
    }

    [Fact]
    public void Skips_row_number_column()
    {
        // TOM adds a hidden RowNumber column to every table; it must not appear in the snapshot.
        var s = TomSnapshotMapper.Map(BuildModel());
        Assert.DoesNotContain(s.AllColumns, c => c.Name.StartsWith("RowNumber", StringComparison.Ordinal));
    }

    [Fact]
    public void Maps_measures()
    {
        var s = TomSnapshotMapper.Map(BuildModel());
        var m = s.AllMeasures.ToDictionary(x => x.Name);

        Assert.Equal("Sales", m["Total Sales"].Table);
        Assert.Equal("SUM ( Sales[Amount] )", m["Total Sales"].Expression);
        Assert.Equal("#,0", m["Total Sales"].FormatString);
        Assert.Equal("Base", m["Total Sales"].DisplayFolder);
        Assert.Equal("Soma das vendas", m["Total Sales"].Description);
        Assert.Null(m["Total Sales"].ErrorMessage);
        Assert.Equal("\"0%\"", m["Dynamic"].FormatStringExpression);
        Assert.Null(m["Dynamic"].FormatString);
    }

    [Fact]
    public void Maps_hierarchy_levels_in_order()
    {
        var s = TomSnapshotMapper.Map(BuildModel());
        var h = Assert.Single(s.FindTable("Date")!.Hierarchies);
        Assert.Equal(["Month", "Date"], h.LevelColumns);
    }

    [Fact]
    public void Maps_relationships()
    {
        var s = TomSnapshotMapper.Map(BuildModel());
        var r = Assert.Single(s.Relationships);

        Assert.Equal(("Sales", "DateKey", "Date", "DateKey"), (r.FromTable, r.FromColumn, r.ToTable, r.ToColumn));
        Assert.True(r.IsBidirectional);
        Assert.False(r.IsManyToMany);
        Assert.True(r.IsActive);
    }

    [Fact]
    public void Maps_roles()
    {
        var s = TomSnapshotMapper.Map(BuildModel());
        var role = Assert.Single(s.Roles);
        var p = Assert.Single(role.TablePermissions);
        Assert.Equal("Brasil", role.Name);
        Assert.Equal("Sales", p.Table);
        Assert.Equal("Sales[Amount] > 0", p.FilterExpression);
        Assert.Empty(p.HiddenColumns);
    }

    [Fact]
    public void Maps_discourage_implicit_measures()
    {
        var model = BuildModel();
        Assert.False(TomSnapshotMapper.Map(model).DiscourageImplicitMeasures);
        model.DiscourageImplicitMeasures = true;
        Assert.True(TomSnapshotMapper.Map(model).DiscourageImplicitMeasures);
    }

    [Fact]
    public void Maps_calculation_group()
    {
        var model = BuildModel();
        model.DiscourageImplicitMeasures = true;
        var cg = new Table { Name = "Time Intel", CalculationGroup = new CalculationGroup() };
        cg.Columns.Add(new DataColumn { Name = "Item", DataType = DataType.String, SourceColumn = "Name" });
        cg.CalculationGroup.CalculationItems.Add(new CalculationItem { Name = "YTD", Expression = "CALCULATE ( SELECTEDMEASURE (), DATESYTD ( 'Date'[Date] ) )" });
        cg.Partitions.Add(new Partition { Name = "p", Source = new CalculationGroupSource() });
        model.Tables.Add(cg);

        var t = TomSnapshotMapper.Map(model).FindTable("Time Intel")!;

        Assert.Equal(TableKind.CalculationGroup, t.Kind);
        var item = Assert.Single(t.CalculationItems);
        Assert.Equal("YTD", item.Name);
        Assert.StartsWith("CALCULATE", item.Expression);
    }

    [Fact]
    public void Maps_calculation_group_selection_expressions_and_item_format()
    {
        var model = BuildModel(compatibilityLevel: 1605);
        model.DiscourageImplicitMeasures = true;
        var cg = new Table
        {
            Name = "Currency",
            CalculationGroup = new CalculationGroup
            {
                MultipleOrEmptySelectionExpression = new CalculationGroupExpression { Expression = "[Total Sales]" },
                NoSelectionExpression = new CalculationGroupExpression { Expression = "SELECTEDMEASURE ()" },
            },
        };
        cg.Columns.Add(new DataColumn { Name = "Item", DataType = DataType.String, SourceColumn = "Name" });
        cg.CalculationGroup.CalculationItems.Add(new CalculationItem
        {
            Name = "BRL",
            Expression = "SELECTEDMEASURE ()",
            FormatStringDefinition = new FormatStringDefinition { Expression = "\"R$ #,0\"" },
        });
        cg.Partitions.Add(new Partition { Name = "p", Source = new CalculationGroupSource() });
        model.Tables.Add(cg);

        var t = TomSnapshotMapper.Map(model).FindTable("Currency")!;

        Assert.Equal("[Total Sales]", t.MultipleOrEmptySelectionExpression);
        Assert.Equal("SELECTEDMEASURE ()", t.NoSelectionExpression);
        Assert.Equal("\"R$ #,0\"", Assert.Single(t.CalculationItems).FormatStringExpression);
        Assert.Null(t.StorageMode);
    }

    [Fact]
    public void Maps_kpi_and_detail_rows()
    {
        var model = BuildModel();
        var m = model.Tables["Sales"].Measures["Total Sales"];
        m.KPI = new KPI { TargetExpression = "[Goal]", StatusExpression = "IF ( [Total Sales] > [Goal], 1, -1 )", TrendExpression = "0" };
        m.DetailRowsDefinition = new DetailRowsDefinition { Expression = "SELECTCOLUMNS ( Sales, \"Amount\", Sales[Amount] )" };

        var s = TomSnapshotMapper.Map(model).AllMeasures.First(x => x.Name == "Total Sales");

        Assert.Equal("[Goal]", s.KpiTargetExpression);
        Assert.StartsWith("IF", s.KpiStatusExpression);
        Assert.Equal("0", s.KpiTrendExpression);
        Assert.StartsWith("SELECTCOLUMNS", s.DetailRowsExpression);
    }

    [Fact]
    public void Maps_inactive_relationship()
    {
        var model = BuildModel();
        model.Relationships["r1"].IsActive = false;
        Assert.False(Assert.Single(TomSnapshotMapper.Map(model).Relationships).IsActive);
    }

    [Fact]
    public void Auto_date_time_detected_from_annotation_alone()
    {
        var model = BuildModel();
        model.Tables.Remove("LocalDateTable_1234");
        Assert.False(TomSnapshotMapper.Map(model).AutoDateTimeEnabled);

        model.Annotations.Add(new Annotation { Name = "__PBI_TimeIntelligenceEnabled", Value = "1" });
        Assert.True(TomSnapshotMapper.Map(model).AutoDateTimeEnabled);
    }

    [Fact]
    public void Date_table_template_is_auto_date()
    {
        var model = BuildModel();
        model.Tables.Add(new Table { Name = "DateTableTemplate_abc", IsPrivate = true });
        Assert.Equal(TableKind.AutoDate, TomSnapshotMapper.Map(model).FindTable("DateTableTemplate_abc")!.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void User_table_named_like_auto_date_is_a_regular_table(bool hidden)
    {
        var model = BuildModel();
        model.Tables.Add(new Table { Name = "LocalDateTable_Mine", IsHidden = hidden });
        Assert.NotEqual(TableKind.AutoDate, TomSnapshotMapper.Map(model).FindTable("LocalDateTable_Mine")!.Kind);
    }

    [Fact]
    public void Maps_table_description_and_hidden()
    {
        var model = BuildModel();
        model.Tables["Sales"].Description = "Fato de vendas";
        model.Tables["Sales"].IsHidden = true;

        var t = TomSnapshotMapper.Map(model).FindTable("Sales")!;

        Assert.Equal("Fato de vendas", t.Description);
        Assert.True(t.IsHidden);
    }

    [Fact]
    public void Detects_field_parameter()
    {
        var model = BuildModel();
        var fp = new Table { Name = "Metric" };
        fp.Partitions.Add(new Partition { Name = "p", Source = new CalculatedPartitionSource { Expression = "{ (\"Vendas\", NAMEOF ( [Total Sales] ), 0) }" } });
        var col = new CalculatedTableColumn { Name = "Metric Fields", DataType = DataType.String, SourceColumn = "[Value2]" };
        col.ExtendedProperties.Add(new JsonExtendedProperty { Name = "ParameterMetadata", Value = "{\"version\":3,\"kind\":2}" });
        fp.Columns.Add(col);
        model.Tables.Add(fp);

        var t = TomSnapshotMapper.Map(model).FindTable("Metric")!;

        Assert.Equal(TableKind.FieldParameter, t.Kind);
        Assert.Contains("NAMEOF", t.Expression);
    }

    [Fact]
    public void Default_partition_mode_resolves_to_model_default()
    {
        var model = BuildModel();
        model.DefaultMode = ModeType.DirectQuery;
        model.Tables["Sales"].Partitions["p"].Mode = ModeType.Default;

        Assert.Equal("DirectQuery", TomSnapshotMapper.Map(model).FindTable("Sales")!.StorageMode);
    }

    [Fact]
    public void Maps_role_permission_and_object_level_security()
    {
        var model = BuildModel();
        var perm = model.Roles["Brasil"].TablePermissions["Sales"];
        perm.ColumnPermissions.Add(new ColumnPermission { Column = model.Tables["Sales"].Columns["Margin"], MetadataPermission = MetadataPermission.None });
        perm.ColumnPermissions.Add(new ColumnPermission { Column = model.Tables["Sales"].Columns["Amount"], MetadataPermission = MetadataPermission.Read });

        var role = Assert.Single(TomSnapshotMapper.Map(model).Roles);
        var p = Assert.Single(role.TablePermissions);

        Assert.Equal("Read", role.ModelPermission);
        Assert.Equal("Default", p.MetadataPermission);
        Assert.Equal(["Margin"], p.HiddenColumns);
    }

    [Fact]
    public void Empty_strings_become_null()
    {
        var model = BuildModel();
        model.Tables["Sales"].Measures["Total Sales"].Description = "   ";
        var m = TomSnapshotMapper.Map(model).AllMeasures.First(x => x.Name == "Total Sales");
        Assert.Null(m.Description);
    }
}
