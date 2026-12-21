namespace PbiQuality.Analysis.Usage;

/// <summary>Short names of the reports read together, never their full path.</summary>
public static class ReportNames
{
    /// <summary>"Vendas.pbix", or "Vendas" for the folder Vendas.Report of a project.</summary>
    public static string Of(string path)
    {
        var name = LastPart(path);
        return name.EndsWith(".Report", StringComparison.OrdinalIgnoreCase) && name.Length > ".Report".Length ? name[..^".Report".Length] : name;
    }

    /// <summary>One name for each path, all different: "Vendas.pbix (2025)" and "Vendas.pbix (2026)" say the folder.</summary>
    public static IReadOnlyList<string> Of(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var names = paths.Select(Of).ToList();
        Distinguish(i => LastPart(ParentOf(paths[i])) is { Length: > 0 } folder ? $"{names[i]} ({folder})" : names[i]);
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // The folders have the same name too: number them, in the order of the list.
        Distinguish(i => $"{names[i]} #{used[names[i]] = used.GetValueOrDefault(names[i]) + 1}");
        return names;

        void Distinguish(Func<int, string> longer)
        {
            var repeated = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var changed = Enumerable.Range(0, names.Count).Where(i => repeated.Contains(names[i])).Select(i => (Index: i, Name: longer(i))).ToList();
            foreach (var (index, name) in changed) names[index] = name;
        }
    }

    /// <summary>The same names, by path.</summary>
    public static Dictionary<string, string> ByPath(IReadOnlyList<string> paths)
    {
        var distinct = paths.Distinct(StringComparer.Ordinal).ToList();
        return distinct.Zip(Of(distinct)).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
    }

    // Written by hand: a path saved on Windows must be split the same way wherever the tests run.
    private static string LastPart(string path) => path.TrimEnd('\\', '/').Split('\\', '/')[^1];

    private static string ParentOf(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        return cut < 0 ? "" : trimmed[..cut];
    }
}
