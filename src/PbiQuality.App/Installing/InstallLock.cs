using System.IO;

namespace PbiQuality.App.Installing;

/// <summary>
/// One window at a time installs, removes or registers the button: two could undo the copy of each other. It is an open file, and not a
/// mutex, which belongs to a thread and is lost at the first await. Windows closes and deletes it even when the program is ended by force.
/// </summary>
internal static class InstallLock
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int Tries = 4;

    /// <returns>Dispose it at the end; null when another window has it.</returns>
    /// <exception cref="IOException">The file cannot be created, for another reason.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static async Task<FileStream?> TryTakeAsync(string file)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            // An antivirus may hold the file for a moment, also when it has just been deleted.
            catch (Exception ex) when (i < Tries && ex is IOException or UnauthorizedAccessException) { await Task.Delay(100).ConfigureAwait(false); }
            catch (IOException ex) when (ex.HResult == SharingViolation) { return null; }
        }
    }
}
