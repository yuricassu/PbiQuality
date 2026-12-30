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

    private readonly Dictionary<string, HashSet<string>> _columns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MeasureSnapshot> _measures = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _anyColumn = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The DAX of calculated tables and columns, by "table" and "table[column]".</summary>
    private readonly Dictionary<string, string> _calculated = new(StringComparer.OrdinalIgnoreCase);

    public DaxNames(ModelSnapshot model)
    {
        foreach (var table in model.Tables)
        {
            _columns[table.Name] = table.Columns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _anyColumn.UnionWith(table.Columns.Select(c => c.Name));
            foreach (var measure in table.Measures) _measures.TryAdd(measure.Name, measure);
            // NAMEOF ( [x] ) is only a text: it does not calculate the measure.
            if (table is { Kind: TableKind.Calculated, Expression: { } dax } && !dax.Contains("NAMEOF", StringComparison.OrdinalIgnoreCase)) _calculated[table.Name] = dax;
            foreach (var column in table.Columns.Where(c => c is { Kind: ColumnKind.Calculated, Expression: not null })) _calculated[$"{table.Name}[{column.Name}]"] = column.Expression!;
        }
    }

    public MeasureSnapshot? Measure(string name) => _measures.GetValueOrDefault(name);
    public bool IsColumn(string table, string name) => _columns.TryGetValue(table, out var columns) && columns.Contains(name);

    /// <param name="isProposed">Whether a measure with this name is still only a proposal.</param>
    /// <returns>Why the DAX cannot be taken (pt-BR), or null.</returns>
    public string? ProblemOf(string dax, string measure, Func<string, bool> isProposed)
    {
        foreach (var (table, name, start) in Cited(dax))
        {
            if (table is not null && !_columns.ContainsKey(table)) return $"A tabela '{PlainText.Clip(table)}' não existe no modelo{At(dax, start)}.";
            if (name is null || _measures.ContainsKey(name) || IsSomeColumn(table, name)) continue;
            if (Same(name, measure)) return OnItself;
            if (isProposed(name)) return $"Cita a medida [{PlainText.Clip(name)}], que ainda é só uma proposta. Proponha esta depois de a pessoa gravar a primeira.";
            if (table is not null) return $"{PlainText.Clip(table)}[{PlainText.Clip(name)}] não existe no modelo{At(dax, start)}.";
        }
        return CycleOf(dax, measure);
    }

    private bool IsSomeColumn(string? table, string name) => table is null ? _anyColumn.Contains(name) : IsColumn(table, name);

    /// <summary>From the DAX, by the measures, calculated columns and calculated tables that it cites, back to the measure.</summary>
    private string? CycleOf(string dax, string measure)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var open = new Stack<(string Dax, string? By)>([(dax, null)]);
        while (open.TryPop(out var one))
        {
            foreach (var (table, name, _) in Cited(one.Dax))
            {
                if (name is not null && !IsSomeColumn(table, name))
                {
                    if (Same(name, measure)) return one.By is null ? OnItself : $"Referência circular: {PlainText.Clip(one.By)}, que este DAX cita, depende desta medida.";
                    if (_measures.TryGetValue(name, out var cited)) Follow($"[{cited.Name}]", cited.Expression);
                    continue;
                }
                if (table is null) continue; // [x] that may be a column: of which table is not certain
                if (_calculated.TryGetValue(table, out var ofTable)) Follow(table, ofTable);
                if (name is not null && _calculated.TryGetValue($"{table}[{name}]", out var ofColumn)) Follow($"{table}[{name}]", ofColumn);
            }

            void Follow(string what, string expression) { if (seen.Add(what)) open.Push((expression, one.By ?? what)); }
        }
        return null;
    }

    /// <summary>What is certainly a name of the model, or should be: a table between quotes, a column with its table, and what is between brackets.</summary>
    private IEnumerable<(string? Table, string? Name, int Start)> Cited(string dax)
    {
        var tokens = DaxExpression.Parse(dax).Tokens;
        var texts = tokens.Where(t => t.Kind == DaxTokenKind.String).Select(t => t.Value).ToList();
        var made = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var variables = tokens.Zip(tokens.Skip(1)).Where(p => p.First.Kind == DaxTokenKind.Identifier && Same(p.First.Value, "VAR")).Select(p => p.Second.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var (before, next) = (i > 0 ? tokens[i - 1] : null, i + 1 < tokens.Count ? tokens[i + 1] : null);
            var name = next?.Kind == DaxTokenKind.BracketName ? next : null;
            switch (token.Kind)
            {
                // Without quotes it may also be RETURN [x] or a variable: only a table of the model counts.
                case DaxTokenKind.QuotedName when _columns.ContainsKey(token.Value) || !IsMadeHere(token.Value):
                case DaxTokenKind.Identifier when name is not null && _columns.ContainsKey(token.Value) && !variables.Contains(token.Value):
                    yield return (token.Value, name is null || IsMadeHere(name.Value) ? null : name.Value, token.Start);
                    if (name is not null) i++;
                    break;
                case DaxTokenKind.QuotedName when name is not null: // SELECTCOLUMNS ( …, "'Nova'[x]", … )
                    i++;
                    break;
                case DaxTokenKind.Identifier when next is not { Kind: DaxTokenKind.Symbol, Text: "(" } && _calculated.ContainsKey(token.Value) && !variables.Contains(token.Value):
                    yield return (token.Value, null, token.Start);
                    break;
                // Not Vendas[Data].[Ano], a level of the automatic dates, which are not in the snapshot as a column of the table; nor sumiu[x], of a table that is not there.
                case DaxTokenKind.BracketName when before?.Text != "." && !IsWithTable(before, token) && !OfDax().IsMatch(token.Value) && !IsMadeHere(token.Value):
                    yield return (null, token.Value, token.Start);
                    break;
            }
        }

        static bool IsWithTable(DaxToken? before, DaxToken name) => before is { Kind: DaxTokenKind.Identifier } && before.Start + before.Text.Length == name.Start;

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
