using System.Text.RegularExpressions;
using PbiQuality.Core.Model;

namespace PbiQuality.PowerQuery;

/// <summary>
/// Finds passwords and keys written in a query, only in the forms that leave little doubt. Says where, never what.
/// </summary>
internal static partial class Secrets
{
    private const string Names = "password|passwd|pwd|senha|secret|client[_-]?secret|api[_-]?key|x-api-key|access[_-]?token|auth[_-]?token|token|subscription-key|account[_-]?key|sig";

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

    /// <summary>Stands for a value that is not there: @p, ?, :p, {0}, ****, &lt;senha&gt;, xxx, SUA_SENHA.</summary>
    [GeneratedRegex(@"^(['""]?[@:?$<\[].*|\{(\d*|password|pwd|senha|token)\}|%\w+%|[*.•]+|x{3,}|null|true|false|(your|sua|seu|minha|my)[ _-]\w+|password|senha|token|secret|bearer|basic|api[_-]?key|\d)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"[A-ZÀ-Þ]+(?![a-zß-ÿ])|[A-ZÀ-Þ]?[a-zß-ÿ]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    private static readonly HashSet<string> FieldNames = new(StringComparer.Ordinal)
    {
        "password", "passwd", "pwd", "senha", "secret", "clientsecret", "apikey", "xapikey", "token", "accesstoken", "authtoken", "xauthtoken",
        "authorization", "subscriptionkey", "ocpapimsubscriptionkey", "xfunctionskey", "accountkey",
    };

    private static bool IsValue(string value) => value.Trim() is { Length: > 0 } v && !Placeholder().IsMatch(v);

    /// <summary>Whether a text of the query has a secret inside it.</summary>
    public static SecretPlace? InText(string text)
    {
        if (UserInAddress().Match(text) is { Success: true } user && IsValue(user.Groups["value"].Value)) return SecretPlace.Address;
        if (LongKey().IsMatch(text)) return SecretPlace.Address;
        if (HeaderValue().IsMatch(text)) return SecretPlace.Field;
        if (SqlStart().IsMatch(text)) return null; // senha = @p, token = t.token
        return Pair().Matches(text).FirstOrDefault(p => IsValue(p.Groups["value"].Value)) is not { } pair ? null
            : pair.Groups[1].Value is "?" or "&" || text.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? SecretPlace.Address
            : SecretPlace.ConnectionText;
    }

    /// <summary>Whether this text, encoded for a Basic header, has the password written in it.</summary>
    public static bool IsUserAndPassword(string text) => UserAndPassword().Match(text) is { Success: true } m && IsValue(m.Groups["value"].Value);

    /// <summary>Whether this fixed value was given to a field or step with the name of a secret.</summary>
    public static bool IsInField(string name, string value) =>
        LongKey().IsMatch($"?{name}={value}") ||
        FieldNames.Contains(new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant())
        && !(IsNumber(value) && name.EndsWith("token", StringComparison.OrdinalIgnoreCase))
        && IsValue(Scheme().Replace(value.Trim(), "")) && !IsAddress(value);

    /// <summary>Whether a parameter with this name (SenhaApi, api_token) and this fixed value keeps a secret.</summary>
    public static bool IsInParameter(string name, string value)
    {
        var words = Word().Matches(name).Select(w => w.Value.ToLowerInvariant()).ToList();
        var isSecret = words.Any(w => w is "senha" or "password" or "passwd" or "pwd" or "secret" or "token" or "apikey")
            || words.Zip(words.Skip(1)).Any(p => p is ("api", "key") or ("access", "key") or ("chave", "api") or ("account", "key"));
        if (IsNumber(value) && words.Contains("token")) return false; // PageToken, TokenExpiracaoDias
        return isSecret && IsValue(Scheme().Replace(value.Trim(), "")) && !IsAddress(value);
    }

    /// <param name="names">The queries of the model: "api_key=ChaveApi" only says which parameter is used.</param>
    public static bool InComment(string comment, IReadOnlySet<string> names) =>
        IsInFreeText(comment, CommentPair().Matches(comment), names);

    private static bool IsInFreeText(string text, IEnumerable<Match> pairs, IReadOnlySet<string> names) =>
        Loose().Matches(text).Concat(pairs).Select(m => Scheme().Replace(m.Groups["value"].Value, "")).Any(v => IsValue(v) && !names.Contains(v));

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
