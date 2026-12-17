using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;

namespace PbiQuality.Tests.Html;

/// <summary>Quality reports built by hand for the HTML writer tests (the writer never sees a model).</summary>
internal static class HtmlFixtures
{
    public static readonly ReportMetadata Meta = new("Vendas", new DateTime(2026, 12, 16, 14, 30, 0), "0.1.0");

    public static readonly ModelOverview Overview = new() { Tables = 4, Columns = 37, Measures = 12, Relationships = 3 };

    public static readonly LayoutSummary Layout = new(@"C:\Relatórios\Vendas.pbix", "PbixLegacy", new DateTime(2026, 12, 1, 9, 5, 0), 3, 42, 120, 0, 0);

    public static RuleInfo Rule(
        string id, string category, Severity severity, FindingKind kind = FindingKind.Problem,
        string why = "Porque sim.", string fix = "Corrija.", string? example = null) =>
        new(id, category, severity, "medida sem formato", "medidas sem formato", "Todas as medidas têm formato", why, fix, example, kind);

    public static Finding Finding(RuleInfo rule, string type, string? table, string name, string detail = "detalhe") =>
        new(rule.Id, rule.Category, rule.Kind, rule.Severity, rule.Singular, detail, new ObjectRef(type, table, name), rule.Fix);

    public static RuleSummary Summary(RuleInfo rule, int n, string table = "Vendas") =>
        new(rule, Enumerable.Range(1, n).Select(i => Finding(rule, ObjectTypes.Measure, table, $"Medida {i}")).ToList());

    public static CategoryScore Category(string code, int? score, CategoryStatus status = CategoryStatus.Evaluated, params RuleDeduction[] deductions) =>
        new(code, ScoreRules.Weights.Single(w => w.Category == code).Weight, score, score is { } s ? ScoreRules.BandOf(s) : null, status, deductions);

    public static QualityScore Score(int? overall, bool capped = false, IReadOnlyList<CategoryScore>? categories = null, IReadOnlyList<RuleDeduction>? reasons = null)
    {
        var cats = categories ??
        [
            Category(Categories.Usage, null, CategoryStatus.NotEvaluated),
            Category(Categories.Dax, 90),
            Category(Categories.Model, 80),
            Category(Categories.Documentation, 80),
        ];
        var why = reasons ?? cats.SelectMany(c => c.Deductions).OrderByDescending(d => d.Points).ToList();
        return new QualityScore(overall, overall is { } o ? ScoreRules.BandOf(o) : null, capped, cats, why);
    }

    /// <summary>A typical report: one critical and one warning problem, one improvement, good points, no layout.</summary>
    public static QualityReport Typical(LayoutSummary? layout = null, int measuresToFormat = 0, IReadOnlyList<RuleFailure>? failures = null)
    {
        var dax = Rule("DAX001", Categories.Dax, Severity.Error, fix: "Corrija a expressão.", example: "Total = SUM ( Vendas[Valor] )");
        var doc = Rule("DOC001", Categories.Documentation, Severity.Warning);
        var imp = Rule("DAX010", Categories.Dax, Severity.Info, FindingKind.Improvement);
        var deductions = new[]
        {
            new RuleDeduction("DAX001", Categories.Dax, Severity.Error, "1 medida com erro", 1, 10, false),
            new RuleDeduction("DOC001", Categories.Documentation, Severity.Warning, "7 medidas sem formato", 7, 20, true),
        };
        var score = Score(74, capped: true, categories:
        [
            Category(Categories.Usage, layout is null ? null : 100, layout is null ? CategoryStatus.NotEvaluated : CategoryStatus.Evaluated),
            Category(Categories.Dax, 90, CategoryStatus.Evaluated, deductions[0]),
            Category(Categories.Model, 100),
            Category(Categories.Documentation, 80, CategoryStatus.Evaluated, deductions[1]),
        ]);
        return new QualityReport(
            Meta, Overview, layout, score,
            [Summary(dax, 1), Summary(doc, 7, "Clientes")],
            [Summary(imp, 2)],
            ["Todas as colunas têm tipo", "Nenhum relacionamento ambíguo"],
            failures ?? [],
            23, 25, measuresToFormat);
    }

    /// <summary>Names, DAX and texts that would break the page or run script if they were not escaped.</summary>
    public static QualityReport Hostile()
    {
        const string evil = "<script>alert(1)</script>";
        var rule = Rule("DAX001", Categories.Dax, Severity.Error,
            why: "Texto com <b>negrito</b> & \"aspas\" e 'apóstrofo' <!-- comentário -->",
            fix: "Feche </style> e </script> aqui",
            example: "Medida = \"</script><script>alert(2)</script>\"\r\n    & \"<!--\"");
        var findings = new List<Finding>
        {
            Finding(rule, ObjectTypes.Measure, "Vendas\"&'<!--", evil, "detalhe </script> <img src=x onerror=alert(3)>"),
            Finding(rule, ObjectTypes.Column, evil, "Coluna \"x\" & 'y'"),
        };
        var deduction = new RuleDeduction("DAX001", Categories.Dax, Severity.Error, "2 " + evil, 2, 20, false);
        var score = Score(60, capped: false, categories:
        [
            Category(Categories.Usage, null, CategoryStatus.NotEvaluated),
            Category(Categories.Dax, 80, CategoryStatus.Evaluated, deduction),
            Category(Categories.Model, 100),
            Category(Categories.Documentation, 100),
        ]);
        return new QualityReport(
            Meta with { FileName = "Relatório <b>&</b> \"x\"", ToolVersion = "1.0<script>" },
            Overview, Layout with { Path = @"C:\<script>\a&b.pbix", Format = "<i>x</i>" }, score,
            [new RuleSummary(rule, findings)], [],
            [evil],
            [new RuleFailure("MOD001", "Falhou com <script>alert(4)</script>")],
            23, 25, 2);
    }
}
