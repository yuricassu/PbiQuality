using System.Globalization;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;

namespace PbiQuality.Html;

/// <param name="InlineAssets">False replaces the embedded CSS and JS with a marker (golden tests do not break on style changes).</param>
public sealed record HtmlReportOptions(bool InlineAssets = true);

/// <summary>
/// Writes the quality report as one self-contained HTML file (no network, no external resources).
/// Pure: no file or clock access; the same report gives the same text, with "\n" line endings.
/// </summary>
public static class HtmlReportWriter
{
    internal const string CssMarker = "/* report.css */";
    internal const string JsMarker = "/* report.js */";

    /// <summary>"Por que esta nota" shows this many reasons; the rest go into a collapsed list.</summary>
    internal const int VisibleReasons = 8;

    private const double RingRadius = 52;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Write(QualityReport report, HtmlReportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        options ??= new HtmlReportOptions();

        var jsText = options.InlineAssets ? Assets.Js : JsMarker;
        var css = options.InlineAssets ? Assets.CssHtml : Html.Markup(CssMarker);
        var js = options.InlineAssets ? Assets.JsHtml : Html.Markup(JsMarker);
        var findingCount = report.Problems.Sum(s => s.Count) + report.Improvements.Sum(s => s.Count);
        var h = new HtmlBuilder(32 * 1024 + findingCount * 600);
        var title = $"Relatório de qualidade – {FileName(report.Meta)}";

        h.Append(Html.Markup("<!DOCTYPE html>")).Line();
        h.Open("html", new Attr("lang", "pt-BR"), new Attr("class", "no-js")).Line();
        h.Open("head").Line();
        h.Open("meta", new Attr("charset", "utf-8")).Line();
        h.Open("meta", new Attr("http-equiv", "Content-Security-Policy"), new Attr("content", ContentSecurityPolicy(jsText))).Line();
        h.Open("meta", new Attr("name", "viewport"), new Attr("content", "width=device-width, initial-scale=1")).Line();
        h.Open("meta", new Attr("name", "generator"), new Attr("content", $"PbiQuality {Version(report.Meta)}")).Line();
        h.Element("title", title).Line();
        h.Open("style").Line().Append(css).Line().Close("style").Line();
        h.Close("head").Line();
        h.Open("body").Line();
        h.Element("a", "Pular para o detalhe", new Attr("class", "skip"), new Attr("href", "#detalhe")).Line();

        WriteHeader(h, report, title);
        h.Open("main").Line();
        WriteScore(h, report);
        WriteSummary(h, report);
        WriteProblems(h, report.Problems, report.Ignored.Count > 0);
        WriteRules(h, "melhorias", "Melhorias sugeridas",
            "Não descontam da nota, mas deixam o modelo mais fácil de manter.", report.Improvements, "Nenhuma melhoria sugerida.");
        WriteGoodPoints(h, report);
        WriteWithoutDesktop(h, report);
        WriteDetail(h, report);
        WriteIgnored(h, report);
        WriteObservations(h, report);
        h.Close("main").Line();

        h.Open("footer").Line();
        h.Element("p", $"Gerado localmente pelo PbiQuality {Version(report.Meta)}. Nenhum dado saiu deste computador.").Line();
        h.Element("p", "Este arquivo contém nomes de tabelas, colunas e medidas e trechos de DAX do modelo. Revise antes de repassar.").Line();
        h.Close("footer").Line();
        h.Open("script").Line().Append(js).Line().Close("script").Line();
        h.Close("body").Line();
        h.Close("html").Line();
        return h.ToString();
    }

    /// <summary>Blocks every network request; only the inline style and exactly this script (as written: "\n" + script + "\n") may run.</summary>
    internal static string ContentSecurityPolicy(string script) =>
        $"default-src 'none'; style-src 'unsafe-inline'; script-src {Assets.ScriptHash("\n" + script + "\n")}; img-src data:; base-uri 'none'; form-action 'none'";

    private static string FileName(ReportMetadata meta) => string.IsNullOrWhiteSpace(meta.FileName) ? "modelo sem nome" : meta.FileName;

    private static string Version(ReportMetadata meta) => string.IsNullOrWhiteSpace(meta.ToolVersion) ? "(versão desconhecida)" : meta.ToolVersion;

    // ---- Header ----

