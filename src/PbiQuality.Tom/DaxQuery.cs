using System.Security;
using System.Text;
using Microsoft.AnalysisServices;
using PbiQuality.Dax;
using Tabular = Microsoft.AnalysisServices.Tabular;

namespace PbiQuality.Tom;

/// <summary>
/// What the engine said of a DAX that it did not take or could not calculate. For this project only: <see cref="Message"/> may have data of the tables.
/// </summary>
/// <param name="Code">The same in any language of Power BI Desktop; 0 when there is none.</param>
/// <param name="Line">In the query, from 1.</param>
internal sealed record DaxError(uint Code, string Message, int? Line, int? Column);

/// <param name="Error">Null when it answered.</param>
internal sealed record DaxAnswer(IReadOnlyList<object?[]> Rows, DaxError? Error);

/// <summary>
/// The only place that sends a DAX to Power BI Desktop. It reads, and writes nothing: a query with DEFINE MEASURE does not touch the model. One at a time in the
/// whole program, each one with its own connection and a time limit that the engine itself enforces.
/// </summary>
internal sealed class DaxQuery : IDisposable
{
    /// <summary>A heavy query does not compete with another one of ours, nor with the reports more than it has to.</summary>
    private static readonly SemaphoreSlim One = new(1, 1);

    private readonly Tabular.Server _server;
    private readonly Tabular.Database _database;
    private readonly CancellationToken _cancellationToken;

    private DaxQuery(Tabular.Server server, string databaseId, CancellationToken cancellationToken)
    {
        (_server, _cancellationToken) = (server, cancellationToken);
        _database = server.Databases.Find(databaseId) ?? throw new ModelConnectionException("O modelo lido não está mais aberto no Power BI Desktop.");
    }

    /// <summary>To look at only. Read when it is asked for: in a model of thousands of measures it takes longer than a query.</summary>
    public Tabular.Model Model => _database.Model;

    /// <summary>Another one after each change of the model, whoever made it. A query does not change it.</summary>
    public (long Version, DateTime LastUpdate) Edition => (_database.Version, _database.LastUpdate);

    /// <param name="limit">For each query of <paramref name="ask"/>.</param>
    /// <exception cref="ModelConnectionException">Power BI Desktop, or the model that was read, is gone.</exception>
    /// <exception cref="OperationCanceledException">Cancelled, also in the middle of a query.</exception>
    public static async Task<T> AskAsync<T>(string serverAddress, string databaseId, TimeSpan limit, Func<DaxQuery, T> ask, CancellationToken cancellationToken)
    {
        await One.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                using var query = Open(serverAddress, databaseId, limit, cancellationToken);
                return ask(query);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { One.Release(); }
    }

    /// <summary>Defense in depth for the "no network" rule: only the local Power BI Desktop instance.</summary>
    public static string LocalOnly(string serverAddress)
    {
        ArgumentNullException.ThrowIfNull(serverAddress);
        return serverAddress.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase) ? serverAddress
            : throw new ArgumentException("Only localhost servers are allowed.", nameof(serverAddress));
    }

    private static DaxQuery Open(string serverAddress, string databaseId, TimeSpan limit, CancellationToken cancellationToken)
    {
        var server = new Tabular.Server();
        try
        {
            server.Connect($"Data Source={LocalOnly(serverAddress)};Connect Timeout=5;Timeout={(int)Math.Ceiling(limit.TotalSeconds)}");
            return new DaxQuery(server, databaseId, cancellationToken);
        }
        catch (Exception ex)
        {
            server.Dispose();
            if (ex is ModelConnectionException) throw;
            throw new ModelConnectionException("Não foi possível falar com o Power BI Desktop. Ele pode ter sido fechado.", ex);
        }
    }

    public DaxAnswer Run(string dax)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        // The connection goes away only after this registration does, which waits for a cancellation that is running.
        using var stop = _cancellationToken.Register(Stop);
        try
        {
            var properties = new Dictionary<string, string> { ["Catalog"] = _database.ID };
            var reader = _server.ExecuteReader(Statement(dax), out var results, properties, true);
            if (reader is null)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                return new([], ErrorOf(results));
            }
            using (reader)
            {
                var rows = new List<object?[]>();
                while (reader.Read())
                    rows.Add([.. Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null : reader.GetValue(i))]);
                return new(rows, null);
            }
        }
        // An error of the calculation, and not of the DAX, comes like this.
        catch (OperationException ex)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            return new([], ErrorOf(ex.Results) is { Code: not 0 } error ? error : new(0, ex.Message, null, null));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            throw new ModelConnectionException("O Power BI Desktop não respondeu. Ele pode ter sido fechado.", ex);
        }
    }

    public void Dispose() => _server.Dispose();

    private void Stop()
    {
        try { _server.CancelCommand(); }
        catch (Exception) { /* it had just ended, or the time limit ends it */ }
    }

    /// <summary>The line endings go as they are: XML would change them, also inside a text of the DAX.</summary>
    internal static string Statement(string dax) =>
        $"<Statement xmlns=\"urn:schemas-microsoft-com:xml-analysis\">{SecurityElement.Escape(dax).Replace("\r", "&#xD;", StringComparison.Ordinal)}</Statement>";

    private static DaxError ErrorOf(XmlaResultCollection? results)
    {
        var messages = results?.Cast<XmlaResult>().SelectMany(r => r.Messages.Cast<XmlaMessage>()).ToList() ?? [];
        var first = messages.OfType<Microsoft.AnalysisServices.XmlaError>().FirstOrDefault();
        var at = first?.Location is { StartLine: > 0 } location ? location : null;
        return new(unchecked((uint)(first?.ErrorCode ?? 0)), first?.Description ?? messages.FirstOrDefault()?.Description ?? "", at?.StartLine, at?.StartColumn);
    }
}

