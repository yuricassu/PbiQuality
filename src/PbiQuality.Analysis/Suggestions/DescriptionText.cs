using System.Globalization;
using System.Text;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Suggestions;

/// <summary>Tells a description that documents the object from one that only repeats what is already on screen.</summary>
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
        return Problem("da medida", measure.Name, measure.Expression, description);
    }

    public static string? Problem(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Problem(table, table.Description);
    }

    /// <summary>The same for a text not written yet.</summary>
    public static string? Problem(TableSnapshot table, string? description)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Problem("da tabela", table.Name, table.Expression, description);
    }

    public static string? Problem(ColumnSnapshot column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return Problem(column, column.Description);
    }

    /// <summary>The same for a text not written yet. The name of the table before the one of the column adds nothing either.</summary>
    public static string? Problem(ColumnSnapshot column, string? description)
    {
        ArgumentNullException.ThrowIfNull(column);
        return Problem("da coluna", column.Name, column.Expression, description)
            ?? (Letters(description!) == Letters(column.Table + column.Name) ? "A descrição só repete o nome da tabela e da coluna." : null);
    }

    private static string? Problem(string ofObject, string name, string? expression, string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return Missing;

        var text = Letters(description);
        if (text.Length == 0) return "A descrição não tem texto.";
        if (text == Letters(name)) return $"A descrição só repete o nome {ofObject}.";
        if (expression is not null && text == Letters(expression)) return $"A descrição só repete o DAX {ofObject}.";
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
