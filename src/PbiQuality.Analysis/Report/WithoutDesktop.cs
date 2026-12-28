using System.Globalization;
using PbiQuality.Analysis.Rules;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Report;

/// <summary>What was not looked at because the model was read from project files. The command and the HTML say the same (pt-BR).</summary>
/// <param name="Short">For one line: "erros nas medidas", "4 colunas sem tipo".</param>
/// <param name="Details">One sentence each, with the rules that did not run or ran in part.</param>
public sealed record WithoutDesktop(IReadOnlyList<string> Short, IReadOnlyList<string> Details)
{
    public const string ReadFrom = "Lido dos arquivos do projeto, sem o Power BI Desktop";
    public const string Heading = "Não avaliado sem o Power BI Desktop";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Null for a model open in the Desktop.</summary>
    public static WithoutDesktop? From(RuleRun run, ModelSnapshot model)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(model);
        if (model.Source != ModelSource.ProjectFiles) return null;

        var brief = new List<string>();
        var details = new List<string>();
        foreach (var (rule, reason) in run.NotEvaluated)
        {
            if (reason != NotEvaluatedReason.NeedsDesktop) continue;
            var (name, why) = rule.Id switch
            {
                "DAX008" => ("erros nas medidas", "os arquivos não dizem se uma medida dá erro"),
                "DOC002" => ("formato das medidas", "os arquivos não dizem quais medidas são de texto, que não precisam de formato"),
                "MOD011" => ("tamanho das tabelas", "os arquivos não dizem quantas linhas cada tabela tem"),
                _ => (rule.Plural, "a regra precisa do modelo aberto"),
            };
            brief.Add(name);
            details.Add($"{Capitalize(name)} ({rule.Id}): {why}.");
        }
        if (run.UntypedColumns is > 0 and var count)
        {
            var columns = count == 1 ? "1 coluna sem tipo" : $"{count.ToString("N0", PtBr)} colunas sem tipo";
            brief.Add(columns);
            details.Add($"{Capitalize(columns)} nos arquivos, em geral calculada{(count == 1 ? "" : "s")}: as regras que dependem de saber se a coluna é número ou data"
                + (run.PartlyEvaluated.Count(r => r.ReadsColumnTypes) == 0 ? "" : $" ({string.Join(", ", run.PartlyEvaluated.Where(r => r.ReadsColumnTypes).Select(r => r.Id).Order(StringComparer.Ordinal))})")
                + $" não olharam para {(count == 1 ? "ela" : "elas")}.");
        }
        return new WithoutDesktop(brief, details);
    }

    private static string Capitalize(string s) => char.ToUpperInvariant(s[0]) + s[1..];
}
