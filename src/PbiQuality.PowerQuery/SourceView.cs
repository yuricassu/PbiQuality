namespace PbiQuality.PowerQuery;

/// <summary>
/// A text taken out of a file (a query, a description, what is inside a JSON string) that knows where in the file each of its characters was
/// written, so that what is found in it can be hidden there.
/// </summary>
internal sealed class SourceView
{
    private readonly int _at;
    /// <summary>For each character, where it starts and ends in the file; null when the text is there as it is.</summary>
    private readonly (int Start, int End)[]? _places;

    private SourceView(string text, int at, (int, int)[]? places) => (Text, _at, _places) = (text, at, places);

    public string Text { get; }

    /// <summary>It is written in another way in the file, with escapes or in more than one line.</summary>
    public bool IsRewritten => _places is not null;

    public static SourceView Whole(string file) => new(file, 0, null);

    public SourceView Slice(int start, int end) => new(Text[start..end], _at + start, _places);

    /// <summary>The content of a JSON string that is at these characters, without its quotes.</summary>
    /// <remarks>The escapes were already checked by <see cref="JsonText"/>.</remarks>
    public SourceView Unescaped(int start, int end)
    {
        if (!Text.AsSpan(start, end - start).Contains('\\')) return Slice(start, end);
        var text = new System.Text.StringBuilder(end - start);
        var places = new List<(int, int)>(end - start);
        for (var i = start; i < end;)
        {
            var length = Text[i] != '\\' ? 1 : Text[i + 1] == 'u' ? 6 : 2;
            text.Append(length switch
            {
                1 => Text[i],
                6 => (char)Convert.ToUInt16(Text.Substring(i + 2, 4), 16),
                _ => Text[i + 1] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', var c => c },
            });
            places.Add((PlaceOf(i).Start, PlaceOf(i + length - 1).End));
            i += length;
        }
        return new SourceView(text.ToString(), 0, [.. places]);
    }

    /// <summary>One text from the lines of a list, as <c>model.bim</c> keeps a query.</summary>
    public static SourceView Joined(IReadOnlyList<SourceView> lines)
    {
        var places = new List<(int, int)>();
        for (var l = 0; l < lines.Count; l++)
        {
            if (l > 0) places.Add((-1, -1)); // the break is not written anywhere
            for (var i = 0; i < lines[l].Text.Length; i++) places.Add(lines[l].PlaceOf(i));
        }
        return new SourceView(string.Join('\n', lines.Select(l => l.Text)), 0, [.. places]);
    }

    /// <summary>The pieces of the file these characters came from: more than one when something else is written between them.</summary>
    public IEnumerable<(int Start, int End)> InFile(int start, int end)
    {
        if (start >= end) yield break;
        if (_places is null)
        {
            yield return (_at + start, _at + end);
            yield break;
        }
        var (from, to) = (-1, -1);
        for (var i = start; i < end; i++)
        {
            var place = PlaceOf(i);
            if (place.Start < 0) continue;
            if (from >= 0 && place.Start == to) { to = place.End; continue; }
            if (from >= 0) yield return (from, to);
            (from, to) = place;
        }
        if (from >= 0) yield return (from, to);
    }

    private (int Start, int End) PlaceOf(int i) => _places is null ? (_at + i, _at + i + 1) : _places[_at + i];
}
