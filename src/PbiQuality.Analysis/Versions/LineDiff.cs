namespace PbiQuality.Analysis.Versions;

/// <summary>Lines of before that go away, and the ones of after that come in their place. The starts count from 0; one of the counts may be 0.</summary>
public readonly record struct LineChange(int BeforeStart, int BeforeCount, int AfterStart, int AfterCount);

/// <summary>What changed between the lines of two texts, with the fewest lines marked (the way of Myers, as git does).</summary>
/// <param name="Changes">From the top; between two of them there is at least one equal line.</param>
/// <param name="IsWhole">Too different to tell line by line: one change, from the first different line to the last, and there may be equal ones in it.</param>
public sealed record LineDiff(IReadOnlyList<LineChange> Changes, bool IsWhole)
{
    /// <summary>Lines that go and come, together. The memory grows with its square: 15 MB for this many.</summary>
    public const int MaxDifferent = 2000;

    public int Removed => Changes.Sum(c => c.BeforeCount);
    public int Added => Changes.Sum(c => c.AfterCount);

    /// <param name="before">Lines are equal when they are the same text: put in it all that counts.</param>
    public static LineDiff Of(IReadOnlyList<string> before, IReadOnlyList<string> after, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        // Numbers in the place of the texts: each is looked at once, however many times it is compared.
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var (a, b) = (Ids(before), Ids(after));
        int[] Ids(IReadOnlyList<string> lines)
        {
            var result = new int[lines.Count];
            for (var i = 0; i < result.Length; i++)
            {
                if (!ids.TryGetValue(lines[i], out var id)) ids.Add(lines[i], id = ids.Count);
                result[i] = id;
            }
            return result;
        }

        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        var (endA, endB) = (a.Length, b.Length);
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) (endA, endB) = (endA - 1, endB - 1);
        if (start == endA && start == endB) return new LineDiff([], false);
        var whole = new LineChange(start, endA - start, start, endB - start);
        if (whole.BeforeCount == 0 || whole.AfterCount == 0) return new LineDiff([whole], false);
        return Between(a.AsSpan(start, whole.BeforeCount), b.AsSpan(start, whole.AfterCount), start, cancellationToken) is { } changes
            ? new LineDiff(changes, false) : new LineDiff([whole], true);
    }

    /// <summary>
    /// Null when there are more than <see cref="MaxDifferent"/>. A path goes from the first lines to the last: down is a line that comes, right is one that
    /// goes, diagonal is one that stays. Round d keeps, for each diagonal, how far a path with d changes gets.
    /// </summary>
    private static List<LineChange>? Between(ReadOnlySpan<int> a, ReadOnlySpan<int> b, int offset, CancellationToken cancellationToken)
    {
        if (Math.Abs(a.Length - b.Length) > MaxDifferent) return null;
        var rounds = new List<int[]>();
        var reach = new int[2 * MaxDifferent + 3];
        const int zero = MaxDifferent + 1;
        for (var d = 0; d <= MaxDifferent; d++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var k = -d; k <= d; k += 2)
            {
                var x = IsDown(reach, zero, k, d) ? reach[zero + k + 1] : reach[zero + k - 1] + 1;
                var y = x - k;
                while (x < a.Length && y < b.Length && x >= 0 && y >= 0 && a[x] == b[y]) (x, y) = (x + 1, y + 1);
                reach[zero + k] = x;
                if (x >= a.Length && y >= b.Length) return Back(rounds, k, d, a.Length, b.Length, offset);
            }
            rounds.Add(reach[(zero - d)..(zero + d + 1)]);
        }
        return null;
    }

    private static bool IsDown(int[] reach, int zero, int k, int d) => k == -d || (k != d && reach[zero + k - 1] < reach[zero + k + 1]);

    private static List<LineChange> Back(List<int[]> rounds, int k, int d, int x, int y, int offset)
    {
        var changes = new List<LineChange>();
        for (; d > 0; d--)
        {
            // Round d - 1 has the diagonals from -(d - 1) to d - 1.
            var previous = rounds[d - 1];
            var isDown = k == -d || (k != d && previous[k - 1 + d - 1] < previous[k + 1 + d - 1]);
            k += isDown ? 1 : -1;
            var fromX = previous[k + d - 1];
            var fromY = fromX - k;
            var change = new LineChange(offset + fromX, isDown ? 0 : 1, offset + fromY, isDown ? 1 : 0);
            // The next one down, when nothing stays between the two.
            if (changes.Count > 0 && changes[^1] is var next && next.BeforeStart == change.BeforeStart + change.BeforeCount && next.AfterStart == change.AfterStart + change.AfterCount)
                changes[^1] = new LineChange(change.BeforeStart, change.BeforeCount + next.BeforeCount, change.AfterStart, change.AfterCount + next.AfterCount);
            else changes.Add(change);
        }
        changes.Reverse();
        return changes;
    }
}
