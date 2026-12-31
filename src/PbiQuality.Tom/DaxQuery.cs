using System.Globalization;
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
/// <param name="Line">In the query, from 1; null also when the error is in a measure of the model that the query uses.</param>
internal sealed record DaxError(uint Code, string Message, int? Line, int? Column)
{
    public const uint TimedOut = 0xC10C0031;
}

/// <param name="Error">Null when it answered.</param>
internal sealed record DaxAnswer(IReadOnlyList<object?[]> Rows, DaxError? Error);

/// <summary>
/// The only place that sends a DAX to Power BI Desktop. It reads, and writes nothing: a query with DEFINE MEASURE does not touch the model. Each one has its own
/// connection and a time limit, for the engine and also here: while Power BI Desktop asks the person how to reach a source, the engine waits and nothing stops it.
/// </summary>
internal sealed class DaxQuery : IDisposable
{
    /// <summary>One at a time in the whole program: a heavy query does not compete with another one of ours, nor with the reports more than it has to.</summary>
    public static readonly SemaphoreSlim Calculating = new(1, 1);

    /// <summary>One at a time too, but apart: they calculate nothing, and what Claude asks for does not wait for the numbers that the person asked for.</summary>
    public static readonly SemaphoreSlim Checking = new(1, 1);

    /// <summary>For the connection and the database, before the first query.</summary>
    private static readonly TimeSpan ToOpen = TimeSpan.FromSeconds(15);

    /// <summary>After the limit, for the engine to stop by itself first.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(4);

    /// <summary>After it was told to stop.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan MaxPause = TimeSpan.FromSeconds(5);

    private readonly Tabular.Server _server;
    private readonly Tabular.Database _database;
    private readonly TimeSpan _limit;
    private readonly CancellationTokenSource _late;

    private DaxQuery(Tabular.Server server, string databaseId, TimeSpan limit, CancellationTokenSource late)
    {
        (_server, _limit, _late) = (server, limit, late);
        _database = server.Databases.Find(databaseId) ?? throw new ModelConnectionException("O modelo lido não está mais aberto no Power BI Desktop.");
    }

    /// <summary>To look at only. Read when it is asked for: in a model of thousands of measures it takes longer than a query.</summary>
    /// <exception cref="ModelConnectionException">Power BI Desktop is gone.</exception>
    public Tabular.Model Model
    {
        get
        {
            try { return _database.Model; }
            catch (Exception ex) { throw new ModelConnectionException(NoAnswer, ex); }
        }
    }

    private const string NoAnswer = "O Power BI Desktop não respondeu. Ele pode ter sido fechado.";

    /// <summary>Another one after each change of the model, whoever made it. A query does not change it.</summary>
    public (long Version, DateTime LastUpdate) Edition => (_database.Version, _database.LastUpdate);

