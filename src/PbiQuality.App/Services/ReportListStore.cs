using System.IO;

namespace PbiQuality.App.Services;

/// <summary>What the user changed in the list of reports of one Power BI file. Its own report is in the list by itself.</summary>
/// <param name="Added">Paths, in the order they were added.</param>
/// <param name="OwnRemoved">The user took the report of the file itself out of the list.</param>
public sealed record ReportChoices(IReadOnlyList<string> Added, bool OwnRemoved = false)
{
    public static ReportChoices None { get; } = new([]);

    /// <summary>Paths taken out since the list was last saved: while it cannot be saved, they must not come back from the disk.</summary>
    public IReadOnlyList<string> Dropped { get; private init; } = [];

    /// <summary>Nothing was changed.</summary>
    public bool IsEmpty => Added.Count == 0 && Dropped.Count == 0 && !OwnRemoved;

    public ReportChoices With(string path) => new(Has(Added, path) ? Added : [.. Added, path], OwnRemoved) { Dropped = Except(Dropped, path) };

    public ReportChoices Without(string path) => new(Except(Added, path), OwnRemoved) { Dropped = [.. Except(Dropped, path), path] };

    /// <summary>These and the saved ones, less the ones taken out here; whether the own report is out is what this one says.</summary>
    public ReportChoices And(ReportChoices saved) => saved.Added.Where(p => !Has(Dropped, p)).Aggregate(this, (all, path) => all.With(path));

    private static bool Has(IReadOnlyList<string> paths, string path) => paths.Contains(path, StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<string> Except(IReadOnlyList<string> paths, string path) =>
        paths.Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList();
}

/// <param name="File">Full path of the Power BI file.</param>
public sealed record ReportListFile(string File, IReadOnlyList<string> Added, bool OwnRemoved = false, int Version = ReportListFile.CurrentVersion) : IModelFile
{
    public const int CurrentVersion = 1;
}

/// <summary>Keeps the list of reports of each Power BI file on this computer. Nothing is written to the model or to the reports.</summary>
public interface IReportListStore
{
    /// <exception cref="UnreadableModelFileException">The list is damaged or from a newer version.</exception>
    Task<ReportChoices> LoadAsync(string modelPath);

    /// <summary>Changes the list as it is on disk now: another window may have changed it meanwhile.</summary>
    /// <returns>The list as saved.</returns>
    Task<ReportChoices> ChangeAsync(string modelPath, Func<ReportChoices, ReportChoices> change);
}

public sealed class ReportListStore(string? folder = null) : IReportListStore
{
    private readonly ModelFileStore<ReportListFile> _files = new(
        folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "report-lists"),
        "report-lists", ReportListFile.CurrentVersion,
        f => f.Added is not null && f.Added.All(p => !string.IsNullOrWhiteSpace(p)),
        "a lista guardada está danificada", "a lista foi gravada por uma versão mais nova do PbiQuality");

    public Task<ReportChoices> LoadAsync(string modelPath) => Task.Run(() => ChoicesOf(_files.Load(modelPath)));

    public Task<ReportChoices> ChangeAsync(string modelPath, Func<ReportChoices, ReportChoices> change) => Task.Run(() =>
        ChoicesOf(_files.Change(modelPath, current =>
        {
            var changed = change(ChoicesOf(current));
            return new ReportListFile(modelPath, changed.Added, changed.OwnRemoved);
        })));

    private static ReportChoices ChoicesOf(ReportListFile? file) => file is null ? ReportChoices.None : new(file.Added, file.OwnRemoved);
}
