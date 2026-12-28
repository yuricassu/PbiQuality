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
    /// <summary>DAX of a measure created in the report itself.</summary>
    ReportMeasure,
}

/// <param name="Page">Page display name; null for report-level filters.</param>
/// <param name="Visual">Visual title or type; for bookmarks and report measures, their name.</param>
/// <param name="Report">Name of the report, only when several were read together: with one, there is nothing to tell apart.</param>
public sealed record UsageLocation(UsageSource Source, string? Page, string? Visual, string? Report = null)
{
    /// <summary>Short pt-BR description, e.g. "Vendas › Gráfico de linhas", "Filtro da página Vendas" or "Diretoria.pbix: Home › Cartão".</summary>
    public string Describe() => Report is null ? DescribeInReport() : $"{Report}: {DescribeInReport()}";

    /// <summary>The same, without the name of the report.</summary>
    public string DescribeInReport() => Source switch
    {
        UsageSource.Visual => $"{Page} › {Visual}",
        UsageSource.VisualFilter => $"Filtro do visual {Page} › {Visual}",
        UsageSource.PageFilter => $"Filtro da página {Page}",
        UsageSource.ReportFilter => "Filtro do relatório",
        UsageSource.Bookmark => $"Indicador {Visual}",
        UsageSource.ReportMeasure => $"Medida do relatório {Visual}",
        _ => Visual ?? Page ?? "",
    };
}

public sealed record FieldUse(FieldRef Field, UsageLocation Location);

/// <summary>A measure created in the report over a model it does not own: it is in the report file, not in the model.</summary>
/// <param name="Table">Model table it is shown in.</param>
public sealed record ReportMeasure(string Table, string Name, string Expression);

/// <summary>A page of the report and the visuals in it that ask the model for data.</summary>
/// <param name="IsHidden">Not in the list of pages when reading.</param>
/// <param name="IsTooltip">Shown only over a visual.</param>
/// <param name="DataVisuals">Type, in pt-BR, of each visual that is seen and has a field; its filters do not count.</param>
public sealed record PageInfo(string Name, bool IsHidden, bool IsTooltip, IReadOnlyList<string> DataVisuals);

/// <summary>Every field the report's visuals, filters and bookmarks refer to.</summary>
public sealed record ReportUsage(string Path, ReportFormat Format, DateTime SavedAt, IReadOnlyList<FieldUse> Uses)
{
    public int PageCount { get; init; }
    public int VisualCount { get; init; }
    public IReadOnlyList<PageInfo> Pages { get; init; } = [];

    /// <summary>To compare this report with itself at another moment; null when it was not asked for.</summary>
    public ReportSnapshot? Snapshot { get; init; }

    /// <summary>Measures that exist only in this report.</summary>
    public IReadOnlyList<ReportMeasure> Measures { get; init; } = [];

    /// <summary>The report may have measures of its own that could not be read: a measure the model lacks may be one of them.</summary>
    public bool MeasuresUnreadable { get; init; }

    /// <summary>Visuals, pages or configs whose JSON could not be read: their fields are missing from Uses.</summary>
    public int UnreadableParts { get; init; }
}
