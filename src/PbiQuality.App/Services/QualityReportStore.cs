using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace PbiQuality.App.Services;

/// <param name="folder">Defaults to %LOCALAPPDATA%\PbiQuality\reports.</param>
/// <param name="start">Starts a process; replaced in tests so no browser or Explorer window opens.</param>
public sealed class QualityReportStore(string? folder = null, Action<ProcessStartInfo>? start = null) : IQualityReportStore
{
    private readonly Action<ProcessStartInfo> _start = start ?? (info => Process.Start(info)?.Dispose());

    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "reports");

    public Task<string> SaveAsync(string html, string fileName, DateTime at) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(fileName);
        Directory.CreateDirectory(Folder);
        var baseName = $"{JsonFiles.SafeFileName(fileName)}_{at:yyyy-MM-dd_HHmm}";
        var path = Path.Combine(Folder, baseName + ".html");
        for (var i = 2; File.Exists(path) || Directory.Exists(path); i++) path = Path.Combine(Folder, $"{baseName}_{i}.html");

        JsonFiles.WriteAllTextDurably(path, html);
        return path;
    });

    public bool Open(string path)
    {
        // A missing file must not read as "no program for .html files".
        if (!File.Exists(path)) throw new FileNotFoundException("O relatório não foi encontrado.", path);
        try
        {
            _start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception)
        {
            return false; // no program associated with .html files
        }
    }

    public void OpenFolder(string? selectFile = null)
    {
        Directory.CreateDirectory(Folder);
        var args = selectFile is not null && File.Exists(selectFile) ? $"/select,\"{selectFile}\"" : $"\"{Folder}\"";
        _start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }
}
