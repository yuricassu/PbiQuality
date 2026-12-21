using System.Globalization;
using System.Text;

namespace PbiQuality.App.ViewModels;

/// <summary>The one way every page searches text: upper/lower case and accents make no difference ("media" finds "Média").</summary>
public static class TextSearch
{
    public static bool ContainsText(this string text, string term)
    {
        if (text.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        // Without accents on either side, the comparison above already said everything.
        if (Ascii.IsValid(text) && Ascii.IsValid(term)) return false;
        // A term that is only an accent finds nothing, rather than everything.
        return Fold(term) is { Length: > 0 } folded && Fold(text).Contains(folded, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The text without accents, as the search of the HTML report does (report.js, fold).</summary>
    private static string Fold(string text)
    {
        string decomposed;
        try { decomposed = text.Normalize(NormalizationForm.FormD); }
        catch (ArgumentException) { return text; } // half of a surrogate pair: compare as it is

        var folded = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) folded.Append(c);
        return folded.ToString();
    }
}
