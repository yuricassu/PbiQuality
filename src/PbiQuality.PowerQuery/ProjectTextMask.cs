using System.Text;
using PbiQuality.Core;

namespace PbiQuality.PowerQuery;

/// <summary>
/// One text file of a project on its way to be shown. Its text can be put in and never taken out: only what <see cref="ProjectTextMask"/> gives back
/// may reach a screen.
/// </summary>
/// <param name="path">In the project, with "/".</param>
public sealed class ProjectText(string path, string text)
{
    public string Path { get; } = path ?? throw new ArgumentNullException(nameof(path));
    internal string Text { get; } = text ?? throw new ArgumentNullException(nameof(text));

    public override string ToString() => $"{Path} (texto do arquivo)";
}

/// <param name="Text">Without the end of the line.</param>
/// <param name="SecretMark">
/// Made from what was hidden in the line; null when nothing was. Two lines with the same text and different marks: only the secret changed. It is good only
/// for the two sides of the same call, and says nothing about the secret.
/// </param>
public sealed record MaskedLine(string Text, string? SecretMark);

public enum LineEnds { None, Lf, CrLf, Mixed }

/// <param name="Lines">As many as in the file, with the same numbers. A file that ends with a line break has an empty last one.</param>
/// <param name="Path">As it was given, to find the same file in the two sides. The name of a table is in it, and may have a secret: never to be shown.</param>
/// <param name="HiddenReason">In pt-BR, when nothing of the file is shown.</param>
public sealed record MaskedFile(string Path, IReadOnlyList<MaskedLine> Lines, string? HiddenReason)
{
    /// <summary>The path to show, with the secrets hidden. Two files may have the same.</summary>
    public required string ShownPath { get; init; }

    /// <summary>
    /// Made from the whole file, also when nothing of it is shown: different marks, the file changed. As the one of a line, it is good only for the two
    /// sides of the same call.
    /// </summary>
    public required string ContentMark { get; init; }

    /// <summary>With <see cref="HasByteOrderMark"/>, what can change in a file without changing any line.</summary>
    public LineEnds Ends { get; init; }
    public bool HasByteOrderMark { get; init; }
}

/// <param name="Files">In the order they were given.</param>
public sealed record MaskedProject(IReadOnlyList<MaskedFile> Files);

/// <summary>What is put in the place of the hidden text.</summary>
internal static class Masked
{
    public const char Dot = '•';
    /// <summary>Always the same size: it does not tell the one of the secret.</summary>
    public const string Dots = "••••";
    public const string UnreadQuery = "Esta consulta não pôde ser lida e pode ter uma senha. O texto não é mostrado.";
    public const string OldSource = "Fonte de dados antiga, que pode ter uma senha. O conteúdo não é mostrado.";

    /// <summary>Where each line starts and ends, without its break. After the last break there is one more, empty or not.</summary>
    public static IEnumerable<(int Start, int End)> LinesOf(string text)
    {
        for (var start = 0; ;)
        {
            var length = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (length < 0)
            {
                yield return (start, text.Length);
                yield break;
            }
            var end = start + length;
            yield return (start, end);
            start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
        }
    }
}

/// <summary>
/// Hides the passwords and keys of the files of a project, for the comparison of two versions in code. What cannot be read well enough to say where a
/// password would be is not shown at all.
/// </summary>
public static class ProjectTextMask
{
    private const string UnknownFile = "A ferramenta não sabe procurar senhas neste tipo de arquivo. O texto não é mostrado.";
    private const string NotSplit = "Este arquivo não pôde ser separado em partes e pode ter uma senha. O texto não é mostrado.";
    private const string ModelLeft = "A conferência final encontrou uma senha no texto do modelo. Nenhum arquivo do modelo é mostrado.";
    private const string FileLeft = "A conferência final encontrou uma senha neste arquivo. O texto não é mostrado.";

    /// <summary>
    /// The two sides go together. A secret recognized in one is hidden in both: an old password still written in a note of the new version would otherwise
    /// be the very line that the comparison shows in color. And the marks of one side can only be compared with those of the other.
    /// </summary>
    public static (MaskedProject Before, MaskedProject After) Hide(IReadOnlyList<ProjectText> before, IReadOnlyList<ProjectText> after, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var texts = before.Concat(after).ToList();
        var files = new List<FileScan>(texts.Count);
        foreach (var file in texts)
        {
            ct.ThrowIfCancellationRequested();
            files.Add(new FileScan(file.Path, HasMark(file.Text) ? file.Text[1..] : file.Text, isMasked: false, ct));
        }

        var names = files.SelectMany(f => f.QueryNames()).ToHashSet(StringComparer.Ordinal);
        var found = files.Select(f => f.Search(names, null)).ToList();
        var known = KnownSecrets.From(found.SelectMany(f => f.Values), names, ct);
        if (known is not null) found = files.Select(f => f.Search(names, known)).ToList();

        var print = Fingerprint.Temporary();
        var masked = new List<MaskedFile>(files.Count);
        var isModelLeft = false;
        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (file, ranges) = (files[i], found[i].Ranges);
            var reason = file.IsUnknown ? UnknownFile : file.IsSplit ? null : NotSplit;
            var lines = reason is null ? LinesOf(file.Text, ranges, print) : [];
            // Without anything hidden, the text is the same that was just read.
            if (reason is null && ranges.Count > 0 && HasSecret(file.Path, lines, names, known, ct))
            {
                (reason, lines) = (FileLeft, []);
                isModelLeft |= file.IsOfModel;
            }
            masked.Add(new MaskedFile(file.Path, lines, reason) { ShownPath = PathOf(file.Path, known, ct), ContentMark = print.Of(texts[i].Text), Ends = EndsOf(file.Text), HasByteOrderMark = HasMark(texts[i].Text) });
        }
        if (isModelLeft)
            for (var i = 0; i < files.Count; i++)
                if (files[i].IsOfModel) masked[i] = masked[i] with { Lines = [], HiddenReason = ModelLeft };

