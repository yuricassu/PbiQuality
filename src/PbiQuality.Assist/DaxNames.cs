using System.Text.RegularExpressions;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Assist;

/// <summary>
/// The names that a DAX cites, against the model. It only says what is certain: a name that DAX could make up (a column of ADDCOLUMNS, [Value], [Date]) is left for
/// Power BI to tell, since refusing a DAX that is right is worse than asking.
/// </summary>
internal sealed partial class DaxNames
{
    private const string OnItself = "Referência circular: a medida citaria a si mesma.";

    /// <summary>RETURN[x], without a space, is not a column of a table.</summary>
    private static readonly HashSet<string> Keywords = new(["RETURN", "IN", "NOT", "BY"], StringComparer.OrdinalIgnoreCase);
    /// <summary>DATEADD ( …, -1, MONTH ): not the table with this name.</summary>
    private static readonly HashSet<string> Intervals = new(["DAY", "WEEK", "MONTH", "QUARTER", "YEAR"], StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, HashSet<string>> _columns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MeasureSnapshot> _measures = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The tables that have a column with this name.</summary>
    private readonly Dictionary<string, List<string>> _tablesWith = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The DAX of calculated tables and columns, by "table" and "table[column]".</summary>
    private readonly Dictionary<string, string> _calculated = new(StringComparer.OrdinalIgnoreCase);

    public DaxNames(ModelSnapshot model)
    {
        foreach (var table in model.Tables)
        {
            _columns[table.Name] = table.Columns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var column in table.Columns)
            {
                if (!_tablesWith.TryGetValue(column.Name, out var tables)) _tablesWith[column.Name] = tables = [];
                tables.Add(table.Name);
            }
            foreach (var measure in table.Measures) _measures.TryAdd(measure.Name, measure);
            if (table is { Kind: TableKind.Calculated, Expression: { } dax }) _calculated[table.Name] = dax;
            foreach (var column in table.Columns.Where(c => c is { Kind: ColumnKind.Calculated, Expression: not null })) _calculated[$"{table.Name}[{column.Name}]"] = column.Expression!;
        }
    }

    public MeasureSnapshot? Measure(string name) => _measures.GetValueOrDefault(name);
    public bool IsColumn(string table, string name) => _columns.TryGetValue(table, out var columns) && columns.Contains(name);

    /// <summary>Something of the model has exactly this name, whatever its characters.</summary>
    public bool IsName(string name) => _measures.ContainsKey(name) || _columns.ContainsKey(name) || _tablesWith.ContainsKey(name);

    /// <param name="isProposed">Whether a measure with this name is still only a proposal.</param>
    /// <returns>Why the DAX cannot be taken (pt-BR), or null.</returns>
    public string? ProblemOf(string dax, string measure, Func<string, bool> isProposed)
    {
        foreach (var (table, name, start, isColumn, _) in Cited(dax, null))
        {
            if (table is not null && !_columns.ContainsKey(table)) return $"A tabela '{PlainText.Clip(table)}' não existe no modelo{At(dax, start)}.";
            if (name is null || _measures.ContainsKey(name) || isColumn) continue;
            if (Same(name, measure)) return OnItself;
            if (isProposed(name)) return $"Cita a medida [{PlainText.Clip(name)}], que ainda é só uma proposta. Proponha esta depois de a pessoa gravar a primeira.";
            if (table is not null) return $"{PlainText.Clip(table)}[{PlainText.Clip(name)}] não existe no modelo{At(dax, start)}.";
        }
        return CycleOf(dax, measure);
    }

