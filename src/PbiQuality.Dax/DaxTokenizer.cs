using System.Text;

namespace PbiQuality.Dax;

public enum DaxTokenKind
{
    Whitespace,
    /// <summary>// or -- up to the end of the line, which for Power BI is only "\n": a "\r" alone is still the comment.</summary>
    LineComment,
    /// <summary>/* ... */, and one may have another inside, as in Power BI.</summary>
    BlockComment,
    /// <summary>"text", with "" as an escaped quote.</summary>
    String,
    Number,
    /// <summary>'Table name', with '' as an escaped quote.</summary>
    QuotedName,
    /// <summary>[Column or measure], with ]] as an escaped bracket.</summary>
    BracketName,
    /// <summary>Function, keyword, variable or unquoted table name.</summary>
    Identifier,
    /// <summary>Operators and punctuation: ( ) , = &amp;&amp; etc.</summary>
    Symbol,
    /// <summary>Text the tokenizer could not classify (e.g. an unterminated string); kept so no text is lost.</summary>
    Unknown,
}

/// <param name="Text">Exact source text, including quotes and brackets.</param>
/// <param name="Value">Unescaped content for names and strings; equal to Text otherwise.</param>
public sealed record DaxToken(DaxTokenKind Kind, string Text, string Value, int Start)
{
    public bool IsTrivia => Kind is DaxTokenKind.Whitespace or DaxTokenKind.LineComment or DaxTokenKind.BlockComment;
}

/// <summary>
/// Splits DAX into tokens without losing any character: concatenating every token's Text gives the input back.
/// </summary>
public static class DaxTokenizer
{
    private static readonly string[] TwoCharSymbols = ["&&", "||", "<=", ">=", "<>", "=="];

    public static IReadOnlyList<DaxToken> Tokenize(string? dax)
    {
        var tokens = new List<DaxToken>();
        if (string.IsNullOrEmpty(dax)) return tokens;

        var i = 0;
        while (i < dax.Length)
        {
            var start = i;
            var c = dax[i];

            if (char.IsWhiteSpace(c))
            {
                while (i < dax.Length && char.IsWhiteSpace(dax[i])) i++;
                tokens.Add(Simple(DaxTokenKind.Whitespace, dax, start, i));
            }
            else if ((c == '/' && Peek(dax, i + 1) == '/') || (c == '-' && Peek(dax, i + 1) == '-'))
            {
                while (i < dax.Length && dax[i] != '\n') i++;
                while (dax[i - 1] == '\r') i--; // of the "\r\n"
                tokens.Add(Simple(DaxTokenKind.LineComment, dax, start, i));
            }
            else if (c == '/' && Peek(dax, i + 1) == '*')
            {
                var depth = 1;
                for (i += 2; depth > 0 && i < dax.Length;)
                {
                    var step = (dax[i], Peek(dax, i + 1)) switch { ('/', '*') => 1, ('*', '/') => -1, _ => 0 };
                    depth += step;
                    i += step == 0 ? 1 : 2;
                }
                tokens.Add(Simple(depth > 0 ? DaxTokenKind.Unknown : DaxTokenKind.BlockComment, dax, start, i));
            }
            else if (c == '"')
            {
                tokens.Add(Delimited(DaxTokenKind.String, dax, ref i, '"', '"'));
            }
            else if (c == '\'')
            {
                tokens.Add(Delimited(DaxTokenKind.QuotedName, dax, ref i, '\'', '\''));
            }
            else if (c == '[')
            {
                tokens.Add(Delimited(DaxTokenKind.BracketName, dax, ref i, '[', ']'));
            }
            else if (char.IsDigit(c) || (c == '.' && char.IsDigit(Peek(dax, i + 1))))
            {
                // Digits, decimal point, exponent letters and an exponent sign (1E+3, 2.5e-4).
                while (i < dax.Length && (char.IsLetterOrDigit(dax[i]) || dax[i] == '.'
                    || (dax[i] is '+' or '-' && dax[i - 1] is 'e' or 'E' && char.IsDigit(Peek(dax, i + 1)))))
                    i++;
                tokens.Add(Simple(DaxTokenKind.Number, dax, start, i));
            }
            else if (char.IsLetter(c) || c == '_')
            {
                // Unquoted names: letters, digits, underscore; function names may contain dots (e.g. PERCENTILE.INC).
                while (i < dax.Length && (char.IsLetterOrDigit(dax[i]) || dax[i] == '_' || dax[i] == '.')) i++;

                // Date literal dt"2024-01-01": one token, since a space after dt would change its meaning.
                if (i - start == 2 && dax.AsSpan(start, 2).Equals("dt", StringComparison.OrdinalIgnoreCase) && Peek(dax, i) == '"')
                {
                    var literal = Delimited(DaxTokenKind.String, dax, ref i, '"', '"');
                    tokens.Add(literal.Kind == DaxTokenKind.Unknown
                        ? new DaxToken(DaxTokenKind.Unknown, dax[start..], dax[start..], start)
                        : new DaxToken(DaxTokenKind.String, dax[start..i], literal.Value, start));
                    continue;
                }

                tokens.Add(Simple(DaxTokenKind.Identifier, dax, start, i));
            }
            else
            {
                var two = i + 1 < dax.Length ? dax.Substring(i, 2) : "";
                i += TwoCharSymbols.Contains(two) ? 2 : 1;
                tokens.Add(Simple(DaxTokenKind.Symbol, dax, start, i));
            }
        }

        return tokens;
    }

    private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

    private static DaxToken Simple(DaxTokenKind kind, string dax, int start, int end)
    {
        var text = dax[start..end];
        return new DaxToken(kind, text, text, start);
    }

    /// <summary>Reads open…close where a doubled close character is an escape. Unterminated → Unknown up to the end.</summary>
    private static DaxToken Delimited(DaxTokenKind kind, string dax, ref int i, char open, char close)
    {
        var start = i;
        var value = new StringBuilder();
        i++; // skip opening char
        while (i < dax.Length)
        {
            if (dax[i] == close)
            {
                if (Peek(dax, i + 1) == close)
                {
                    value.Append(close);
                    i += 2;
                    continue;
                }

                i++;
                return new DaxToken(kind, dax[start..i], value.ToString(), start);
            }

            value.Append(dax[i]);
            i++;
        }

        return new DaxToken(DaxTokenKind.Unknown, dax[start..], dax[start..], start);
    }
}
