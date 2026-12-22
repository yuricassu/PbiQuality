using System.Text;
using PbiQuality.App.Services;

namespace PbiQuality.App.ViewModels;

/// <summary>Semicolon-separated text, the default list separator for Excel in pt-BR.</summary>
internal static class CsvText
{
    public static StringBuilder AppendRow(this StringBuilder text, params string[] cells) => text.AppendJoin(';', cells.Select(Cell)).AppendLine();

    private static string Cell(string value)
    {
        value = CsvCell.Escape(value);
        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