    private static void WriteHeader(HtmlBuilder h, QualityReport report, string title)
    {
        h.Open("header", new Attr("class", "page-header")).Line();
        h.Element("h1", title).Line();
        h.Element("p", $"Gerado em {report.Meta.GeneratedAt.ToString("dd/MM/yyyy 'às' HH:mm", PtBr)} · PbiQuality {Version(report.Meta)} · "
            + $"Regras avaliadas: {N(report.RulesEvaluated)} de {N(report.RulesTotal)}", new Attr("class", "meta")).Line();
        if (report.WithoutDesktop is not null)
        {
            h.Open("p", new Attr("class", "meta")).Text(WithoutDesktop.ReadFrom + ".");
            if (report.WithoutDesktop.Details.Count > 0) h.Text(" ").Element("a", "Veja o que não foi avaliado", new Attr("href", "#sem-desktop")).Text(".");
            h.Close("p").Line();
        }

        var usage = report.Score.Categories.FirstOrDefault(c => c.Category == Categories.Usage);
        var usageName = Labels.Category(Categories.Usage);
        if (report.Layout is { } layout)
        {
            if (layout.Reports.Count == 0)
            {
                h.Element("p", "Layout lido: " + ReportLine(LayoutName(layout.Path), layout.Format, layout.SavedAt, layout.Pages, layout.Visuals),
                    new Attr("class", "meta")).Line();
            }
            else
            {
                h.Element("p", $"{Count(layout.Reports.Count, "relatório lido", "relatórios lidos")} · {Count(layout.Pages, "página", "páginas")} · "
                    + $"{Count(layout.Visuals, "visual", "visuais")}:", new Attr("class", "meta")).Line();
                h.Open("ul", new Attr("class", "meta")).Line();
                foreach (var r in layout.Reports) h.Element("li", ReportLine(r.Name, r.Format, r.SavedAt, r.Pages, r.Visuals)).Line();
                h.Close("ul").Line();
            }
            if (layout.NotRead.Count > 0)
            {
                Notice(h, "warn", (layout.NotRead.Count == 1
                    ? $"O relatório {layout.NotRead[0]} não pôde ser lido, e o que só ele usa pareceria sem uso"
                    : $"Os relatórios {JoinPt(layout.NotRead)} não puderam ser lidos, e o que só eles usam pareceria sem uso")
                    + $": a categoria {usageName} não entra na nota.");
            }
            else if (usage?.Status == CategoryStatus.NotEvaluated)
            {
                Notice(h, "warn", NothingToRead(layout)
                    ? $"{NoFields(layout)}: a categoria {usageName} não entra na nota."
                    : $"As regras de {usageName} não puderam rodar (veja Observações): a categoria não entra na nota.");
            }
            if (layout.UnreadableParts > 0)
                Notice(h, "warn", $"{Count(layout.UnreadableParts, "parte do layout não pôde ser lida", "partes do layout não puderam ser lidas")}: "
                    + "o uso nos visuais pode estar incompleto.");
            if (layout.MissingFields > 0)
                Notice(h, "crit", $"{Count(layout.MissingFields, "campo usado nos visuais não existe", "campos usados nos visuais não existem")} "
                    + "mais no modelo: esses visuais aparecem quebrados.");
        }
        else
        {
            Notice(h, "warn", "Visuais não analisados: o layout do relatório não foi lido (arquivo não encontrado ou modelo sem relatório), "
                + $"então a categoria {usageName} não entra na nota.");
        }

        var others = report.Score.Categories
            .Where(c => c.Category != Categories.Usage && c.Status == CategoryStatus.NotEvaluated)
            .Select(c => Labels.Category(c.Category)).ToList();
        if (others.Count > 0)
            Notice(h, "warn", others.Count == 1
                ? $"A categoria {others[0]} não foi avaliada e não entra na nota."
                : $"As categorias {JoinPt(others)} não foram avaliadas e não entram na nota.");

        h.Element("p", "A nota resume boas práticas; não avalia desempenho com os dados reais, o resultado das consultas do Power Query, segurança (RLS), "
            + "a aparência das páginas nem se os números estão certos.", new Attr("class", "meta")).Line();
        h.Close("header").Line();
    }

    /// <summary>A notice says its level with an icon and a hidden word, never with the color alone.</summary>
    private static void Notice(HtmlBuilder h, string kind, string text)
    {
        var critical = kind == "crit";
        h.Open("p", new Attr("class", $"notice {kind}"))
            .Append(critical ? Icons.Error : Icons.Warning)
            .Element("span", critical ? "Crítico: " : "Atenção: ", new Attr("class", "sr"))
            .Element("span", text)
            .Close("p").Line();
    }

    // ---- Score ----

    private static void WriteScore(HtmlBuilder h, QualityReport report)
    {
        var score = report.Score;
        OpenSection(h, "nota", "Nota");

        h.Open("div", new Attr("class", "score")).Line();
        WriteRing(h, score.Overall, score.Band);
        h.Open("div", new Attr("class", "score-text")).Line();
        if (score.Overall is { } overall && score.Band is { } band)
        {
            h.Open("p", new Attr("class", $"band {BandClass(band)}")).Append(BandIcon(band)).Text(Labels.Band(band)).Close("p").Line();
            h.Element("p", $"Nota geral {N(overall)} de 100 ({BandRange(band)}).").Line();
        }
        else
        {
            h.Element("p", "Sem nota", new Attr("class", "band")).Line();
            h.Element("p", "Nenhuma categoria pôde ser avaliada neste modelo.").Line();
        }
        if (score.CappedByError)
            Notice(h, "crit", $"A nota foi limitada a {N(ScoreRules.ErrorCap)} porque há achados críticos. Corrija-os primeiro: estão em \"Corrigir primeiro\".");
        if (Labels.IgnoredNote(report.Ignored.Count, score.Overall, report.ScoreWithIgnored?.Overall) is { } ignored)
            h.Open("p").Text(ignored + " ").Element("a", "Ver os ignorados", new Attr("href", "#ignorados")).Close("p").Line();
        h.Close("div").Line();
        h.Close("div").Line();

        h.Element("h3", "Por que esta nota").Line();
        if (score.Reasons.Count == 0)
        {
            h.Element("p", report.Ignored.Count == 0 ? "Nenhum desconto: as regras avaliadas não encontraram problemas."
                : "Nenhum desconto: os problemas encontrados foram ignorados ou não descontam.").Line();
        }
        else
        {
            WriteReasons(h, score.Reasons.Take(VisibleReasons));
            if (score.Reasons.Count > VisibleReasons)
            {
                var rest = score.Reasons.Count - VisibleReasons;
                h.Open("details", new Attr("class", "more")).Line();
                h.Element("summary", rest == 1 ? "Mais 1 motivo" : $"Mais {N(rest)} motivos").Line();
                WriteReasons(h, score.Reasons.Skip(VisibleReasons));
                h.Close("details").Line();
            }
        }

        h.Element("h3", "Notas por categoria").Line();
        h.Open("ul", new Attr("class", "cats")).Line();
        foreach (var c in score.Categories) WriteCategory(h, c, report);
        h.Close("ul").Line();

        h.Element("p", HowItWorks(), new Attr("class", "muted")).Line();
        h.Close("section").Line();
    }

