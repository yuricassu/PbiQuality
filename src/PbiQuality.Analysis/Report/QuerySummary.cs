using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Report;

/// <summary>The Power Query queries in numbers: nothing here says a server, an address or a path.</summary>
/// <param name="Sources">Types of source and how many queries read from each, most used first.</param>
public sealed record QuerySummary(int Count, int Unreadable, IReadOnlyList<(string Source, int Count)> Sources)
{
    /// <returns>Null when the queries were not read.</returns>
    public static QuerySummary? From(ModelSnapshot model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Queries is not { } queries ? null : new QuerySummary(queries.Count, queries.Count(q => !q.IsReadable),
            queries.SelectMany(q => q.Sources.Distinct()).GroupBy(s => s).Select(g => (Labels.QuerySource(g.Key), g.Count()))
                .OrderByDescending(s => s.Item2).ThenBy(s => s.Item1, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>"2 consultas não puderam ser lidas: …"; null when all of them were.</summary>
    public string? UnreadableText => Unreadable switch
    {
        0 => null,
        1 => "1 consulta do Power Query não pôde ser lida: os problemas dela não foram verificados.",
        _ => $"{Unreadable} consultas do Power Query não puderam ser lidas: os problemas delas não foram verificados.",
    };
}
