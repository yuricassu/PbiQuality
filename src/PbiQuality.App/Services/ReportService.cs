using System.IO;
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
            .Select(f => new FileInfo(f))
            .ToList();
        var savedAt = files.Count == 0 ? Directory.GetLastWriteTime(folder) : files.Max(f => f.LastWriteTime);
        var contents = files.Select(f => (Path.GetRelativePath(folder, f.FullName), File.ReadAllText(f.FullName)));
        return ReportReader.ReadPbipFolder(contents, folder, savedAt);
    }

    /// <summary>The "&lt;Name&gt;.Report" folder for a .pbip file, a .Report folder, or a folder that contains one.</summary>
    private static string? ReportFolder(string path)
    {
        if (File.Exists(path) && path.EndsWith(".pbip", StringComparison.OrdinalIgnoreCase))
        {
            var sibling = Path.ChangeExtension(path, null) + ".Report";
            return Directory.Exists(sibling) ? sibling : null;
        }

        if (!Directory.Exists(path)) return null;
        if (path.TrimEnd('\\', '/').EndsWith(".Report", StringComparison.OrdinalIgnoreCase)) return path;
        return Directory.EnumerateDirectories(path, "*.Report").FirstOrDefault();
    }
}
