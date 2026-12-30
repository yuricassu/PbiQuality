using System.IO;
using PbiQuality.Analysis.Versions;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.Files.Versions;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>How the report is now, to be kept or compared.</summary>
/// <param name="Copy">The files it came from, as they were before the reading; null when they cannot be copied (<see cref="CopyProblem"/>).</param>
public sealed record VersionReading(VersionContent Content, CopySource? Copy)
{
    public bool IsProject { get; init; }
    public string? CopyProblem { get; init; }

    /// <summary>When the file, or the last file of the project, was saved.</summary>
    public DateTime? SavedAt { get; init; }

    /// <summary>When the pages were saved; null when they were not read.</summary>
    public DateTime? PagesSavedAt { get; init; }

    /// <summary>Why there are no pages (pt-BR, lower case).</summary>
    public string? ReportProblem { get; init; }

    /// <summary>What the open model has that the files do not, for a project; null when that could not be told.</summary>
    public int? UnsavedChanges { get; init; }
}

public interface IVersionReader
{
    /// <exception cref="Exception">Of the model or of its files: see <see cref="ViewModels.VersionsViewModel.Explain"/>.</exception>
    Task<VersionReading> ReadAsync(PowerBiInstance instance, string file, CancellationToken cancellationToken);
}

/// <summary>
/// A project is read from its saved files, model and pages, all of the same moment. Only Power BI Desktop reads the model of a .pbix: it comes
/// from the open one, and the pages from the file. Read-only.
/// </summary>
public sealed class VersionReader(ReportService reports, VersionKeyStore keys) : IVersionReader
{
    /// <summary>Power BI writes a project file by file: with something this new, it may not have finished.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);
    private const int QuietChecks = 5;

    public Task<VersionReading> ReadAsync(PowerBiInstance instance, string file, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        var print = keys.Get();
        var isProject = !file.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".pbit", StringComparison.OrdinalIgnoreCase);

        // First: if anything is saved from here on, the copy tells.
        CopySource? copy = null;
        string? copyProblem = null;
        try
        {
            copy = ProjectArchive.Of(file);
            for (var check = 0; isProject && check < QuietChecks && DateTime.UtcNow - copy.Files.Max(f => f.SavedAt) is var age && age >= TimeSpan.Zero && age < Quiet; check++)
            {
                await Task.Delay(Quiet - age, cancellationToken).ConfigureAwait(false);
                copy = ProjectArchive.Of(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            copyProblem = ex is ProjectFileException ? ex.Message : "O Windows não deixou ver todos os arquivos.";
        }

        var saved = isProject ? ReadProject(file, print, cancellationToken) : null;
        cancellationToken.ThrowIfCancellationRequested();
        var (report, savedAt, problem) = await ReadReportAsync(file, print, cancellationToken).ConfigureAwait(false);

        ModelSnapshot? open = null;
        try { open = ModelReader.ReadSnapshot(new ToolArguments(instance.Server, null), print); }
        catch (Exception) when (saved is not null) { /* only to tell what is not saved */ }
        cancellationToken.ThrowIfCancellationRequested();

        return new VersionReading(VersionContent.Of(print, saved ?? open!, report), copy)
        {
            IsProject = isProject, CopyProblem = copyProblem, PagesSavedAt = savedAt, SavedAt = isProject && copy is not null ? copy.Files.Max(f => f.SavedAt).ToLocalTime() : savedAt, ReportProblem = problem,
            UnsavedChanges = saved is not null && open is not null ? VersionComparer.Compare(VersionContent.Of(print, saved, null), VersionContent.Of(print, open, null)).Differences.Count : null,
        };
    }, cancellationToken);

    private static ModelSnapshot ReadProject(string file, Fingerprint print, CancellationToken cancellationToken)
    {
        return ReadModel(ProjectFiles.ReadModel(ProjectFiles.Locate(file), cancellationToken), print);
    }

    /// <exception cref="ProjectModelException"/>
    internal static ModelSnapshot ReadModel((IReadOnlyList<(string Path, string Text)> Tmdl, string? Bim) text, Fingerprint print)
    {
        var (tmdl, bim) = text;
        return bim is not null ? ProjectModelReader.FromBim(bim, print) : ProjectModelReader.FromTmdl(tmdl.Select(f => new ProjectDocument(f.Path, f.Text)), print);
    }

    private async Task<(ReportSnapshot?, DateTime?, string?)> ReadReportAsync(string file, Fingerprint print, CancellationToken cancellationToken)
    {
        try
        {
            var usage = await reports.ReadAsync(file, print, cancellationToken).ConfigureAwait(false);
            return (usage.Snapshot, usage.SavedAt, null);
        }
        catch (ReportFileException ex) { return (null, null, ex.Message); }
    }
}
