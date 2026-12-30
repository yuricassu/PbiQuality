using PbiQuality.Analysis.Usage;
using PbiQuality.ReportLayout;

namespace PbiQuality.Assist;

/// <summary>
/// The names of the reports as they may leave the computer. <see cref="UsageAnalysis.NameOf"/> tells two equal files apart by the folder of each one, which is a
/// piece of the path: here they are numbered.
/// </summary>
internal sealed class ReportLabels
{
    private readonly Dictionary<string, string> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _byName = new(StringComparer.Ordinal);

    public ReportLabels(UsageAnalysis? usage)
    {
        if (usage is null) return;
        var paths = usage.Reports.Select(r => r.Path).Concat(usage.Failed.Select(f => f.Path)).Distinct(StringComparer.Ordinal);
        foreach (var same in paths.GroupBy(ReportNames.Of, StringComparer.OrdinalIgnoreCase))
        {
            var number = 0;
            foreach (var path in same)
            {
                var label = same.Skip(1).Any() ? $"{same.Key} #{++number}" : same.Key;
                _byPath[path] = label;
                _byName[usage.NameOf(path)] = label;
            }
        }
    }

    public string Of(string path) => _byPath.GetValueOrDefault(path) ?? ReportNames.Of(path);

    /// <summary>"Home", or "Diretoria.pbix: Home" when several reports are read together; null for what is on no page.</summary>
    public string? PageOf(UsageLocation location) => location.Page is null ? null
        : location.Report is null ? location.Page
        : $"{_byName.GetValueOrDefault(location.Report) ?? "Outro relatório"}: {location.Page}";
}
