using System.Text.RegularExpressions;
using PbiQuality.Core.Model;

namespace PbiQuality.PowerQuery;

/// <summary>
/// Finds passwords and keys written in a query, only in the forms that leave little doubt. Says where, never what.
/// </summary>
internal static partial class Secrets
{
    private const string Names = "password|passwd|pwd|senha|secret|client[_-]?secret|api[_-]?key|x-api-key|access[_-]?token|auth[_-]?token|token|subscription-key|account[_-]?key|sig|"
        + "passphrase|refresh[_-]?token|private[_-]?token|shared[_-]?access[_-]?key";

    /// <summary>name=value in a connection text or in the query of an address.</summary>
    [GeneratedRegex(@"(^|[;?&])\s*(" + Names + @")\s*=\s*(?<value>[^;&\s]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pair();

    /// <summary>In a comment there is no structure: a value in quotes that ends there (code left out may go on with "&amp;"), or right after the "=".</summary>
    [GeneratedRegex(@"(?<![\w-])(" + Names + @"|authorization)(""?\s*=\s*""(?<value>[^""\s&][^""]*)""(?=\s*([,;\])]|\*/|$))|=(?<value>[^\s;&"",\])]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommentPair();

    /// <summary>In the middle of a comment or of a description: a user and password in an address, or the value of a header.</summary>
    [GeneratedRegex(@"https?://[^/\s:@?#""]*:(?<value>[^/\s@?#""]+)@|(\bbearer|\bauthorization""?\s*[:=]\s*""?basic)\s+(?=[^\s""]*[0-9=])(?<value>[A-Za-z0-9+/=._~\-]{12,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Loose();

    /// <summary>Keys whose name in the address says little ("key", "code"): only when the value has the size of a key.</summary>
    [GeneratedRegex(@"[?&](key|code)=[A-Za-z0-9_/+=%\-]{30,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LongKey();

    /// <summary>"ana:S3gredo", the text that goes into a Basic header.</summary>
    [GeneratedRegex(@"^[^\s:/]+:(?<value>\S+)$", RegexOptions.CultureInvariant)]
    private static partial Regex UserAndPassword();

    [GeneratedRegex(@"^\s*(select|with|insert|update|delete|merge|exec|execute|call|declare|set)\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SqlStart();

    [GeneratedRegex(@"^https?://[^/\s:@?#]*:(?<value>[^/\s@?#]+)@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserInAddress();

    [GeneratedRegex(@"^(bearer|basic)\s+(?=\S*[0-9=])[A-Za-z0-9+/=._~\-]{12,}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderValue();

    [GeneratedRegex(@"^(bearer|basic|token|apikey)(\s+|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    /// <summary>
    /// Stands for a value that is not there, and only when all of it does: ?, @p, :p1, {0}, {senha}, &lt;sua senha&gt;, [senha], ${senha}, %SENHA%, ****, xxx,
    /// null, SUA_SENHA. A password may well start with one of these signs: $3nh4Forte!, @Dm1n2024, &lt;abc.
    /// </summary>
    [GeneratedRegex(@"^['""]?(\?|[@:][\p{L}_]+\d*|\{(\d*|password|pwd|senha|token)\}|<[^<>]*>|\[[^\[\]]*\]|\$\{[^{}]*\}|%\w+%|[*.•]+|x{3,}|null|true|false|(your|sua|seu|minha|my)[ _-]\p{L}[\p{L} _-]*)['""]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    /// <summary>Words that explain the place of a value, and could still be a bad password: the rules let them be, the mask does not.</summary>
    [GeneratedRegex(@"^(password|senha|token|secret|bearer|basic|api[_-]?key|\d)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OnlyWord();

    /// <summary>
    /// Other ways to write a place: $senha, $1, :1, $(senha), $env:SENHA, &lt;&lt;senha&gt;&gt;, @senha2_prod, the #{0} and #[Senha] of Text.Format, the % of a LIKE.
    /// Of a "$", only the name of a secret, without numbers: $enha and $senha2024 may be passwords. The mask hides all of them.
    /// </summary>
    [GeneratedRegex(@"^['""]?(\$[\p{L}_]*(senha|password|passwd|pwd|secret|token|api_?key)[\p{L}_]*|[$:]\d{1,2}|\$\([\w.:\- ]+\)|\$env:\w+|<<[^<>]*>>|[@:](senha|password|passwd|pwd|secret|token|api_?key)\w*|#\{[^{}]*\}|#\[[^\[\]]*\]|%)['""]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherPlaceholder();

    /// <summary>@Admin2024, @Admin12 and @dmin have the form of a name, and the one of a password. @p, :p1 and @senha only of a name.</summary>
    [GeneratedRegex(@"^['""]?[@:](?!((\p{L}|param|parameter|valor|value|user|usuario|senha|password|passwd|pwd|token|secret)\d{0,2}|(senha|password|passwd|pwd|token|secret)_?\p{L}*)['""]?$)[\p{L}_]+\d*['""]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LooseName();

    [GeneratedRegex(@"[A-ZÀ-Þ]+(?![a-zß-ÿ])|[A-ZÀ-Þ]?[a-zß-ÿ]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    private static readonly HashSet<string> FieldNames = new(StringComparer.Ordinal)
    {
        "password", "passwd", "pwd", "senha", "secret", "clientsecret", "apikey", "xapikey", "token", "accesstoken", "authtoken", "xauthtoken",
        "passphrase", "refreshtoken", "privatetoken", "sharedaccesskey",
        "authorization", "subscriptionkey", "ocpapimsubscriptionkey", "xfunctionskey", "accountkey",
    };

    /// <param name="isMask">To hide it: in doubt, it is a secret. Without this, to tell the user that there is one.</param>
    private static bool IsValue(string value, bool isMask = false) =>
        value.Trim() is { Length: > 0 } v && (isMask ? !Placeholder().IsMatch(v) || LooseName().IsMatch(v) : !Placeholder().IsMatch(v) && !OnlyWord().IsMatch(v) && (v.Length > MaxPassword || !OtherPlaceholder().IsMatch(v)));

    /// <summary>The same for a piece of a text. The searches end a value at a space or a comma: "&lt;sua senha&gt;" and "[senha]" go on after it.</summary>
    private static bool IsValue(string text, Group value, bool isMask = false)
    {
        if (!IsValue(value.Value, isMask)) return false;
        var rest = text.AsSpan(value.Index, Math.Min(MaxPassword, text.Length - value.Index));
        var close = rest switch
        {
            ['<', '<', ..] => ">>",
            ['<', ..] => ">",
            ['[', ..] or ['#', '[', ..] => "]",
            ['$' or '#', '{', ..] => "}",
            ['$', '(', ..] => ")",
            _ => "",
        };
        var length = close.Length == 0 ? 0 : rest.IndexOf(close, StringComparison.Ordinal) + close.Length;
        if (length <= value.Length) return true;
        var after = value.Index + length;
        return (after < text.Length && !char.IsWhiteSpace(text[after]) && !";&\"',)]*@".Contains(text[after])) || IsValue(text.Substring(value.Index, length), isMask);
    }

    /// <summary>OPEN SYMMETRIC KEY k DECRYPTION BY PASSWORD = 'x', CREATE LOGIN a WITH PASSWORD = N'x'. Not where senha = 'x', which compares a column.</summary>
    [GeneratedRegex(@"\b(((by|with)\s+|encryption\s+|old_)password\s*=|identified\s+by)\s*N?'(?<value>(?>(?:[^']|'')+))'", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SqlPassword();

    /// <summary>{'user': 'ana', 'password': 'x'}</summary>
    [GeneratedRegex(@"'(?<name>" + Names + @"|authorization)'\s*:\s*'(?<value>[^'\s][^']*)'", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SinglePair();

    /// <summary>Whether a text of the query has a secret inside it.</summary>
    public static SecretPlace? InText(string text)
    {
        if (UserInAddress().Match(text) is { Success: true } user && IsValue(text, user.Groups["value"])) return SecretPlace.Address;
        if (LongKey().IsMatch(text)) return SecretPlace.Address;
        if (HeaderValue().IsMatch(text)) return SecretPlace.Field;
        if (SqlPassword().Matches(text).Any(p => IsValue(p.Groups["value"].Value))) return SecretPlace.Field;
        if (SinglePair().Matches(text).Any(p => IsInField(p.Groups["name"].Value, p.Groups["value"].Value))) return SecretPlace.Field;
        // senha = @p, token = t.token are not a secret; a connection written inside of the command is.
        var sql = WithoutSqlComments(text);
        if (SqlStart().IsMatch(sql))
        {
            // A connection written in the comment that comes first; "token=t.token" there is still a command.
            var isInFirst = !SqlStart().IsMatch(text) && SqlCommentOrText().Matches(text).Select(c => c.Value).Any(c => c[0] != '\'' && Pair().Matches(c).Any(p => IsValue(c, p.Groups["value"]) && !IsColumn(p.Groups["value"].Value)));
            return isInFirst || SqlText().Matches(sql).Any(q => q.Value.Contains(';') && HasPair(q.Groups["text"].Value)) ? SecretPlace.ConnectionText : null;
        }
        return Pair().Matches(text).FirstOrDefault(p => IsValue(text, p.Groups["value"])) is not { } pair ? null
            : pair.Groups[1].Value is "?" or "&" || text.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? SecretPlace.Address
            : SecretPlace.ConnectionText;
    }

    private static bool HasPair(string text) => Pair().Matches(text).Any(p => IsValue(text, p.Groups["value"]));

    /// <summary>A quote in a comment does not start a text, nor "--" in a text a comment.</summary>
    [GeneratedRegex(@"'(?>(?:[^']|'')*)'|--[^\r\n]*|/\*(?>(?:[^*]|\*(?!/))*)(\*/|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex SqlCommentOrText();

    /// <summary>With spaces in the place of the comments: what is left is where it was.</summary>
    private static string WithoutSqlComments(string text) =>
        text.Contains("--", StringComparison.Ordinal) || text.Contains("/*", StringComparison.Ordinal)
            ? SqlCommentOrText().Replace(text, m => m.Value[0] == '\'' ? m.Value : new string(' ', m.Length)) : text;

    /// <summary>t.token, u.[Senha].</summary>
    private static bool IsColumn(string value) => value.LastIndexOf('.') is > 0 and var dot
        && FieldNames.Contains(new string(value[(dot + 1)..].Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant());

    /// <summary>A text of SQL, where '' is a quote.</summary>
    [GeneratedRegex(@"'(?<text>(?>(?:[^']|'')*))'", RegexOptions.CultureInvariant)]
    private static partial Regex SqlText();

    /// <summary>Whether this text, encoded for a Basic header, has the password written in it.</summary>
    public static bool IsUserAndPassword(string text) => UserAndPassword().Match(text) is { Success: true } m && IsValue(m.Groups["value"].Value);

    /// <summary>Whether this fixed value was given to a field or step with the name of a secret.</summary>
    public static bool IsInField(string name, string value, bool isMask = false) =>
        LongKey().IsMatch($"?{name}={value}") ||
        (FieldNames.Contains(new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant()) || (isMask && IsCompoundName(name)))
        && !(IsNumber(value) && name.EndsWith("token", StringComparison.OrdinalIgnoreCase))
        && IsValue(Scheme().Replace(value.Trim(), ""), isMask) && !IsAddress(value);

    /// <summary>Whether a parameter with this name (SenhaApi, api_token) and this fixed value keeps a secret.</summary>
    public static bool IsInParameter(string name, string value, bool isMask = false)
    {
        var words = Word().Matches(name).Select(w => w.Value.ToLowerInvariant()).ToList();
        var isSecret = words.Any(w => w is "senha" or "password" or "passwd" or "pwd" or "secret" or "token" or "apikey" or "passphrase")
            || words.Zip(words.Skip(1)).Any(p => p is ("api", "key") or ("access", "key") or ("chave", "api") or ("account", "key"));
        // ChaveAcesso is not here: in Brazil, it is the number printed on every invoice.
        if (IsNumber(value) && words.Contains("token")) return false; // PageToken, TokenExpiracaoDias
        isSecret |= isMask && IsCompoundName(name);
        return isSecret && IsValue(Scheme().Replace(value.Trim(), ""), isMask) && !IsAddress(value);
    }

    /// <param name="names">The queries of the model: "api_key=ChaveApi" only says which parameter is used.</param>
    public static bool InComment(string comment, IReadOnlySet<string> names) =>
        IsInFreeText(comment, CommentPair().Matches(comment), names);

    private static bool IsInFreeText(string text, IEnumerable<Match> pairs, IReadOnlySet<string> names) =>
        Loose().Matches(text).Concat(pairs).Any(m => IsValue(text, m.Groups["value"]) && Scheme().Replace(m.Groups["value"].Value, "") is var v && IsValue(v) && !names.Contains(v));

    /// <summary>Whether a free text about the query (its description) has a secret.</summary>
    public static bool InNote(string text, IReadOnlySet<string> names) => 
        LongKey().IsMatch(text) || IsInFreeText(text, CommentPair().Matches(text).Where(m => IsLikelyInNote(m, text)), names);

    /// <summary>In prose, "SIG=Sistema de Informação" and "token=identificador" explain a word.</summary>
    private static bool IsLikelyInNote(Match pair, string text) => pair.Value.Split('=', '"', ' ')[0].ToLowerInvariant() switch
    {
        "sig" => pair.Index > 0 && text[pair.Index - 1] is '?' or '&',
        "token" => pair.Groups["value"].Value.Any(char.IsAsciiDigit),
        _ => true,
    };

    /// <summary>A size or a page; a long number can be a token.</summary>
    private static bool IsNumber(string value) => value.Trim() is { Length: <= 6 } v && v.All(char.IsAsciiDigit);

    private static bool IsAddress(string value) => value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}
