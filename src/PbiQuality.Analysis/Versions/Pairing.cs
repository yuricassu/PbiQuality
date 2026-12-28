namespace PbiQuality.Analysis.Versions;

/// <summary>Which object of one moment is which of the other: by its own id when both have it, then by name.</summary>
internal sealed record Pairing<T>(IReadOnlyList<(T Before, T After)> Both, IReadOnlyList<T> Removed, IReadOnlyList<T> New) where T : class
{
    public static Pairing<T> Of(IReadOnlyList<T> before, IReadOnlyList<T> after, Func<T, string?> id, Func<T, string> name)
    {
        var pairs = new Dictionary<T, T>(ReferenceEqualityComparer.Instance);
        var taken = new HashSet<T>(ReferenceEqualityComparer.Instance);
        // An id copied along with its object says nothing: it only counts when it is unique on both sides.
        Match(id, StringComparer.Ordinal);
        Match(name, StringComparer.OrdinalIgnoreCase);
        return new Pairing<T>(before.Where(pairs.ContainsKey).Select(b => (b, pairs[b])).ToList(),
            before.Where(b => !pairs.ContainsKey(b)).ToList(), after.Where(a => !taken.Contains(a)).ToList());

        void Match(Func<T, string?> key, StringComparer comparer)
        {
            var old = Unique(before.Where(b => !pairs.ContainsKey(b)), key, comparer);
            foreach (var (k, a) in Unique(after.Where(a => !taken.Contains(a)), key, comparer))
                if (old.TryGetValue(k, out var b)) { pairs[b] = a; taken.Add(a); }
        }
    }

    private static Dictionary<string, T> Unique(IEnumerable<T> items, Func<T, string?> key, StringComparer comparer) =>
        items.Where(i => !string.IsNullOrEmpty(key(i))).GroupBy(i => key(i)!, comparer).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First(), comparer);
}
