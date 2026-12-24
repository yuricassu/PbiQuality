using System.Text;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

/// <summary>
/// DAX011: measures with the same formula, one finding per group. It compares the whole measure, never a part of it: the
/// rule about repeated parts (DAX006) was dropped for its false positives.
/// </summary>
public sealed class DuplicateMeasures : Rule
{
    private const int MaxDetail = 100;

    public override RuleInfo Info { get; } = new(
        "DAX011", Categories.Dax, Severity.Info,
        "grupo de medidas com o mesmo DAX", "grupos de medidas com o mesmo DAX",
        "Nenhuma medida repete a fórmula de outra",
        "Quando a regra de negócio muda, é preciso lembrar de mudar todas as cópias. Se uma ficar para trás, dois visuais mostram números diferentes para a mesma coisa.",
        "Mantenha a fórmula numa medida só e faça as outras apontarem para ela. Ou troque nos visuais e exclua as cópias, no Power BI Desktop, depois de conferir onde cada uma aparece.",
        "Receita = [Total Vendas]",
        Kind: FindingKind.Improvement, Population: RulePopulation.ComparableMeasures);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        var groups = Comparable(ctx).GroupBy(m => KeyOf(ctx, m), StringComparer.Ordinal).Where(g => g.Count() > 1);
        foreach (var group in groups)
        {
            var measures = group.OrderBy(m => m.Table, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var dax = ctx.Dax(measures[0].Expression);
            yield return Hit(Measure(measures[0]), OneLine(dax)) with
            {
                Members = measures.Select(m => $"[{m.Name}]").ToList(),
                Dax = DaxFormatter.Format(measures[0].Expression).Text,
            };
        }
    }

    /// <summary>
    /// The measures worth comparing. Left out: one that only points to another (that is the fix), a constant, one with an
    /// error, and one with a column written without its table, whose meaning may depend on where the measure is.
    /// </summary>
    internal static IEnumerable<MeasureSnapshot> Comparable(RuleContext ctx) => ctx.Measures.Where(m =>
    {
        if (m.ErrorMessage is not null) return false;
        var dax = ctx.Dax(m.Expression);
        if (dax.IsEmpty || !dax.IsWellFormed || IsOnlyAnotherMeasure(ctx, dax)) return false;
        return (AmbiguousReference.HasReferences(ctx, dax) || dax.References.Any(ctx.Index.IsTable)) && !AmbiguousReference.HasColumnWithoutTable(ctx, dax);
    });

    private static bool IsOnlyAnotherMeasure(RuleContext ctx, DaxExpression dax) =>
        (dax.Tokens.Count == 1 || (dax.Tokens.Count == 2 && dax.Tokens[0].Kind is DaxTokenKind.Identifier or DaxTokenKind.QuotedName)) && dax.Tokens[^1].Kind == DaxTokenKind.BracketName && ctx.Index.FindMeasure(dax.Tokens[^1].Value) is not null;

    /// <summary>The formula and everything else that makes two measures show different things.</summary>
    internal static string KeyOf(RuleContext ctx, MeasureSnapshot m)
    {
        var key = new StringBuilder();
        foreach (var dax in new[] { m.Expression, m.FormatStringExpression, m.DetailRowsExpression, m.KpiTargetExpression, m.KpiStatusExpression, m.KpiTrendExpression })
        {
            AppendCode(key, ctx.Dax(dax).Tokens);
            key.Append('\u0002');
        }
        return key.Append(m.FormatString).ToString();
    }

    /// <summary>Names mean the same in any case, and a table with or without quotes; a text is compared as it is.</summary>
    private static void AppendCode(StringBuilder key, IReadOnlyList<DaxToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var isTable = t.Kind == DaxTokenKind.QuotedName
                || (t.Kind == DaxTokenKind.Identifier && i + 1 < tokens.Count && tokens[i + 1].Kind == DaxTokenKind.BracketName);
            key.Append(isTable ? $"'{t.Value.ToUpperInvariant()}'"
                : t.Kind is DaxTokenKind.Identifier or DaxTokenKind.BracketName ? t.Text.ToUpperInvariant() : t.Text).Append('\u0001');
        }
    }

    /// <summary>"SUM ( vendas[valor] )", without comments and cut when long.</summary>
    private static string OneLine(DaxExpression dax)
    {
        var text = new StringBuilder();
        foreach (var t in dax.Tokens)
        {
            if (text.Length > 0 && t.Text != "," && !(t.Kind == DaxTokenKind.BracketName && EndsWithName(text))) text.Append(' ');
            text.Append(t.Text.ReplaceLineEndings(" "));
            if (text.Length > MaxDetail) return $"{text.ToString(0, MaxDetail).TrimEnd()}…";
        }
        return text.ToString();

        static bool EndsWithName(StringBuilder s) => char.IsLetterOrDigit(s[^1]) || s[^1] is '_' or '\'';
    }
}
