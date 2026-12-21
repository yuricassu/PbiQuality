using System.Text;

namespace PbiQuality.App.ViewModels;

/// <summary>Semicolon-separated text, the default list separator for Excel in pt-BR.</summary>
internal static class CsvText
{
    public static StringBuilder AppendRow(this StringBuilder text, params string[] cells) => text.AppendJoin(';', cells.Select(Cell)).AppendLine();

    private static string Cell(string value)
    {
        // A cell starting with = + - @ (or tab/CR) is a formula for Excel: prefix it so it stays text.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
