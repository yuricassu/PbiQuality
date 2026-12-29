using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core.Model;

namespace PbiQuality.Tom;

/// <summary>Converts a TOM <see cref="Model"/> into a <see cref="ModelSnapshot"/>. Pure: no connection needed.</summary>
public static class TomSnapshotMapper
{
    public static ModelSnapshot Map(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var db = model.Database;

        var tables = model.Tables.Select(t => MapTable(t, model.DefaultMode)).ToList();

        return new ModelSnapshot
        {
            DatabaseName = db?.Name ?? model.Name ?? "",
            DatabaseId = db?.ID ?? "",
            CompatibilityLevel = db?.CompatibilityLevel ?? 0,
            Culture = model.Culture,
            AutoDateTimeEnabled = tables.Any(t => t.Kind == TableKind.AutoDate)
                || model.Annotations.Find("__PBI_TimeIntelligenceEnabled")?.Value == "1",
            DiscourageImplicitMeasures = model.DiscourageImplicitMeasures,
            Tables = tables,
            Relationships = model.Relationships.OfType<SingleColumnRelationship>().Select(MapRelationship).ToList(),
            Roles = model.Roles.Select(MapRole).ToList(),
        };
    }

    public static bool IsAutoDateTableName(string name) =>
        name.StartsWith("LocalDateTable_", StringComparison.Ordinal)
        || name.StartsWith("DateTableTemplate_", StringComparison.Ordinal);

    /// <summary>Auto date/time tables: LocalDateTable_* are ShowAsVariationsOnly, DateTableTemplate_* are private.</summary>
    private static bool IsAutoDateTable(Table table) =>
        IsAutoDateTableName(table.Name) && (table.ShowAsVariationsOnly || table.IsPrivate);

    /// <summary>Field parameters keep their configuration in a "ParameterMetadata" extended property of a column.</summary>
    private static bool IsFieldParameter(Table table) =>
        table.Columns.Any(c => c.ExtendedProperties.Any(p => p.Name == "ParameterMetadata"));

    /// <summary>The same tables as <see cref="Core.ModelValues.IsProtected"/>, on the live model.</summary>
    internal static bool IsKeptByPowerBi(Table table) => table.CalculationGroup is not null || IsAutoDateTable(table) || IsFieldParameter(table);

    private static TableSnapshot MapTable(Table table, ModeType defaultMode)
    {
        var partition = table.Partitions.FirstOrDefault();
        var calculatedSource = partition?.Source as CalculatedPartitionSource;
        var calcGroup = table.CalculationGroup;

        var kind = calcGroup is not null ? TableKind.CalculationGroup
            : IsAutoDateTable(table) ? TableKind.AutoDate
            : IsFieldParameter(table) ? TableKind.FieldParameter
            : calculatedSource is not null ? TableKind.Calculated
            : TableKind.Query;

        string? storageMode = null;
        if (kind == TableKind.Query && partition is not null)
            storageMode = (partition.Mode == ModeType.Default ? defaultMode : partition.Mode).ToString();

        return new TableSnapshot
        {
            Name = table.Name,
            LineageTag = Blank(table.LineageTag),
            Kind = kind,
            StorageMode = storageMode,
            IsHidden = table.IsHidden,
            Description = Blank(table.Description),
            DataCategory = Blank(table.DataCategory),
            Expression = Blank(calculatedSource?.Expression),
            Columns = table.Columns
                .Where(c => c.Type != ColumnType.RowNumber)
                .Select(c => MapColumn(table.Name, c))
                .ToList(),
            Measures = table.Measures.Select(m => MapMeasure(table.Name, m)).ToList(),
            Hierarchies = table.Hierarchies.Select(h => new HierarchySnapshot
            {
                Table = table.Name,
                Name = h.Name,
                IsHidden = h.IsHidden,
                LevelColumns = h.Levels.OrderBy(l => l.Ordinal).Select(l => l.Column.Name).ToList(),
            }).ToList(),
            CalculationItems = calcGroup?.CalculationItems.Select(i => new CalculationItemSnapshot
            {
                Table = table.Name,
                Name = i.Name,
                Expression = i.Expression ?? "",
                FormatStringExpression = Blank(i.FormatStringDefinition?.Expression),
            }).ToList() ?? [],
            MultipleOrEmptySelectionExpression = Blank(calcGroup?.MultipleOrEmptySelectionExpression?.Expression),
            NoSelectionExpression = Blank(calcGroup?.NoSelectionExpression?.Expression),
        };
    }

    private static ColumnSnapshot MapColumn(string table, Column column) => new()
    {
        Table = table,
        Name = column.Name,
        LineageTag = Blank(column.LineageTag),
        Kind = column switch
        {
            CalculatedColumn => ColumnKind.Calculated,
            CalculatedTableColumn => ColumnKind.CalculatedTableColumn,
            _ => ColumnKind.Data,
        },
        DataType = column.DataType.ToString(),
        Expression = column is CalculatedColumn cc ? Blank(cc.Expression) : null,
        SourceColumn = column is DataColumn data ? Blank(data.SourceColumn) : null,
        IsHidden = column.IsHidden,
        IsKey = column.IsKey,
        SortByColumn = column.SortByColumn?.Name,
        SummarizeBy = column.SummarizeBy.ToString(),
        FormatString = Blank(column.FormatString),
        DisplayFolder = Blank(column.DisplayFolder),
        Description = Blank(column.Description),
    };

    private static MeasureSnapshot MapMeasure(string table, Measure measure) => new()
    {
        Table = table,
        Name = measure.Name,
        LineageTag = Blank(measure.LineageTag),
        Expression = measure.Expression ?? "",
        FormatString = Blank(measure.FormatString),
        DataType = measure.DataType.ToString(),
        FormatStringExpression = Blank(measure.FormatStringDefinition?.Expression),
        DetailRowsExpression = Blank(measure.DetailRowsDefinition?.Expression),
        DisplayFolder = Blank(measure.DisplayFolder),
        Description = Blank(measure.Description),
        IsHidden = measure.IsHidden,
        KpiTargetExpression = Blank(measure.KPI?.TargetExpression),
        KpiStatusExpression = Blank(measure.KPI?.StatusExpression),
        KpiTrendExpression = Blank(measure.KPI?.TrendExpression),
        ErrorMessage = Blank(measure.ErrorMessage),
    };

    private static RelationshipSnapshot MapRelationship(SingleColumnRelationship r) => new()
    {
        Name = r.Name,
        FromTable = r.FromTable.Name,
        FromColumn = r.FromColumn.Name,
        ToTable = r.ToTable.Name,
        ToColumn = r.ToColumn.Name,
        FromCardinality = r.FromCardinality.ToString(),
        ToCardinality = r.ToCardinality.ToString(),
        CrossFilteringBehavior = r.CrossFilteringBehavior.ToString(),
        IsActive = r.IsActive,
    };

    private static RoleSnapshot MapRole(ModelRole role) => new()
    {
        Name = role.Name,
        ModelPermission = role.ModelPermission.ToString(),
        TablePermissions = role.TablePermissions
            .Select(p => new TablePermissionSnapshot(p.Table.Name, Blank(p.FilterExpression))
            {
                MetadataPermission = p.MetadataPermission.ToString(),
                HiddenColumns = p.ColumnPermissions
                    .Where(c => c.MetadataPermission == MetadataPermission.None)
                    .Select(c => c.Column.Name)
                    .ToList(),
            })
            .ToList(),
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
