using System.Text.RegularExpressions;
using System.Xml;

namespace PbiQuality.Dax;

public enum DaxFragmentProblem
{
    Empty,
    TooLong,
    /// <summary>A character that cannot be sent to the engine, or a "\r" alone: a new line on the screen, and not one for the engine.</summary>
    Character,
    /// <summary>A parenthesis, brace, text, name or comment that does not close, or closes what was not open.</summary>
    Unclosed,
    /// <summary>A command of a query (EVALUATE, DEFINE, MEASURE…) in the place of a formula, or stuck to a number.</summary>
    Statement,
}

/// <summary>
/// Whether a DAX that came from outside is one formula, and nothing else, before it goes inside a query: with a word more it would end the formula and
/// ask for another thing. The only check of this, for whoever receives the DAX and for whoever sends it to the engine. It knows the words of a query, not
/// the grammar: whoever sends the DAX also puts it between parentheses, with a new line before the last one, and then a word more is an error of the engine.
/// </summary>
public static partial class DaxFragment
{
    public const int MaxLength = 50_000;

    /// <summary>Null when it can go inside a query. It may still be wrong: only the engine tells.</summary>
    public static DaxFragmentProblem? ProblemOf(string? dax)
    {
        if (string.IsNullOrWhiteSpace(dax)) return DaxFragmentProblem.Empty;
        if (dax.Length > MaxLength) return DaxFragmentProblem.TooLong;
        if (!HasOnlyXmlCharacters(dax) || HasLoneReturn(dax)) return DaxFragmentProblem.Character;

        var tokens = DaxTokenizer.Tokenize(dax).Where(t => !t.IsTrivia).ToList();
        if (tokens.Count == 0) return DaxFragmentProblem.Empty; // only comments
        var open = new Stack<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind == DaxTokenKind.Unknown) return DaxFragmentProblem.Unclosed;
            if (token.Kind == DaxTokenKind.Identifier && IsStatement(token.Text, i + 1 < tokens.Count ? tokens[i + 1] : null)) return DaxFragmentProblem.Statement;
            if (token.Kind == DaxTokenKind.Number && !Number().IsMatch(token.Text)) return DaxFragmentProblem.Statement; // 1EVALUATE
            if (token.Kind != DaxTokenKind.Symbol) continue;
            if (token.Text is "(" or "{") open.Push(token.Text);
            else if (token.Text is ")" or "}" && (!open.TryPop(out var other) || other != (token.Text == ")" ? "(" : "{"))) return DaxFragmentProblem.Unclosed;
        }
        return open.Count > 0 ? DaxFragmentProblem.Unclosed : null;
    }

    /// <summary>MEASURE, COLUMN, TABLE and FUNCTION only matter when they declare something: "MEASURE T[x] = 1", and not "VAR t = Table RETURN".</summary>
    private static bool IsStatement(string word, DaxToken? next) => word.ToUpperInvariant() switch
    {
        "EVALUATE" or "DEFINE" or "MPARAMETER" => true,
        "MEASURE" or "COLUMN" or "TABLE" or "FUNCTION" => next?.Kind is DaxTokenKind.QuotedName
            || next?.Kind is DaxTokenKind.Identifier && next.Text.ToUpperInvariant() is not ("VAR" or "RETURN" or "IN"),
        _ => false,
    };

    [GeneratedRegex(@"^(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$")]
    private static partial Regex Number();

    private static bool HasLoneReturn(string text)
    {
        for (var i = text.IndexOf('\r'); i >= 0; i = text.IndexOf('\r', i + 1))
            if (i + 1 == text.Length || text[i + 1] != '\n') return true;
        return false;
    }

    private static bool HasOnlyXmlCharacters(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i])) continue;
            if (i + 1 >= text.Length || !XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i])) return false;
            i++;
        }
        return true;
    }
}
