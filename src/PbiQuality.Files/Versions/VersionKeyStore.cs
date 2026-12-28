using PbiQuality.Core;

namespace PbiQuality.Files.Versions;

/// <summary>
/// The key of the fingerprints of this Windows account. It is not in the folder of the versions: a copy of that folder does
/// not take along what is needed to guess a password.
/// </summary>
public sealed class VersionKeyStore(string? folder = null)
{
    private readonly string _path = Path.Combine(
        folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "keys"), "versions.key");

    /// <summary>The key, made the first time. A damaged one gives place to another: what it made is no longer compared, and the tool says so.</summary>
    public Fingerprint Get()
    {
        using var mutex = new Mutex(false, "PbiQuality.versions.key");
        var owned = false;
        try
        {
            try { owned = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
            catch (AbandonedMutexException) { owned = true; }
            if (!owned) throw new BusyModelFileException();
            if (Read() is { } key) return new Fingerprint(key);
            key = Fingerprint.NewKey();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            JsonFiles.ReplaceTextDurably(_path, Convert.ToBase64String(key));
            return new Fingerprint(key);
        }
        finally { if (owned) mutex.ReleaseMutex(); }
    }

    private byte[]? Read()
    {
        if (!File.Exists(_path)) return null;
        try { return Convert.FromBase64String(File.ReadAllText(_path)) is { Length: Fingerprint.KeyLength } key ? key : null; }
        catch (FormatException) { return null; }
    }
}
