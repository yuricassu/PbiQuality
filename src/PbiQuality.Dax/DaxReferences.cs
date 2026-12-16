namespace PbiQuality.Dax;

public enum DaxReferenceKind
{
    /// <summary>'Table'[Name] or Table[Name]: a column, or a measure written with its table.</summary>
    Qualified,
    /// <summary>[Name] alone: usually a measure; a column in row context (calculated columns, iterators).</summary>
    Unqualified,
    /// <summary>'Table' or Table alone (e.g. COUNTROWS ( Sales )). Unquoted candidates must be checked against the model.</summary>
    Table,
}

/// <param name="Table">Table name for Qualified and Table references; null for Unqualified.</param>
/// <param name="Name">Column or measure name; null for Table references.</param>
/// <param name="IsQuotedTable">For Table references: written as 'Table'. Unquoted ones may also be other identifiers.</param>
public sealed record DaxReference(DaxReferenceKind Kind, string? Table, string? Name, bool IsQuotedTable = false);

/// <summary>Finds the objects a DAX expression refers to, ignoring comments and strings.</summary>
public static class DaxReferences
{
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "VAR", "RETURN", "IN", "NOT", "AND", "OR", "TRUE", "FALSE", "ASC", "DESC",
        "DEFINE", "EVALUATE", "MEASURE", "COLUMN", "TABLE", "ORDER", "BY", "START", "AT",
    };

    public static IReadOnlyList<DaxReference> Extract(string? dax) =>
        Extract(DaxTokenizer.Tokenize(dax).Where(t => !t.IsTrivia).ToList());

    /// <summary>Same as <see cref="Extract(string?)"/> for tokens already without trivia (no new tokenizing).</summary>
    public static IReadOnlyList<DaxReference> Extract(IReadOnlyList<DaxToken> tokens)
    {
        var variables = DeclaredVariables(tokens);
        var result = new List<DaxReference>();

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var next = i + 1 < tokens.Count ? tokens[i + 1] : null;

            switch (t.Kind)
            {
                case DaxTokenKind.QuotedName when next?.Kind == DaxTokenKind.BracketName:
                case DaxTokenKind.Identifier when next?.Kind == DaxTokenKind.BracketName && !variables.Contains(t.Value):
                    result.Add(new DaxReference(DaxReferenceKind.Qualified, t.Value, next.Value));
                    i++;
                    break;

                case DaxTokenKind.QuotedName:
                    result.Add(new DaxReference(DaxReferenceKind.Table, t.Value, null, IsQuotedTable: true));
                    break;

                case DaxTokenKind.BracketName:
                    result.Add(new DaxReference(DaxReferenceKind.Unqualified, null, t.Value));
                    break;

                case DaxTokenKind.Identifier
                    when next is not { Kind: DaxTokenKind.Symbol, Text: "(" }
                         && !variables.Contains(t.Value)
                         && !Keywords.Contains(t.Value)
                         && !IsAfterVar(tokens, i):
                    // Could be an unquoted table, a keyword (RETURN, DESC…) or an enum (DAY, MONTH…):
                    // the caller keeps it only if a table with this name exists.
                    result.Add(new DaxReference(DaxReferenceKind.Table, t.Value, null));
                    break;
            }
        }

        return result;
    }

    private static HashSet<string> DeclaredVariables(IReadOnlyList<DaxToken> tokens)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Kind == DaxTokenKind.Identifier
                && tokens[i].Value.Equals("VAR", StringComparison.OrdinalIgnoreCase)
                && tokens[i + 1].Kind == DaxTokenKind.Identifier)
                names.Add(tokens[i + 1].Value);
        }

        return names;
    }

    private static bool IsAfterVar(IReadOnlyList<DaxToken> tokens, int i) =>
        i > 0 && tokens[i - 1].Kind == DaxTokenKind.Identifier
              && tokens[i - 1].Value.Equals("VAR", StringComparison.OrdinalIgnoreCase);
}
