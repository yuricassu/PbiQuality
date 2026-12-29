namespace PbiQuality.Files;

/// <summary>A PBIP project on disk.</summary>
/// <param name="File">What identifies it, the same as in the window: the .pbip when there is one.</param>
/// <param name="ReportFolder">Its own report; null when only the model was pointed at.</param>
public sealed record ProjectLocation(string File, string ModelFolder, string? ReportFolder)
{
    public string Name => Path.GetFileNameWithoutExtension(File);
}

/// <summary>The project could not be found or read; the message (pt-BR, a whole sentence) is for the user.</summary>
public sealed class ProjectFileException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>Finds the model and the report of a PBIP project and reads the text of the model. Read-only.</summary>
public static class ProjectFiles
{
    private const string ModelExtension = ".SemanticModel";
    private const string ReportExtension = ".Report";

    /// <param name="input">The .pbip, the folder it is in, or the folder of the model or of the report.</param>
    /// <exception cref="ProjectFileException"/>
    public static ProjectLocation Locate(string input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        try
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
            if (Directory.Exists(path)) return InFolder(path);
            if (!File.Exists(path)) throw new ProjectFileException($"{Path.GetFileName(path)} não existe. Confira o caminho.");
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".pbip" => OfProject(path),
                ".pbir" => OfReport(Path.GetDirectoryName(path)!),
                ".pbix" or ".pbit" => throw new ProjectFileException(
                    $"{Path.GetFileName(path)}: só o Power BI Desktop abre o modelo de dentro de um .pbix ou .pbit. "
                    + "Salve como projeto (Arquivo > Salvar como > .pbip) ou use o botão PbiQuality no Power BI Desktop."),
                _ => throw new ProjectFileException($"{Path.GetFileName(path)} não é um projeto do Power BI. Indique o arquivo .pbip ou a pasta dele."),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ProjectFileException($"\"{input}\" não é um caminho válido.", ex);
        }
        catch (Exception ex) when (ex is not ProjectFileException && ReportService.Explain(ex) is { } why)
        {
            throw new ProjectFileException($"Não foi possível abrir o projeto: {why}", ex);
        }
    }

    /// <summary>
    /// Whether a project was saved with changes of the Power Query editor that were not applied: Power BI then drops the changes that
    /// others make to its queries. False for a .pbix or an unknown file, which do not tell (the user is warned); null for a project that could
    /// not be looked at.
    /// </summary>
    public static bool? HasPendingQueries(string? file)
    {
        if (Path.GetExtension(file)?.Equals(".pbip", StringComparison.OrdinalIgnoreCase) != true) return false;
        try { return File.Exists(Path.Combine(Locate(file!).ModelFolder, ".pbi", "unappliedChanges.json")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>The files of the model, each with its path relative to the "definition" folder; or the single "model.bim" of the older format.</summary>
    /// <exception cref="ProjectFileException"/>
    public static (IReadOnlyList<(string Path, string Text)> Tmdl, string? Bim) ReadModel(ProjectLocation project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        try
        {
            var definition = Path.Combine(project.ModelFolder, "definition");
            var tmdl = Directory.Exists(definition) ? Directory.GetFiles(definition, "*.tmdl", SearchOption.AllDirectories) : [];
            if (tmdl.Length > 0)
            {
                return (tmdl.Order(StringComparer.OrdinalIgnoreCase).Select(f =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return (Path.GetRelativePath(definition, f), File.ReadAllText(f));
                }).ToList(), null);
            }
            var bim = Path.Combine(project.ModelFolder, "model.bim");
            if (File.Exists(bim)) return ([], File.ReadAllText(bim));
        }
        catch (Exception ex) when (ReportService.Explain(ex) is { } why)
        {
            throw new ProjectFileException($"Não foi possível ler o modelo do projeto: {why}", ex);
        }
        throw new ProjectFileException($"A pasta {Path.GetFileName(project.ModelFolder)} não tem um modelo: faltam os arquivos .tmdl da pasta definition ou o model.bim.");
    }

    /// <summary>
    /// Whether the project is in a git repository, seen only by its folders: git is not started. Looks for ".git", which is a file in a worktree or in a
    /// submodule, in the folders of the project and above them, and also where a link leads.
    /// </summary>
    /// <param name="file">What <see cref="Locate"/> accepts. When its folders are not found, only where it is counts.</param>
    public static bool IsInsideGit(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        var full = Path.GetFullPath(file);
        var folders = new Stack<string>([full]);
        try
        {
            var project = Locate(full);
            folders.Push(project.ModelFolder);
            if (project.ReportFolder is { } report) folders.Push(report);
        }
        catch (ProjectFileException) { /* a .pbix, or a project that is not whole */ }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (folders.TryPop(out var folder))
        {
            for (var current = Path.GetFullPath(folder); current is not null && seen.Add(current); current = Path.GetDirectoryName(current))
            {
                if (Path.Exists(Path.Combine(current, ".git"))) return true;
                if (TargetOf(current) is { } target) folders.Push(target);
            }
        }
        return false;
    }

    private static string? TargetOf(string folder)
    {
        try { return Directory.ResolveLinkTarget(folder, returnFinalTarget: true)?.FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static ProjectLocation InFolder(string folder)
    {
        if (folder.EndsWith(ReportExtension, StringComparison.OrdinalIgnoreCase)) return OfReport(folder);
        if (folder.EndsWith(ModelExtension, StringComparison.OrdinalIgnoreCase)) return new ProjectLocation(folder, folder, null);

        if (OnlyOne(Directory.GetFiles(folder, "*.pbip"), folder, "arquivo .pbip") is { } project) return OfProject(project);
        // A project in git may have no .pbip.
        if (OnlyOne(Directory.GetDirectories(folder, "*" + ReportExtension), folder, "relatório") is { } report) return OfReport(report);
        if (OnlyOne(Directory.GetDirectories(folder, "*" + ModelExtension), folder, "modelo") is { } model) return new ProjectLocation(model, model, null);
        throw new ProjectFileException($"A pasta {Path.GetFileName(folder)} não tem um projeto do Power BI (.pbip). Indique o arquivo .pbip ou a pasta em que ele está.");
    }

    private static string? OnlyOne(string[] found, string folder, string what) => found.Length <= 1 ? found.FirstOrDefault()
        : throw new ProjectFileException($"A pasta {Path.GetFileName(folder)} tem mais de um {what}: "
            + $"{string.Join(", ", found.Select(Path.GetFileName).Order(StringComparer.CurrentCultureIgnoreCase))}. Indique qual deles ler.");

    private static ProjectLocation OfProject(string pbip)
    {
        if (ReportService.ReportFolder(pbip) is { } report) return new ProjectLocation(pbip, ModelOf(report), report);
        var sibling = Path.ChangeExtension(pbip, null) + ModelExtension;
        return Directory.Exists(sibling) ? new ProjectLocation(pbip, sibling, null)
            : throw new ProjectFileException($"Não encontramos as pastas do projeto {Path.GetFileName(pbip)}. Elas ficam ao lado dele, com os nomes terminados em .Report e .SemanticModel.");
    }

    private static ProjectLocation OfReport(string report)
    {
        var pbip = Path.ChangeExtension(report, ".pbip");
        return new ProjectLocation(File.Exists(pbip) ? pbip : report, ModelOf(report), report);
    }

    private static string ModelOf(string report)
    {
        var name = Path.GetFileName(report);
        var (folder, isPublished) = ReportService.ModelOf(report);
        if (isPublished)
            throw new ProjectFileException($"O relatório {name} usa um modelo publicado, que não está nos arquivos do projeto. Indique o projeto que tem o modelo.");
        // Without a reference that can be read, the model with the same name is the one Power BI Desktop saves.
        folder ??= Path.ChangeExtension(report, ModelExtension);
        return Directory.Exists(folder) ? folder
            : throw new ProjectFileException($"Não encontramos a pasta {Path.GetFileName(folder)}, o modelo que o relatório {name} usa.");
    }
}
