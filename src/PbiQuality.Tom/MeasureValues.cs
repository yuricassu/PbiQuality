using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core.Proposals;
using PbiQuality.Dax;

namespace PbiQuality.Tom;

/// <summary>
/// The numbers of a measure with the DAX of the model and with the proposed one, without writing. For the person only: PbiQuality.Assist does not see this
/// project. Without the filters of the page and without the filters of security.
/// </summary>
public sealed partial class MeasureValues
{
    public const int MaxRows = 50;

    /// <summary>For each query: the total, and the parts.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    /// <summary>In the place of the value, when the DAX of the model is the one that does not work.</summary>
    public const string Broken = "não calcula";

    /// <summary>The same, when it is too slow, or when it is not known: only some of the parts fail, or this program cannot send it.</summary>
    public const string TooSlow = "não deu tempo", NotKnown = "não calculado";

    private readonly string _serverAddress, _databaseId;

    /// <param name="databaseId">Only this one: the numbers of another model are of no use.</param>
    public MeasureValues(string serverAddress, string databaseId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseId);
        (_serverAddress, _databaseId) = (DaxQuery.LocalOnly(serverAddress), databaseId);
    }

    /// <param name="table">With <paramref name="column"/>, for the parts too; null for the total only.</param>
    /// <exception cref="ArgumentException">The change is a text, which has no numbers.</exception>
    /// <exception cref="OperationCanceledException">Cancelled. Anything else that goes wrong is in the result.</exception>
    public async Task<MeasureComparison> CompareAsync(ProposedChange change, string? table, string? column, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!change.ChangesNumbers) throw new ArgumentException("A text has no numbers.", nameof(change));
        if (table is null != column is null) throw new ArgumentException("The column goes with its table.", nameof(column));
        try
        {
            return await DaxQuery.AskAsync(DaxQuery.Calculating, _serverAddress, _databaseId, Limit, query => Compare(query.Model, query.Run, change, table, column), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ModelConnectionException ex) { return None(ex.Message); }
        catch (Exception) when (!cancellationToken.IsCancellationRequested) { return None("O Power BI não devolveu o que era esperado."); }
    }

    /// <param name="run">One query. Apart, for the tests.</param>
    internal static MeasureComparison Compare(Model model, Func<string, DaxAnswer> run, ProposedChange change, string? table, string? column)
    {
        var dax = DaxChecker.DaxOf(change)!;
        if (DaxFragment.ProblemOf(dax) is not null) return None("O DAX proposto está incompleto ou tem um comando que não é de fórmula.");
        if (model.Tables.Find(change.Table) is not { } home) return None($"A tabela {change.Table} não existe mais no modelo.");

        string? before = null;
        var (format, isDynamic) = ("", false);
        if (change is ProposedChange.Dax { Edit: var edit })
        {
            if (home.Measures.Find(edit.Name) is not { } now) return None($"A medida [{edit.Name}] não existe mais na tabela {edit.Table}.");
            if ((now.Expression ?? "") != edit.Before) return None($"O DAX de [{edit.Name}] mudou no Power BI desde a leitura.");
            before = edit.Before;
            (format, isDynamic) = (now.FormatString ?? "", now.FormatStringDefinition is not null);
        }
        else if (change is ProposedChange.Measure { Created: var created }) format = created.FormatString;
        if (isDynamic) format = ""; // a DAX that only works inside a visual

        Column? by = null;
        if (column is not null)
        {
            by = model.Tables.Find(table)?.Columns.Find(column);
            if (by is null or { Type: ColumnType.RowNumber }) return None($"A coluna {table}[{column}] não existe mais no modelo.");
        }

        var problem = before is null ? null : DaxFragment.ProblemOf(before);
        var queries = new ValueQueries(change.Table, change.Name, dax, problem is null ? before : null,
            format, FreeName(model), new ModelNames(model).Between(dax, change.Name) ?? []);

        // Without the DAX of the model: why. It is left out when it is the one in the way: the proposal may be what fixes it, or what makes it fast.
        // One that cannot be sent may well work in the model.
        var missing = problem switch { null => null, DaxFragmentProblem.Character or DaxFragmentProblem.TooLong => NotKnown, _ => Broken };
        var total = Ask(q => q.Total(), Broken);
        if (total.Error is { } error) return None(Say(error));
        if (total.Rows is not [{ Length: 4 } row]) return None("O Power BI não devolveu o resultado.");
        var whole = queries.Read(row, 0, "", missing);
        if (by is null) return new(whole, [], false, null);

        var parts = Ask(q => q.Parts(by), NotKnown);
        if (parts.Error is { } wrong) return new(whole, [], false, Say(wrong));
        var values = parts.Rows.Select(r => queries.Read(r, 2, Show(r[0], r[1] as string), missing)).ToList();
        return new(whole, FirstOf(values), values.Count > MaxRows, null);

        DaxAnswer Ask(Func<ValueQueries, string> query, string whenItFails)
        {
            var answer = run(query(queries));
            if (answer.Error is null || queries.Before is null) return answer;
            missing = IsTimeout(answer.Error) ? TooSlow : whenItFails;
            queries = queries with { Before = null };
            return run(query(queries));
        }
    }

    /// <summary>In the order they came. When there are too many, the equal ones are the first to go.</summary>
    private static List<ComparedValue> FirstOf(IReadOnlyList<ComparedValue> values) =>
        values.Select((value, i) => (value, i)).OrderBy(x => x.value.IsSame).ThenBy(x => x.i).Take(MaxRows).OrderBy(x => x.i).Select(x => x.value).ToList();

    private static MeasureComparison None(string why) => new(null, [], false, why);

    private static bool IsTimeout(DaxError error) => error.Code == DaxError.TimedOut;

    /// <summary>The message of the engine may have data, and here it may: it is shown to the person, in the window, and goes nowhere else.</summary>
    private static string Say(DaxError error)
    {
        if (IsTimeout(error)) return $"O DAX novo passou de {Limit.TotalSeconds:0} segundos e foi interrompido."; // the one of the model was left out before
        var message = Place().Replace(error.Message, "").Replace("''", "'", StringComparison.Ordinal).Trim();
        if (message.Length > MaxMessage) message = message[..(char.IsHighSurrogate(message[MaxMessage - 1]) ? MaxMessage - 1 : MaxMessage)] + "…";
        return message.Length == 0 ? "O Power BI não conseguiu calcular." : $"O Power BI não conseguiu calcular: {message}";
    }

    private const int MaxMessage = 300;

    /// <summary>A place in our query, or in all the measures of the model together, which the person does not see.</summary>
    [GeneratedRegex(@"^(Query|MdxScript\(\w+\)) \(\d+, \d+\) ")]
    private static partial Regex Place();

    /// <summary>For the DAX of the model, beside the new one, in the same query.</summary>
    private static string FreeName(Model model)
    {
        var name = "PbiQuality antes";
        while (model.Tables.Any(t => t.Measures.ContainsName(name) || t.Columns.ContainsName(name))) name += "_";
        return name;
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <param name="formatted">By the engine, with the format of the measure or of the column.</param>
    internal static string Show(object? value, string? formatted) => value switch
    {
        null => "(vazio)",
        string text => text.Length == 0 ? "(texto vazio)" : text,
        bool yes => yes ? "Verdadeiro" : "Falso",
        double number when !double.IsFinite(number) => double.IsNaN(number) ? "não é um número" : number > 0 ? "infinito" : "-infinito",
        _ when !string.IsNullOrEmpty(formatted) => formatted,
        double number when number != 0 && Math.Abs(number) < 1e-6 => number.ToString("0.###E+0", PtBr),
        double number => number.ToString("#,0.##########", PtBr),
        decimal number => number.ToString("#,0.####", PtBr),
        long number => number.ToString("#,0", PtBr),
        DateTime date => date.ToString(date.TimeOfDay == TimeSpan.Zero ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm:ss", PtBr),
        _ => Convert.ToString(value, PtBr) ?? "",
    };

    /// <summary>
    /// The same value. The engine adds in parallel, in any order: the last digits of a sum of decimals may change from one query to the next, and that is not a
    /// difference, nor is what is left of numbers that cancel each other. Nothing and zero are different.
    /// </summary>
    internal static bool IsSame(object? before, object? after) => (before, after) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        (double or decimal or long, double or decimal or long) when before is double || after is double =>
            Near(Convert.ToDouble(before, CultureInfo.InvariantCulture), Convert.ToDouble(after, CultureInfo.InvariantCulture)),
        (decimal or long, decimal or long) => Convert.ToDecimal(before, CultureInfo.InvariantCulture) == Convert.ToDecimal(after, CultureInfo.InvariantCulture),
        _ => before.Equals(after),
    };

    private static bool Near(double a, double b) => a.Equals(b) || double.IsFinite(a) && double.IsFinite(b) && Math.Abs(a - b) <= 1e-12 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
}

