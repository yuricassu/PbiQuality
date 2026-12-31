using System.Buffers;

namespace PbiQuality.PowerQuery;

/// <summary>The secrets recognized somewhere in the project, to hide them where nothing else tells what they are.</summary>
internal sealed class KnownSecrets
{
    /// <summary>
    /// Shorter ones, and plain words, are hidden only where they were recognized. "vendas" or "1234" taken out of everywhere would leave the files
    /// unreadable, and the gaps would tell the password to who knows what the text should say.
    /// </summary>
    private const int MinLength = 6;

    /// <summary>The largest tokens and keys have less. Looking for a whole text in all the others could take forever.</summary>
    private const int MaxLength = 8000;

    private readonly SearchValues<string> _any;
    private readonly ILookup<char, string> _byStart;

    private KnownSecrets(IReadOnlyCollection<string> values)
    {
        _any = SearchValues.Create([.. values], StringComparison.Ordinal);
        _byStart = values.OrderByDescending(v => v.Length).ToLookup(v => v[0]);
    }

    /// <param name="names">Of the queries: "api_key=ChaveApi" only says which parameter is used.</param>
    /// <returns>Null when there is none to look for.</returns>
    public static KnownSecrets? From(IEnumerable<string> found, IReadOnlySet<string> names)
    {
        var values = found.Select(v => v.Trim()).SelectMany(v => new[] { v, Decoded(v), Encoded(v) }).Where(v => IsDistinct(v) && !names.Contains(v)).ToHashSet(StringComparer.Ordinal);
        return values.Count == 0 ? null : new KnownSecrets(values);
    }

    public IEnumerable<(int Start, int End)> In(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var next = text.AsSpan(i).IndexOfAny(_any);
            if (next < 0) yield break;
            i += next;
            var longest = _byStart[text[i]].First(v => string.CompareOrdinal(text, i, v, 0, v.Length) == 0);
            yield return (i, i + longest.Length); // the next one may start inside of this
        }
    }

    private static bool IsDistinct(string value) =>
        value.Length is >= MinLength and <= MaxLength && !value.Split([' ', '\t', '\r', '\n', '.', ',', ';', ':', '(', ')', '!'], StringSplitOptions.RemoveEmptyEntries).All(IsPlainWord);

    /// <summary>vendas, Vendas, VENDAS; not MinhaChave.</summary>
    private static bool IsPlainWord(string word) => word.All(char.IsLetter) && (word.Skip(1).All(char.IsLower) || word.All(char.IsUpper));

    /// <summary>In an address, "@" is written as "%40".</summary>
    private static string Decoded(string value) => value.Contains('%') ? Uri.UnescapeDataString(value) : value;

    private static string Encoded(string value) => value.Length < 1000 ? Uri.EscapeDataString(value) : value;
}
