using System.IO;
using System.Text.Json;
using PbiQuality.Core;
using PbiQuality.ReportLayout;

namespace PbiQuality.App.Services;

/// <summary>Finds and reads the report file (.pbix or PBIP) that belongs to the open model. Read-only.</summary>
public interface IReportService
{
    /// <summary>Path of the report opened in Power BI Desktop, when it can be known and still exists.</summary>
    string? Locate(PowerBiInstance instance);

    Task<ReportUsage> ReadAsync(string path, CancellationToken cancellationToken = default);
}

public sealed class ReportService : IReportService
{
    public string? Locate(PowerBiInstance instance) =>
        instance.FilePath is { } path && (File.Exists(path) || Directory.Exists(path)) ? path : null;

    public Task<ReportUsage> ReadAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => Read(path), cancellationToken);

    private static ReportUsage Read(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            throw new FileNotFoundException($"o arquivo {Path.GetFileName(path)} não está mais neste lugar. Escolha o relatório de novo.", path);

        // .pbit (template) has the same zip layout as .pbix.
        if (File.Exists(path) && (path.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".pbit", StringComparison.OrdinalIgnoreCase)))
        {
            // Power BI Desktop keeps the file open: share read and write.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReportReader.ReadPbix(stream, path, File.GetLastWriteTime(path));
        }

        if (File.Exists(path) && !path.EndsWith(".pbip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Este tipo de arquivo não é um relatório do Power BI. Escolha um .pbix, .pbit ou .pbip.");

        var folder = ReportFolder(path)
            ?? throw new FileNotFoundException("Não encontramos a pasta .Report do projeto. Escolha o arquivo .pbix ou .pbip.", path);

        var files = Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories)
            .Select(f => (Relative: Path.GetRelativePath(folder, f), Info: new FileInfo(f)))
            .Where(f => !IsLocalState(f.Relative))
            .ToList();
        var savedAt = files.Count == 0 ? Directory.GetLastWriteTime(folder) : files.Max(f => f.Info.LastWriteTime);
        var contents = files.Select(f => (f.Relative, File.ReadAllText(f.Info.FullName)));
        return ReportReader.ReadPbipFolder(contents, folder, savedAt);
    }

    /// <summary>
    /// The report folder of a project: the one a .pbip names in <c>artifacts[].report.path</c>, else the
    /// "&lt;Name&gt;.Report" folder next to it; a .Report folder itself; or a folder that contains one.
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