    private static void WriteReasons(HtmlBuilder h, IEnumerable<RuleDeduction> reasons)
    {
        h.Open("ol", new Attr("class", "reasons")).Line();
        foreach (var r in reasons)
        {
            h.Open("li").Element("span", $"−{N(r.Points)}", new Attr("class", "pts"))
                .Text($" {Labels.Category(r.Category)} · {r.Title}{ShareText(r)}{(r.Capped ? " (teto da regra)" : "")}")
                .Close("li").Line();
        }
        h.Close("ol").Line();
    }

    /// <summary>" · 10% do que foi avaliado": why the same count weighs less in a larger model.</summary>
    private static string ShareText(RuleDeduction r) => r.Severity == Severity.Error || r.Share is not { } share ? ""
        : share < 0.01 ? " · menos de 1% do que foi avaliado"
        : $" · {Percent(Math.Floor(Math.Round(share * 100, 6)) / 100)} do que foi avaliado";

    /// <summary>Decorative: the paragraph next to it says the same in words.</summary>
    private static void WriteRing(HtmlBuilder h, int? overall, ScoreBand? band)
    {
        var circumference = 2 * Math.PI * RingRadius;
        var r = F(RingRadius);
        h.Open("svg", new Attr("class", "ring"), new Attr("viewBox", "0 0 120 120"), new Attr("aria-hidden", "true"), new Attr("focusable", "false"));
        h.Open("circle", new Attr("class", "track"), new Attr("cx", "60"), new Attr("cy", "60"), new Attr("r", r)).Close("circle");
        if (overall is > 0 && band is { } b)
        {
            var arc = circumference * Math.Clamp(overall.Value, 0, 100) / 100;
            h.Open("circle", new Attr("class", $"value {BandClass(b)}"), new Attr("cx", "60"), new Attr("cy", "60"), new Attr("r", r),
                new Attr("stroke-dasharray", $"{F(arc)} {F(circumference)}"), new Attr("transform", "rotate(-90 60 60)")).Close("circle");
        }
        h.Open("text", new Attr("class", "num"), new Attr("x", "60"), new Attr("y", "70"), new Attr("text-anchor", "middle"))
            .Text(overall is { } v ? N(v) : "—").Close("text");
        h.Open("text", new Attr("class", "of"), new Attr("x", "60"), new Attr("y", "89"), new Attr("text-anchor", "middle"))
            .Text("de 100").Close("text");
        h.Close("svg").Line();
    }

    private static void WriteCategory(HtmlBuilder h, CategoryScore c, QualityReport report)
    {
        h.Open("li").Line();
        h.Open("span", new Attr("class", "name")).Text(Labels.Category(c.Category)).Text(" ")
            .Element("span", $"peso {Percent(c.Weight)}", new Attr("class", "weight"))
            .Close("span").Line();

        if (c.Status == CategoryStatus.NotEvaluated || c.Score is null)
        {
            h.Open("span", new Attr("class", "bar na"), new Attr("aria-hidden", "true")).Close("span").Line();
            h.Element("span", "Não avaliada", new Attr("class", "val muted")).Line();
            h.Element("p", NotEvaluatedReason(c, report), new Attr("class", "note")).Line();
        }
        else
        {
            var band = c.Band ?? ScoreRules.BandOf(c.Score.Value);
            h.Open("span", new Attr("class", $"bar {BandClass(band)}"), new Attr("aria-hidden", "true"))
                .Open("span", new Attr("style", $"width:{Math.Clamp(c.Score.Value, 0, 100)}%")).Close("span")
                .Close("span").Line();
            h.Open("span", new Attr("class", $"val {BandClass(band)}"))
                .Element("strong", N(c.Score.Value)).Text($" · {Labels.Band(band)}");
            if (c.Status == CategoryStatus.Partial) h.Element("span", "parcial", new Attr("class", "tag"));
            h.Close("span").Line();
            if (c.Status == CategoryStatus.Partial)
            {
                var hasNotes = report.Failures.Count > 0 || report.Queries is { Unreadable: > 0 };
                h.Element("p", report.WithoutDesktop is null && report.Queries is not { Unreadable: > 0 }
                    ? "Parcial: uma regra desta categoria não pôde ser avaliada, então a nota pode estar alta demais (veja Observações)."
                    : "Parcial: nem tudo desta categoria foi avaliado, então a nota pode estar alta demais (veja "
                        + string.Join(" e ", new[] { report.WithoutDesktop is { Details.Count: > 0 } ? $"\"{WithoutDesktop.Heading}\"" : null, hasNotes ? "Observações" : null }.OfType<string>()) + ").",
                    new Attr("class", "note")).Line();
            }
        }
        if (c.Category == Categories.Documentation && report.Coverage is { } coverage)
            h.Element("p", coverage.Text + ".", new Attr("class", "note")).Line();
        h.Close("li").Line();
    }

    /// <summary>Same test as <c>ScoreCalculator.CanEvaluate</c>: a layout with no visuals or no fields has nothing to evaluate.</summary>
    private static bool NothingToRead(LayoutSummary layout) => layout.Visuals == 0 || layout.FieldUses == 0;

    private static string NoFields(LayoutSummary layout) => layout.Reports.Count > 1
        ? "Os relatórios lidos não têm visuais com campos" : "O relatório lido não tem visuais com campos";

