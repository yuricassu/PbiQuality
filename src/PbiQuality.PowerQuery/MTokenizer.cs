using System.Globalization;
using System.Text;

namespace PbiQuality.PowerQuery;

internal enum MTokenKind
{
    Whitespace,
    /// <summary>// up to the end of the line, or /* ... */.</summary>
    Comment,
    /// <summary>"text", with "" as an escaped quote and #(lf) and the like as escaped characters.</summary>
    Text,
    Number,
    /// <summary>Name, keyword, or function of the library with its dots (Table.SelectRows, #date).</summary>
    Name,
    /// <summary>#"Name with spaces".</summary>
    QuotedName,
    Symbol,
    /// <summary>Text that is not M (an unterminated string, a stray character); kept so no text is lost.</summary>
    Unknown,
}

/// <param name="Text">Exact source text.</param>
/// <param name="Value">Unescaped content for texts and quoted names; equal to Text otherwise.</param>
/// <param name="Start">Index of its first character in the query.</param>
internal sealed record MToken(MTokenKind Kind, string Text, string Value, int Start);

/// <summary>Splits M into tokens without losing any character. Internal: tokens have the text of the query, which must not leave this project.</summary>
internal static class MTokenizer
{
    private const string Symbols = "()[]{},;=<>+-*/&@!?.";
    private static readonly string[] LongSymbols = ["...", "=>", "<>", "<=", ">=", "..", "??"];

    public static IReadOnlyList<MToken> Tokenize(string? m, CancellationToken ct = default)
    {
        var tokens = new List<MToken>();
        if (string.IsNullOrEmpty(m)) return tokens;

        var i = 0;
        while (i < m.Length)
        {
            if (tokens.Count % 4096 == 0) ct.ThrowIfCancellationRequested();
            var start = i;
            var c = m[i];
            var next = Peek(m, i + 1);

            if (char.IsWhiteSpace(c))
            {
                while (i < m.Length && char.IsWhiteSpace(m[i])) i++;
                Add(MTokenKind.Whitespace);
            }
            else if (c == '/' && next == '/')
            {
                while (i < m.Length && m[i] is not ('\n' or '\r')) i++;
                Add(MTokenKind.Comment);
            }
            else if (c == '/' && next == '*')
            {
                var end = m.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? m.Length : end + 2;
                Add(end < 0 ? MTokenKind.Unknown : MTokenKind.Comment);
            }
            else if (c == '"' || (c == '#' && next == '"'))
            {
                i += c == '#' ? 2 : 1;
                var from = i;
                if (!SkipToClosingQuote(m, ref i)) Add(MTokenKind.Unknown);
                else Add(c == '#' ? MTokenKind.QuotedName : MTokenKind.Text, Unescape(m[from..(i - 1)]));
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(next)))
            {
                // 1..5 is a range, not "1." and ".5"; 1e-3 is one number.
                while (i < m.Length && (char.IsAsciiLetterOrDigit(m[i]) || (m[i] == '.' && Peek(m, i + 1) != '.')
                    || (m[i] is '+' or '-' && m[i - 1] is 'e' or 'E' && !IsHex(m, start) && char.IsAsciiDigit(Peek(m, i + 1)))))
                    i++;
                Add(MTokenKind.Number);
            }
            else if (IsNameStart(c) || (c == '#' && IsNameStart(next)))
            {
                i++;
                while (i < m.Length && (IsNamePart(m[i]) || (m[i] == '.' && IsNameStart(Peek(m, i + 1))))) i++;
                Add(MTokenKind.Name);
            }
            else
            {
                var rest = m.AsSpan(i);
                var length = 1;
                foreach (var s in LongSymbols)
                {
                    if (!rest.StartsWith(s, StringComparison.Ordinal)) continue;
                    length = s.Length;
                    break;
                }
                i += length;
                Add(Symbols.Contains(c) ? MTokenKind.Symbol : MTokenKind.Unknown);
            }

            void Add(MTokenKind kind, string? value = null) => tokens.Add(new MToken(kind, m[start..i], value ?? m[start..i], start));
        }

        return tokens;
    }

    private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

    private static bool IsHex(string m, int start) => m[start] == '0' && Peek(m, start + 1) is 'x' or 'X';

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_' || char.GetUnicodeCategory(c) == UnicodeCategory.LetterNumber;

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c)
        is UnicodeCategory.LetterNumber or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark
        or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format;

    /// <returns>False when the text ends first; <paramref name="i"/> is then the end.</returns>
    private static bool SkipToClosingQuote(string m, ref int i)
    {
        while (i < m.Length)
        {
            if (m[i++] != '"') continue;
            if (Peek(m, i) != '"') return true;
            i++; // "" is a quote inside the text
        }
        return false;
    }

    /// <summary>"" and the escapes #(cr), #(lf), #(tab), #(#), #(0041) and lists of them. What is not an escape stays as written.</summary>
    internal static string Unescape(string text)
    {
        if (!text.Contains('"') && !text.Contains("#(", StringComparison.Ordinal)) return text;
        var value = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') i++;
            else if (text[i] == '#' && Peek(text, i + 1) == '(')
            {
                var end = text.IndexOf(')', i);
                if (end > 0 && Characters(text[(i + 2)..end]) is { } characters)
                {
                    value.Append(characters);
                    i = end;
                    continue;
                }
            }
            value.Append(i < text.Length ? text[i] : '"');
        }
        return value.ToString();
    }

    private static string? Characters(string escape)
    {
        var value = new StringBuilder();
        foreach (var part in escape.Split(','))
        {
            switch (part.Trim())
            {
                case "cr": value.Append('\r'); break;
                case "lf": value.Append('\n'); break;
                case "tab": value.Append('\t'); break;
                case "#": value.Append('#'); break;
                case { Length: 4 or 8 } hex when int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) && Rune.IsValid(code):
                    value.Append(new Rune(code).ToString());
                    break;
                default: return null;
            }
        }
        return value.ToString();
    }
}
