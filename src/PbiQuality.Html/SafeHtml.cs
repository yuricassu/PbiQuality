using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace PbiQuality.Html;

/// <summary>
/// Markup that is safe to put in the page. It is born only from <see cref="Html.Text"/> (escaped text),
/// from constant markup written in this assembly (<see cref="Html.Markup"/>) or from the embedded assets (<see cref="Assets"/>), so text from the
/// model can never reach the page unescaped.
/// </summary>
internal readonly struct SafeHtml
{
    private readonly string? _value;

    private SafeHtml(string value) => _value = value;

    public string Value => _value ?? string.Empty;

    public override string ToString() => Value;

    /// <summary>Only <see cref="Html"/> (escaped text or constants) and <see cref="Assets"/> (embedded files) create instances.</summary>
    internal static SafeHtml Create(string value) => new(value);
}

internal static partial class Html
{
    /// <summary>
    /// Escapes text for element content and attribute values: &amp; &lt; &gt; &quot; and &#39;. Accents stay as they
    /// are (the page is UTF-8). Line breaks become "\n"; other control characters (NUL, U+0001-U+001F except tab and line feed, U+007F-U+009F)
    /// become U+FFFD, because HTML treats them as parse errors.
    /// </summary>
    public static SafeHtml Text(string? text) => SafeHtml.Create(Escape(text));

    /// <summary>Constant markup written in this assembly; the attribute makes the analyzer (CA1857) reject anything that is not a compile-time constant.</summary>
    public static SafeHtml Markup([ConstantExpected] string markup) => SafeHtml.Create(markup);

    internal static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            string? replacement = c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                '\r' => i + 1 < text.Length && text[i + 1] == '\n' ? "" : "\n",
                '\t' or '\n' => null,
                _ when char.IsControl(c) => "\uFFFD",
                _ => null,
            };
            if (replacement is null)
            {
                sb?.Append(c);
                continue;
            }
            sb ??= new StringBuilder(text.Length + 16).Append(text, 0, i);
            sb.Append(replacement);
        }
        return sb?.ToString() ?? text;
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9-]*$")]
    internal static partial Regex NameRegex();
}

/// <summary>An attribute; the value is always escaped. A null value writes a boolean attribute (<c>hidden</c>).</summary>
internal readonly record struct Attr(string Name, string? Value = null);

/// <summary>
/// Writes markup with "\n" line endings. Tag and attribute names must be ASCII identifiers written in code;
/// content is <see cref="SafeHtml"/> or text that is escaped here.
/// </summary>
internal sealed class HtmlBuilder(int capacity = 16 * 1024)
{
    private readonly StringBuilder _sb = new(capacity);

    public HtmlBuilder Open(string tag, params Attr[] attrs)
    {
        CheckName(tag);
        _sb.Append('<').Append(tag);
        foreach (var a in attrs)
        {
            CheckName(a.Name);
            _sb.Append(' ').Append(a.Name);
            if (a.Value is not null) _sb.Append("=\"").Append(Html.Escape(a.Value)).Append('"');
        }
        _sb.Append('>');
        return this;
    }

    public HtmlBuilder Close(string tag)
    {
        CheckName(tag);
        _sb.Append("</").Append(tag).Append('>');
        return this;
    }

    /// <summary>Open, escaped text, close.</summary>
    public HtmlBuilder Element(string tag, string? text, params Attr[] attrs) => Open(tag, attrs).Text(text).Close(tag);

    public HtmlBuilder Element(string tag, SafeHtml content, params Attr[] attrs) => Open(tag, attrs).Append(content).Close(tag);

    public HtmlBuilder Text(string? text)
    {
        _sb.Append(Html.Escape(text));
        return this;
    }

    public HtmlBuilder Append(SafeHtml html)
    {
        _sb.Append(html.Value);
        return this;
    }

    public HtmlBuilder Line()
    {
        _sb.Append('\n');
        return this;
    }

    public override string ToString() => _sb.ToString();

    private static void CheckName(string name)
    {
        if (!Html.NameRegex().IsMatch(name)) throw new ArgumentException($"Invalid tag or attribute name: {name}", nameof(name));
    }
}