    /// <summary>"Vendas.pbix · .pbix (layout antigo) · salvo em 01/12/2026 09:05 · 3 páginas · 42 visuais".</summary>
    private static string ReportLine(string name, string format, DateTime savedAt, int pages, int visuals) =>
        $"{name} · {Labels.LayoutFormat(format)}" + (savedAt == default ? "" : $" · salvo em {savedAt.ToString("dd/MM/yyyy HH:mm", PtBr)}")
        + $" · {Count(pages, "página", "páginas")} · {Count(visuals, "visual", "visuais")}";

    private static string NotEvaluatedReason(CategoryScore c, QualityReport report) => c.Category switch
    {
        Categories.Usage when report.Layout is null => "Os visuais do relatório não foram analisados; fica fora da média.",
        Categories.Usage when report.Layout.NotRead.Count > 0 => "Nem todos os relatórios da lista puderam ser lidos; fica fora da média.",
        Categories.Usage when NothingToRead(report.Layout) => $"{NoFields(report.Layout)}; fica fora da média.",
        _ => "Nada a avaliar nesta categoria neste modelo, ou nenhuma das suas regras pôde rodar; fica fora da média.",
    };

    private static string HowItWorks()
    {
        var (e, ec) = ScoreRules.Deduction(Severity.Error);
        var (w, wc) = ScoreRules.Deduction(Severity.Warning);
        var (i, ic) = ScoreRules.Deduction(Severity.Info);
        var weights = string.Join(", ", ScoreRules.Weights.Select(x => $"{Labels.Category(x.Category)} {Percent(x.Weight)}"));
        var bands = string.Join(", ", Enum.GetValues<ScoreBand>().Select(b => $"{BandSpan(b)} {Labels.Band(b)}"));
        return $"Como a nota é calculada: cada categoria começa em 100 e cada regra desconta por objeto afetado "
            + $"({Labels.Severity(Severity.Error)} {N(e)}, {Labels.Severity(Severity.Warning)} {N(w)}, {Labels.Severity(Severity.Info)} {N(i)}) "
            + $"até um teto por regra ({N(ec)}, {N(wc)} e {N(ic)}). "
            + $"Em modelos maiores, conta a parte com o problema: o desconto é no máximo o teto vezes a raiz quadrada dessa parte (e no mínimo 1 ponto), e os críticos sempre contam um a um. Um achado sobre o modelo inteiro desconta o teto de uma vez. "
            + $"A nota geral é a média ponderada das categorias avaliadas ({weights}). "
            + $"Qualquer achado crítico limita a nota a {N(ScoreRules.ErrorCap)}. Melhorias sugeridas não descontam. "
            + $"Faixas: {bands}. Versão do cálculo: {N(ScoreRules.Version)}.";
    }

    // ---- Model summary ----

    private static void WriteSummary(HtmlBuilder h, QualityReport report)
    {
        var o = report.Overview;
        OpenSection(h, "resumo", "Resumo do modelo");
        h.Open("ul", new Attr("class", "numbers")).Line();
        Number(h, o.Tables, "tabela", "tabelas");
        Number(h, o.Columns, "coluna", "colunas");
        Number(h, o.Measures, "medida", "medidas");
        Number(h, o.Relationships, "relacionamento", "relacionamentos");
        if (report.Layout is { } layout)
        {
            Number(h, layout.Pages, "página", "páginas");
            Number(h, layout.Visuals, "visual", "visuais");
        }
        if (report.Queries is { Count: > 0 } q) Number(h, q.Count, "consulta do Power Query", "consultas do Power Query");
        h.Close("ul").Line();
        if (report.Queries is { Sources.Count: > 0 } queries)
            h.Element("p", $"Origem das consultas: {string.Join(", ", queries.Sources.Select(s => $"{s.Source} ({N(s.Count)})"))}.", new Attr("class", "note")).Line();
        h.Close("section").Line();
    }

    private static void Number(HtmlBuilder h, int value, string singular, string plural) =>
        h.Open("li").Element("strong", N(value)).Text(" " + (value == 1 ? singular : plural)).Close("li").Line();

    // ---- Rules (problems and improvements) ----

    /// <summary>
    /// "Corrigir primeiro": critical and attention rules, then the light ones (Info problems, which take little off the
    /// score) in their own subgroup, so they never sit among the serious ones.
    /// </summary>
    private static void WriteProblems(HtmlBuilder h, IReadOnlyList<RuleSummary> problems, bool hasIgnored)
    {
        OpenSection(h, "ruins", "Corrigir primeiro");
        var main = problems.Where(p => p.Rule.Severity != Severity.Info).ToList();
        var light = problems.Where(p => p.Rule.Severity == Severity.Info).ToList();
        var (per, cap) = ScoreRules.Deduction(Severity.Info);
        var lightCost = $"{N(per)} {(per == 1 ? "ponto" : "pontos")} por objeto, até {N(cap)} por regra, e menos em modelos grandes";
        if (problems.Count == 0)
        {
            h.Element("p", hasIgnored ? "Nenhum problema pendente." : "Nenhum problema encontrado.").Line();
        }
        else if (main.Count == 0)
        {
            h.Element("p", $"Nenhum problema crítico ou de atenção. Só ajustes leves, que descontam pouco da nota ({lightCost}).",
                new Attr("class", "muted")).Line();
            foreach (var s in light) WriteRule(h, s);
        }
        else
        {
            h.Element("p", "Problemas que descontam da nota, agrupados por regra, do mais grave ao menos grave; os ajustes leves vêm separados no fim.",
                new Attr("class", "muted")).Line();
            foreach (var s in main) WriteRule(h, s);
            if (light.Count > 0)
            {
                h.Open("div", new Attr("class", "subgroup"), new Attr("role", "group"), new Attr("aria-labelledby", "ruins-leves")).Line();
                h.Open("h3", new Attr("id", "ruins-leves")).Text("Ajustes leves ")
                    .Element("span", Count(light.Count, "regra", "regras"), new Attr("class", "count")).Close("h3").Line();
                h.Element("p", $"Descontam pouco: {lightCost}. Resolva depois dos itens acima.", new Attr("class", "muted")).Line();
                foreach (var s in light) WriteRule(h, s);
                h.Close("div").Line();
            }
        }
        h.Close("section").Line();
    }

