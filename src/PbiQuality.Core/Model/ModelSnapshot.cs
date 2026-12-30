using System.Text.Json.Serialization;

namespace PbiQuality.Core.Model;

/// <summary>
/// Read-only copy of a tabular model's metadata. Produced by PbiQuality.Tom and consumed by the analysis,
/// so that every analyzer can be tested without Power BI running.
/// </summary>
public sealed record ModelSnapshot
{
    /// <summary>Snapshots saved before this existed all came from the Desktop: it must stay the default.</summary>
    public ModelSource Source { get; init; }

    public required string DatabaseName { get; init; }
    public required string DatabaseId { get; init; }
    public int CompatibilityLevel { get; init; }
    public string? Culture { get; init; }

    /// <summary>True when the "Auto date/time" option created hidden LocalDateTable_* tables.</summary>
    public bool AutoDateTimeEnabled { get; init; }

    /// <summary>
    /// "Discourage implicit measures": dragging a numeric column to a visual does not sum it. Always on in a model with a
    /// calculation group. False in the snapshots of older versions, which did not read it.
    /// </summary>
    public bool DiscourageImplicitMeasures { get; init; }

    public IReadOnlyList<TableSnapshot> Tables { get; init; } = [];
    public IReadOnlyList<RelationshipSnapshot> Relationships { get; init; } = [];
    public IReadOnlyList<RoleSnapshot> Roles { get; init; } = [];

    /// <summary>
    /// What is known about the Power Query queries; null when they were not read. Only in memory: the file of the snapshot says
    /// nothing about them.
    /// </summary>
    [JsonIgnore] public IReadOnlyList<QueryFacts>? Queries { get; init; }

    /// <summary>
    /// How many data sources the model keeps outside of the queries, as older models do: they may have a password, which is not looked for. Only in memory.
    /// </summary>
    [JsonIgnore] public int OldDataSources { get; init; }

    [JsonIgnore] public IEnumerable<MeasureSnapshot> AllMeasures => Tables.SelectMany(t => t.Measures);
    [JsonIgnore] public IEnumerable<ColumnSnapshot> AllColumns => Tables.SelectMany(t => t.Columns);

    public TableSnapshot? FindTable(string name) =>
        Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
}

public enum TableKind
{
    /// <summary>Loaded by Power Query (import, DirectQuery or dual).</summary>
    Query,
    /// <summary>Defined by a DAX expression.</summary>
    Calculated,
    CalculationGroup,
    /// <summary>Hidden LocalDateTable_* / DateTableTemplate_* created by Auto date/time.</summary>
    AutoDate,
    /// <summary>Field parameter: calculated table with NAMEOF(...) and ParameterMetadata on a column.</summary>
    FieldParameter,
}

public sealed record TableSnapshot
{
    public required string Name { get; init; }
    public TableKind Kind { get; init; }

    /// <summary>Id that Power BI gives the object and keeps when it is renamed; null in older models.</summary>
    public string? LineageTag { get; init; }

    /// <summary>Storage mode of the first partition: Import, DirectQuery, Dual, ...; null for calculated tables.</summary>
    public string? StorageMode { get; init; }

    public bool IsHidden { get; init; }
    public string? Description { get; init; }

    /// <summary>Table data category; "Time" when marked as date table.</summary>
    public string? DataCategory { get; init; }

    /// <summary>DAX expression for calculated tables.</summary>
    public string? Expression { get; init; }

    public IReadOnlyList<ColumnSnapshot> Columns { get; init; } = [];
    public IReadOnlyList<MeasureSnapshot> Measures { get; init; } = [];
    public IReadOnlyList<HierarchySnapshot> Hierarchies { get; init; } = [];
    public IReadOnlyList<CalculationItemSnapshot> CalculationItems { get; init; } = [];

    /// <summary>Calculation group: DAX used when several or no items are selected (compatibility 1605+).</summary>
    public string? MultipleOrEmptySelectionExpression { get; init; }
    public string? NoSelectionExpression { get; init; }

    /// <summary>Calculation group: the order in which it is applied with others; null for another table, or when not read. Only in memory.</summary>
    [JsonIgnore] public int? Precedence { get; init; }

    /// <summary>
    /// Fingerprint of where the data comes from when it is not a Power Query query (SQL, an entity), and of the incremental refresh. Empty when
    /// there is none; null when it was not asked for. Only in memory.
    /// </summary>
    [JsonIgnore] public string? SourcePrint { get; init; }
    [JsonIgnore] public string? RefreshPrint { get; init; }
}

