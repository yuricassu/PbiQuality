using System.IO;
using PbiQuality.Core;

namespace PbiQuality.App.Services;

/// <summary>What the user accepted in one Power BI file.</summary>
/// <param name="File">Full path of the Power BI file.</param>
public sealed record IgnoredFile(string File, IReadOnlyList<IgnoredFinding> Entries, int Version = IgnoredFile.CurrentVersion) : IModelFile
{
    public const int CurrentVersion = 1;
}

/// <summary>Keeps the accepted findings of each Power BI file on this computer. Nothing is written to the model.</summary>
public interface IIgnoreStore
{
    /// <summary>The accepted findings of a file; empty when there are none.</summary>
    /// <exception cref="UnreadableModelFileException">The list is damaged or from a newer version.</exception>
    Task<IReadOnlyList<IgnoredFinding>> LoadAsync(string modelPath);

    /// <summary>
    /// Changes the list as it is on disk now, not as it was read: another window may have changed it meanwhile.
    /// A damaged list is kept aside, never overwritten; one from a newer version is refused.
    /// </summary>
    /// <returns>The list as saved.</returns>
    Task<IReadOnlyList<IgnoredFinding>> ChangeAsync(
        string modelPath, Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>> change);

    /// <summary>The list of a file that is gone, with the same name or from the same folder: probably this one, moved or renamed.
    /// The user decides; nothing is copied by itself.</summary>
    Task<IgnoredFile?> FindMovedAsync(string modelPath);
}

public sealed class IgnoreStore(string? folder = null) : IIgnoreStore
{
    private readonly ModelFileStore<IgnoredFile> _files = new(
        folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "ignored"),
        "ignored", IgnoredFile.CurrentVersion,
        f => f.Entries is not null && f.Entries.All(e =>
            e is { RuleId: not null, Target: { ObjectType: not null, Name: not null } } && !string.IsNullOrWhiteSpace(e.Reason)),
        "a lista guardada está danificada", "a lista foi gravada por uma versão mais nova do PbiQuality");

    public string Folder => _files.Folder;

    public Task<IReadOnlyList<IgnoredFinding>> LoadAsync(string modelPath) =>
        Task.Run(() => _files.Load(modelPath)?.Entries ?? []);

    public Task<IReadOnlyList<IgnoredFinding>> ChangeAsync(
        string modelPath, Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>> change) =>
        Task.Run(() => _files.Change(modelPath, current => new IgnoredFile(modelPath, change(current?.Entries ?? []))).Entries);

    public Task<IgnoredFile?> FindMovedAsync(string modelPath) => Task.Run(() =>
    {
        if (_files.Exists(modelPath)) return null;

        var name = Path.GetFileName(modelPath);
        var directory = Path.GetDirectoryName(modelPath);
        bool SameName(IgnoredFile f) => string.Equals(Path.GetFileName(f.File), name, StringComparison.OrdinalIgnoreCase);
        return _files.All()
            .Where(f => f.Entries.Count > 0 && !File.Exists(f.File)
                && (SameName(f) || string.Equals(Path.GetDirectoryName(f.File), directory, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(SameName) // stable: the most recent first within each group
            .FirstOrDefault();
    });
}
