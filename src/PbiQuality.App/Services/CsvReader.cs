using System.Text;

namespace PbiQuality.App.Services;

/// <summary>The spreadsheet cannot be used. Message is user-facing (pt-BR).</summary>
public sealed class SheetException(string message) : Exception(message);

/// <param name="Number">The number of the row in Excel, where a cell with line breaks is still one row.</param>
public sealed record CsvRow(int Number, IReadOnlyList<string> Cells);

/// <param name="IsGuessed">The file is not Unicode: accents were read as Western Windows, which the user has to check.</param>
public sealed record CsvTable(IReadOnlyList<CsvRow> Rows, bool IsGuessed);

/// <summary>Reads what Excel saves as CSV or as Unicode text. Pure: the caller reads the file.</summary>
public static class CsvReader
{
    public const int MaxBytes = 20 * 1024 * 1024;

    public static CsvTable Read(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length > MaxBytes) throw new SheetException("O arquivo tem mais de 20 MB.");
        var (text, guessed) = Decode(file);
        if (text.Contains('\0')) throw new SheetException("O arquivo não é um CSV. No Excel, use Salvar como › CSV.");
        return new(Split(text, SeparatorOf(text)), guessed);
    }

    private static (string Text, bool Guessed) Decode(byte[] file)
    {
        if (file is [0xEF, 0xBB, 0xBF, ..]) return (Encoding.UTF8.GetString(file, 3, file.Length - 3), false);
        if (file is [0xFF, 0xFE, ..]) return (Encoding.Unicode.GetString(file, 2, file.Length - 2), false);
        if (file is [0xFE, 0xFF, ..]) return (Encoding.BigEndianUnicode.GetString(file, 2, file.Length - 2), false);
        try
        {
            return (new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(file), false);
        }
        catch (DecoderFallbackException)
        {
            // "CSV (separado por vírgulas)" of Excel in Portuguese.
            return (CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(file), true);
        }
    }

    /// <summary>The most frequent one in the first line, outside quotes. Excel writes ";" or "," depending on the region.</summary>
    private static char SeparatorOf(string text)
    {
        var counts = new Dictionary<char, int> { [';'] = 0, [','] = 0, ['\t'] = 0 };
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (!quoted && c is '\n' or '\r') break;
            else if (!quoted && counts.TryGetValue(c, out var n)) counts[c] = n + 1;
        }
        return counts.MaxBy(p => p.Value).Key; // a tie goes to the first
    }

    private static List<CsvRow> Split(string text, char separator)
    {
        var (rows, cells, cell) = (new List<CsvRow>(), new List<string>(), new StringBuilder());
        var number = 1;
        var i = 0;
        void EndCell()
        {
            cells.Add(CsvCell.Unescape(cell.ToString()));
            cell.Clear();
        }
        void EndRow()
        {
            EndCell();
            if (cells.Any(c => c.Length > 0)) rows.Add(new(number, cells.ToList()));
            cells.Clear();
            number++;
        }

        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"' && cell.Length == 0)
            {
                for (i++; ; i++)
                {
                    if (i >= text.Length) throw new SheetException($"Na linha {number}, uma célula abre aspas e não fecha.");
                    if (text[i] != '"') cell.Append(text[i]);
                    else if (i + 1 < text.Length && text[i + 1] == '"') cell.Append(text[++i]);
                    else break;
                }
                i++;
                // What follows the closing quote, up to the separator, is still the cell.
                while (i < text.Length && text[i] != separator && text[i] is not ('\n' or '\r')) cell.Append(text[i++]);
                if (i >= text.Length) break;
                c = text[i];
            }
            if (c == separator) EndCell();
            else if (c is '\n' or '\r')
            {
                EndRow();
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            }
            else cell.Append(c);
            i++;
        }
        if (cell.Length > 0 || cells.Count > 0) EndRow();
        return rows;
    }
}

/// <summary>A cell starting with = + - @ (or tab/CR) is a formula for Excel: a leading ' keeps it as text.</summary>
public static class CsvCell
{
    public static string Escape(string value) => IsRisky(value) ? "'" + value : value;

    /// <summary>The exact opposite, also when Excel dropped the '.</summary>
    public static string Unescape(string value) => value.StartsWith('\'') && IsRisky(value[1..]) ? value[1..] : value;

    // The ones already in the text count too, so that what comes back is what was there.
    private static bool IsRisky(string value) => value.TrimStart('\'') is [var first, ..] && first is '=' or '+' or '-' or '@' or '\t' or '\r';
}
