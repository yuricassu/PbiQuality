using PbiQuality.Analysis.Report;

namespace PbiQuality.Html;

/// <param name="InlineAssets">False replaces the embedded CSS and JS with a marker (golden tests do not break on style changes).</param>
public sealed record HtmlReportOptions(bool InlineAssets = true);

/// <summary>
/// Writes the quality report as one self-contained HTML file (no network, no external resources).
/// Pure: no file or clock access; the same report gives the same text, with "\n" line endings.
/// </summary>
public static class HtmlReportWriter
{
    public static string Write(QualityReport report, HtmlReportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        return string.Empty; // Fase 5, T2.
    }
}
