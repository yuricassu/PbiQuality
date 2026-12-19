using System.Globalization;
using System.Text;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Suggestions;

/// <summary>Tells a description that documents the measure from one that only repeats what is already on screen.</summary>
public static class DescriptionText
{
    public const string Missing = "Sem descrição.";

    /// <summary>
    /// Why the text is not a description (pt-BR), or null when it is fine. Only exact repetitions of the name or the DAX are
    /// refused, ignoring case, accents, spaces and punctuation. No minimum length: that only produces padding.
    /// </summary>
    public static string? Problem(MeasureSnapshot measure, string? description)
    {
        ArgumentNullException.ThrowIfNull(measure);
        if (string.IsNullOrWhiteSpace(description)) return Missing;

        var text = Letters(description);
        if (text.Length == 0) return "A descrição não tem texto.";
        if (text == Letters(measure.Name)) return "A descrição só repete o nome da medida.";
        if (text == Letters(measure.Expression)) return "A descrição só repete o DAX da medida.";
        return null;
    }

    private static string Letters(string text)
    {
        var result = new StringBuilder(text.Length);
        // Half of an emoji (or another invalid character) makes Normalize throw; none of them is a letter we compare.
        var valid = string.Concat(text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned)));
        foreach (var c in valid.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }
}
