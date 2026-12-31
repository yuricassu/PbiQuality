using System.Buffers;
using System.Text.RegularExpressions;

namespace PbiQuality.PowerQuery;

/// <summary>Where a secret is in a text. It may go beyond <paramref name="Value"/>: a password with a space or a comma has to be hidden to its end.</summary>
/// <param name="Value">What was recognized, to look for it in the other files. It never leaves this project.</param>
internal readonly record struct SecretSpan(int Start, int End, string Value);

/// <summary>
/// The places of all the secrets of a text, to hide them. Everything the checks of the rules recognize is here, and a little more: a wrong
/// finding annoys, but a word hidden by mistake does no harm.
/// </summary>
internal static partial class Secrets
{
    /// <summary>All the forms below need one of these. Most texts of a project have none, and stop here.</summary>
    private static readonly SearchValues<string> Hints = SearchValues.Create(
        ["://", "bearer", "basic", "authorization", "password", "passwd", "pwd", "senha", "secret", "api", "token", "subscription-key", "account", "sig", "key=", "code="],
        StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<string> Schemes = SearchValues.Create(["bearer", "basic"], StringComparison.OrdinalIgnoreCase);

    /// <summary>With spaces inside. One without them has no limit.</summary>
    private const int MaxPassword = 256;

    /// <summary>Of any kind of address, up to the last "@" before its path.</summary>
    [GeneratedRegex(@"://[^/\s:@?#""]*:(?<value>[^/\s?#""]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex PasswordInAddress();

    /// <summary>Password = "a""b", "password": "x", and the same inside another text (\"password\": \"x\").</summary>
    [GeneratedRegex(@"(?<![\w-])(?<name>" + Names + @"|authorization)\\*""?\s*[=:]\s*\\*""(?<value>[^""\s&](?>(?:[^""]|"""")*))""(?!\s*&)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedPair();

    [GeneratedRegex(@"""(?>(?:[^""]|"""")*)""", RegexOptions.CultureInvariant)]
    public static partial Regex Quoted();

    public static bool MayHave(string text) =>
        (text.AsSpan().ContainsAny('=', ':') || text.AsSpan().ContainsAny(Schemes)) && text.AsSpan().ContainsAny(Hints);

    /// <summary>The key goes by the name of what is around it: the whole text is hidden, not only a piece.</summary>
    public static bool NeedsWholeText(string text) => LongKey().IsMatch(text) || HeaderValue().IsMatch(text);

    /// <summary>In a text of a query, or in another value that a program reads (see <see cref="InText"/>).</summary>
    public static List<SecretSpan> PlacesInText(string text)
    {
        var found = new List<SecretSpan>();
        if (!MayHave(text)) return found;
        AddAddresses(text, found);
        if (HeaderValue().IsMatch(text)) found.Add(new SecretSpan(0, text.Length, WithoutScheme(text)));
        if (SqlStart().IsMatch(text)) return found;
        AddConnections(text, found, isNote: false);
        AddPairs(text, found, isCode: false);
        return found;
    }

    /// <summary>In what a person wrote: a description, or a comment (see <see cref="InNote"/> and <see cref="InComment"/>).</summary>
    /// <param name="isCode">A comment with code left out: "token=abc" is not the explanation of a word.</param>
    public static List<SecretSpan> PlacesInNote(string text, IReadOnlySet<string> names, bool isCode)
    {
        var found = new List<SecretSpan>();
        if (!MayHave(text)) return found;
        AddAddresses(text, found);
        AddPairs(text, found, isCode);
        AddConnections(text, found, isNote: true);
        found.RemoveAll(f => names.Contains(f.Value));
        return found;
    }

    /// <summary>The value without "Bearer" and the like.</summary>
    public static string WithoutScheme(string value) => Scheme().Replace(value.Trim(), "");

    /// <summary>The password of "ana:S3gredo", the text that goes into a Basic header; null when it is not one.</summary>
    public static string? PasswordOfUser(string text) => IsUserAndPassword(text) ? UserAndPassword().Match(text).Groups["value"].Value : null;

    private static void AddAddresses(string text, List<SecretSpan> found)
    {
        foreach (var match in UserInAddress().Matches(text).Concat(PasswordInAddress().Matches(text)))
            if (match.Groups["value"] is var value && IsValue(value.Value)) found.Add(new SecretSpan(value.Index, value.Index + value.Length, value.Value));
        foreach (Match match in LongKey().Matches(text))
        {
            var start = match.Index + match.Value.IndexOf('=') + 1;
            var end = EndInAddress(text, start);
            found.Add(new SecretSpan(start, end, text[start..end]));
        }
    }

    private static void AddConnections(string text, List<SecretSpan> found, bool isNote)
    {
        var hidden = 0; // up to here, it is already inside of another: looking again for where each one ends could take forever
        foreach (Match pair in Pair().Matches(text))
        {
            var value = pair.Groups["value"];
            if (!IsValue(value.Value)) continue;
            // At the start, "senha = combinar com a TI" is a sentence; and in "pwd=" & Senha, what comes next is code.
            if (isNote && (pair.Groups[1].Length == 0 || value.Value[0] == '"')) continue;
            var end = value.Index + value.Length;
            var limit = end <= hidden ? end : hidden = Math.Max(end, pair.Groups[1].Value is "?" or "&" ? EndInAddress(text, value.Index) : EndInConnection(text, value.Index));
            found.Add(new SecretSpan(value.Index, limit, value.Value));
        }
    }

    private static void AddPairs(string text, List<SecretSpan> found, bool isCode)
    {
        foreach (Match match in Loose().Matches(text))
        {
            // The one of an address was already found.
            if (match.Groups["value"] is var value && !match.Value.EndsWith('@') && IsValue(value.Value))
                found.Add(new SecretSpan(value.Index, Math.Max(value.Index + value.Length, IndexOfAny(text, value.Index, " \t\r\n\"")), value.Value));
        }
        var hidden = 0;
        foreach (Match match in CommentPair().Matches(text))
        {
            var value = match.Groups["value"];
            if (!IsValue(WithoutScheme(value.Value)) || !(isCode || IsLikelyInNote(match, text))) continue;
            var end = value.Index + value.Length;
            var limit = end <= hidden ? end : hidden = text[value.Index - 1] == '"' ? end : Math.Max(end, EndInNote(text, match.Index, value.Index));
            found.Add(new SecretSpan(value.Index, limit, WithoutScheme(value.Value)));
        }
        foreach (Match match in QuotedPair().Matches(text))
        {
            var value = match.Groups["value"];
            var isLikely = isCode || !match.Groups["name"].Value.Equals("token", StringComparison.OrdinalIgnoreCase) || value.Value.Any(char.IsAsciiDigit);
            if (isLikely && IsValue(WithoutScheme(value.Value))) found.Add(new SecretSpan(value.Index, value.Index + value.Length, WithoutScheme(value.Value).TrimEnd('\\')));
        }
    }

    private static int EndInAddress(string text, int start) => IndexOfAny(text, start, "& \t\r\n\"");

    /// <summary>A password of a connection text may have spaces, and between { } or quotes, also ";".</summary>
    private static int EndInConnection(string text, int start) => EndOfWrapped(text, start) ?? IndexOfAny(text, start, ";\r\n");

    /// <summary>Up to the ";" or the quote that ends a connection text, if there is one; otherwise, one word.</summary>
    private static int EndInNote(string text, int name, int start)
    {
        if (name > 0 && text[name - 1] is '?' or '&') return EndInAddress(text, start);
        if (EndOfWrapped(text, start) is { } wrapped) return wrapped;
        var end = text.AsSpan(start, Math.Min(MaxPassword, text.Length - start)).IndexOfAny(";\"\r\n");
        return end >= 0 && text[start + end] is (';' or '"') ? start + end : IndexOfAny(text, start, " \t\r\n");
    }

    /// <summary>{S3;gredo} and 'S3;gredo', where the closing sign inside is written twice. Without the closing sign, all the line.</summary>
    private static int? EndOfWrapped(string text, int start)
    {
        if (text[start] is not ('{' or '\'' or '"')) return null;
        var close = text[start] == '{' ? '}' : text[start];
        for (var i = start + 1; i < text.Length && text[i] is not ('\r' or '\n'); i++)
        {
            if (text[i] != close) continue;
            if (i + 1 < text.Length && text[i + 1] == close) i++;
            else return Math.Max(i + 1, IndexOfAny(text, i + 1, "; \t\r\n&")); // something glued to it is still the value
        }
        return IndexOfAny(text, start, "\r\n");
    }

    private static int IndexOfAny(string text, int start, string signs) => text.AsSpan(start).IndexOfAny(signs) is >= 0 and var i ? start + i : text.Length;
}
