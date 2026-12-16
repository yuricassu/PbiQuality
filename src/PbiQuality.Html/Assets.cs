using System.Security.Cryptography;
using System.Text;

namespace PbiQuality.Html;

/// <summary>The CSS and JS embedded in the assembly, inlined into every report.</summary>
internal static class Assets
{
    private static readonly Lazy<string> CssText = new(() => Load("PbiQuality.Html.report.css"));
    private static readonly Lazy<string> JsText = new(() => Load("PbiQuality.Html.report.js"));

    public static string Css => CssText.Value;
    public static string Js => JsText.Value;

    /// <summary>The embedded files as markup: checked by <see cref="Validate"/>, so they cannot end their element early.</summary>
    public static SafeHtml CssHtml => SafeHtml.Create(Css);
    public static SafeHtml JsHtml => SafeHtml.Create(Js);

    /// <summary>The CSP source that allows exactly this script text: 'sha256-…' of its UTF-8 bytes.</summary>
    public static string ScriptHash(string script) =>
        $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)))}'";

    private static string Load(string name)
    {
        using var stream = typeof(Assets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded resource not found: {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Validate(name, reader.ReadToEnd());
    }

    /// <summary>
    /// Normalizes line endings and refuses text that cannot be inlined as-is inside &lt;style&gt;/&lt;script&gt;:
    /// a closing tag or comment opener would end the element early.
    /// </summary>
    internal static string Validate(string name, string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Contains("</", StringComparison.Ordinal) || text.Contains("<!--", StringComparison.Ordinal))
            throw new InvalidOperationException($"Embedded resource {name} cannot be inlined: it contains \"</\" or \"<!--\".");
        return text;
    }
}
