using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PbiQuality.Files;

/// <summary>Something kept on this computer about one Power BI file.</summary>
public interface IModelFile
{
    /// <summary>Full path of the Power BI file.</summary>
    string File { get; }
    int Version { get; }
}

/// <summary>What was kept exists but could not be understood: the file is left as it is. Message in pt-BR.</summary>
public class UnreadableModelFileException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>What was kept is fine, but a newer PbiQuality wrote it: this one must not touch it.</summary>
public sealed class NewerModelFileException(string message) : UnreadableModelFileException(message);

/// <summary>Another window held the file for too long; the file itself is fine. Message in pt-BR.</summary>
public sealed class BusyModelFileException() : IOException("outra janela do PbiQuality está usando os dados guardados deste arquivo");

/// <summary>
/// One JSON file per Power BI file, in a folder of this computer. Two windows can share it, a write is whole or does not
/// happen, a damaged file is kept aside and one from a newer version is never touched. Blocks: call it off the UI thread.
/// </summary>
/// <param name="lockName">Of what is kept: windows changing different things do not wait for each other.</param>
/// <param name="isValid">Edited by hand, anything may be missing.</param>
/// <param name="damaged">pt-BR, lower case: goes in the middle of a sentence.</param>
/// <param name="newer">Same, when a newer version wrote it.</param>
internal sealed class ModelFileStore<T>(string folder, string lockName, int currentVersion, Func<T, bool> isValid, string damaged, string newer,
    JsonSerializerOptions? options = null)
    where T : class, IModelFile
{
    private const int HashLength = 16;
    private const int MaxNameLength = 60; // the hash tells the files apart; the name is for whoever opens the folder

    public string Folder => folder;

    /// <summary>What is kept about this file, or null.</summary>
    /// <exception cref="UnreadableModelFileException">Damaged or from a newer version.</exception>
    public T? Load(string modelPath)
    {
        var path = PathFor(modelPath);
        return Locked(path, () => Read(path));
    }

    /// <summary>
    /// Changes what is on disk now, not what was read before: another window may have changed it meanwhile. A damaged file is
    /// copied aside and the change starts from nothing (null); one from a newer version is refused.
    /// </summary>
    /// <param name="change">Returns what to write, or the same object to leave the file alone.</param>
    public T Change(string modelPath, Func<T?, T> change)
    {
        Directory.CreateDirectory(folder);
        var path = PathFor(modelPath);
        return Locked(path, () =>
        {
            T? current;
            var isDamaged = false;
            try { current = Read(path); }
            catch (UnreadableModelFileException ex) when (ex is not NewerModelFileException) { (current, isDamaged) = (null, true); }

            var changed = change(current);
            if (ReferenceEquals(changed, current)) return changed;
            var json = JsonSerializer.Serialize(changed, options ?? JsonFiles.Options);
            if (isDamaged) CopyAside(path); // the damaged file stays in place until the new one replaces it: if that fails, it is still warned about
            JsonFiles.ReplaceTextDurably(path, json);
            return changed;
        });
    }

    /// <summary>Forgets what is kept about this file. A damaged one is copied aside first; one from a newer version is refused.</summary>
    /// <exception cref="NewerModelFileException"/>
    public void Remove(string modelPath)
    {
        var path = PathFor(modelPath);
        Locked(path, () =>
        {
            try { if (Read(path) is null) return false; }
            catch (UnreadableModelFileException ex) when (ex is not NewerModelFileException) { CopyAside(path); }
            File.Delete(path);
            return true;
        });
    }

    /// <exception cref="IOException">It cannot be known.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public bool Exists(string modelPath)
    {
        try { _ = File.GetAttributes(PathFor(modelPath)); return true; } // File.Exists says no when it could not see
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    /// <summary>Whether something is kept about any file with this name, wherever it is.</summary>
    /// <param name="fileName">With or without the extension.</param>
    public bool HasName(string fileName) => Files().Any(f => NameIn(f).Equals(NameFor(fileName), StringComparison.OrdinalIgnoreCase));

    public bool HasAny() => Files().Count > 0;

    private List<string> Files()
    {
        try { return [.. Directory.EnumerateFiles(folder, "*.json")]; }
        catch (DirectoryNotFoundException) { return []; }
    }

    private static string NameIn(string path) => Path.GetFileNameWithoutExtension(path) is { Length: > HashLength } name ? name[..^(HashLength + 1)] : "";

    /// <summary>Everything that can be read, the most recently written first.</summary>
    public IEnumerable<T> All() => !Directory.Exists(folder) ? [] :
        new DirectoryInfo(folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => TryRead(f.FullName)).OfType<T>();

    /// <summary>Whether any file is like this, or may be: true too for one of a newer version or that cannot be opened now. A damaged one does not count.</summary>
    public bool MayHave(Func<T, bool> isIt) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.json").Any(path =>
    {
        try { return Read(path) is { } file && isIt(file); }
        catch (UnreadableModelFileException ex) { return ex is NewerModelFileException; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    });

    private TResult Locked<TResult>(string path, Func<TResult> action) =>
        FileLock.Run($"{lockName}.{Path.GetFileNameWithoutExtension(path)[^HashLength..]}", action);

    private string PathFor(string modelPath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ModelIdentity.Normalize(modelPath))))[..HashLength];
        return Path.Combine(folder, $"{Shorten(Path.GetFileNameWithoutExtension(modelPath))}_{hash}.json");
    }

    /// <summary>The window of Power BI may show the name without the extension, and a name may have a dot of its own.</summary>
    private static string NameFor(string fileName) =>
        Shorten(Path.GetExtension(fileName).ToUpperInvariant() is ".PBIX" or ".PBIP" or ".PBIT" ? Path.GetFileNameWithoutExtension(fileName) : fileName);

    private static string Shorten(string name) => JsonFiles.SafeFileName(name.Length > MaxNameLength ? name[..MaxNameLength] : name);

    private T? TryRead(string path)
    {
        try { return Read(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private T? Read(string path)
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

        T? file;
        try
        {
            // The version first: a newer file may have another shape, and that does not make it damaged.
            using (var document = JsonDocument.Parse(json))
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty(nameof(IModelFile.Version), out var version)
                    && version.ValueKind == JsonValueKind.Number && version.GetDouble() > currentVersion) throw new NewerModelFileException(newer);
            file = JsonSerializer.Deserialize<T>(json, JsonFiles.Options);
        }
        catch (JsonException ex) { throw new UnreadableModelFileException(damaged, ex); }

        return file is { File: not null } && isValid(file) ? file : throw new UnreadableModelFileException(damaged);
    }

    private static void CopyAside(string path)
    {
        var aside = $"{path}.{DateTime.Now:yyyy-MM-dd_HHmmss}.ilegivel";
        for (var i = 2; File.Exists(aside); i++) aside = $"{path}.{DateTime.Now:yyyy-MM-dd_HHmmss}_{i}.ilegivel";
        File.Copy(path, aside);
    }
}
