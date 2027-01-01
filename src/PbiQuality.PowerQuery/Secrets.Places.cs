using System.Buffers;
using System.Text.RegularExpressions;

namespace PbiQuality.PowerQuery;

/// <summary>Where a secret is in a text. It may go beyond <paramref name="Value"/>: a password with a space or a comma has to be hidden to its end.</summary>
/// <param name="Value">What was recognized, to look for it in the other files. It never leaves this project.</param>
/// <param name="IsOnlyHere">It may be any word: hidden here, and not looked for in the other files.</param>
internal readonly record struct SecretSpan(int Start, int End, string Value, bool IsOnlyHere = false);

/// <summary>
/// The places of all the secrets of a text, to hide them. Everything the checks of the rules recognize is here, and a little more: a wrong
/// finding annoys, but a word hidden by mistake does no harm.
/// </summary>
internal static partial class Secrets
{
    /// <summary>All the forms below need one of these. Most texts of a project have none, and stop here.</summary>
    private static readonly SearchValues<string> Hints = SearchValues.Create(
        ["://", "bearer", "basic", "authorization", "password", "passwd", "pwd", "senha", "secret", "api", "token", "subscription-key", "account", "sig", "key=", "code=", "passphrase", "accesskey", "access_key", "access-key"],
        StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<string> Schemes = SearchValues.Create(["bearer", "basic"], StringComparison.OrdinalIgnoreCase);

    /// <summary>With spaces inside. One without them has no limit.</summary>
    private const int MaxPassword = 256;

    /// <summary>Of any kind of address, up to the last "@": the user may have one, and the password a "/" or a "#". In "://h:8080/a@b" there is a port, and no password.</summary>
    [GeneratedRegex(@"://[^/\s:?#""]{0,256}:(?!\d{1,5}([/?#]|$))(?<value>[^\s""]{1,256})@", RegexOptions.CultureInvariant)]
    private static partial Regex PasswordInAddress();

    /// <summary>Password = "a""b", "password": "x", and the same inside another text (\"password\": \"x\").</summary>
    [GeneratedRegex(@"(?<![\w-])(?<name>" + Names + @"|authorization)(?<column>\])?\\*""?\s*[=:]\s*\\*""(?<value>[^""\s&](?>(?:[^""]|"""")*))""(?!\s*&)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedPair();

    /// <summary>senha: S3gredo!, in what a person wrote. Only with a number or a sign in it: "senha: peça para a Ana" is a sentence.</summary>
    [GeneratedRegex(@"(?<![\w-])(" + Names + @"|authorization)\s*[:=]\s*(?<value>[^\s"";]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WrittenPair();

    /// <summary>OPENROWSET('provider', 'server';'user';'password', …).</summary>
    [GeneratedRegex(@"'[^']{0,256}'\s*;\s*'[^']{0,256}'\s*;\s*'(?<value>[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex SqlLogin();

    /// <summary>A text that ends where the secret starts: "…;pwd=" &amp; "S3gredo", "Bearer " &amp; "S3gredo".</summary>
    [GeneratedRegex(@"((^|[^\w-])(" + Names + @")\s*=\s*['{]?|\b(bearer|basic)\s+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpenEnd();

    /// <summary>"x", or "x" &amp; "y".</summary>
    [GeneratedRegex(@"^\s*""(?>(?:[^""]|"""")*)""(\s*&\s*""(?>(?:[^""]|"""")*)"")*\s*$", RegexOptions.CultureInvariant)]
    public static partial Regex OnlyTexts();

    [GeneratedRegex(@"""(?>(?:[^""]|"""")*)""", RegexOptions.CultureInvariant)]
    public static partial Regex Quoted();

    public static bool MayHave(string text) =>
        (text.AsSpan().ContainsAny('=', ':') || text.AsSpan().ContainsAny(Schemes)) && text.AsSpan().ContainsAny(Hints);

    /// <summary>The key goes by the name of what is around it: the whole text is hidden, not only a piece.</summary>
    public static bool NeedsWholeText(string text) => LongKey().IsMatch(text) || HeaderValue().IsMatch(text);

    /// <summary>What comes after this text, joined to it, is a secret.</summary>
    public static bool IsOpenEnd(string text) => MayHave(text) && OpenEnd().IsMatch(text);

    /// <summary>In a text of a query, or in another value that a program reads (see <see cref="InText"/>).</summary>
    /// <param name="isQuery">Outside of a query, "token=identificador" at the start may only explain a word.</param>
    public static List<SecretSpan> PlacesInText(string text, bool isQuery, CancellationToken ct)
    {
        var found = PlacesInPlainText(text, isQuery, ct);
        // An address inside of another: …?c=Server%3Da%3BPwd%3DS3gredo.
        if (found.Count == 0 && text.Contains("%3D", StringComparison.OrdinalIgnoreCase) && MayHave(text))
            found.AddRange(PlacesInPlainText(Uri.UnescapeDataString(text), isQuery, ct).Select(s => new SecretSpan(0, text.Length, s.Value)));
        return found;
    }

    private static List<SecretSpan> PlacesInPlainText(string text, bool isQuery, CancellationToken ct)
    {
        var found = new List<SecretSpan>();
        AddLogins(text, found);
        if (!MayHave(text)) return found;
        AddAddresses(text, found, ct);
        foreach (Match match in SinglePair().Matches(text))
            if (match.Groups["value"] is var value && IsValue(WithoutScheme(value.Value), isMask: true)) found.Add(new SecretSpan(value.Index, value.Index + value.Length, WithoutScheme(value.Value)));
        if (HeaderValue().IsMatch(text)) found.Add(new SecretSpan(0, text.Length, WithoutScheme(text)));
        if (SqlStart().IsMatch(text))
        {
            // Read with and without the comments: in one of them, the quotes of a comment do not get in the way.
            var sql = WithoutSqlComments(text);
            foreach (var quoted in ReferenceEquals(sql, text) ? SqlText().Matches(text) : SqlText().Matches(text).Concat(SqlText().Matches(sql)))
            {
                ct.ThrowIfCancellationRequested();
                var (inside, at) = (quoted.Groups["text"].Value, quoted.Groups["text"].Index);
                var pairs = new List<SecretSpan>();
                if (MayHave(inside)) AddConnections(inside, pairs, isNote: false, isQuery, ct);
                found.AddRange(pairs.Select(p => new SecretSpan(at + p.Start, at + p.End, p.Value)));
            }
            return found;
        }
        AddConnections(text, found, isNote: false, isQuery, ct);
        AddPairs(text, found, isCode: false, ct);
        return found;
    }

    /// <summary>In commands of SQL. OPENROWSET and IDENTIFIED BY have none of the usual words near the password, so this comes before <see cref="MayHave"/>.</summary>
    private static void AddLogins(string text, List<SecretSpan> found)
    {
        if (!text.Contains('\'')) return;
        foreach (var login in SqlPassword().Matches(text).Concat(text.Contains("openrowset", StringComparison.OrdinalIgnoreCase) ? SqlLogin().Matches(text) : Enumerable.Empty<Match>()))
            if (login.Groups["value"] is var value && IsValue(value.Value, isMask: true)) found.Add(new SecretSpan(value.Index, value.Index + value.Length, value.Value));
    }

    /// <summary>In what a person wrote: a description, or a comment (see <see cref="InNote"/> and <see cref="InComment"/>).</summary>
    /// <param name="isWritten">Words, and not DAX: "VAR Senha = T[Ano 2024]" is not a password.</param>
    /// <param name="isCode">A comment with code left out: "token=abc" is not the explanation of a word.</param>
    public static List<SecretSpan> PlacesInNote(string text, IReadOnlySet<string> names, bool isCode, bool isWritten, CancellationToken ct)
    {
        var found = new List<SecretSpan>();
        if (!MayHave(text)) return found;
        AddAddresses(text, found, ct);
        AddPairs(text, found, isCode, ct);
        AddConnections(text, found, isNote: true, isQuery: false, ct);
        if (isWritten) AddWritten(text, found, ct);
        found.RemoveAll(f => names.Contains(f.Value));
        return found;
    }

    /// <summary>The value without "Bearer" and the like.</summary>
    public static string WithoutScheme(string value) => Scheme().Replace(value.Trim(), "");

    /// <summary>The password of "ana:S3gredo", the text that goes into a Basic header; null when it is not one.</summary>
    public static string? PasswordOfUser(string text) =>
        text.IndexOf(':') is > 0 and var colon && text.AsSpan().TrimStart() is not ['{' or '[' or '<', ..] && !text.Contains("://", StringComparison.Ordinal)
        && IsValue(text[(colon + 1)..], isMask: true) ? text[(colon + 1)..] : null;

    /// <summary>SenhaBanco, dbPassword, DB_TOKEN: a name made of others. Not pageToken, tokenType nor desenhar.</summary>
    private static bool IsCompoundName(string name)
    {
        if (!name.AsSpan().ContainsAny(NameHints)) return false;
        var words = Word().Matches(name).Select(w => w.Value.ToLowerInvariant()).ToList();
        for (var i = 0; i < words.Count; i++)
        {
            var (word, before) = (words[i], i > 0 ? words[i - 1] : "");
            if (word is "pwd" or "passwd" or "secret" or "passphrase" or "apikey" || word.StartsWith("senha", StringComparison.Ordinal)
                || word.StartsWith("password", StringComparison.Ordinal) || word.EndsWith("password", StringComparison.Ordinal)) return true;
            if (word == "token" && i == words.Count - 1 && before is not ("page" or "next" or "continuation" or "skip" or "sync" or "delta" or "design")) return true;
            if (word == "key" && before is "api" or "access" or "account" or "private" or "secret") return true;
            if (before == "chave" && word is "api" or "acesso" or "secreta" or "privada") return true;
        }
        return false;
    }

    private static readonly SearchValues<string> NameHints = SearchValues.Create(["pass", "pwd", "senha", "secret", "token", "key", "chave"], StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a value given to this name may be a secret. It is asked for each field of each file: the answer for a name is worth keeping.</summary>
    public static bool IsSecretName(string name) => IsInField(name, "S3-gredo.S3-gredo.S3-gredo.S3-gredo", isMask: true) || IsInField(name, "S3gredoS3gredoS3gredoS3gredoS3gredo", isMask: true);

    private static void AddAddresses(string text, List<SecretSpan> found, CancellationToken ct)
    {
        foreach (var match in UserInAddress().Matches(text).Concat(PasswordInAddress().Matches(text)))
        {
            ct.ThrowIfCancellationRequested();
            if (match.Groups["value"] is var value && IsValue(text, value, isMask: true)) found.Add(new SecretSpan(value.Index, value.Index + value.Length, value.Value));
        }
        var hidden = 0; // up to here, it is already inside of another: looking again for where each one ends could take forever
        foreach (Match match in LongKey().Matches(text))
        {
            ct.ThrowIfCancellationRequested();
            var start = match.Index + match.Value.IndexOf('=') + 1;
            var end = match.Index + match.Length;
            if (end <= hidden) continue;
            hidden = end = Math.Max(end, EndInAddress(text, start));
            found.Add(new SecretSpan(start, end, text[start..end]));
        }
    }

    private static void AddConnections(string text, List<SecretSpan> found, bool isNote, bool isQuery, CancellationToken ct)
    {
        var hidden = 0;
        foreach (Match pair in Pair().Matches(text))
        {
            var value = pair.Groups["value"];
            ct.ThrowIfCancellationRequested();
            if (!IsValue(text, value, isMask: true)) continue;
            // At the start, "senha = combinar com a TI" is a sentence; and in "pwd=" & Senha, what comes next is code.
            if (isNote && (pair.Groups[1].Length == 0 || value.Value[0] == '"')) continue;
            if (!isQuery && pair.Groups[1].Length == 0 && !IsLikely(pair.Groups[2].Value, value.Value, isAfterSign: false)) continue;
            var end = value.Index + value.Length;
            var limit = end <= hidden ? end : hidden = Math.Max(end, pair.Groups[1].Value is "?" or "&" ? EndInAddress(text, value.Index) : EndInConnection(text, value.Index));
            found.Add(new SecretSpan(value.Index, limit, value.Value));
        }
    }

    private static void AddPairs(string text, List<SecretSpan> found, bool isCode, CancellationToken ct)
    {
        foreach (Match match in Loose().Matches(text))
        {
            // The one of an address was already found.
            if (match.Groups["value"] is var value && !match.Value.EndsWith('@') && IsValue(value.Value, isMask: true))
                found.Add(new SecretSpan(value.Index, Math.Max(value.Index + value.Length, IndexOfAny(text, value.Index, " \t\r\n\"")), value.Value));
        }
        var hidden = 0;
        foreach (Match match in CommentPair().Matches(text))
        {
            var value = match.Groups["value"];
            ct.ThrowIfCancellationRequested();
            if (!IsValue(text, value, isMask: true) || !IsValue(WithoutScheme(value.Value), isMask: true) || !(isCode || IsLikelyInNote(match, text))) continue;
            var end = value.Index + value.Length;
            var limit = end <= hidden ? end : hidden = text[value.Index - 1] == '"' ? end : Math.Max(end, EndInNote(text, match.Index, value.Index));
            found.Add(new SecretSpan(value.Index, limit, WithoutScheme(value.Value), !isCode && IsVariable(text, match.Index)));
        }
        foreach (Match match in QuotedPair().Matches(text))
        {
            var value = match.Groups["value"];
            ct.ThrowIfCancellationRequested();
            if (!isCode && match.Groups["column"].Success) continue; // [Senha] = "x" compares a column, in DAX
            if ((isCode || IsLikely(match.Groups["name"].Value, value.Value, isAfterSign: false)) && IsValue(WithoutScheme(value.Value), isMask: true)) found.Add(new SecretSpan(value.Index, value.Index + value.Length, WithoutScheme(value.Value).TrimEnd('\\'), !isCode && IsVariable(text, match.Index)));
        }
    }

    /// <summary>VAR Token = "Regiao2024", in DAX.</summary>
    private static bool IsVariable(string text, int name) => text.AsSpan(0, name).TrimEnd() is var before && before.Length < name && before.EndsWith("VAR", StringComparison.OrdinalIgnoreCase)
        && (before.Length == 3 || !char.IsLetterOrDigit(before[^4]));

    private static void AddWritten(string text, List<SecretSpan> found, CancellationToken ct)
    {
        foreach (Match match in WrittenPair().Matches(text))
        {
            ct.ThrowIfCancellationRequested();
            var value = match.Groups["value"];
            var word = value.Value.TrimEnd('.', ',', ')', ']', ':', '!', '?');
            if (word.StartsWith(Masked.Dots, StringComparison.Ordinal)) continue; // in the last check: what comes after the dots was already looked at
            // With an open bracket it is code, and an address is not a password.
            if (word.Contains('(') || IsAddress(word) || !IsValue(text, value, isMask: true) || !IsValue(word, isMask: true)) continue;
            if (!IsLikely(match.Groups[1].Value, word, isAfterSign: false)) continue;
            if (word.Any(char.IsAsciiDigit) || word.AsSpan().ContainsAny("!@#$%^&*+~|\\/=")) found.Add(new SecretSpan(value.Index, value.Index + value.Length, word));
        }
    }

    /// <summary>In prose, "SIG=Sistema de Informação" and "token=identificador" explain a word.</summary>
    private static bool IsLikely(string name, string value, bool isAfterSign) => name.ToLowerInvariant() switch
    {
        "sig" => isAfterSign,
        "token" => value.Any(char.IsAsciiDigit),
        _ => true,
    };

    private static int EndInAddress(string text, int start) => IndexOfAny(text, start, "& \t\r\n\"");

    /// <summary>A password of a connection text may have spaces, and between { } or quotes, also ";".</summary>
    private static int EndInConnection(string text, int start) => EndOfWrapped(text, start, isOneLine: false) ?? IndexOfAny(text, start, ";\r\n");

    /// <summary>Up to the ";" or the quote that ends a connection text, if there is one; otherwise, one word.</summary>
    private static int EndInNote(string text, int name, int start)
    {
        if (name > 0 && text[name - 1] is '?' or '&') return EndInAddress(text, start);
        if (EndOfWrapped(text, start, isOneLine: true) is { } wrapped) return wrapped;
        var end = text.AsSpan(start, Math.Min(MaxPassword, text.Length - start)).IndexOfAny(";\"\r\n");
        return end >= 0 && text[start + end] is (';' or '"') ? start + end : IndexOfAny(text, start, " \t\r\n");
    }

    /// <summary>{S3;gredo} and 'S3;gredo', where the closing sign inside is written twice. Without the closing sign, all the line.</summary>
    private static int? EndOfWrapped(string text, int start, bool isOneLine)
    {
        if (text[start] is not ('{' or '\'' or '"')) return null;
        var close = text[start] == '{' ? '}' : text[start];
        var last = Math.Min(text.Length, start + MaxPassword);
        for (var i = start + 1; i < last && !(isOneLine && text[i] is '\r' or '\n'); i++)
        {
            if (text[i] != close) continue;
            if (i + 1 < text.Length && text[i + 1] == close) i++;
            else return Math.Max(i + 1, IndexOfAny(text, i + 1, "; \t\r\n&")); // something glued to it is still the value
        }
        return IndexOfAny(text, start, "\r\n");
    }

    private static int IndexOfAny(string text, int start, string signs) => text.AsSpan(start).IndexOfAny(signs) is >= 0 and var i ? start + i : text.Length;
}