/// <summary>The pure part: the queries, with both DAX in each one, and the values in their rows.</summary>
/// <param name="Before">Null when there is none, or when it does not calculate: the new one is asked for alone.</param>
/// <param name="FreeName">Of no measure in the model.</param>
internal sealed record ValueQueries(
    string Table, string Name, string After, string? Before, string Format, string FreeName, IReadOnlyList<(string Table, string Name, string Dax)> Chain)
{
    private string New => DaxText.Of(Table, Name);
    private string Old => Before is null ? "BLANK ()" : DaxText.Of(Table, FreeName);

    private string Define() => DaxText.Define([(Table, Name, After), .. Before is { } dax ? [(Table, FreeName, dax)] : Array.Empty<(string, string, string)>(), .. Chain]);

    /// <summary>FORMAT over a column of texts is an error of types, and a DAX may give a text in one row and a number in another.</summary>
    private static string Formatted(string value, string? format) =>
        string.IsNullOrEmpty(format) ? "\"\"" : $"IF ( ISTEXT ( {value} ), \"\", FORMAT ( {value}, {DaxText.Text(format)}, \"pt-BR\" ) )";

    private string Values(string old, string @new) => $"\"b\", {old}, \"bf\", {Formatted(old, Format)}, \"a\", {@new}, \"af\", {Formatted(@new, Format)}";

    public string Total() => $"{Define()}EVALUATE ROW ( {Values(Old, New)} )";

    /// <summary>What <see cref="MeasureValues.IsSame"/> says, for the engine: 1 or 0. The last digits of a sum would fill the places of what does change.
    /// Never "[@b] = [@a]": with another type on each side the whole query fails.</summary>
    private const string Same = """
        IF (
                        ISNUMBER ( [@b] ) && ISNUMBER ( [@a] ),
                        IF ( EXACT ( [@b] & "", [@a] & "" ) || ABS ( [@b] - [@a] ) < 1E-12 * MAX ( 1, MAX ( ABS ( [@b] ), ABS ( [@a] ) ) ), 1, 0 ),
                        IF ( ISBLANK ( [@b] ) = ISBLANK ( [@a] ) && ISTEXT ( [@b] ) = ISTEXT ( [@a] ) && EXACT ( [@b] & "", [@a] & "" ), 1, 0 )
                    )
        """;

    /// <summary>
    /// In the order of the column, or of the one that sorts it. When there are too many, the ones that change are the first to stay: otherwise fifty equal rows
    /// would hide the one that matters.
    /// </summary>
    public string Parts(Column by)
    {
        var key = DaxText.Of(by.Table.Name, by.Name);
        var sort = by.SortByColumn is { } other && other != by ? DaxText.Of(by.Table.Name, other.Name) : null;
        return $"""
            {Define()}EVALUATE
            SELECTCOLUMNS (
                TOPN (
                    {MeasureValues.MaxRows + 1},
                    SUMMARIZECOLUMNS ( {key}, {(sort is null ? "" : sort + ", ")}"@b", {Old}, "@a", {New} ),
                    {Same}, ASC,
                    {sort ?? key}, ASC
                ),
                "k", {key}, "kf", {Formatted(key, by.DataType is DataType.String or DataType.Boolean ? null : by.FormatString)}, {Values("[@b]", "[@a]")}, "s", {sort ?? key}
            )
            ORDER BY [s] ASC
            """;
    }

    /// <param name="at">Where the four of <see cref="Values"/> begin.</param>
    /// <param name="missing">What to say in the place of the value of the DAX of the model, when there is one and it was left out.</param>
    public ComparedValue Read(object?[] row, int at, string label, string? missing) => new(label,
        missing ?? (Before is null ? null : MeasureValues.Show(row[at], row[at + 1] as string)),
        MeasureValues.Show(row[at + 2], row[at + 3] as string),
        missing is null && Before is not null && MeasureValues.IsSame(row[at], row[at + 2])) { IsCompared = missing is null or MeasureValues.Broken };
}