        return (new MaskedProject(masked[..before.Count]), new MaskedProject(masked[before.Count..]));
    }

    /// <summary>definition/tables/pwd=S3gredo.tmdl. A sign that a file name cannot have is written as in an address.</summary>
    private static string PathOf(string path, KnownSecrets? known, CancellationToken ct)
    {
        var parts = path.Split('/');
        return string.Join('/', parts.Select((part, i) => PartOf(part, isFile: i == parts.Length - 1)));

        string PartOf(string part, bool isFile)
        {
            // What comes after the last dot of a folder may be the end of the password.
            var hasKind = isFile || part.EndsWith(".SemanticModel", StringComparison.OrdinalIgnoreCase) || part.EndsWith(".Report", StringComparison.OrdinalIgnoreCase);
            var name = hasKind ? Path.GetFileNameWithoutExtension(part) : part;
            return Has(name) || (name.Contains('%') && Has(Uri.UnescapeDataString(name))) ? Masked.Dots + part[name.Length..] : part;
        }

        bool Has(string name) => Secrets.PlacesInNote(name, new HashSet<string>(), isCode: false, isWritten: true, ct).Count > 0
            || Secrets.PlacesInText(name, isQuery: false, ct).Count > 0 || known?.In(name, ct).Any() == true;
    }

    private static bool HasMark(string text) => text is ['\uFEFF', ..];

    /// <summary>Reads what is going to be shown as if it were a new file.</summary>
    private static bool HasSecret(string path, IReadOnlyList<MaskedLine> lines, IReadOnlySet<string> names, KnownSecrets? known, CancellationToken ct)
    {
        var file = new FileScan(path, string.Join('\n', lines.Select(l => l.Text)), isMasked: true, ct);
        return !file.IsSplit || file.Search(names, known) is { HasKnown: true } or { Values.Count: > 0 };
    }

    private static List<MaskedLine> LinesOf(string text, List<HiddenRange> ranges, Fingerprint print)
    {
        var hidden = Merged(ranges);
        var lines = new List<MaskedLine>();
        var next = 0;
        foreach (var (start, end) in Masked.LinesOf(text))
        {
            while (next < hidden.Count && hidden[next].End <= start) next++;
            if (next == hidden.Count || hidden[next].Start >= end)
            {
                lines.Add(new MaskedLine(text[start..end], null));
                continue;
            }
            var (shown, secret, at) = (new StringBuilder(), new StringBuilder(), start);
            for (var h = next; h < hidden.Count && hidden[h].Start < end; h++)
            {
                var from = Math.Max(hidden[h].Start, start);
                var to = Math.Min(hidden[h].End, end);
                // Of a block, the spaces before each line stay.
                if (hidden[h].Start < start) while (from < to && char.IsWhiteSpace(text[from])) from++;
                if (from == to) continue;
                shown.Append(text, at, from - at).Append(hidden[h].Start >= start ? hidden[h].Notice ?? Masked.Dots : Masked.Dots);
                secret.Append(to - from).Append(':').Append(text, from, to - from);
                at = to;
            }
            shown.Append(text, at, end - at);
            lines.Add(new MaskedLine(shown.ToString(), secret.Length == 0 ? null : print.Of(secret.ToString())));
        }
        return lines;
    }

    /// <summary>In order, and one where there were some on top of each other or side by side: two in a row would tell that there are two.</summary>
    private static List<HiddenRange> Merged(List<HiddenRange> ranges)
    {
        var merged = new List<HiddenRange>();
        foreach (var range in ranges.Where(r => r.End > r.Start).OrderBy(r => r.Start).ThenByDescending(r => r.End))
        {
            if (merged.Count > 0 && merged[^1] is var last && range.Start <= last.End) merged[^1] = new HiddenRange(last.Start, Math.Max(last.End, range.End), last.Notice ?? range.Notice);
            else merged.Add(range);
        }
        return merged;
    }

    private static LineEnds EndsOf(string text)
    {
        var (lf, crLf) = (false, false);
        foreach (var (_, end) in Masked.LinesOf(text))
        {
            if (end == text.Length) break;
            if (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n') crLf = true;
            else lf = true;
        }
        return (lf, crLf) switch { (false, false) => LineEnds.None, (true, false) => LineEnds.Lf, (false, true) => LineEnds.CrLf, _ => LineEnds.Mixed };
    }
}
