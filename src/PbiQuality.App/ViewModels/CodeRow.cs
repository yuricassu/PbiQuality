using PbiQuality.Analysis.Versions;
using PbiQuality.App.Services;
using PbiQuality.PowerQuery;

namespace PbiQuality.App.ViewModels;

public enum CodeRowKind { Same, Removed, Added, Fold }

/// <summary>One line on the screen, or the place of the equal ones that are not shown.</summary>
/// <param name="Before">Its number before, from 1; null for one that comes.</param>
/// <param name="After">Its number after; null for one that goes.</param>
/// <param name="Note">What the text does not tell: that only the password changed, that it was cut.</param>
/// <param name="Count">Of a fold: how many lines.</param>
/// <remarks>A class of its own for each line: two equal ones must not share the same place on the screen.</remarks>
public sealed class CodeRow(CodeRowKind kind, int? before, int? after, string text, string? note = null, int count = 0)
{
    private const int Context = 3;
    /// <summary>The visuals of the older format are in lines with thousands of characters.</summary>
    internal const int MaxLength = 1000;
    private const int BeforeTheChange = 80;

    public CodeRowKind Kind { get; } = kind;
    public int? Before { get; } = before;
    public int? After { get; } = after;
    public string Text { get; } = text;
    public string? Note { get; } = note;
    public int Count { get; } = count;
    public bool IsFold => Kind == CodeRowKind.Fold;
    public string Sign => Kind switch { CodeRowKind.Removed => "−", CodeRowKind.Added => "+", _ => "" };

    /// <summary>For a screen reader: number, what happened and the text.</summary>
    public string AccessibleName => Kind == CodeRowKind.Fold ? $"{Text}. Enter mostra."
        : $"Linha {After ?? Before}{Kind switch { CodeRowKind.Removed => " de antes, saiu", CodeRowKind.Added => ", entrou", _ => "" }}: {(Text.Trim() is { Length: > 0 } said ? said : "em branco")}{(Note is null ? "" : $". {Note}")}";

    public override string ToString() => AccessibleName;

    /// <param name="starts">The first row of each change.</param>
    internal static List<CodeRow> Of(CodeChange change, out List<CodeRow> starts)
    {
        var (rows, first) = (new List<CodeRow>(), new List<CodeRow>());
        var (before, after) = (0, 0);
        foreach (var part in change.Diff.Changes)
        {
            AddSame(part.BeforeStart - before, isFirst: before == 0 && after == 0, isLast: false);
            var start = rows.Count;
            var (old, now) = (Slice(change.Before, part.BeforeStart, part.BeforeCount), Slice(change.After, part.AfterStart, part.AfterCount));
            for (var i = 0; i < old.Count; i++) rows.Add(Line(CodeRowKind.Removed, part.BeforeStart + i, old[i], i < now.Count ? now[i] : null));
            for (var i = 0; i < now.Count; i++) rows.Add(Line(CodeRowKind.Added, part.AfterStart + i, now[i], i < old.Count ? old[i] : null));
            first.Add(rows[start]);
            (before, after) = (part.BeforeStart + part.BeforeCount, part.AfterStart + part.AfterCount);
        }
        AddSame(change.Before.Count - before, isFirst: change.Diff.Changes.Count == 0, isLast: true);
        starts = first;
        return rows;

        void AddSame(int count, bool isFirst, bool isLast)
        {
            var (top, bottom) = (isFirst ? 0 : Context, isLast ? 0 : Context);
            if (count <= top + bottom + 1) (top, bottom) = (count, 0); // a fold of one line would take its place
            rows.AddRange(Equal(change, before, after, top));
            if (count > top + bottom) rows.Add(new CodeRow(CodeRowKind.Fold, before + top, after + top, $"Mostrar {count - top - bottom} linhas iguais", count: count - top - bottom));
            rows.AddRange(Equal(change, before + count - bottom, after + count - bottom, bottom));
        }
    }

    /// <summary>The equal lines that a fold stands for.</summary>
    internal static IEnumerable<CodeRow> Unfold(CodeChange change, CodeRow fold) => Equal(change, fold.Before!.Value, fold.After!.Value, fold.Count);

    private static IEnumerable<CodeRow> Equal(CodeChange change, int before, int after, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var (text, note) = Cut(change.After[after + i].Text, null);
            yield return new CodeRow(CodeRowKind.Same, before + i + 1, after + i + 1, text, note);
        }
    }

    private static CodeRow Line(CodeRowKind kind, int index, MaskedLine line, MaskedLine? other)
    {
        var (text, note) = Cut(line.Text, other?.Text);
        if (other is not null && other.Text == line.Text && other.SecretMark != line.SecretMark) note = "A senha desta linha mudou.";
        return new CodeRow(kind, kind == CodeRowKind.Removed ? index + 1 : null, kind == CodeRowKind.Added ? index + 1 : null, text, note);
    }

    /// <summary>Of a long line, the part where it begins to be different.</summary>
    private static (string Text, string? Note) Cut(string text, string? other)
    {
        text = text.Replace("\t", "    ", StringComparison.Ordinal);
        if (text.Length <= MaxLength) return (text, null);
        var start = other is null ? 0 : Math.Max(0, text.AsSpan().CommonPrefixLength(other.Replace("\t", "    ", StringComparison.Ordinal)) - BeforeTheChange);
        start = Math.Min(start, text.Length - MaxLength);
        var end = start + MaxLength;
        // Never half of a character.
        if (start > 0 && char.IsLowSurrogate(text[start])) start--;
        if (end < text.Length && char.IsLowSurrogate(text[end])) end--;
        return ($"{(start > 0 ? "…" : "")}{text[start..end]}{(end < text.Length ? "…" : "")}", $"Linha com {text.Length:N0} caracteres: só um trecho aparece.");
    }

    private static List<MaskedLine> Slice(IReadOnlyList<MaskedLine> lines, int start, int count)
    {
        var slice = new List<MaskedLine>(count);
        for (var i = 0; i < count; i++) slice.Add(lines[start + i]);
        return slice;
    }
}