    private static void WriteRules(HtmlBuilder h, string id, string heading, string lead, IReadOnlyList<RuleSummary> rules, string empty)
    {
        OpenSection(h, id, heading);
        if (rules.Count == 0)
        {
            h.Element("p", empty).Line();
        }
        else
        {
            h.Element("p", lead, new Attr("class", "muted")).Line();
            foreach (var s in rules) WriteRule(h, s);
        }
        h.Close("section").Line();
    }

    private static void WriteRule(HtmlBuilder h, RuleSummary s)
    {
        var info = s.Rule;
        h.Open("details", new Attr("class", "rule"), new Attr("id", $"r-{info.Id}")).Line();
        h.Open("summary")
            .Open("span", new Attr("class", $"sev {GroupClass(info.Kind, info.Severity)}")).Append(GroupIcon(info.Kind, info.Severity))
            .Text(Labels.Group(info.Kind, info.Severity)).Close("span")
            .Element("span", Labels.Category(info.Category), new Attr("class", "cat"))
            .Element("span", s.Title, new Attr("class", "title"))
            .Element("span", info.Id, new Attr("class", "id"))
            .Close("summary").Line();
        h.Open("div", new Attr("class", "body")).Line();
        h.Open("dl", new Attr("class", "facts")).Line();
        h.Element("dt", "Por que importa").Element("dd", info.Why).Line();
        h.Element("dt", "O que fazer").Element("dd", info.Fix).Line();
        if (info.Reference is not null) h.Element("dt", "Referência").Element("dd", info.Reference).Line();
        if (!string.IsNullOrWhiteSpace(info.Example))
            h.Element("dt", "Exemplo").Open("dd").Open("pre").Element("code", info.Example).Close("pre").Close("dd").Line();
        h.Element("dt", $"Objetos afetados ({N(s.Count)})").Line();
        h.Open("dd").Line();
        h.Open("ul", new Attr("class", "objects")).Line();
        foreach (var f in s.Findings)
        {
            h.Open("li").Element("span", ObjectName(f), new Attr("class", "name"));
            var where = Where(f);
            if (where.Length > 0) h.Text(" ").Element("span", where, new Attr("class", "type"));
            if (!string.IsNullOrWhiteSpace(f.Detail)) h.Text(" ").Element("span", $"— {f.Detail}", new Attr("class", "detail"));
            if (f.Breakdown is not null) h.Open("details").Element("summary", "Ver os visuais da página").Element("p", string.Join(" · ", f.Breakdown)).Close("details");
            if (f.Dax is not null) h.Open("details").Element("summary", "Ver o DAX em comum").Open("pre").Element("code", f.Dax).Close("pre").Close("details");
            h.Close("li").Line();
        }
        h.Close("ul").Line();
        h.Close("dd").Line();
        h.Close("dl").Line();
        h.Close("div").Line();
        h.Close("details").Line();
    }

    // ---- Good points ----

    private static void WriteGoodPoints(HtmlBuilder h, QualityReport report)
    {
        OpenSection(h, "bons", "O que já está bom");
        if (report.GoodPoints.Count == 0)
        {
            h.Element("p", "Nenhum ponto bom para mostrar: toda regra avaliada encontrou algo, ou não havia o que avaliar.").Line();
            NotApplicableNote(h, report);
            h.Close("section").Line();
            return;
        }
        h.Open("details", new Attr("class", "good")).Line();
        h.Element("summary", report.GoodPoints.Count == 1
            ? "1 regra sem nenhum achado"
            : $"{N(report.GoodPoints.Count)} regras sem nenhum achado").Line();
        h.Open("ul", new Attr("class", "good-list")).Line();
        foreach (var g in report.GoodPoints)
            h.Open("li").Append(Icons.Check).Element("span", g).Close("li").Line();
        h.Close("ul").Line();
        h.Close("details").Line();
        NotApplicableNote(h, report);
        h.Close("section").Line();
    }

    /// <summary>Same line as the rules page, so good + with findings + not applicable add up to the rules evaluated.</summary>
    private static void NotApplicableNote(HtmlBuilder h, QualityReport report)
    {
        if (report.RulesNotApplicable > 0)
            h.Element("p", $"{Labels.NotApplicable(report.RulesNotApplicable)}: não havia o que examinar, então "
                + (report.RulesNotApplicable == 1 ? "não conta como ponto bom." : "não contam como ponto bom."),
                new Attr("class", "muted")).Line();
        if (report.RulesPartlyClean > 0)
            h.Element("p", report.RulesPartlyClean == 1
                ? "1 regra não achou nada, mas só olhou parte do modelo: não conta como ponto bom."
                : $"{N(report.RulesPartlyClean)} regras não acharam nada, mas só olharam parte do modelo: não contam como ponto bom.",
                new Attr("class", "muted")).Line();
        if (report.RulesOnlyIgnored > 0)
            h.Element("p", report.RulesOnlyIgnored == 1
                ? "1 regra só tem achados ignorados: não conta como ponto bom."
                : $"{N(report.RulesOnlyIgnored)} regras só têm achados ignorados: não contam como ponto bom.",
                new Attr("class", "muted")).Line();
    }

