using PbiQuality.Files;

namespace PbiQuality.Cli;

/// <summary>The HTML cannot go there; the message (pt-BR, a whole sentence) says why.</summary>
public sealed class HtmlFileException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>Writes the report where the user asked. Takes the place of an earlier report of PbiQuality, never of another file.</summary>
public static class HtmlFile
{
    /// <summary>What the HTML writer puts near the top of every report.</summary>
    private const string Mark = "<meta name=\"generator\" content=\"PbiQuality ";

    /// <summary>Before the analysis, so that a wrong path is said at once.</summary>
    /// <returns>The full path.</returns>
    /// <exception cref="HtmlFileException"/>
    public static string Check(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new HtmlFileException($"\"{path}\" não é um caminho válido para o HTML.", ex);
        }

        var name = Path.GetFileName(full);
        if (name.Length == 0 || Directory.Exists(full)) throw new HtmlFileException($"\"{path}\" é uma pasta. Indique também o nome do arquivo HTML.");
        return Guard(name, () =>
        {
            RefuseProject(Path.GetDirectoryName(full));
            RefuseOtherFile(full);
            return full;
        });
    }

    /// <inheritdoc cref="Check" path="/exception"/>
    public static void Save(string path, string html) => Guard(Path.GetFileName(path), () =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        RefuseOtherFile(path); // again: it may have appeared during the analysis
        JsonFiles.ReplaceTextDurably(path, html);
        return path;
    });

    private static T Guard<T>(string name, Func<T> action)
    {
        try { return action(); }
        catch (Exception ex) when (ex is not HtmlFileException && ex is IOException or UnauthorizedAccessException)
        {
            throw new HtmlFileException($"Não foi possível gravar {name}: confira a pasta, a permissão e se o arquivo está aberto em outro programa.", ex);
        }
    }

    private static void RefuseOtherFile(string path)
    {
        if (File.Exists(path) && !IsReport(path))
            throw new HtmlFileException($"{Path.GetFileName(path)} já existe e não é um relatório do PbiQuality. Escolha outro nome.");
    }

    /// <summary>Also through a link to a folder of the project, wherever in the path it is.</summary>
    private static void RefuseProject(string? start)
    {
        for (var folder = start; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (folder.EndsWith(".Report", StringComparison.OrdinalIgnoreCase) || folder.EndsWith(".SemanticModel", StringComparison.OrdinalIgnoreCase))
                throw new HtmlFileException($"O HTML não pode ficar dentro da pasta {Path.GetFileName(folder)}, que é do Power BI. Escolha outra pasta.");
            // The root of a drive is no link, and asking about it fails.
            if (Path.GetDirectoryName(folder) is not null && Directory.Exists(folder)
                && Directory.ResolveLinkTarget(folder, returnFinalTarget: true) is { } target) RefuseProject(target.FullName);
        }
    }

    private static bool IsReport(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var start = new char[4096];
        var read = reader.ReadBlock(start, 0, start.Length);
        return new string(start, 0, read).Contains(Mark, StringComparison.Ordinal);
    }
}
