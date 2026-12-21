using System.Globalization;
using PbiQuality.Analysis.Rules;

namespace PbiQuality.Analysis.Overview;

/// <summary>How many objects of one type have a useful description. <paramref name="Ignored"/> ones have none, and the user accepted it.</summary>
public sealed record CoveragePart(string RuleId, string Singular, string Plural, int Described, int Total, int Ignored)
{
    public int Pending => Total - Described - Ignored;
}

/// <summary>
/// "Com descrição: 7 de 8 medidas · 0 de 4 tabelas · 0 de 9 colunas". Made of the same run the rules page and the score use,
/// so the numbers always match. An ignored finding is not a description: it is shown apart.
/// </summary>
public sealed class MetadataCoverage
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly (string RuleId, string Singular, string Plural)[] Counted =
    [
        ("DOC001", "medida", "medidas"),
        ("DOC005", "tabela", "tabelas"),
        ("DOC006", "coluna", "colunas"),
    ];

    /// <summary>Rules whose findings are missing descriptions.</summary>
    public static bool IsCounted(string ruleId) => Counted.Any(c => c.RuleId == ruleId);

    private MetadataCoverage(IReadOnlyList<CoveragePart> parts) => Parts = parts;

    /// <summary>Only the types with something to describe, and whose rule ran.</summary>
    public IReadOnlyList<CoveragePart> Parts { get; }

    public int Ignored => Parts.Sum(p => p.Ignored);

    /// <summary>Something still waits for a description.</summary>
    public bool HasPending => Parts.Any(p => p.Pending > 0);

    public string Text
    {
        get
        {
            var text = "Com descrição: " + string.Join(" · ", Parts.Select(p => $"{N(p.Described)} de {N(p.Total)} {(p.Total == 1 ? p.Singular : p.Plural)}"));
            return Ignored == 0 ? text : $"{text} ({(Ignored == 1 ? "1 sem descrição foi ignorada" : $"{N(Ignored)} sem descrição foram ignoradas")})";
        }
    }

    /// <summary>Null when there is nothing to describe or none of the rules ran.</summary>
    public static MetadataCoverage? From(RuleRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var ran = run.Evaluated.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var parts = new List<CoveragePart>();
        foreach (var (id, singular, plural) in Counted.Where(c => ran.Contains(c.RuleId)))
        {
            if (run.Populations?.GetValueOrDefault(id) is not (> 0 and var total)) continue; // never "0 de 0"
            var ignored = run.Ignored.Count(i => i.Finding.RuleId == id);
            var missing = run.Findings.Count(f => f.RuleId == id);
            parts.Add(new CoveragePart(id, singular, plural, Math.Max(0, total - missing - ignored), total, ignored));
        }
        return parts.Count == 0 ? null : new MetadataCoverage(parts);
    }

    private static string N(int value) => value.ToString("N0", PtBr);
}
