using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PbiQuality.Core.Model;

namespace PbiQuality.App.Services;

/// <summary>Saves model snapshots as JSON in %LOCALAPPDATA%\PbiQuality\snapshots, keeping the most recent ones.</summary>
public interface ISnapshotStore
{
    string Folder { get; }
    Task<string> SaveAsync(ModelSnapshot snapshot, string? fileName);
    void OpenFolder();
}

public sealed class SnapshotStore : ISnapshotStore
{
    // Snapshots may contain RLS expressions; keep only the most recent ones.
    private const int MaxSnapshots = 20;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public SnapshotStore(string? folder = null)
    {
        Folder = folder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "snapshots");
    }

    public string Folder { get; }

    public Task<string> SaveAsync(ModelSnapshot snapshot, string? fileName) => Task.Run(() =>
    {
        Directory.CreateDirectory(Folder);

        var baseName = SafeFileName(fileName ?? snapshot.DatabaseName);
        var path = Path.Combine(Folder, $"{baseName}_{DateTime.Now:yyyy-MM-dd_HHmmss}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(snapshot, JsonOptions), new UTF8Encoding(false));

        foreach (var old in new DirectoryInfo(Folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxSnapshots))
        {
            try { old.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* locked: try again next time */ }
        }

        return path;
    });

    public void OpenFolder()
    {
        Directory.CreateDirectory(Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Folder}\"") { UseShellExecute = true });
    }

    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = string.Concat(name.Select(c => invalid.Contains(c) ? '_' : c)).Trim();
        return safe.Length == 0 ? "modelo" : safe;
    }
}
