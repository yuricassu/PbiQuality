using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PbiQuality.App.Services;

/// <summary>JSON settings and file helpers shared by the snapshot and backup stores.</summary>
public static class JsonFiles
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Same, in one line: for files nobody edits and that may have thousands of entries.</summary>
    public static JsonSerializerOptions Compact { get; } = new(Options) { WriteIndented = false };

    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = string.Concat(name.Select(c => invalid.Contains(c) ? '_' : c)).Trim();
        return safe.Length == 0 ? "modelo" : safe;
    }

    /// <summary>Writes to a temporary file, flushes it to disk and renames it: the file is either complete or absent.</summary>
    public static void WriteAllTextDurably(string path, string content) => Write(path, path + ".tmp", content, overwrite: false);

    /// <summary>Same, taking the place of the file that is there: whoever reads it gets the old text or the new one, never half.
    /// Another program may be reading it (an antivirus, for example): tries for up to a second. Not for the UI thread.</summary>
    public static void ReplaceTextDurably(string path, string content) => Write(path, $"{path}.{Guid.NewGuid():N}.tmp", content, overwrite: true);

    private static void Move(string temp, string path, bool overwrite)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite);
                return;
            }
            catch (Exception ex) when (overwrite && attempt < 20 && ex is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(50);
            }
        }
    }

    private static void Write(string path, string temp, string content, bool overwrite)
    {
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(new UTF8Encoding(false).GetBytes(content));
                stream.Flush(flushToDisk: true);
            }
            Move(temp, path, overwrite);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort: keep the original error */ }
            throw;
        }
    }
}
