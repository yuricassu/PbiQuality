using System.IO.Compression;
using System.Text;
using PbiQuality.Core;

namespace PbiQuality.ReportLayout;

/// <summary>
/// Reads the report definition from content the caller opened (the App does file I/O):
/// a .pbix as a stream, or the files of a PBIP ".Report" folder as text.
/// </summary>
public static class ReportReader
{
    private const string LegacyEntry = "Report/Layout";
    private const string PbirPrefix = "Report/definition/";

    /// <summary>Reads a .pbix (zip). Only the report entries are read; the data model and images are skipped.</summary>
    /// <param name="print">Asks for <see cref="ReportUsage.Snapshot"/> too.</param>
    public static ReportUsage ReadPbix(Stream pbix, string path, DateTime savedAt, CancellationToken cancellationToken = default, Fingerprint? print = null)
    {
        using var zip = new ZipArchive(pbix, ZipArchiveMode.Read, leaveOpen: true);

        var pbirEntries = zip.Entries
            .Where(e => e.FullName.StartsWith(PbirPrefix, StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (pbirEntries.Count > 0)
        {
            var files = pbirEntries.Select(e =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return (e.FullName[PbirPrefix.Length..], ReadEntry(e, Encoding.UTF8));
            }).ToList();
            return Build(PbirParser.Parse(files), path, ReportFormat.PbixPbir, savedAt, f => f.FromPbir(files, ReportFormat.PbixPbir), print);
        }

        var layout = zip.GetEntry(LegacyEntry)
            ?? throw new FormatException("O arquivo não tem o layout do relatório (Report/Layout). Pode ser um arquivo sem relatório.");
        var json = ReadEntry(layout, Encoding.Unicode);
        return Build(LegacyLayoutParser.Parse(json), path, ReportFormat.PbixLegacy, savedAt, f => f.FromLegacy(json, ReportFormat.PbixLegacy), print);
    }

    /// <summary>
    /// Reads a PBIP report folder given its files, with paths relative to the ".Report" folder
    /// (e.g. "definition/pages/x/page.json" or "report.json").
    /// </summary>
    /// <param name="print">Asks for <see cref="ReportUsage.Snapshot"/> too.</param>
    public static ReportUsage ReadPbipFolder(IEnumerable<(string RelativePath, string Json)> files, string path, DateTime savedAt, Fingerprint? print = null)
    {
        var all = files.Select(f => (Path: f.RelativePath.Replace('\\', '/'), f.Json)).ToList();
        var definition = all.Where(f => f.Path.StartsWith("definition/", StringComparison.OrdinalIgnoreCase))
            .Select(f => (f.Path["definition/".Length..], f.Json))
            .ToList();
        if (definition.Count > 0)
            return Build(PbirParser.Parse(definition), path, ReportFormat.PbipPbir, savedAt, f => f.FromPbir(definition, ReportFormat.PbipPbir), print);

        var legacy = all.FirstOrDefault(f => f.Path.Equals("report.json", StringComparison.OrdinalIgnoreCase));
        if (legacy.Json is null)
            throw new FormatException("A pasta do relatório não tem definition/ nem report.json.");
        return Build(LegacyLayoutParser.Parse(legacy.Json), path, ReportFormat.PbipLegacy, savedAt, f => f.FromLegacy(legacy.Json, ReportFormat.PbipLegacy), print);
    }

    private static string ReadEntry(ZipArchiveEntry entry, Encoding encoding)
    {
        using var reader = new StreamReader(entry.Open(), encoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static ReportUsage Build(ParsedLayout parsed, string path, ReportFormat format, DateTime savedAt, Func<SnapshotParser, ReportSnapshot> snapshot, Fingerprint? print) =>
        new(path, format, savedAt, parsed.Uses) { PageCount = parsed.PageCount, VisualCount = parsed.VisualCount, Pages = parsed.Pages, UnreadableParts = parsed.UnreadableParts, Measures = parsed.Measures, MeasuresUnreadable = parsed.MeasuresUnreadable, Snapshot = print is null ? null : snapshot(new SnapshotParser(print)) };
}
