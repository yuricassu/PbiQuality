using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Rules;

/// <summary>USO006: a page with many visuals that ask the model for data. One finding per page of each report.</summary>
public sealed class CrowdedPage : Rule
{
    /// <summary>A reference, not a rule of Power BI: the texts say so.</summary>
    public const int Limit = 15;

    public override RuleInfo Info { get; } = new(
        "USO006", Categories.Usage, Severity.Info,
        "página com visuais demais", "páginas com visuais demais",
        "Nenhuma página tem visuais demais",
        "Cada visual com campos faz pelo menos uma consulta ao abrir a página e a cada clique num filtro. Com muitos, a página demora e o leitor não sabe para onde olhar.",
        "Junte cartões num só visual, leve o detalhe para outra página ou para uma dica de ferramenta. Para medir, use o Analisador de Desempenho do Power BI Desktop.",
        Kind: FindingKind.Improvement, NeedsReport: true, Population: RulePopulation.PagesWithData,
        Reference: $"{Limit} visuais por página é uma referência, não uma regra do Power BI. Se a página precisa de mais, ignore com o motivo.");

    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        Pages(ctx).Where(p => p.Page.DataVisuals.Count > Limit).Select(p =>
            Hit(p.Target, $"{p.Page.DataVisuals.Count} visuais com campos (referência: {Limit})") with
            {
                Breakdown = p.Page.DataVisuals.GroupBy(v => v, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(g => $"{g.Key}: {g.Count()}").ToList(),
            });

    /// <summary>
    /// Pages the reader sees that ask for data. A page always goes with the name of its report, so a decision about it still
    /// holds when another report joins the list; two pages with the same name are numbered.
    /// </summary>
    internal static IEnumerable<(ObjectRef Target, PageInfo Page)> Pages(RuleContext ctx)
    {
        var seen = new HashSet<ObjectRef>();
        foreach (var report in ctx.Usage?.Reports ?? [])
        {
            var name = ReportNames.Of(report.Path);
            foreach (var page in report.Pages.Where(p => p is { IsHidden: false, IsTooltip: false, DataVisuals.Count: > 0 }))
            {
                var target = new ObjectRef(ObjectTypes.Page, name, page.Name);
                for (var i = 2; !seen.Add(new ObjectRef(ObjectTypes.Page, name.ToUpperInvariant(), target.Name.ToUpperInvariant())); i++)
                    target = target with { Name = $"{page.Name} ({i})" };
                yield return (target, page);
            }
        }
    }
}
