namespace PbiQuality.App.ViewModels;

/// <summary>
/// Which lines change between two DAX, as they are on the screen: a sentence, and a mark with the number beside each line, so that it never depends on the color.
/// By text, and not by meaning: another indentation is another line.
/// </summary>
public sealed class DaxLines
{
    /// <summary>Above it, comparing line by line would take too long: everything between the equal ends counts as changed.</summary>
    private const int MaxCells = 4_000_000;

    private readonly string[] _before, _after;

    /// <summary>The lines of before that go away, and the ones of after that come.</summary>
    private readonly bool[] _gone, _new;

    /// <summary>Too long to compare line by line: it is only known where the changes start and end.</summary>
    private bool _isRange;

    /// <summary>Lines that go away with no other in their place.</summary>
    private readonly List<int> _onlyGone = [];

    /// <param name="before">Null for a measure that does not exist yet.</param>
    public DaxLines(string? before, string after)
    {
        (_before, _after) = (before is null ? [] : Split(before), Split(after));
        (_gone, _new) = (new bool[_before.Length], new bool[_after.Length]);
        Compare();
    }

    /// <summary>"− 4" beside what goes away and the number beside the others, a line for each line.</summary>
    public string BeforeMarks => Marks(_gone, "−");
    public string AfterMarks => Marks(_new, "+");

    /// <summary>"No DAX, muda a linha 4, de 9.": beside other lines, such as the ones of the numbers.</summary>
    public string InDax => Summary is var text && text.Contains("DAX inteiro", StringComparison.Ordinal) ? text : $"No DAX, {char.ToLowerInvariant(text[0])}{text[1..].Replace(" do DAX de antes", " que havia antes", StringComparison.Ordinal)}";

    /// <summary>"Mudam as linhas 4 e 7, de 9."</summary>
    public string Summary
    {
        get
        {
            if (_before.Length == 0) return $"{TableItem.Plural(_after.Length, "linha", "linhas")}.";
            if (!_isRange && _gone.All(g => g) && _new.All(n => n)) return $"Muda o DAX inteiro: {TableItem.Plural(_before.Length, "linha", "linhas")} antes, {_after.Length} depois.";
            var changed = Enumerable.Range(1, _new.Length).Where(n => _new[n - 1]).ToList();
            if (_isRange) return changed.Count == 0 ? $"Saem linhas entre a {_onlyGone[0]} e a {_onlyGone[^1]} do DAX de antes." : $"Há mudanças entre a linha {changed[0]} e a {changed[^1]}, de {_after.Length}.";
            var parts = new List<string>();
            if (changed.Count > 0) parts.Add($"{(changed.Count == 1 ? "Muda" : "Mudam")} {Name(changed)}, de {_after.Length}.");
            if (_onlyGone.Count > 0) parts.Add($"{(_onlyGone.Count == 1 ? "Sai" : "Saem")} {Name(_onlyGone)} do DAX de antes.");
            return parts.Count == 0 ? "Só mudam linhas em branco no começo ou no fim." : string.Join(" ", parts);
        }
    }

    /// <summary>No mark on a measure that is all new, nor where it is not known which ones change.</summary>
    private string Marks(bool[] marked, string mark) =>
        string.Join("\n", marked.Select((m, i) => m && !_isRange && _before.Length > 0 ? $"{mark} {i + 1}" : $"{i + 1}"));

    /// <summary>"a linha 4", "as linhas 4, 7 a 9 e 12".</summary>
    private static string Name(IReadOnlyList<int> numbers)
    {
        const int max = 6;
        var ranges = new List<(int First, int Last)>();
        foreach (var n in numbers)
            if (ranges.Count > 0 && ranges[^1].Last == n - 1) ranges[^1] = (ranges[^1].First, n);
            else ranges.Add((n, n));
        var texts = ranges.Take(max).SelectMany<(int First, int Last), string>(r => r.Last - r.First < 2 ? Enumerable.Range(r.First, r.Last - r.First + 1).Select(n => $"{n}") : [$"{r.First} a {r.Last}"]).ToList();
        if (ranges.Count > max) texts.Add($"mais {ranges.Skip(max).Sum(r => r.Last - r.First + 1)}");
        return (numbers.Count == 1 ? "a linha " : "as linhas ") + ChangeText.Join(texts);
    }

    private static string[] Split(string dax) => Display.Dax(dax).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private void Compare()
    {
        int start = 0, end = 0;
        while (start < _before.Length && start < _after.Length && _before[start] == _after[start]) start++;
        while (end < _before.Length - start && end < _after.Length - start && _before[^(end + 1)] == _after[^(end + 1)]) end++;
        var (rows, columns) = (_before.Length - end - start, _after.Length - end - start);

        // The longest common part of what is left, from each pair of lines to the end.
        var common = (long)(rows + 1) * (columns + 1) <= MaxCells ? new int[rows + 1, columns + 1] : null;
        _isRange = common is null;
        if (common is not null)
            for (var i = rows - 1; i >= 0; i--)
                for (var j = columns - 1; j >= 0; j--)
                    common[i, j] = _before[start + i] == _after[start + j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);

        var (gone, came) = (new List<int>(), 0); // since the last equal line
        for (int b = 0, a = 0; b < rows || a < columns;)
        {
            if (common is not null && b < rows && a < columns && _before[start + b] == _after[start + a])
            {
                Close();
                (b, a) = (b + 1, a + 1);
            }
            else if (b < rows && (a == columns || common is null || common[b + 1, a] >= common[b, a + 1]))
            {
                _gone[start + b] = true;
                gone.Add(start + ++b);
            }
            else
            {
                _new[start + a++] = true;
                came++;
            }
        }
        Close();

        void Close()
        {
            if (came == 0) _onlyGone.AddRange(gone);
            gone.Clear();
            came = 0;
        }
    }
}
