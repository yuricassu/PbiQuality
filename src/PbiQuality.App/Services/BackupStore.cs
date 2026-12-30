using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using PbiQuality.Core;
using PbiQuality.Files.Versions;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>What a backup file holds: the original values (one per object and property), enough to restore them by hand or with Desfazer.</summary>
public sealed record ModelBackup(
    string File, string Server, string DatabaseId, DateTime CreatedAt, string ToolVersion, IReadOnlyList<ModelChange> Changes)
{
    /// <summary>Full path of the Power BI file, when known: the DatabaseId changes each time it is opened. Missing before 1.2.0.</summary>
    public string? FilePath { get; init; }

    /// <summary>What the write was. The backup of an undo or of a restore has the values the other way around. Missing before 1.5.0.</summary>
    public WriteKind? Kind { get; init; }

    /// <summary>
    /// The deleted columns, only with <see cref="WriteKind.Remove"/>, and then there are no changes. Versions before 2.2.0 do not know
    /// that kind and refuse the file whole.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RemovedColumn>? Removals { get; init; }

    /// <summary>The steps that took the columns of <see cref="Removals"/> out of their queries: one for each table with a column from a query.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AddedStep>? Steps { get; init; }

    /// <summary>
    /// The DAX that a measure had, or the measure that was created or deleted, only with <see cref="WriteKind.Proposal"/>, and then there are no
    /// changes. Versions before 3.0.0 do not know that kind and refuse the file whole.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MeasureWrite? Measure { get; init; }

    /// <summary>Only with <see cref="Measure"/>: Undo or Restore when the write took something back. Null for a proposal of Claude.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WriteKind? TakenBackBy { get; init; }

    /// <summary>
    /// Proof that this tool wrote the removals or the measure, on this Windows account: bringing a column back creates it, and only what the tool
    /// deleted may be created; a DAX with another meaning is only given back to a measure that had it, and only a measure that the tool created is
    /// deleted (CLAUDE.md rule 2). A file edited by hand does not have it, and neither does one from another computer.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Seal { get; init; }

    /// <summary>Without steps, the same as in 2.2.0: the seals of its backups are still good.</summary>
    internal string SealWith(Fingerprint key)
    {
        var createdAt = CreatedAt.ToString("s", CultureInfo.InvariantCulture);
        if (IsProposal)
            return key.Of(JsonSerializer.Serialize(new { Use = "backup-measure", File, FilePath, Server, DatabaseId, CreatedAt = createdAt, ToolVersion, Measure, TakenBackBy }, JsonFiles.Compact));
        return key.Of(Steps is null
            ? JsonSerializer.Serialize(new { Use = "backup-removals", FilePath, DatabaseId, CreatedAt = createdAt, Removals }, JsonFiles.Compact)
            : JsonSerializer.Serialize(new { Use = "backup-removals-2", FilePath, DatabaseId, CreatedAt = createdAt, Removals, Steps }, JsonFiles.Compact));
    }

    [JsonIgnore] public bool IsRemoval => Kind == WriteKind.Remove;
    [JsonIgnore] public bool IsProposal => Kind == WriteKind.Proposal;
}

/// <param name="Backups">Newest first, without the ones of another file.</param>
/// <param name="Unreadable">Files of the folder that are not a backup or are damaged.</param>
public sealed record BackupList(IReadOnlyList<BackupEntry> Backups, int Unreadable)
{
    /// <summary>Left out because they are of another file, which still exists.</summary>
    public int OfOtherFiles { get; init; }

    /// <summary>The backups of one measure (<see cref="ModelBackup.Measure"/>), newest first. Apart: they have no values to compare one by one.</summary>
    public IReadOnlyList<BackupEntry> Measures { get; init; } = [];
}

public sealed record BackupEntry(string Path, ModelBackup Backup, BackupOrigin Origin)
{
    /// <summary>False for removals and measures without the seal of this tool: they are shown, and cannot be brought back. A measure only by who looked at it.</summary>
    public bool IsTrusted { get; init; } = !Backup.IsProposal;
}

/// <summary>Saves the original values before anything is written to the model. Old backups are never deleted.</summary>
public interface IBackupStore
{
    string Folder { get; }

    /// <summary>The path of the saved file. Throws when it cannot be saved: then nothing may be written to the model.</summary>
    Task<string> SaveAsync(ModelBackup backup);

    /// <summary>The backups that may be of the open file.</summary>
    /// <param name="modelPath">The open file, or null when not known.</param>
    Task<BackupList> ListAsync(string? modelPath, string databaseId);

    void OpenFolder(string? selectFile = null);

    /// <summary>The key of the seals, also for the fingerprints of the steps. Throws when it cannot be read nor made.</summary>
    Fingerprint GetKey() => throw new NotSupportedException();
}

/// <param name="keys">Where the key of the seals is, away from the backups.</param>
public sealed class BackupStore(string? folder = null, VersionKeyStore? keys = null) : IBackupStore
{
    private readonly VersionKeyStore _keys = keys ?? new VersionKeyStore(folder is null ? null : Path.Combine(folder, "keys"), "backups.key");

    private bool IsTrusted(ModelBackup backup)
    {
        if (!backup.IsRemoval && !backup.IsProposal) return true;
        try { return backup.Seal is { } seal && seal == backup.SealWith(_keys.Get()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public Fingerprint GetKey() => _keys.Get();

    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "backups");

    public static string ToolVersion =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "?";

    public Task<string> SaveAsync(ModelBackup backup) => Task.Run(() =>
    {
        if (backup.IsRemoval || backup.IsProposal) backup = backup with { Seal = backup.SealWith(_keys.Get()) };
        Directory.CreateDirectory(Folder);
        var baseName = $"{JsonFiles.SafeFileName(backup.File)}_{backup.CreatedAt:yyyy-MM-dd_HHmmss}";
        var path = Path.Combine(Folder, baseName + ".json");
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(Folder, $"{baseName}_{i}.json");

        JsonFiles.WriteAllTextDurably(path, JsonSerializer.Serialize(backup, JsonFiles.Options));
        return path;
    });

    public Task<BackupList> ListAsync(string? modelPath, string databaseId) => Task.Run(() =>
    {
        if (!Directory.Exists(Folder)) return new BackupList([], 0);
        var (entries, measures) = (new List<BackupEntry>(), new List<BackupEntry>());
        int unreadable = 0, others = 0;
        foreach (var path in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                var backup = BackupReader.Read(path);
                var origin = BackupReader.OriginOf(backup, modelPath, databaseId);
                if (origin == BackupOrigin.OtherFile) others++;
                else if (backup.IsProposal) measures.Add(new(path, backup, origin) { IsTrusted = IsTrusted(backup) });
                else if (backup.Changes.Count > 0 || backup.IsRemoval) entries.Add(new(path, backup, origin) { IsTrusted = IsTrusted(backup) });
            }
            catch (BackupFileException)
            {
                unreadable++;
            }
        }
        return new BackupList(NewestFirst(entries), unreadable) { OfOtherFiles = others, Measures = NewestFirst(measures) };
    });

    private static List<BackupEntry> NewestFirst(IEnumerable<BackupEntry> entries) =>
        entries.OrderByDescending(e => e.Backup.CreatedAt).ThenByDescending(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList();

    public void OpenFolder(string? selectFile = null)
    {
        Directory.CreateDirectory(Folder);
        var args = selectFile is not null && File.Exists(selectFile) ? $"/select,\"{selectFile}\"" : $"\"{Folder}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }
}
