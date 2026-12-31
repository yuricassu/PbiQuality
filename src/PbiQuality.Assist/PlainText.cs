using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace PbiQuality.Assist;

/// <summary>Texts that came from outside, before they go into a message, a proposal, the screen or an answer.</summary>
internal static partial class PlainText
{
    /// <summary>For a name inside a message: in one line, without control characters, and cut when long.</summary>
    public static string Clip(string text, int length = 80)
    {
        var line = string.Concat(text.Take(length + 1).Select(c => char.IsControl(c) || ChangesTheScreen(c) ? ' ' : c));
        if (line.Length <= length) return line;
        return string.Concat(line.AsSpan(0, char.IsHighSurrogate(line[length - 1]) ? length - 1 : length), "…");
    }

    /// <summary>
    /// Whether every character can be kept by the model and is seen on the screen where it is. One that takes no space, turns the order of the text around or
    /// breaks the line only for whoever draws it would show the user another text than the one that is written: "Total" and "Total\u200B" look the same.
    /// </summary>
    public static bool IsPlain(string text, bool oneLine)
    {
        Rune? before = null;
        for (var i = 0; i < text.Length;)
        {
            if (!Rune.TryGetRuneAt(text, i, out var rune)) return false; // half of an emoji
            i += rune.Utf16SequenceLength;
            if (rune.IsBmp && !XmlConvert.IsXmlChar((char)rune.Value)) return false;
            if (Rune.IsControl(rune) && (oneLine || rune.Value is not ('\n' or '\r' or '\t'))) return false;
            if (IsHidden(rune) && !(before is { } b && IsOfEmoji(b, rune, i < text.Length && Rune.TryGetRuneAt(text, i, out var next) ? next : null))) return false;
            before = rune;
        }
        return true;
    }

    private const int Joiner = 0x200D, AsText = 0xFE0E, AsEmoji = 0xFE0F, Keycap = 0x20E3;

    /// <summary>The ones of format (zero width, order of the text, tags), the ends of line that DAX does not know, and the letters and marks that draw nothing.</summary>
    private static bool IsHidden(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        || rune.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x2800 or 0x3164 or (>= 0xFE00 and <= 0xFE0F) or 0xFFA0 or (>= 0xE0000 and <= 0xE0FFF);

    /// <summary>A family, a red heart or a 1 in a box is several characters: the hidden ones among them are part of the drawing.</summary>
    private static bool IsOfEmoji(Rune before, Rune rune, Rune? next) => rune.Value switch
    {
        Joiner => (IsSymbol(before) || before.Value == AsEmoji) && next is { } n && IsSymbol(n),
        AsText or AsEmoji => IsSymbol(before) || (next?.Value == Keycap && before.Value is (>= '0' and <= '9') or '#' or '*'),
        _ => false,
    };

    private static bool IsSymbol(Rune rune) => rune.Value is 0xA9 or 0xAE or 0x203C or 0x2049 or 0x2139
        || (rune.Value >= 0x2000 && Rune.GetUnicodeCategory(rune) is UnicodeCategory.OtherSymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.MathSymbol);

    /// <summary>The marks that turn the order around (U+202A to U+202E, U+2066 to U+2069) and the ends of line that DAX does not know.</summary>
    private static bool ChangesTheScreen(char c) => c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u2028' or '\u2029' or '\u0085';

    /// <summary>
    /// Whether a description seems to have a password or a key. Wider than the rule PQ001, which cannot be used here and only looks at the tables of queries that
    /// were read: a description that is kept for nothing costs little.
    /// </summary>
    public static bool MayHaveSecret(string? text) => text is not null && Secret().IsMatch(text);

    // "Senha do banco: x", "**Senha** -> x", "a senha é x"; and "senha x" or "senha - x" only when x has letters and digits. "Secretaria" is not a secret. Every repetition
    // has a limit, or a text made for it would take minutes.
    [GeneratedRegex(@"(passw(or)?d|pwd|passphrase|senha|secret(?!ari|ári)|segredo|(api|access|account|subscription)[ _-]?key|chave[ _-](de[ _-])?(api|acesso)|token|credencia(l|is)|authorization)"
        + @"([^\r\n=:]{0,40}?(=|:|->|→|\s(é|is)\s)\s{0,20}\S|(s?\s{1,20}|[^\r\n=:]{0,40}?[-–—|]\s{0,20})(?=\S{0,40}[0-9])(?=\S{0,40}[a-z])\S{6})"
        + @"|[?&](sig|key|code)=\S|://[^/\s@:]{0,200}:[^/\s@]{1,200}@|\b(bearer|basic)\s{1,20}(?=\S{0,200}[0-9=])[\w+/=.~-]{12}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Secret();
}
