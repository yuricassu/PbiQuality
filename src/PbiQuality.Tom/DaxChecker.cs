using PbiQuality.Core.Proposals;
using PbiQuality.Dax;

namespace PbiQuality.Tom;

/// <summary>
/// Asks the Power BI Desktop that the model was read from. The query defines the measure and does not ask for its value: the engine looks at the whole DAX, does
/// not calculate it, and does not go to the source of a DirectQuery table, which Claude would otherwise make it do.
/// </summary>
public sealed class DaxChecker : IDaxChecker
{
    private const uint Circular = 0xC13A0002;

    /// <summary>It takes some thousandths of a second. The rest is for a Power BI that is busy.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private readonly string _serverAddress, _databaseId;

    /// <summary>Good while the model is in the same edition. Set by one query at a time.</summary>
    private volatile Known? _known;

    private sealed record Known((long, DateTime) Edition, ModelNames Names);

    /// <param name="databaseId">Only this one: a DAX that is good for another model says nothing.</param>
    public DaxChecker(string serverAddress, string databaseId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseId);
        (_serverAddress, _databaseId) = (DaxQuery.LocalOnly(serverAddress), databaseId);
    }

    public async Task<DaxProblem?> CheckAsync(ProposedChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (DaxOf(change) is not { } dax) return null; // a text has no DAX
        if (DaxFragment.ProblemOf(dax) is not null) return new(DaxProblemKind.Syntax);
        try
        {
            return await DaxQuery.AskAsync(DaxQuery.Checking, _serverAddress, _databaseId, Limit, query =>
            {
                var error = query.Run(QueryFor(change.Table, change.Name, dax)).Error;
                // A measure that depends on itself is only an error for the engine when something asks for it, and it is the first thing that the engine sees. Any
                // other error of this query is of the calculation or of the source, and says nothing of a DAX that was already taken.
                if (error is null && NamesOf(query).Between(dax, change.Name) is { } chain
                    && query.Run(CircularQueryFor(change.Table, change.Name, dax, chain)).Error is { Code: Circular } circular) error = circular;
                return error is null ? null : ProblemOf(() => NamesOf(query), dax, error);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return new(DaxProblemKind.NotChecked); } // its message may have data
    }

    private ModelNames NamesOf(DaxQuery query)
    {
        if (_known is { } known && known.Edition == query.Edition) return known.Names;
        var names = new ModelNames(query.Model);
        _known = new(query.Edition, names);
        return names;
    }

    internal static string? DaxOf(ProposedChange change) => change switch
    {
        ProposedChange.Dax { Edit: var edit } => edit.After,
        ProposedChange.Measure { Created: var created } => created.Expression,
        _ => null,
    };

    internal static string QueryFor(string table, string name, string dax) => $"{DaxText.Define([(table, name, dax)])}EVALUATE ROW ( \"v\", 1 )";

    /// <summary>It leaves out its only row: nothing is calculated here either, but a DirectQuery table may be reached when it is not circular after all.</summary>
    internal static string CircularQueryFor(string table, string name, string dax, IEnumerable<(string Table, string Name, string Dax)> chain) =>
        $"{DaxText.Define([(table, name, dax), .. chain])}EVALUATE FILTER ( ROW ( \"v\", {DaxText.Of(table, name)} ), FALSE () )";

    /// <summary>By the code, and never by the message, which is in the language of Power BI Desktop.</summary>
    internal static DaxProblem ProblemOf(Func<ModelNames> names, string dax, DaxError error)
    {
        var (line, column) = DaxText.Within(dax, error);
        DaxProblemKind? kind = error.Code switch
        {
            _ when error.Code >> 16 == 0xC10E => DaxProblemKind.Syntax,
            Circular => DaxProblemKind.Circular,
            0xC13A0003 or 0xC13A002D => DaxProblemKind.UnknownName,
            // [Valor]: nothing with this name, or a column that cannot be used there, such as one that needs a SUM around it.
            0xC13A0004 or 0xC13A0005 or 0xC13A002C => IsColumn(names, dax, line, column) ? DaxProblemKind.Other : DaxProblemKind.UnknownName,
            _ => null,
        };
        // Another error of the DAX. Whatever else there is, such as the time limit, says nothing about it.
        kind ??= (error.Code >> 16) is 0xC10A or 0xC13A ? DaxProblemKind.Other : DaxProblemKind.NotChecked;
        return kind is DaxProblemKind.NotChecked ? new(DaxProblemKind.NotChecked) : new(kind.Value, line, column);
    }

    private static bool IsColumn(Func<ModelNames> names, string dax, int? line, int? column)
    {
        if (line is null || column is null) return false;
        var start = 0;
        for (var i = 1; i < line; i++) start = dax.IndexOf('\n', start) + 1;
        start += column.Value - 1;
        var cited = DaxTokenizer.Tokenize(dax).Where(t => t.Start >= start && !t.IsTrivia).Take(2).ToList();
        return cited switch
        {
            [{ Kind: DaxTokenKind.BracketName } name, ..] => names().IsColumn(null, name.Value),
            [{ Kind: DaxTokenKind.QuotedName or DaxTokenKind.Identifier } table, { Kind: DaxTokenKind.BracketName } name] => names().IsColumn(table.Value, name.Value),
            _ => false,
        };
    }
}
