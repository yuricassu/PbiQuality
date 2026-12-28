using System.IO;
using System.Text.Json;
using PbiQuality.Core;
using PbiQuality.ReportLayout;

namespace PbiQuality.Files;

/// <param name="Path">What to read: the file, or the ".Report" folder when the path was of a project. The same report always gives the same one.</param>
/// <param name="Problem">Why this report is not of the open model (pt-BR, lower case), when that is certain; null otherwise.</param>
public sealed record ReportTarget(string Path, string? Problem = null);

/// <summary>Finds and reads the report files (.pbix or PBIP) that use the open model. Read-only.</summary>
public interface IReportService
{
    /// <summary>Path of the report opened in Power BI Desktop, when it can be known and still exists.</summary>
    string? Locate(PowerBiInstance instance);

    /// <param name="own">The report of the open file, to tell whether the other one uses the same model; null when unknown.</param>
    Task<ReportTarget> ResolveAsync(string path, string? own);

    Task<ReportUsage> ReadAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>A report could not be read; the message (pt-BR, without the full path) is for the user.</summary>
/// <param name="isMissing">It is not there any more.</param>
public sealed class ReportFileException(string message, bool isMissing = false, Exception? inner = null) : IOException(message, inner)
{
    public bool IsMissing { get; } = isMissing;
}

public sealed class ReportService : IReportService
{
    public string? Locate(PowerBiInstance instance) =>
        instance.FilePath is { } path && (File.Exists(path) || Directory.Exists(path)) ? path : null;

    public Task<ReportUsage> ReadAsync(string path, CancellationToken cancellationToken = default) => ReadAsync(path, null, cancellationToken);

    /// <param name="print">Asks for <see cref="ReportUsage.Snapshot"/> too.</param>
    public Task<ReportUsage> ReadAsync(string path, Fingerprint? print, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try { return Read(path, print, cancellationToken); }
            catch (Exception ex) when (ex is not ReportFileException && Explain(ex) is { } message)
            {
                throw new ReportFileException(message, ex is FileNotFoundException or DirectoryNotFoundException, ex);
            }
        }, cancellationToken);