/// <summary>The pure part: a measure inside a query, and where an error of the query is in its DAX.</summary>
internal static class DaxText
{
    public static string Table(string name) => $"'{name.Replace("'", "''", StringComparison.Ordinal)}'";
    public static string Of(string table, string name) => $"{Table(table)}[{name.Replace("]", "]]", StringComparison.Ordinal)}]";
    public static string Text(string text) => $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <summary>What comes before the DAX in <see cref="Define"/>, when it is the first one. No name of a table or measure has a new line.</summary>
    private const int LinesBefore = 2;

    /// <summary>
    /// Between parentheses, and the last one in a line of its own: a word more in the DAX is an error, and not another command, and a comment at the end closes
    /// nothing. The new line of the engine is only "\n".
    /// </summary>
    /// <param name="measures">Each DAX has passed by <see cref="DaxFragment"/>.</param>
    public static string Define(IEnumerable<(string Table, string Name, string Dax)> measures)
    {
        var text = new StringBuilder("DEFINE\n");
        foreach (var (table, name, dax) in measures) text.Append("MEASURE ").Append(Of(table, name)).Append(" = (\n").Append(dax).Append("\n)\n");
        return text.ToString();
    }

    /// <summary>In the DAX of the first measure; nothing when the error is around it or in another one.</summary>
    public static (int? Line, int? Column) Within(string dax, DaxError error)
    {
        var line = error.Line - LinesBefore;
        return line >= 1 && line <= dax.Count(c => c == '\n') + 1 ? (line, error.Column) : (null, null);
    }
}

/// <summary>What the checks need of a model, apart from it: the DAX of the measures and the names of the columns.</summary>
internal sealed class ModelNames
{
    private readonly Dictionary<string, (string Table, string Name, string Dax)> _measures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _columns = new(StringComparer.OrdinalIgnoreCase);

    public ModelNames(Tabular.Model model)
    {
        foreach (var table in model.Tables)
        {
            _columns[table.Name] = table.Columns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var measure in table.Measures) _measures.TryAdd(measure.Name, (table.Name, measure.Name, measure.Expression ?? ""));
        }
    }

    /// <param name="table">Null for any.</param>
    public bool IsColumn(string? table, string name) =>
        table is null ? _columns.Values.Any(c => c.Contains(name)) : _columns.TryGetValue(table, out var columns) && columns.Contains(name);

    /// <summary>
    /// In a query with another DAX for a measure, the ones that use it still see the old one, unless they are written in the query too. Only those that the new
    /// DAX reaches matter: then it depends on itself, and only this way the engine tells.
    /// </summary>
    /// <returns>
    /// The measures between the DAX and the measure itself, as they are in the model; empty when it cites itself directly; null when it does not come back to
    /// the measure. By the names, and a column may have the same one: only the engine is sure.
    /// </returns>
    public IReadOnlyList<(string Table, string Name, string Dax)>? Between(string dax, string measure)
    {
        var usedBy = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { measure };
        var first = Cited(dax);
        var open = new Queue<string>(first.Where(seen.Add));
        while (open.TryDequeue(out var name))
        {
            foreach (var cited in Cited(_measures[name].Dax))
            {
                if (!usedBy.TryGetValue(cited, out var users)) usedBy[cited] = users = [];
                users.Add(name);
                if (seen.Add(cited)) open.Enqueue(cited);
            }
        }

        var found = new List<string>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { measure };
        var back = new Queue<string>([measure]);
        while (back.TryDequeue(out var name))
        {
            foreach (var user in usedBy.GetValueOrDefault(name, []).Where(known.Add))
            {
                found.Add(user);
                back.Enqueue(user);
            }
        }
        if (found.Count == 0 && !first.Contains(measure, StringComparer.OrdinalIgnoreCase)) return null;
        // One that is broken in the model would break the query even without being asked for.
        return found.Select(n => _measures[n]).Where(m => DaxFragment.ProblemOf(m.Dax) is null).ToList();

        List<string> Cited(string expression) => DaxReferences.Extract(expression).Select(r => r.Name).OfType<string>()
            .Where(n => _measures.ContainsKey(n) || ColumnReferenceScanner.Same(n, measure)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
