using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using PbiQuality.Core;

namespace PbiQuality.App.Services;

/// <summary>What a backup file holds: the original values (one per measure and property), enough to restore them by hand or with Desfazer.</summary>
public sealed record MeasureBackup(
    string File, string Server, string DatabaseId, DateTime CreatedAt, string ToolVersion, IReadOnlyList<MeasureChange> Changes)
{
    /// <summary>Full path of the Power BI file, when known: the DatabaseId changes each time it is opened. Missing before 1.2.0.</summary>
    public string? FilePath { get; init; }
}

/// <summary>Saves the original values before anything is written to the model. Old backups are never deleted.</summary>
public interface IBackupStore
{
    string Folder { get; }

    /// <summary>The path of the saved file. Throws when it cannot be saved: then nothing may be written to the model.</summary>
    Task<string> SaveAsync(MeasureBackup backup);

    void OpenFolder(string? selectFile = null);
}

public sealed class BackupStore(string? folder = null) : IBackupStore
{
    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "backups");

    public static string ToolVersion =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "?";

    public Task<string> SaveAsync(MeasureBackup backup) => Task.Run(() =>
    {
        Directory.CreateDirectory(Folder);
        var baseName = $"{JsonFiles.SafeFileName(backup.File)}_{backup.CreatedAt:yyyy-MM-dd_HHmmss}";
        var path = Path.Combine(Folder, baseName + ".json");
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(Folder, $"{baseName}_{i}.json");

        JsonFiles.WriteAllTextDurably(path, JsonSerializer.Serialize(backup, JsonFiles.Options));
        return path;
    });

    public void OpenFolder(string? selectFile = null)
    {
        Directory.CreateDirectory(Folder);
        var args = selectFile is not null && File.Exists(selectFile) ? $"/select,\"{selectFile}\"" : $"\"{Folder}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }
}