    /// <summary>The messages of Windows and .NET are in English and carry the full path; null for what is not a known failure.</summary>
    internal static string? Explain(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => "o arquivo não está mais neste lugar.",
        InvalidDataException => "o arquivo está danificado ou não é um relatório do Power BI.",
        UnauthorizedAccessException => "o Windows não deu permissão para abrir o arquivo.",
        IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) } => "outro programa está usando o arquivo. Feche-o e tente de novo.",
        IOException => "o Windows não conseguiu abrir o arquivo. Se ele está na rede ou na nuvem, confira a conexão.",
        _ => null,
    };

    public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.Run(() =>
    {
        if (ProjectFolder(path) is not { } folder) return new ReportTarget(path);
        var model = ModelOf(folder).Folder;
        var ownModel = own is not null && ProjectFolder(own) is { } ownFolder ? ModelOf(ownFolder).Folder : null;
        return model is null || ownModel is null || model.Equals(ownModel, StringComparison.OrdinalIgnoreCase) ? new ReportTarget(folder)
            : new ReportTarget(folder, $"ele usa outro modelo ({Path.GetFileName(model)}), não o que está aberto.");
    });

    private static string? ProjectFolder(string path) =>
        ReportFolder(path) is { } folder ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) : null;

    /// <summary>The model a project report points to (<c>definition.pbir</c>, <c>datasetReference</c>): the folder of <c>byPath.path</c>, or a
    /// published one (<c>byConnection</c>). Neither when it cannot be read.</summary>
    internal static (string? Folder, bool IsPublished) ModelOf(string reportFolder)
    {
        try
        {
            var file = Path.Combine(reportFolder, "definition.pbir");
            if (!File.Exists(file)) return default;
            using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("datasetReference", out var reference) || reference.ValueKind != JsonValueKind.Object) return default;
            if (reference.TryGetProperty("byPath", out var byPath) && byPath.ValueKind == JsonValueKind.Object
                && byPath.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(p.GetString()) && Resolve(p.GetString()!, reportFolder) is { } model)
                return (Path.TrimEndingDirectorySeparator(model), false);
            return (null, reference.TryGetProperty("byConnection", out var published) && published.ValueKind == JsonValueKind.Object);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    private static ReportUsage Read(string path, Fingerprint? print, CancellationToken cancellationToken)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            throw new ReportFileException($"o arquivo {Path.GetFileName(path)} não está mais neste lugar.", isMissing: true);

        // .pbit (template) has the same zip layout as .pbix.
        if (File.Exists(path) && (path.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".pbit", StringComparison.OrdinalIgnoreCase)))
        {
            // Power BI Desktop keeps the file open: share read and write.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReportReader.ReadPbix(stream, path, File.GetLastWriteTime(path), cancellationToken, print);
        }

        if (File.Exists(path) && !path.EndsWith(".pbip", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".pbir", StringComparison.OrdinalIgnoreCase))
            throw new ReportFileException("Este tipo de arquivo não é um relatório do Power BI. Escolha um .pbix, .pbit, .pbip ou .pbir.");

        var folder = ReportFolder(path)
            ?? throw new ReportFileException("Não encontramos a pasta .Report do projeto. Escolha o arquivo .pbix ou .pbip.", isMissing: true);

        var files = Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories)
            .Select(f => (Relative: Path.GetRelativePath(folder, f), Info: new FileInfo(f)))
            .Where(f => !IsLocalState(f.Relative))
            .ToList();
        var savedAt = files.Count == 0 ? Directory.GetLastWriteTime(folder) : files.Max(f => f.Info.LastWriteTime);
        var contents = files.Select(f =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (f.Relative, File.ReadAllText(f.Info.FullName));
        });
        return ReportReader.ReadPbipFolder(contents, folder, savedAt, print);
    }

    /// <summary>
    /// The report folder of a project: the one a .pbip names in <c>artifacts[].report.path</c>, else the
    /// "&lt;Name&gt;.Report" folder next to it; the one a definition.pbir is in (a project in git may have no .pbip); a .Report folder itself; or a folder that contains one.
    /// </summary>
    internal static string? ReportFolder(string path)
    {
        if (File.Exists(path) && path.EndsWith(".pbip", StringComparison.OrdinalIgnoreCase))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if (DeclaredReportPath(path) is { } declared && Resolve(declared, dir) is { } full && Directory.Exists(full))
                return full;
            var sibling = Path.ChangeExtension(path, null) + ".Report";
            return Directory.Exists(sibling) ? sibling : null;
        }

        if (File.Exists(path) && path.EndsWith(".pbir", StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(Path.GetFullPath(path));

        if (!Directory.Exists(path)) return null;
        if (path.TrimEnd('\\', '/').EndsWith(".Report", StringComparison.OrdinalIgnoreCase)) return path;
        return Directory.EnumerateDirectories(path, "*.Report").FirstOrDefault();
    }

    /// <summary>A declared path, relative to the .pbip folder (also "\x" without a drive); null when it is not a valid path.</summary>
    private static string? Resolve(string declared, string baseFolder)
    {
        try { return Path.GetFullPath(declared, baseFolder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>The first <c>artifacts[].report.path</c> of a .pbip file, or null when it is missing or unreadable.</summary>
    internal static string? DeclaredReportPath(string pbipFile)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(pbipFile), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (!doc.RootElement.TryGetProperty("artifacts", out var artifacts) || artifacts.ValueKind != JsonValueKind.Array) return null;
            foreach (var artifact in artifacts.EnumerateArray())
            {
                if (artifact.ValueKind == JsonValueKind.Object
                    && artifact.TryGetProperty("report", out var report) && report.ValueKind == JsonValueKind.Object
                    && report.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(p.GetString()))
                    return p.GetString();
            }
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Files Power BI Desktop rewrites just by opening the project (".pbi" folder: local settings, cache): they are not
    /// part of the report and would make "salvo em" show when the project was opened, not saved.
    /// </summary>
    internal static bool IsLocalState(string relativePath) =>
        relativePath.Split('\\', '/').Any(part => part.Equals(".pbi", StringComparison.OrdinalIgnoreCase));
}
