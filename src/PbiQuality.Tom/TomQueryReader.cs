using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;

namespace PbiQuality.Tom;

/// <summary>
/// Reads the Power Query queries of a model. Their text has servers, paths and passwords: it goes from here straight to
/// <see cref="QuerySetReader"/>, and only facts come back.
/// </summary>
public static class TomQueryReader
{
    /// <returns>Null when the queries could not be read: the rest of the model is still worth showing.</returns>
    public static IReadOnlyList<QueryFacts>? Read(Microsoft.AnalysisServices.Tabular.Model model, Fingerprint? print = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        try { return QuerySetReader.Read(Queries(model), print); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; } // the message could quote a query: it is not kept
    }

    private static List<QueryText> Queries(Microsoft.AnalysisServices.Tabular.Model model)
    {
        var queries = new List<QueryText>();
        // Direct Lake tables have no query of their own: they go through a shared one.
        var throughEntities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in model.Tables)
        {
            foreach (var entity in table.Partitions.Select(p => p.Source).OfType<EntityPartitionSource>())
                if (entity.ExpressionSource is { } source) throughEntities.Add(source.Name);

            var partitions = table.Partitions.Where(p => p.Source is MPartitionSource).ToList();
            if (partitions.Count == 0) continue;
            var texts = partitions.Select(p => ((MPartitionSource)p.Source).Expression).ToList();
            if (table.RefreshPolicy is BasicRefreshPolicy { SourceExpression: { Length: > 0 } incremental }) texts.Add(incremental);
            var mode = partitions[0].Mode is ModeType.Default ? model.DefaultMode : partitions[0].Mode;
            queries.Add(new QueryText(table.Name, [.. texts])
            {
                IsLoaded = true,
                LineageTag = Text(table.LineageTag),
                Group = Text(partitions[0].QueryGroup?.Folder),
                Mode = mode.ToString(),
                IsIncremental = table.RefreshPolicy is not null,
                Partitions = table.Partitions.Count,
                Polling = (table.RefreshPolicy as BasicRefreshPolicy)?.PollingExpression,
            });
        }
        foreach (var expression in model.Expressions.Where(e => e.Kind == ExpressionKind.M))
        {
            queries.Add(new QueryText(expression.Name, expression.Expression)
            {
                LineageTag = Text(expression.LineageTag),
                Group = Text(expression.QueryGroup?.Folder),
                IsKnownFunction = expression.Annotations.Find("PBI_ResultType")?.Value == "Function",
                IsUsedByTables = throughEntities.Contains(expression.Name),
                Attributes = expression.MAttributes,
            });
        }
        return queries;
    }

    private static string? Text(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
