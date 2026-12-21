using PbiQuality.Analysis.Usage;

namespace PbiQuality.Analysis.History;

/// <summary>
/// The reports a reading was made with, as one text (<see cref="Core.Reading.ReportPath"/>): readings of different sets are
/// not compared in the usage rules. One report gives its own path, as versions up to 1.3.0 wrote it, so their readings still count.
/// </summary>
public static class ReportSet
{
    // Neither can be in a Windows path.
    private const char Separator = '|';
    private const char NotRead = '?';

    /// <summary>Null when no report was read. The order of the list does not matter; not being able to read one does.</summary>
    public static string? KeyOf(UsageAnalysis? usage) => usage is not { Reports.Count: > 0 } ? null
        : string.Join(Separator, usage.Reports.Select(r => r.Path).Concat(usage.Failed.Select(f => NotRead + f.Path))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase));

    /// <summary>The list was the same; what changed is which reports of it could be read.</summary>
    public static bool IsSameList(string? a, string? b) => a is not null && b is not null
        && Paths(a).SetEquals(Paths(b));

    private static HashSet<string> Paths(string key) =>
        key.Split(Separator).Select(p => p.TrimStart(NotRead)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The key is about a list with more than one report.</summary>
    public static bool IsSeveral(string? key) => key?.Contains(Separator) == true;
}