    /// <summary>What a report read from project files cannot say, so that silence is not taken for a good point.</summary>
    private static void WriteWithoutDesktop(HtmlBuilder h, QualityReport report)
    {
        if (report.WithoutDesktop is not { Details.Count: > 0 } without) return;
        OpenSection(h, "sem-desktop", WithoutDesktop.Heading);
        h.Element("p", "O modelo foi lido dos arquivos do projeto, que não têm estas informações. O que está aqui não é problema nem ponto bom.",
            new Attr("class", "muted")).Line();
        h.Open("ul").Line();
        foreach (var line in without.Details) h.Element("li", line).Line();
        h.Close("ul").Line();
        h.Element("p", "Para avaliar tudo, abra o projeto no Power BI Desktop e use o botão PbiQuality.").Line();
        h.Close("section").Line();
    }

    // ---- All findings ----

    private static void WriteDetail(HtmlBuilder h, QualityReport report)
    {
        OpenSection(h, "detalhe", "Todos os achados");
        var rows = report.Problems.Concat(report.Improvements)
            .SelectMany(s => s.Findings.Select(f => (Rule: s.Rule, Finding: f)))
            .ToList();
        if (rows.Count == 0)
        {
            h.Element("p", "Nenhum achado.").Line();
            h.Close("section").Line();
            return;
        }

        WriteFilters(h, rows);
        h.Element("p", ShowingAll(rows.Count), new Attr("id", "f-count"), new Attr("aria-live", "polite"), new Attr("class", "muted")).Line();

        h.Open("table", new Attr("id", "achados")).Line();
        h.Element("caption", "Todos os achados das regras avaliadas", new Attr("class", "sr")).Line();
        h.Open("thead").Open("tr").Line();
        Header(h, "Gravidade", "sev");
        Header(h, "Categoria", "text");
        Header(h, "Tabela", "text");
        Header(h, "Objeto", "text");
        Header(h, "Achado", "text");
        h.Close("tr").Close("thead").Line();
        h.Open("tbody").Line();
        foreach (var (rule, f) in rows) WriteFindingRow(h, rule, f);
        h.Close("tbody").Line();
        h.Close("table").Line();
        h.Element("p", "Nenhum achado com esses filtros.", new Attr("id", "f-vazio"), new Attr("hidden")).Line();
        h.Close("section").Line();
    }

    /// <summary>Same text the script writes when nothing is filtered, so the live region does not speak on load.</summary>
    private static string ShowingAll(int total) => total == 1 ? "Mostrando 1 achado" : $"Mostrando todos os {N(total)} achados";

