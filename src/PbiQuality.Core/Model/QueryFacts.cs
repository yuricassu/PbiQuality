namespace PbiQuality.Core.Model;

public enum QueryKind
{
    /// <summary>Loads a table of the model.</summary>
    Table,
    /// <summary>Not loaded: a step for other queries, or a leftover.</summary>
    Unloaded,
    Parameter,
    Function,
}

/// <summary>Where a query gets its data from. Only the type of the source: never the server, the address or the path.</summary>
public enum QuerySourceKind
{
    Excel, Csv, Json, Xml, Pdf, Parquet, File, Folder, SharePoint, Web, OData, SqlServer, Oracle, MySql, PostgreSql, Odbc, OleDb, Access,
    AnalysisServices, Dataflow, Dataverse, Fabric, Databricks, Snowflake, BigQuery, AzureStorage, Typed,
}

public enum QueryHitKind
{
    /// <summary>A password, key or token written in the query.</summary>
    Secret,
    /// <summary>An address of Web.Contents put together from values known only when the query runs.</summary>
    DynamicAddress,
    /// <summary>A path of this computer given to a function that reads files.</summary>
    LocalFile,
    /// <summary>A parameter with a path of this computer, given to a function that reads files.</summary>
    LocalPathParameter,
}

public enum SecretPlace
{
    ConnectionText,
    Address,
    Field,
    ParameterValue,
    Comment,
    /// <summary>What a parameter offers to choose from, or its default value.</summary>
    ParameterOptions,
    /// <summary>The description, or the attributes Power BI keeps with the query.</summary>
    Description,
    /// <summary>What an incremental refresh asks to know if there is something new.</summary>
    ChangeDetection,
}

/// <summary>What a query gives as its result.</summary>
public enum QueryEnd
{
    /// <summary>The text could not be read.</summary>
    Unknown,
    /// <summary>The value of one of its steps, as the Power Query editor writes it.</summary>
    Step,
    /// <summary>Something calculated after "in".</summary>
    Expression,
    /// <summary>It has no steps (let … in).</summary>
    NoSteps,
}

/// <param name="Name">Null when the name itself could tell a path or an address: Power BI names steps after the folder they open.</param>
/// <param name="Number">1 for the first step.</param>
public sealed record QueryStep(int Number, string? Name)
{
    /// <summary>Of what the step does, without spaces and comments (see <see cref="Fingerprint"/>); null when it was not asked for.</summary>
    public string? Print { get; init; }
}

/// <param name="Step">Null when it is not inside a step.</param>
/// <param name="Place">Only for <see cref="QueryHitKind.Secret"/>.</param>
public sealed record QueryHit(QueryHitKind Kind, QueryStep? Step = null, SecretPlace? Place = null);

/// <summary>
/// What is known about one Power Query query. Has no text of the query on purpose: no value, server, path or address, and not
/// even the length of a password.
/// </summary>
/// <param name="Name">For a loaded query, the name of its table.</param>
public sealed record QueryFacts(QueryKind Kind, string Name)
{
    public string? LineageTag { get; init; }

    /// <summary>Folder of the query in the Power Query editor.</summary>
    public string? Group { get; init; }

    /// <summary>Import, DirectQuery…; null when it loads no table.</summary>
    public string? Mode { get; init; }

    /// <summary>Power BI makes the partitions of the table by itself (incremental refresh).</summary>
    public bool IsIncremental { get; init; }

    public int Partitions { get; init; } = 1;

    public QueryEnd End { get; init; }

    /// <summary>The step whose value the query gives; null when there is none or when its name could tell a path.</summary>
    public string? ResultStep { get; init; }

    /// <summary>False when the text is empty or could not be understood: nothing is known about its problems.</summary>
    public bool IsReadable { get; init; } = true;

    public IReadOnlyList<QueryStep> Steps { get; init; } = [];
    public IReadOnlyList<QuerySourceKind> Sources { get; init; } = [];

    /// <summary>Opens a file or folder from a path, whatever the path is.</summary>
    public bool ReadsFiles { get; init; }

    /// <summary>Names of the other queries it uses.</summary>
    public IReadOnlyList<string> Uses { get; init; } = [];

    /// <summary>The ones cited in its text, and not only in what Power BI keeps beside it.</summary>
    public IReadOnlyList<string> Cites { get; init; } = [];

    /// <summary>It can reach any query by a name put together when it runs (#shared, Expression.Evaluate).</summary>
    public bool MayUseAny { get; init; }

    /// <summary>Tables of the model go through it without a query of their own (Direct Lake).</summary>
    public bool IsUsedByTables { get; init; }

    public IReadOnlyList<QueryHit> Hits { get; init; } = [];

    /// <summary>Of the whole query, without spaces and comments (see <see cref="Fingerprint"/>); null when it was not asked for.</summary>
    public string? Print { get; init; }
}