    /// <summary>From the DAX, by the measures, calculated columns and calculated tables that it cites, back to the measure.</summary>
    private string? CycleOf(string dax, string measure)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var open = new Stack<(string Dax, string? Owner, string? By)>([(dax, null, null)]);
        while (open.TryPop(out var one))
        {
            foreach (var (table, name, _, isColumn, isOnlyName) in Cited(one.Dax, one.Owner))
            {
                if (isOnlyName) continue; // NAMEOF ( [x] ) is a text: it calculates nothing
                if (name is not null && !isColumn)
                {
                    if (Same(name, measure)) return one.By is null ? OnItself : $"Referência circular: {PlainText.Clip(one.By)}, que este DAX cita, depende desta medida.";
                    if (_measures.TryGetValue(name, out var cited)) Follow($"[{cited.Name}]", cited.Expression, null);
                    continue;
                }
                if (table is null) continue; // [x] that may be a column: of which table is not certain
                if (_calculated.TryGetValue(table, out var ofTable)) Follow(table, ofTable, null);
                if (name is not null && _calculated.TryGetValue($"{table}[{name}]", out var ofColumn)) Follow($"{table}[{name}]", ofColumn, table);
            }

            void Follow(string what, string expression, string? owner) { if (seen.Add(what)) open.Push((expression, owner, one.By ?? what)); }
        }
        return null;
    }

    /// <summary>
    /// What is certainly a name of the model, or should be: a table between quotes, a column with its table, and what is between brackets. That may be a column when
    /// the DAX cites a table that has it, or is of one.
    /// </summary>
    /// <param name="owner">The table of a calculated column.</param>
    private IEnumerable<(string? Table, string? Name, int Start, bool IsColumn, bool IsOnlyName)> Cited(string dax, string? owner)
    {
        var tokens = DaxExpression.Parse(dax).Tokens;
        var texts = tokens.Where(t => t.Kind == DaxTokenKind.String).Select(t => t.Value).ToList();
        var made = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var variables = tokens.Zip(tokens.Skip(1)).Where(p => p.First.Kind == DaxTokenKind.Identifier && Same(p.First.Value, "VAR")).Select(p => p.Second.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tables = tokens.Where(t => t.Kind is DaxTokenKind.QuotedName or DaxTokenKind.Identifier).Select(t => t.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (owner is not null) tables.Add(owner);
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var (before, next) = (i > 0 ? tokens[i - 1] : null, i + 1 < tokens.Count ? tokens[i + 1] : null);
            var name = next?.Kind == DaxTokenKind.BracketName ? next : null;
            var isOnlyName = i > 1 && before!.Text == "(" && tokens[i - 2] is { Kind: DaxTokenKind.Identifier } call && Same(call.Value, "NAMEOF");
            switch (token.Kind)
            {
                // Without quotes it may also be RETURN [x] or a variable: only a table of the model counts.
                case DaxTokenKind.QuotedName when _columns.ContainsKey(token.Value) || !IsMadeHere(token.Value):
                case DaxTokenKind.Identifier when name is not null && _columns.ContainsKey(token.Value) && !variables.Contains(token.Value):
                    var known = name is null || IsMadeHere(name.Value) ? null : name.Value;
                    yield return (token.Value, known, token.Start, known is not null && IsColumn(token.Value, known), isOnlyName);
                    if (name is not null) i++;
                    break;
                case DaxTokenKind.QuotedName when name is not null: // SELECTCOLUMNS ( …, "'Nova'[x]", … )
                    i++;
                    break;
                case DaxTokenKind.Identifier when next is not { Kind: DaxTokenKind.Symbol, Text: "(" } && _calculated.ContainsKey(token.Value) && !variables.Contains(token.Value) && !Intervals.Contains(token.Value):
                    yield return (token.Value, null, token.Start, false, isOnlyName);
                    break;
                // Not Vendas[Data].[Ano], a level of the automatic dates, which are not in the snapshot as a column of the table; nor sumiu[x], of a table that is not there.
                case DaxTokenKind.BracketName when before?.Text != "." && !IsWithTable(before, token) && !OfDax().IsMatch(token.Value) && !IsMadeHere(token.Value):
                    yield return (null, token.Value, token.Start, _tablesWith.TryGetValue(token.Value, out var with) && with.Any(tables.Contains), isOnlyName);
                    break;
            }
        }

        static bool IsWithTable(DaxToken? before, DaxToken name) => before is { Kind: DaxTokenKind.Identifier } && !Keywords.Contains(before.Value) && before.Start + before.Text.Length == name.Start;

        bool IsMadeHere(string cited) => made.TryGetValue(cited, out var known) ? known : made[cited] = texts.Any(t => t.Contains(cited, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The columns that DAX names by itself: { 1, 2 }, GENERATESERIES and CALENDAR.</summary>
    [GeneratedRegex(@"^(Value\d*|Date)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OfDax();

    private static string At(string dax, int start)
    {
        var before = dax.AsSpan(0, start);
        return $" (linha {before.Count('\n') + 1}, coluna {start - before.LastIndexOf('\n')})";
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
