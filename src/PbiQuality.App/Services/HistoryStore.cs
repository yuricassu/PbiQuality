using System.IO;
using PbiQuality.Analysis.History;
using PbiQuality.Core;

namespace PbiQuality.App.Services;

/// <summary>The last readings of one Power BI file, oldest first.</summary>
/// <param name="File">Full path of the Power BI file.</param>
public sealed record HistoryFile(string File, IReadOnlyList<Reading> Readings, int Version = HistoryFile.CurrentVersion) : IModelFile
{
    public const int CurrentVersion = 1;
}

/// <summary>Keeps the last readings of each Power BI file on this computer, to say what changed. No DAX and no reasons.</summary>
public interface IHistoryStore
{
    /// <summary>The readings of a file, oldest first; empty when there are none.</summary>
    /// <exception cref="UnreadableModelFileException">The history is damaged or from a newer version.</exception>
    Task<IReadOnlyList<Reading>> LoadAsync(string modelPath);

    /// <summary>
    /// Keeps the reading in place of the one the same window kept before. One equal to the last of the others is not kept:
    /// opening a file without changing it leaves no trace. A damaged history is set aside and starts again.
    /// </summary>
    Task SaveAsync(string modelPath, Reading reading);
}

public sealed class HistoryStore(string? folder = null) : IHistoryStore
{
    public const int KeepPerFile = 10;

    /// <summary>A model with 20,000 findings takes 3 MB per reading: the oldest ones leave before the tenth.</summary>
    public const int KeepFindings = 40_000;
    private const int KeepAtLeast = 3; // the earlier ones that are worth comparing with, and this one

    private readonly ModelFileStore<HistoryFile> _files = new(
        folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "history"),
        "history", HistoryFile.CurrentVersion, f => f.Readings is not null && f.Readings.All(IsWhole),
        "as leituras guardadas estão danificadas", "elas foram gravadas por uma versão mais nova do PbiQuality", JsonFiles.Compact);

    public string Folder => _files.Folder;

    public Task<IReadOnlyList<Reading>> LoadAsync(string modelPath) =>
        Task.Run(() => _files.Load(modelPath)?.Readings ?? []);

    public Task SaveAsync(string modelPath, Reading reading) => Task.Run(() => _files.Change(modelPath, current =>
    {
        var readings = current?.Readings ?? [];
        var others = readings.Where(r => r.Session != reading.Session).ToList();
        if (others.LastOrDefault() is { } last && ReadingComparer.SameContent(last, reading))
        {
            if (others.Count == readings.Count) return current!; // nothing to add, nothing to take away
        }
        else others.Add(reading);
        return new HistoryFile(modelPath, Newest(others));
    }));

    private static List<Reading> Newest(List<Reading> readings)
    {
        var (from, findings) = (readings.Count, 0);
        while (from > 0 && readings.Count - from < KeepPerFile)
        {
            findings += readings[from - 1].Findings.Count + readings[from - 1].Ignored.Count;
            if (findings > KeepFindings && readings.Count - from >= KeepAtLeast) break;
            from--;
        }
        return readings[from..];
    }

    private static bool IsWhole(Reading r) =>
        r is { Session: not null, ToolVersion: not null, Categories: not null, Rules: not null, Findings: not null, Ignored: not null }
        && r.Categories.All(c => c is { Category: not null })
        && r.Rules.All(x => x is { Id: not null }) && r.Rules.DistinctBy(x => x.Id).Count() == r.Rules.Count
        && r.Findings.Concat(r.Ignored).All(k => k is { RuleId: not null, Target: { ObjectType: not null, Name: not null } });
}
