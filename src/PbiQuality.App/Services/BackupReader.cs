using System.IO;
using System.Text.Json;
using PbiQuality.Core;

namespace PbiQuality.App.Services;

/// <summary>A backup that cannot be used. The message is pt-BR, for the user.</summary>
public sealed class BackupFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Whether a backup is of the file that is open.</summary>
public enum BackupOrigin
{
    ThisFile,

    /// <summary>It cannot be told: saved before 1.2.0, the open file is not known, or its file was renamed, moved or deleted.</summary>
    Unknown,

    /// <summary>Another file, which still exists: never offered.</summary>
    OtherFile,
}

/// <summary>
/// Reads the backups, of any version. The file may have been edited by hand and what comes out of it may be written to a
/// model, so anything out of place refuses all of it.
/// </summary>
public static class BackupReader
{
    /// <summary>A backup has a few KB; the largest models give less than 1 MB.</summary>
    internal const long MaxBytes = 10 * 1024 * 1024;

    private const string Damaged = "O backup está danificado ou foi alterado fora da ferramenta.";

    /// <exception cref="BackupFileException">The file cannot be read or is not a backup.</exception>
    public static ModelBackup Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes) throw new BackupFileException("O arquivo é grande demais para ser um backup do PbiQuality.");
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BackupFileException("O Windows não conseguiu abrir o backup.", ex);
        }
    }

    public static ModelBackup Parse(string json)
    {
        ModelBackup? backup;
        try
        {
            backup = JsonSerializer.Deserialize<ModelBackup>(json, JsonFiles.Options);
        }
        catch (JsonException ex)
        {
            throw new BackupFileException(Damaged, ex);
        }

        // The reader leaves null where the text is missing, whatever the type says, and takes any number as a property.
        if (backup?.Changes is null || backup.Changes.Any(c => c is null || c.Table is null || c.Name is null
                || c.Before is null || c.After is null || !c.IsValid)
            || backup.Kind is { } kind && !Enum.IsDefined(kind)
            // What a page wrote; only the backup of an undo or a restore may hold the way back.
            || backup.Kind is null or WriteKind.Write && backup.Changes.Any(c => !c.IsOffered)
            // Either columns or values, never both.
            || backup.IsRemoval != backup.Removals is { Count: > 0 } || backup.IsRemoval && backup.Changes.Count > 0
            || backup.Removals is { } removals && (removals.Any(c => c is not { IsValid: true })
                || removals.DistinctBy(c => (c.Table.ToUpperInvariant(), c.Name.ToUpperInvariant())).Count() != removals.Count)
            || !HasRightSteps(backup)
            // One measure, and nothing besides it.
            || backup.IsProposal != backup.Measure is { IsValid: true } || backup.IsProposal && backup.Changes.Count > 0
            || backup.TakenBackBy is { } by && (!backup.IsProposal || by is not (WriteKind.Undo or WriteKind.Restore))
            || backup.CreatedAt == default)
            throw new BackupFileException(Damaged);

        // The same value twice counts once; two different values for the same property, nobody knows which one is right.
        var changes = backup.Changes.Distinct().ToList();
        if (changes.DistinctBy(c => (c.Table.ToUpperInvariant(), c.Name.ToUpperInvariant(), c.Property)).Count() != changes.Count)
            throw new BackupFileException(Damaged);

        return backup with
        {
            File = string.IsNullOrWhiteSpace(backup.File) ? "arquivo sem nome" : backup.File,
            Changes = changes,
        };
    }

    /// <summary>One step for each table with a column from a query, with those columns and no other.</summary>
    private static bool HasRightSteps(ModelBackup backup)
    {
        var tables = (backup.Removals ?? []).Where(c => c.IsFromQuery).ToLookup(c => c.Table, c => c.SourceColumn!, StringComparer.Ordinal);
        if (backup.Steps is not { } steps) return tables.Count == 0;
        return steps.Count > 0 && steps.Count == tables.Count && steps.All(s => s is { IsValid: true })
            && steps.DistinctBy(s => s.Table).Count() == steps.Count && steps.All(s => s.Columns.Order(StringComparer.Ordinal).SequenceEqual(tables[s.Table].Order(StringComparer.Ordinal), StringComparer.Ordinal));
    }

    /// <param name="modelPath">The open file, or null when not known.</param>
    public static BackupOrigin OriginOf(ModelBackup backup, string? modelPath, string databaseId, Func<string, bool>? exists = null)
    {
        if (backup.DatabaseId == databaseId) return BackupOrigin.ThisFile; // written since the file was opened
        if (string.IsNullOrWhiteSpace(backup.FilePath) || modelPath is null) return BackupOrigin.Unknown;
        try
        {
            if (ModelIdentity.Normalize(backup.FilePath) == ModelIdentity.Normalize(modelPath)) return BackupOrigin.ThisFile;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return BackupOrigin.Unknown; // a path edited by hand
        }
        return (exists ?? File.Exists)(backup.FilePath) ? BackupOrigin.OtherFile : BackupOrigin.Unknown;
    }
}