public enum ColumnKind
{
    Data,
    Calculated,
    /// <summary>Column of a calculated table.</summary>
    CalculatedTableColumn,
}

public sealed record ColumnSnapshot
{
    public required string Table { get; init; }
    public required string Name { get; init; }
    public ColumnKind Kind { get; init; }
    public required string DataType { get; init; }

    /// <summary>Id that Power BI gives the object and keeps when it is renamed; null in older models.</summary>
    public string? LineageTag { get; init; }

    /// <summary>DAX expression for calculated columns.</summary>
    public string? Expression { get; init; }

    /// <summary>Name in the result of the Power Query query; only for columns that come from one, and only in memory.</summary>
    [JsonIgnore] public string? SourceColumn { get; init; }

    public bool IsHidden { get; init; }
    public bool IsKey { get; init; }
    public string? SortByColumn { get; init; }

    /// <summary>Default summarization: Default, None, Sum, Count, ...</summary>
    public string SummarizeBy { get; init; } = "Default";

    public string? FormatString { get; init; }
    public string? DisplayFolder { get; init; }
    public string? Description { get; init; }
}

public sealed record MeasureSnapshot
{
    public required string Table { get; init; }
    public required string Name { get; init; }
    public required string Expression { get; init; }
    public string? FormatString { get; init; }

    /// <summary>Id that Power BI gives the object and keeps when it is renamed; null in older models.</summary>
    public string? LineageTag { get; init; }

    /// <summary>Result type inferred by the engine: Int64, Double, Decimal, String, Boolean, DateTime, Variant…</summary>
    public string? DataType { get; init; }

    /// <summary>Dynamic format string (DAX), when used.</summary>
    public string? FormatStringExpression { get; init; }

    public string? DetailRowsExpression { get; init; }
    public string? DisplayFolder { get; init; }
    public string? Description { get; init; }
    public bool IsHidden { get; init; }

    /// <summary>KPI expressions (DAX), when the measure is a KPI.</summary>
    public string? KpiTargetExpression { get; init; }
    public string? KpiStatusExpression { get; init; }
    public string? KpiTrendExpression { get; init; }

    /// <summary>Syntax or semantic error reported by the engine; null when valid.</summary>
    public string? ErrorMessage { get; init; }
}

public sealed record HierarchySnapshot
{
    public required string Table { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<string> LevelColumns { get; init; } = [];

    /// <summary>What a visual asks for: the name of a level may not be the one of its column. Null when not read; only in memory.</summary>
    [JsonIgnore] public IReadOnlyList<string>? LevelNames { get; init; }
    public bool IsHidden { get; init; }
}

public sealed record CalculationItemSnapshot
{
    public required string Table { get; init; }
    public required string Name { get; init; }
    public required string Expression { get; init; }
    public string? FormatStringExpression { get; init; }
}

public sealed record RelationshipSnapshot
{
    public required string Name { get; init; }
    public required string FromTable { get; init; }
    public required string FromColumn { get; init; }
    public required string ToTable { get; init; }
    public required string ToColumn { get; init; }

    /// <summary>One or Many.</summary>
    public required string FromCardinality { get; init; }
    public required string ToCardinality { get; init; }

    /// <summary>OneDirection, BothDirections or Automatic.</summary>
    public required string CrossFilteringBehavior { get; init; }
    public bool IsActive { get; init; } = true;

    /// <summary>The rarer options that change numbers: referential integrity, how dates join, security. Null when not read; only in memory.</summary>
    [JsonIgnore] public string? Options { get; init; }

    [JsonIgnore] public bool IsBidirectional => CrossFilteringBehavior == "BothDirections";
    [JsonIgnore] public bool IsManyToMany => FromCardinality == "Many" && ToCardinality == "Many";
}

public sealed record RoleSnapshot
{
    public required string Name { get; init; }

    /// <summary>None, Read, ReadRefresh, Refresh, Administrator.</summary>
    public string ModelPermission { get; init; } = "Read";

    public IReadOnlyList<TablePermissionSnapshot> TablePermissions { get; init; } = [];
}

/// <summary>RLS filter of a table, plus object-level security (OLS) on the table and its columns.</summary>
public sealed record TablePermissionSnapshot(string Table, string? FilterExpression)
{
    /// <summary>Table-level OLS: Default, None (hidden) or Read.</summary>
    public string MetadataPermission { get; init; } = "Default";

    /// <summary>Columns with OLS set to None (hidden from the role).</summary>
    public IReadOnlyList<string> HiddenColumns { get; init; } = [];
}
