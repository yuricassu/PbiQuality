namespace PbiQuality.ReportLayout;

public enum ReportFormat
{
    /// <summary>.pbix with Report/Layout (UTF-16 JSON).</summary>
    PbixLegacy,
    /// <summary>.pbix with Report/definition (PBIR).</summary>
    PbixPbir,
    /// <summary>PBIP folder with report.json.</summary>
    PbipLegacy,
    /// <summary>PBIP folder with definition/ (PBIR).</summary>
    PbipPbir,
}

public enum FieldKind
{
    Column,
    Measure,
    /// <summary>A level of a user hierarchy: Name is the hierarchy, Level the level.</summary>
    HierarchyLevel,
}

/// <summary>A field as written in the report: Table is the entity name in the query (a measure may live in any table).</summary>
public sealed record FieldRef(string Table, string Name, FieldKind Kind, string? Level = null)
{
    /// <summary>Table of a field whose source could not be resolved (unexpected alias or shape).</summary>
    public const string UnknownTable = "";

    /// <summary>True when the table is unknown: consumers must treat it as a possible use of any object with this name.</summary>
    public bool IsUnresolved => Table.Length == 0;
}

public enum UsageSource
{
    Visual,
    VisualFilter,
    PageFilter,
    ReportFilter,
    Bookmark,
}

/// <param name="Page">Page display name; null for report-level filters.</param>
/// <param name="Visual">Visual title or type; for bookmarks, the bookmark name.</param>
public sealed record UsageLocation(UsageSource Source, string? Page, string? Visual)
{
    /// <summary>Short pt-BR description, e.g. "Vendas › Gráfico de linhas" or "Filtro da página Vendas".</summary>
    public string Describe() => Source switch
    {
        UsageSource.Visual => $"{Page} › {Visual}",
        UsageSource.VisualFilter => $"Filtro do visual {Page} › {Visual}",
        UsageSource.PageFilter => $"Filtro da página {Page}",
        UsageSource.ReportFilter => "Filtro do relatório",
        UsageSource.Bookmark => $"Indicador {Visual}",
        _ => Visual ?? Page ?? "",
    };
}

public sealed record FieldUse(FieldRef Field, UsageLocation Location);

/// <summary>Every field the report's visuals, filters and bookmarks refer to.</summary>
public sealed record ReportUsage(string Path, ReportFormat Format, DateTime SavedAt, IReadOnlyList<FieldUse> Uses)
{
    public int PageCount { get; init; }
    public int VisualCount { get; init; }

    /// <summary>Visuals, pages or configs whose JSON could not be read: their fields are missing from Uses.</summary>
    public int UnreadableParts { get; init; }
}