    private static void WriteFilters(HtmlBuilder h, IReadOnlyList<(RuleInfo Rule, Finding Finding)> rows)
    {
        var categoryOrder = ScoreRules.Weights.Select(w => w.Category).ToList();
        var comparer = StringComparer.Create(PtBr, CompareOptions.IgnoreCase);

        h.Open("div", new Attr("class", "filters"), new Attr("role", "search")).Line();
        h.Open("label", new Attr("class", "grow")).Text("Buscar")
            .Open("input", new Attr("type", "search"), new Attr("id", "f-busca"), new Attr("autocomplete", "off"),
                new Attr("placeholder", "Nome, tabela ou achado")).Close("label").Line();
        var findings = rows.Select(r => r.Finding).ToList();
        Select(h, "f-gravidade", "Gravidade",
            rows.Select(r => (Rank: Labels.GroupRank(r.Rule.Kind, r.Finding.Severity), Text: Labels.Group(r.Rule.Kind, r.Finding.Severity)))
                .Distinct().OrderByDescending(g => g.Rank)
                .Select(g => (g.Rank.ToString(CultureInfo.InvariantCulture), g.Text)));
        Select(h, "f-categoria", "Categoria",
            findings.Select(f => f.Category).Distinct()
                .OrderBy(c => categoryOrder.IndexOf(c) is var i and >= 0 ? i : int.MaxValue).ThenBy(c => c, StringComparer.Ordinal)
                .Select(c => (c, Labels.Category(c))));
        Select(h, "f-tabela", "Tabela",
            findings.Select(TableOf).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal)
                .OrderBy(t => t, comparer).ThenBy(t => t, StringComparer.Ordinal)
                .Select(t => (t, t)));
        h.Element("button", "Limpar filtros", new Attr("type", "button"), new Attr("id", "f-limpar")).Line();
        h.Close("div").Line();
    }

    private static void WriteFindingRow(HtmlBuilder h, RuleInfo rule, Finding f)
    {
        h.Open("tr",
            new Attr("data-sev", Labels.GroupRank(rule.Kind, f.Severity).ToString(CultureInfo.InvariantCulture)),
            new Attr("data-cat", f.Category),
            new Attr("data-table", TableOf(f)));
        h.Open("td", new Attr("data-label", "Gravidade"))
            .Element("span", Labels.Group(rule.Kind, f.Severity), new Attr("class", $"sev {GroupClass(rule.Kind, f.Severity)}")).Close("td");
        h.Element("td", Labels.Category(f.Category), new Attr("data-label", "Categoria"));
        h.Element("td", TableOf(f), new Attr("data-label", "Tabela"));
        h.Open("td", new Attr("data-label", "Objeto")).Text(IsGroup(f) ? ObjectName(f) : f.Target?.Name ?? "(sem objeto)");
        var type = IsGroup(f) ? "" : TypeName(f.Target);
        if (type.Length > 0) h.Text(" ").Element("span", type, new Attr("class", "kind"));
        h.Close("td");
        h.Open("td", new Attr("data-label", "Achado")).Text(Capitalize(f.Title));
        if (!string.IsNullOrWhiteSpace(f.Detail)) h.Text(" ").Element("span", $"— {f.Detail}", new Attr("class", "detail"));
        h.Close("td");
        h.Close("tr").Line();
    }

    private static void Select(HtmlBuilder h, string id, string label, IEnumerable<(string Value, string Text)> options)
    {
        h.Open("label").Text(label).Open("select", new Attr("id", id)).Line();
        h.Element("option", "Todas", new Attr("value", ""));
        foreach (var (value, text) in options) h.Element("option", text, new Attr("value", value));
        h.Line().Close("select").Close("label").Line();
    }

    /// <summary>Sort buttons start disabled: without the script they would do nothing; the script enables them.</summary>
    private static void Header(HtmlBuilder h, string text, string sort) =>
        h.Open("th", new Attr("scope", "col"), new Attr("data-sort", sort))
            .Element("button", text, new Attr("type", "button"), new Attr("disabled")).Close("th").Line();

    // ---- Ignored findings ----

    /// <summary>What the author accepted, with the reason: whoever receives the report sees that it was not hidden.</summary>
    private static void WriteIgnored(HtmlBuilder h, QualityReport report)
    {
        if (report.Ignored.Count == 0) return;
        OpenSection(h, "ignorados", "Achados ignorados");
        h.Element("p", "Quem avaliou o modelo decidiu não tratar estes achados. Eles não descontam da nota.", new Attr("class", "muted")).Line();
        h.Open("details", new Attr("class", "more")).Line();
        h.Element("summary", Count(report.Ignored.Count, "achado ignorado", "achados ignorados")).Line();
        h.Open("ul", new Attr("class", "objects")).Line();
        foreach (var (f, entry) in report.Ignored)
        {
            h.Open("li").Element("span", ObjectName(f), new Attr("class", "name"));
            var where = Where(f);
            if (where.Length > 0) h.Text(" ").Element("span", where, new Attr("class", "type"));
            h.Text(" ").Element("span", $"— {Capitalize(f.Title)} ({f.RuleId}). Motivo: {entry.Reason} ({entry.IgnoredAt.ToString("dd/MM/yyyy", PtBr)})",
                new Attr("class", "detail"));
            h.Close("li").Line();
        }
        h.Close("ul").Line();
        h.Close("details").Line();
        h.Close("section").Line();
    }

    // ---- Observations ----

    private static void WriteObservations(HtmlBuilder h, QualityReport report)
    {
        if (report.MeasuresToFormat <= 0 && report.Failures.Count == 0 && report.Uncounted.Count == 0 && report.Queries is not { Unreadable: > 0 }) return;
        OpenSection(h, "observacoes", "Observações");
        if (report.MeasuresToFormat > 0)
            h.Element("p", $"{Count(report.MeasuresToFormat, "medida mudaria", "medidas mudariam")} com o formatador (Formatar DAX no app).").Line();
        if (report.Queries?.UnreadableText is { } unreadable) h.Element("p", unreadable).Line();
        if (report.Failures.Count > 0)
        {
            h.Element("p", report.Failures.Count == 1
                ? "1 regra não foi avaliada porque deu erro ao rodar; ela não conta na nota:"
                : $"{N(report.Failures.Count)} regras não foram avaliadas porque deram erro ao rodar; elas não contam na nota:").Line();
            WriteRuleErrors(h, report.Failures);
        }
        if (report.Uncounted.Count > 0)
        {
            h.Element("p", report.Uncounted.Count == 1
                ? "1 regra não encontrou nada, mas não foi possível saber se havia o que examinar neste modelo; por isso ela não aparece em O que já está bom:"
                : $"{N(report.Uncounted.Count)} regras não encontraram nada, mas não foi possível saber se havia o que examinar neste modelo; por isso elas não aparecem em O que já está bom:").Line();
            WriteRuleErrors(h, report.Uncounted);
        }
        h.Close("section").Line();
    }

    private static void WriteRuleErrors(HtmlBuilder h, IReadOnlyList<RuleFailure> errors)
    {
        h.Open("ul").Line();
        foreach (var f in errors)
        {
            var rule = RuleCatalog.All.FirstOrDefault(r => r.Info.Id == f.RuleId)?.Info;
            h.Open("li").Element("strong", f.RuleId);
            if (rule is not null) h.Text($" ({Capitalize(rule.Plural)})");
            // The .NET message may be in English: kept for diagnosis, set apart from the pt-BR text.
            h.Text(": ").Element("span", $"detalhe técnico: {f.Message}", new Attr("class", "muted")).Close("li").Line();
        }
        h.Close("ul").Line();
    }

    // ---- Helpers ----

    private static void OpenSection(HtmlBuilder h, string id, string heading)
    {
        h.Open("section", new Attr("id", id), new Attr("aria-labelledby", $"{id}-titulo")).Line();
        h.Element("h2", heading, new Attr("id", $"{id}-titulo")).Line();
    }

    private static string N(int value) => value.ToString("N0", PtBr);

    /// <summary>
    /// Only the file (or PBIP folder) name: the full path would show the Windows user name to whoever gets the report.
    /// </summary>
    internal static string LayoutName(string? path)
    {
        var trimmed = (path ?? "").Trim().TrimEnd('\\', '/');
        var name = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length == 0 ? "(caminho desconhecido)" : name;
    }

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Percent(double weight) => $"{N((int)Math.Round(weight * 100, MidpointRounding.AwayFromZero))}%";

    private static string Count(int value, string singular, string plural) => $"{N(value)} {(value == 1 ? singular : plural)}";

    private static string JoinPt(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Join("", items) : $"{string.Join(", ", items.Take(items.Count - 1))} e {items[^1]}";

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], PtBr) + s[1..];

    /// <summary>Score range of a band, read from <see cref="ScoreRules.BandOf"/> so the text never drifts from the rule.</summary>
    internal static (int Min, int Max) BandLimits(ScoreBand band)
    {
        var scores = Enumerable.Range(0, 101).Where(s => ScoreRules.BandOf(s) == band).ToList();
        return scores.Count == 0 ? (0, 0) : (scores.Min(), scores.Max());
    }

    private static string BandSpan(ScoreBand band)
    {
        var (min, max) = BandLimits(band);
        return min == 0 ? $"abaixo de {N(max + 1)}" : $"{N(min)} a {N(max)}";
    }

    private static string BandRange(ScoreBand band) => $"faixa {(BandLimits(band).Min == 0 ? "" : "de ")}{BandSpan(band)}";

    private static string BandClass(ScoreBand band) => band switch
    {
        ScoreBand.Excellent => "b-excellent",
        ScoreBand.Good => "b-good",
        ScoreBand.NeedsAttention => "b-attention",
        _ => "b-insufficient",
    };

    private static SafeHtml BandIcon(ScoreBand band) => band switch
    {
        ScoreBand.Excellent or ScoreBand.Good => Icons.Check,
        ScoreBand.NeedsAttention => Icons.Warning,
        _ => Icons.Error,
    };

    /// <summary>Class of a rule's group: Leve and Melhoria are secondary gray, never the link color.</summary>
    private static string GroupClass(FindingKind kind, Severity severity) => kind == FindingKind.Improvement ? "s-improve" : severity switch
    {
        Severity.Error => "s-error",
        Severity.Warning => "s-warning",
        _ => "s-light",
    };

    /// <summary>Same icons as the app: wrench for Leve, lightbulb for Melhoria.</summary>
    private static SafeHtml GroupIcon(FindingKind kind, Severity severity) => kind == FindingKind.Improvement ? Icons.Lightbulb : severity switch
    {
        Severity.Error => Icons.Error,
        Severity.Warning => Icons.Warning,
        _ => Icons.Wrench,
    };

    /// <summary>The table an object belongs to (a table is its own table); empty for relationships and the model.</summary>
    internal static string TableOf(ObjectRef? target) => target switch
    {
        null => "",
        { ObjectType: ObjectTypes.Table } => target.Name,
        { ObjectType: ObjectTypes.Page } => "", // its Table is the report
        _ => target.Table ?? "",
    };

    /// <summary>The measures of a group may be in several tables: none is said.</summary>
    private static string TableOf(Finding f) => IsGroup(f) ? "" : TableOf(f.Target);

    private static bool IsGroup(Finding f) => Observations.IsGroup(f.Target, f.Members);

    /// <summary>A group has the name of every measure: the file is also read on paper, where nothing can be opened.</summary>
    private static string ObjectName(Finding f) => IsGroup(f) ? JoinPt(f.Members!) : ObjectName(f.Target);

    private static string Where(Finding f) => IsGroup(f) ? Count(f.Members!.Count, "medida", "medidas") : ObjectWhere(f.Target);

    private static string ObjectName(ObjectRef? target) => target is null ? "(sem objeto)" : Observations.Display(target);

    private static string ObjectWhere(ObjectRef? target)
    {
        var type = TypeName(target);
        if (target?.Table is { Length: > 0 } table && target.ObjectType is not (ObjectTypes.Table or ObjectTypes.Page))
            return type.Length > 0 ? $"{type} · {table}" : table;
        return type;
    }

    /// <summary>Object type in words; empty for the whole model, whose name already says "Modelo".</summary>
    private static string TypeName(ObjectRef? target) => target?.ObjectType switch
    {
        ObjectTypes.Measure => "Medida",
        ObjectTypes.Column => "Coluna",
        ObjectTypes.Table => "Tabela",
        ObjectTypes.Relationship => "Relacionamento",
        ObjectTypes.CalculationItem => "Item de cálculo",
        ObjectTypes.Page => "Página",
        ObjectTypes.Query => "Consulta",
        _ => "",
    };

    /// <summary>16 px line icons drawn inline (no files, no namespace URL: the HTML parser puts &lt;svg&gt; in the SVG namespace).</summary>
    private static class Icons
    {
        private const string Open = "<svg class=\"icon\" viewBox=\"0 0 16 16\" aria-hidden=\"true\" focusable=\"false\">";

        public static readonly SafeHtml Check = Html.Markup(Open + "<circle cx=\"8\" cy=\"8\" r=\"6.5\"/><path d=\"M5 8.2l2 2 4-4.2\"/></svg>");
        public static readonly SafeHtml Warning = Html.Markup(Open + "<path d=\"M8 1.8L14.6 13.5H1.4Z\"/><path d=\"M8 6v3.6M8 11.6v.1\"/></svg>");
        public static readonly SafeHtml Error = Html.Markup(Open + "<circle cx=\"8\" cy=\"8\" r=\"6.5\"/><path d=\"M5.6 5.6l4.8 4.8M10.4 5.6l-4.8 4.8\"/></svg>");
        public static readonly SafeHtml Wrench = Html.Markup(Open + "<path d=\"M10.6 1.8a3.4 3.4 0 0 0-3.3 4.4L2.2 11.3a1.6 1.6 0 0 0 2.3 2.3l5.1-5.1a3.4 3.4 0 0 0 4.4-3.3l-2 2-2-.6-.6-2z\"/></svg>");
        public static readonly SafeHtml Lightbulb = Html.Markup(Open + "<path d=\"M5.6 10.4a4.4 4.4 0 1 1 4.8 0v1.6H5.6zM6.4 14.4h3.2\"/></svg>");
    }
}