    /// <param name="lane"><see cref="Checking"/> or <see cref="Calculating"/>.</param>
    /// <param name="limit">For each query of <paramref name="ask"/>.</param>
    /// <exception cref="ModelConnectionException">Power BI Desktop, or the model that was read, is gone.</exception>
    /// <exception cref="OperationCanceledException">Cancelled, also in the middle of a query.</exception>
    public static async Task<T> AskAsync<T>(SemaphoreSlim lane, string serverAddress, string databaseId, TimeSpan limit, Func<DaxQuery, T> ask, CancellationToken cancellationToken)
    {
        await lane.WaitAsync(cancellationToken).ConfigureAwait(false);
        var late = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        late.CancelAfter(ToOpen);
        // It closes its own connection, also when nobody waits for it any more.
        var work = Task.Factory.StartNew(() =>
        {
            using var query = Open(serverAddress, databaseId, limit, late);
            return ask(query);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            return await work.WaitAsync(late.Token).ConfigureAwait(false);
        }
        catch (Exception) when (late.IsCancellationRequested) // also the error of a query that was told to stop
        {
            await Task.WhenAny(work, Task.Delay(Patience, CancellationToken.None)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            throw new ModelConnectionException("O Power BI Desktop não respondeu. Veja se ele está esperando uma resposta sua, como a forma de acessar uma fonte de dados.");
        }
        finally
        {
            lane.Release();
            _ = work.ContinueWith(t => { _ = t.Exception; late.Dispose(); }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    /// <summary>Defense in depth for the "no network" rule: only the local Power BI Desktop instance, and nothing more for the connection.</summary>
    public static string LocalOnly(string serverAddress)
    {
        ArgumentNullException.ThrowIfNull(serverAddress);
        return serverAddress.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase) && ushort.TryParse(serverAddress.AsSpan(10), NumberStyles.None, CultureInfo.InvariantCulture, out _)
            ? serverAddress
            : throw new ArgumentException("Only localhost servers are allowed.", nameof(serverAddress));
    }

    private static DaxQuery Open(string serverAddress, string databaseId, TimeSpan limit, CancellationTokenSource late)
    {
        var server = new Tabular.Server();
        try
        {
            server.Connect($"Data Source={LocalOnly(serverAddress)};Connect Timeout=5;Timeout={(int)Math.Ceiling(limit.TotalSeconds)}");
            return new DaxQuery(server, databaseId, limit, late);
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
        _late.Token.ThrowIfCancellationRequested();
        _late.CancelAfter(_limit + Grace);
        using var ended = new CancellationTokenSource();
        Task? stopping = null;
        try
        {
            // Never in the thread that cancels, which may be the one of the window: it talks to the engine.
            using (_late.Token.Register(() => stopping = Task.Run(() => Stop(ended.Token)))) return Ask(dax);
        }
        finally
        {
            // The registration is gone, and so nothing else starts one. The connection only goes away after it.
            ended.Cancel();
            stopping?.Wait(CancellationToken.None);
        }
    }

    /// <summary>More than once: the first one may come before the engine has the command. Then less and less: it may be waiting for the person.</summary>
    private void Stop(CancellationToken ended)
    {
        for (var pause = TimeSpan.FromMilliseconds(250); !ended.IsCancellationRequested; pause = pause * 2 < MaxPause ? pause * 2 : MaxPause)
        {
            try { _server.CancelCommand(); }
            catch (Exception) { /* it had just ended */ }
            ended.WaitHandle.WaitOne(pause);
        }
    }

    private DaxAnswer Ask(string dax)
    {
        try
        {
            var properties = new Dictionary<string, string> { ["Catalog"] = _database.ID };
            var reader = _server.ExecuteReader(Statement(dax), out var results, properties, true);
            if (reader is null) return new([], ErrorOf(results));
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
            return new([], ErrorOf(ex.Results) is { Code: not 0 } error ? error : new(0, ex.Message, null, null));
        }
        catch (Exception ex)
        {
            throw new ModelConnectionException(NoAnswer, ex);
        }
    }

    public void Dispose() => _server.Dispose();

    /// <summary>The line endings go as they are: XML would change them, also inside a text of the DAX.</summary>
    internal static string Statement(string dax) =>
        $"<Statement xmlns=\"urn:schemas-microsoft-com:xml-analysis\">{SecurityElement.Escape(dax).Replace("\r", "&#xD;", StringComparison.Ordinal)}</Statement>";

    private static DaxError ErrorOf(XmlaResultCollection? results)
    {
        var messages = results?.Cast<XmlaResult>().SelectMany(r => r.Messages.Cast<XmlaMessage>()).ToList() ?? [];
        var first = messages.OfType<Microsoft.AnalysisServices.XmlaError>().FirstOrDefault();
        // "MdxScript(Model) (1, 5)" is a place in a measure of the model.
        var at = first?.Location is { StartLine: > 0 } location && first.Description?.StartsWith("MdxScript(", StringComparison.Ordinal) != true ? location : null;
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

        // Vendas[Valor] is the column when the table has one: a measure of another table may have the same name.
        List<string> Cited(string expression) => DaxReferences.Extract(expression).Where(r => r.Table is null || r.Name is null || !IsColumn(r.Table, r.Name))
            .Select(r => r.Name).OfType<string>().Where(n => _measures.ContainsKey(n) || string.Equals(n, measure, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
