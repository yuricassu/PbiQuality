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
            var (hiddenBefore, hiddenAfter) = (Hidden(old), Hidden(now));
            for (var i = 0; i < old.Count; i++) rows.Add(Line(CodeRowKind.Removed, part.BeforeStart + i, old[i], i < now.Count ? now[i] : null, hiddenAfter));
            for (var i = 0; i < now.Count; i++) rows.Add(Line(CodeRowKind.Added, part.AfterStart + i, now[i], i < old.Count ? old[i] : null, hiddenBefore));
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
            if (count > top + bottom) rows.Add(Fold(before + top, after + top, count - top - bottom));
            rows.AddRange(Equal(change, before + count - bottom, after + count - bottom, bottom));
        }
    }

    /// <summary>More at once would stop the window.</summary>
    internal const int MaxUnfold = 1000;

    private static CodeRow Fold(int before, int after, int count) =>
        new(CodeRowKind.Fold, before, after, count > MaxUnfold ? $"Mostrar mais {MaxUnfold:N0} de {count:N0} linhas iguais" : $"Mostrar {count} linhas iguais", count: count);

    /// <summary>The equal lines that a fold stands for; of a large one, the first ones and another fold.</summary>
    internal static IEnumerable<CodeRow> Unfold(CodeChange change, CodeRow fold)
    {
        var (before, after, count) = (fold.Before!.Value, fold.After!.Value, Math.Min(fold.Count, MaxUnfold));
        var lines = Equal(change, before, after, count);
        return count == fold.Count ? lines : lines.Append(Fold(before + count, after + count, fold.Count - count));
    }

    private static IEnumerable<CodeRow> Equal(CodeChange change, int before, int after, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var (text, note) = Cut(change.After[after + i].Text, null);
            yield return new CodeRow(CodeRowKind.Same, before + i + 1, after + i + 1, text, note);
        }
    }

    /// <summary>By text, what is hidden in the lines of one side of a change.</summary>
    private static ILookup<string, string> Hidden(IEnumerable<MaskedLine> lines) => lines.Where(l => l.SecretMark is not null).ToLookup(l => l.Text, l => l.SecretMark!, StringComparer.Ordinal);

    /// <param name="beside">The one in the same place of the other side, to cut both alike.</param>
    /// <param name="hidden">Of the other side: the same line may be further up or down there.</param>
    private static CodeRow Line(CodeRowKind kind, int index, MaskedLine line, MaskedLine? beside, ILookup<string, string> hidden)
    {
        var (text, note) = Cut(line.Text, beside?.Text);
        if (line.SecretMark is { } mark && hidden[line.Text] is var others && others.Any() && !others.Contains(mark))
            note = line.Text.Contains("••••", StringComparison.Ordinal) ? "A senha desta linha mudou." : "O que está escondido nesta linha mudou.";
        else if (beside is not null && beside.Text != line.Text && WithoutSpaces(beside.Text) == WithoutSpaces(line.Text)) note ??= "Nesta linha, só mudaram os espaços.";
        return new CodeRow(kind, kind == CodeRowKind.Removed ? index + 1 : null, kind == CodeRowKind.Added ? index + 1 : null, text, note);
    }

    private static string WithoutSpaces(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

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
