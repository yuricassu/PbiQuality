namespace PbiQuality.App.Services;

/// <summary>
/// Saves HTML quality reports in %LOCALAPPDATA%\PbiQuality\reports\&lt;file&gt;_&lt;yyyy-MM-dd_HHmm&gt;.html and opens them.
/// Reports are kept (never deleted automatically).
/// </summary>
public interface IQualityReportStore
{
    string Folder { get; }

    /// <summary>Writes the file durably; a second report in the same minute gets a "_2" suffix. Returns the full path.</summary>
    Task<string> SaveAsync(string html, string fileName, DateTime at);

    /// <summary>Opens the report in the default browser; false when Windows has no program for .html files.</summary>
    bool Open(string path);

    /// <summary>Opens the reports folder in Explorer, selecting the file when given.</summary>
    void OpenFolder(string? selectFile = null);
}
