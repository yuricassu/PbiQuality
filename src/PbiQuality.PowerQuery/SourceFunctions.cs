using PbiQuality.Core.Model;

namespace PbiQuality.PowerQuery;

/// <summary>Functions of the M library that bring data in.</summary>
internal static class SourceFunctions
{
    private static readonly Dictionary<string, QuerySourceKind> Exact = new(StringComparer.Ordinal)
    {
        ["Excel.Workbook"] = QuerySourceKind.Excel,
        ["Csv.Document"] = QuerySourceKind.Csv,
        ["Json.Document"] = QuerySourceKind.Json,
        ["Xml.Document"] = QuerySourceKind.Xml,
        ["Xml.Tables"] = QuerySourceKind.Xml,
        ["Pdf.Tables"] = QuerySourceKind.Pdf,
        ["Parquet.Document"] = QuerySourceKind.Parquet,
        ["Access.Database"] = QuerySourceKind.Access,
        ["Web.Contents"] = QuerySourceKind.Web,
        ["Web.BrowserContents"] = QuerySourceKind.Web,
        ["Web.Page"] = QuerySourceKind.Web,
        ["OData.Feed"] = QuerySourceKind.OData,
        ["PowerPlatform.Dataflows"] = QuerySourceKind.Dataflow,
        ["PowerBI.Dataflows"] = QuerySourceKind.Dataflow,
        ["#table"] = QuerySourceKind.Typed,
    };

    private static readonly (string Prefix, QuerySourceKind Kind)[] Prefixes =
    [
        ("Folder.", QuerySourceKind.Folder), ("SharePoint.", QuerySourceKind.SharePoint), ("Sql.", QuerySourceKind.SqlServer),
        ("Oracle.", QuerySourceKind.Oracle), ("MySQL.", QuerySourceKind.MySql), ("PostgreSQL.", QuerySourceKind.PostgreSql),
        ("Odbc.", QuerySourceKind.Odbc), ("OleDb.", QuerySourceKind.OleDb), ("AnalysisServices.", QuerySourceKind.AnalysisServices),
        ("CommonDataService.", QuerySourceKind.Dataverse), ("Lakehouse.", QuerySourceKind.Fabric), ("Fabric.", QuerySourceKind.Fabric),
        ("Databricks.", QuerySourceKind.Databricks), ("DatabricksMultiCloud.", QuerySourceKind.Databricks), ("Snowflake.", QuerySourceKind.Snowflake),
        ("GoogleBigQuery.", QuerySourceKind.BigQuery), ("AzureStorage.", QuerySourceKind.AzureStorage),
    ];

    /// <summary>These read a file or folder from a path.</summary>
    public static bool ReadsPath(string function) => function is "File.Contents" or "Folder.Files" or "Folder.Contents";

    public static IReadOnlyList<QuerySourceKind> In(MQuery query)
    {
        var kinds = new List<QuerySourceKind>();
        var readsFile = false;
        for (var i = 0; i + 1 < query.Items.Count; i++)
        {
            var item = query.Items[i];
            if (!item.IsReference || !query.Items[i + 1].Is("(")) continue;
            readsFile |= item.Value == "File.Contents";
            if (IsTypedTable(query, i)) kinds.Add(QuerySourceKind.Typed);
            else if (Exact.TryGetValue(item.Value, out var kind)) kinds.Add(kind);
            else if (Prefixes.FirstOrDefault(p => item.Value.StartsWith(p.Prefix, StringComparison.Ordinal)) is { Prefix: not null } found) kinds.Add(found.Kind);
        }
        if (kinds.Count == 0 && readsFile) kinds.Add(QuerySourceKind.File);
        return kinds.Distinct().ToList();
    }

    /// <summary>"Enter data" keeps the table as Json.Document(Binary.Decompress(Binary.FromText("…"))).</summary>
    private static bool IsTypedTable(MQuery query, int i) =>
        query.Items[i].Value == "Json.Document" && i + 2 < query.Items.Count && query.Items[i + 2].Value == "Binary.Decompress";
}
