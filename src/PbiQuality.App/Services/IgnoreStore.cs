using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PbiQuality.Core;

namespace PbiQuality.App.Services;

/// <summary>What the user accepted in one Power BI file.</summary>
/// <param name="File">Full path of the Power BI file.</param>
public sealed record IgnoredFile(string File, IReadOnlyList<IgnoredFinding> Entries, int Version = IgnoredFile.CurrentVersion)
{
    public const int CurrentVersion = 1;
}

/// <summary>The list exists but could not be understood: nothing is ignored, and the file is left as it is. Message in pt-BR.</summary>
public class UnreadableIgnoreFileException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>The list is fine, but a newer PbiQuality wrote it: this one must not touch it.</summary>
public sealed class NewerIgnoreFileException()
    : UnreadableIgnoreFileException("a lista foi gravada por uma versão mais nova do PbiQuality");

/// <summary>Keeps the accepted findings of each Power BI file on this computer. Nothing is written to the model.</summary>
public interface IIgnoreStore
{
    /// <summary>The accepted findings of a file; empty when there are none.</summary>
    /// <exception cref="UnreadableIgnoreFileException">The list is damaged or from a newer version.</exception>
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
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);

    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "ignored");

    public Task<IReadOnlyList<IgnoredFinding>> LoadAsync(string modelPath) => Task.Run(() =>
    {
        var path = PathFor(modelPath);
        return Locked(path, () => Read(path)?.Entries ?? []);
    });

    public Task<IReadOnlyList<IgnoredFinding>> ChangeAsync(
        string modelPath, Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>> change) => Task.Run(() =>
    {
        Directory.CreateDirectory(Folder);
        var path = PathFor(modelPath);
        return Locked(path, () =>
        {
            IReadOnlyList<IgnoredFinding> current;
            var damaged = false;
            try { current = Read(path)?.Entries ?? []; }
            catch (UnreadableIgnoreFileException ex) when (ex is not NewerIgnoreFileException) { (current, damaged) = ([], true); }

            var entries = change(current);
            var json = JsonSerializer.Serialize(new IgnoredFile(modelPath, entries), JsonFiles.Options);
            if (damaged) CopyAside(path); // the damaged list stays in place until the new one replaces it: if that fails, it is still warned about
            JsonFiles.ReplaceTextDurably(path, json);
            return entries;
        });
    });

    private static T Locked<T>(string path, Func<T> action)
    {
        // Two windows may have the same file open. A mutex belongs to its thread: nothing is awaited while it is held.
        using var mutex = new Mutex(false, "PbiQuality.ignored." + Path.GetFileNameWithoutExtension(path)[^HashLength..]);
        bool owned;
        try { owned = mutex.WaitOne(LockTimeout); }
        catch (AbandonedMutexException) { owned = true; } // the other window died; the file itself is always whole
        if (!owned) throw new IOException("outra janela do PbiQuality está usando a lista");
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    public Task<IgnoredFile?> FindMovedAsync(string modelPath) => Task.Run(() =>
    {
        var target = PathFor(modelPath);
        if (File.Exists(target) || !Directory.Exists(Folder)) return null;

        var name = Path.GetFileName(modelPath);
        var directory = Path.GetDirectoryName(modelPath);
        bool SameName(IgnoredFile f) => string.Equals(Path.GetFileName(f.File), name, StringComparison.OrdinalIgnoreCase);
        return new DirectoryInfo(Folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => TryRead(f.FullName))
            .OfType<IgnoredFile>()
            .Where(f => f.Entries.Count > 0 && !File.Exists(f.File)
                && (SameName(f) || string.Equals(Path.GetDirectoryName(f.File), directory, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(SameName) // stable: the most recent first within each group
            .FirstOrDefault();
    });

    private const int HashLength = 16;
    private const int MaxNameLength = 60; // the hash tells the files apart; the name is for whoever opens the folder

    private string PathFor(string modelPath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ModelIdentity.Normalize(modelPath))))[..HashLength];
        var name = Path.GetFileNameWithoutExtension(modelPath);
        if (name.Length > MaxNameLength) name = name[..MaxNameLength];
        return Path.Combine(Folder, $"{JsonFiles.SafeFileName(name)}_{hash}.json");
    }

    private static IgnoredFile? TryRead(string path)
    {
        try { return Read(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static IgnoredFile? Read(string path)
    {
        string json;
        try
        {
            // Shared even for deletion: reading here must not stop another window from replacing the file.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            json = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }

        IgnoredFile? file;
        try
        {
            // The version first: a newer list may have another shape, and that does not make it damaged.
            using (var document = JsonDocument.Parse(json))
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty(nameof(IgnoredFile.Version), out var version)
                    && version.ValueKind == JsonValueKind.Number && version.GetDouble() > IgnoredFile.CurrentVersion) throw new NewerIgnoreFileException();
            file = JsonSerializer.Deserialize<IgnoredFile>(json, JsonFiles.Options);
        }
        catch (JsonException ex) { throw new UnreadableIgnoreFileException(Damaged, ex); }

        // Edited by hand, anything may be missing.
        if (file is not { File: not null, Entries: not null }
            || file.Entries.Any(e => e is not { RuleId: not null, Target: { ObjectType: not null, Name: not null } } || string.IsNullOrWhiteSpace(e.Reason)))
            throw new UnreadableIgnoreFileException(Damaged);
        return file;
    }

    private const string Damaged = "a lista guardada está danificada";

    private static void CopyAside(string path)
    {
        var aside = $"{path}.{DateTime.Now:yyyy-MM-dd_HHmmss}.ilegivel";
        for (var i = 2; File.Exists(aside); i++) aside = $"{path}.{DateTime.Now:yyyy-MM-dd_HHmmss}_{i}.ilegivel";
        File.Copy(path, aside);
    }
}
