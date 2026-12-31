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

    /// <summary>Only looks: it creates nothing, and what a power cut left behind does not count.</summary>
    public static async Task<bool> IsTakenAsync(string file)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                using var free = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return false;
            }
            catch (IOException ex) when (ex.HResult == SharingViolation)
            {
                if (i == Tries) return true;
                await Task.Delay(100).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } // not there, or whoever installs will say why not
        }
    }
}
