using System.IO;
using PbiQuality.Core;

namespace PbiQuality.App.Services;

/// <summary>
/// Which file a loaded model is, across sessions. The Desktop gives a new DatabaseId each time it opens the same file,
/// so only the path identifies it.
/// </summary>
public static class ModelIdentity
{
    /// <summary>
    /// The path of the open file, or null when it is not known: the Desktop was started without it (opened from its own
    /// menu), or its window shows another name (after "Salvar como" or opening another file). Without a title, the path
    /// the Desktop was started with is the best there is.
    /// </summary>
    public static string? PathOf(PowerBiInstance instance)
    {
        if (string.IsNullOrWhiteSpace(instance.FilePath)) return null;
        var name = Path.GetFileNameWithoutExtension(instance.FilePath);
        return instance.FileName is null
            || instance.FileName.Equals(name, StringComparison.OrdinalIgnoreCase)
            || instance.FileName.Equals(Path.GetFileName(instance.FilePath), StringComparison.OrdinalIgnoreCase)
            ? instance.FilePath : null;
    }

    /// <summary>The same file written with another case is the same file.</summary>
    public static string Normalize(string path) => Path.GetFullPath(path).ToUpperInvariant();
}
