using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Html;
using static PbiQuality.Tests.Html.HtmlFixtures;

namespace PbiQuality.Tests.Html;

public class HtmlReportWriterTests
{
    private static readonly string[] SectionOrder = ["nota", "resumo", "ruins", "melhorias", "bons", "detalhe", "observacoes"];

    private static int Occurrences(string text, string value) => Regex.Matches(text, Regex.Escape(value)).Count;

    private static string Script(string html) =>
        Regex.Match(html, "<script>(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;

    // ---- Ignored findings ----

    [Fact]
    public void Ignored_findings_are_listed_with_the_reason_and_both_scores()
    {
        var rule = Rule("DOC002", Categories.Documentation, Severity.Warning);
        var finding = Finding(rule, ObjectTypes.Measure, "Vendas", "Margem");
        var entry = new IgnoredFinding("DOC002", finding.Target!, "<b>É intencional</b>", new DateTime(2026, 12, 19));
        var html = HtmlReportWriter.Write(Typical() with { Ignored = [new IgnoredHit(finding, entry)], ScoreWithIgnored = Score(71), RulesOnlyIgnored = 1 });

        Assert.Contains("1 achado ignorado não entra na nota. Com ele, ela seria 71.", html);
        Assert.Contains("href=\"#ignorados\"", html);
        Assert.Contains("id=\"ignorados\"", html);
        Assert.Contains("(DOC002). Motivo: &lt;b&gt;É intencional&lt;/b&gt; (19/12/2026)", html);
        Assert.Contains("1 regra só tem achados ignorados: não conta como ponto bom.", html);
    }

    [Fact]
    public void Without_ignored_findings_nothing_is_said_about_them() =>
        Assert.DoesNotContain("ignorado", HtmlReportWriter.Write(Typical(), new HtmlReportOptions(InlineAssets: false)));

    [Theory]
    [InlineData(0, 90, 80, null)]
    [InlineData(1, 90, 80, "1 achado ignorado não entra na nota. Com ele, ela seria 80.")]
    [InlineData(3, 90, 90, "3 achados ignorados não entram na nota. Com eles, ela seria a mesma.")]
    [InlineData(2, null, null, "2 achados ignorados não entram na nota.")]
    public void The_note_about_ignored_findings(int count, int? score, int? with, string? expected) =>
        Assert.Equal(expected, Labels.IgnoredNote(count, score, with));

    // ---- Escaping ----

    [Fact]
    public void Hostile_texts_are_written_as_text()
    {
        var html = HtmlReportWriter.Write(Hostile());

        Assert.Equal(1, Occurrences(html, "<script"));
        Assert.Equal(1, Occurrences(html, "</script>"));
        Assert.Equal(1, Occurrences(html, "</style>"));
        Assert.DoesNotContain("<!--", html);
        Assert.DoesNotContain("<b>", html);
        Assert.DoesNotContain("<i>", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("&lt;/script&gt;&lt;script&gt;alert(2)&lt;/script&gt;", html);
        Assert.Contains("Relatório &lt;b&gt;&amp;&lt;/b&gt; &quot;x&quot;", html);
        Assert.Contains("data-table=\"Vendas&quot;&amp;&#39;&lt;!--\"", html);
        Assert.Contains("<option value=\"Vendas&quot;&amp;&#39;&lt;!--\">", html);
        Assert.Contains("&#39;apóstrofo&#39;", html);
    }

    [Fact]
    public void Escape_covers_the_five_characters_and_keeps_accents()
    {
        Assert.Equal("&amp;&lt;&gt;&quot;&#39;", PbiQuality.Html.Html.Escape("&<>\"'"));
        Assert.Equal("Relatório ação ç", PbiQuality.Html.Html.Escape("Relatório ação ç"));
        Assert.Equal("a\nb\nc\n", PbiQuality.Html.Html.Escape("a\r\nb\rc\n"));
        Assert.Equal("a\uFFFDb", PbiQuality.Html.Html.Escape("a\0b"));
        Assert.Equal("a\uFFFDb\uFFFDc\uFFFDd\uFFFDe", PbiQuality.Html.Html.Escape("a\u0001b\u001Fc\u007Fd\u0085e"));
        Assert.Equal("a\tb\uFFFDc", PbiQuality.Html.Html.Escape("a\tb\fc"));
        Assert.Equal("", PbiQuality.Html.Html.Escape(null));
    }

    [Theory]
    [InlineData("script onload")]
    [InlineData("a\"b")]
    [InlineData("")]
    [InlineData("1a")]
    public void Builder_rejects_names_that_are_not_identifiers(string name)
    {
        Assert.Throws<ArgumentException>(() => new HtmlBuilder().Open(name));
        Assert.Throws<ArgumentException>(() => new HtmlBuilder().Open("p", new Attr(name, "x")));
    }

    // ---- Rule 1: nothing external ----

    private static readonly Regex External = new(
        @"https?:|//[a-z0-9]|src\s*=|<link|@import|url\((?!\s*['""]?data:)|fetch\s*\(|XMLHttpRequest|sendBeacon|WebSocket|import\s*\(|xmlns",
        RegexOptions.IgnoreCase);

    [Fact]
    public void Output_and_assets_reference_nothing_external()
    {
        var html = HtmlReportWriter.Write(Typical(Layout, measuresToFormat: 2));
        Assert.Empty(External.Matches(html).Select(m => m.Value));
        Assert.Empty(External.Matches(Assets.Css).Select(m => m.Value));
        Assert.Empty(External.Matches(Assets.Js).Select(m => m.Value));
    }

    [Fact]
    public void Content_security_policy_blocks_the_network_and_allows_only_the_inline_script()
    {
        foreach (var inline in new[] { true, false })
        {
            var html = HtmlReportWriter.Write(Typical(), new HtmlReportOptions(inline));
            var csp = System.Net.WebUtility.HtmlDecode(Regex.Match(html, "<meta http-equiv=\"Content-Security-Policy\" content=\"([^\"]*)\">").Groups[1].Value);

            Assert.StartsWith("default-src 'none'; style-src 'unsafe-inline'; script-src 'sha256-", csp);
            Assert.Contains("img-src data:", csp);
            var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Script(html))));
            Assert.Contains($"script-src 'sha256-{hash}';", csp);
            Assert.Equal(1, Occurrences(html, "<script"));
        }
    }

    [Fact]
    public void Meta_charset_is_the_first_element_of_head()
    {
        var html = HtmlReportWriter.Write(Typical());
        Assert.StartsWith("<!DOCTYPE html>\n<html lang=\"pt-BR\" class=\"no-js\">\n<head>\n<meta charset=\"utf-8\">\n", html);
    }

    [Fact]
    public void Script_never_writes_markup()
    {
        var js = Assets.Js;
        foreach (var sink in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function" })
            Assert.DoesNotContain(sink, js);
        Assert.Contains(".hidden", js);
        Assert.Contains("aria-sort", js);
        Assert.Contains("'no-js'", js);
        Assert.Contains("beforeprint", js);
    }

    [Fact]
    public void Inline_svg_has_no_namespace_url()
    {
        var html = HtmlReportWriter.Write(Typical(Layout));
        Assert.Contains("<svg class=\"ring\"", html);
        Assert.DoesNotContain("xmlns", html);
    }

    // ---- Structure ----

    [Fact]
    public void Sections_have_fixed_ids_in_order()
    {
        var html = HtmlReportWriter.Write(Typical(Layout, measuresToFormat: 3));
        var ids = Regex.Matches(html, "<section id=\"([a-z]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(SectionOrder, ids);
        Assert.Equal(1, Occurrences(html, "<h1>"));
        Assert.Equal(SectionOrder.Length, Occurrences(html, "<h2 "));
        Assert.Contains("<a class=\"skip\" href=\"#detalhe\">Pular para o detalhe</a>", html);
        Assert.Contains("Gerado neste computador pelo PbiQuality 0.1.0, sem usar a internet.", html);
    }

    [Fact]
    public void Header_shows_file_date_version_and_rules_evaluated()
    {
        var html = HtmlReportWriter.Write(Typical(Layout));
        Assert.Contains("<title>Relatório de qualidade – Vendas</title>", html);
        Assert.Contains("<h1>Relatório de qualidade – Vendas</h1>", html);
        Assert.Contains("Gerado em 16/12/2026 às 14:30 · PbiQuality 0.1.0 · Regras avaliadas: 23 de 25", html);
        Assert.DoesNotContain(@"C:\Relatórios", html);
        Assert.Contains(@"Layout lido: Vendas.pbix · .pbix (layout antigo) · salvo em 01/12/2026 09:05 · 3 páginas · 42 visuais", html);
        Assert.Contains("A nota resume boas práticas; não avalia desempenho", html);
        Assert.Contains("Este arquivo contém nomes de tabelas", Footer(html));
        Assert.DoesNotContain("Visuais não analisados", html);
    }

    [Fact]
    public void Several_reports_are_listed_by_name()
    {
        var at = new DateTime(2026, 12, 1, 9, 5, 0);
        var html = HtmlReportWriter.Write(Typical(Layout with
        {
            Pages = 5, Visuals = 43,
            Reports = [new("Vendas.pbix", "PbixLegacy", at, 3, 42), new("<b>Diretoria</b>", "PbipPbir", default, 2, 1)],
        }));

        Assert.Contains("<p class=\"meta\">2 relatórios lidos · 5 páginas · 43 visuais:</p>", html);
        Assert.Contains("<li>Vendas.pbix · .pbix (layout antigo) · salvo em 01/12/2026 09:05 · 3 páginas · 42 visuais</li>", html);
        Assert.Contains("<li>&lt;b&gt;Diretoria&lt;/b&gt; · ", html);
        Assert.DoesNotContain(@"C:\Relatórios", html);
        Assert.DoesNotContain("Layout lido", html);
        Assert.DoesNotContain("não pôde ser lido", html);
    }

    [Theory]
    [InlineData(new[] { "Financeiro.pbix" }, "O relatório Financeiro.pbix não pôde ser lido, e o que só ele usa pareceria sem uso: a categoria Uso no relatório não entra na nota.")]
    [InlineData(new[] { "A.pbix", "B.pbix" }, "Os relatórios A.pbix e B.pbix não puderam ser lidos, e o que só eles usam pareceria sem uso: a categoria Uso no relatório não entra na nota.")]
    public void A_report_that_could_not_be_read_explains_why_usage_has_no_score(string[] notRead, string expected)
    {
        var report = Typical(Layout with { Reports = [new("Vendas.pbix", "PbixLegacy", default, 3, 42)], NotRead = notRead });
        report = report with
        {
            Score = report.Score with
            {
                Categories = [.. report.Score.Categories.Select(c => c.Category == Categories.Usage
                    ? Category(Categories.Usage, null, CategoryStatus.NotEvaluated) : c)],
            },
        };
        var html = HtmlReportWriter.Write(report);

        Assert.Contains(expected, html);
        Assert.Contains("1 relatório lido · ", html);
        Assert.Contains("Nem todos os relatórios da lista puderam ser lidos; fica fora da média.", html);
        Assert.DoesNotContain("não puderam rodar", html);
    }

    [Fact]
    public void Without_layout_the_header_warns_that_usage_is_out_of_the_score()
    {
        var html = HtmlReportWriter.Write(Typical());
        Assert.Contains("Visuais não analisados:", html);
        Assert.Contains("a categoria Uso no relatório não entra na nota.", html);
        Assert.DoesNotContain("Layout lido", html);
        Assert.DoesNotContain("visuais</li>", html);
    }

    [Fact]
    public void Layout_without_visuals_and_layout_problems_are_announced()
    {
        var layout = Layout with { Visuals = 0, UnreadableParts = 2, MissingFields = 1 };
        var report = Typical(layout);
        report = report with
        {
            Score = report.Score with
            {
                Categories = [.. report.Score.Categories.Select(c => c.Category == Categories.Usage
                    ? Category(Categories.Usage, null, CategoryStatus.NotEvaluated) : c)],
            },
        };
        var html = HtmlReportWriter.Write(report);
        Assert.Contains("O relatório lido não tem visuais com campos: a categoria Uso no relatório não entra na nota.", html);
        Assert.Contains("2 partes do layout não puderam ser lidas", html);
        Assert.Contains("1 campo usado nos visuais não existe mais no modelo", html);
        Assert.Contains("O relatório lido não tem visuais com campos; fica fora da média.", html);
    }

    [Fact]
    public void Score_shows_the_ring_band_reasons_and_categories()
    {
        var html = HtmlReportWriter.Write(Typical(Layout));
        Assert.Contains("<svg class=\"ring\" viewBox=\"0 0 120 120\" aria-hidden=\"true\" focusable=\"false\">", html);
        Assert.Contains("Nota geral 74 de 100 (faixa de 50 a 74).", html);
        Assert.Matches("<p class=\"band b-attention\"><svg[^>]*>.*?</svg>Precisa de atenção</p>", html);
        Assert.Contains("<span class=\"pts\">−20</span> Documentação · 7 medidas sem formato (teto da regra)", html);
        Assert.True(html.IndexOf("−20", StringComparison.Ordinal) < html.IndexOf("−10", StringComparison.Ordinal));
        Assert.Contains("<strong>80</strong> · Bom", html);
        Assert.Contains("peso 30%", html);
        Assert.Contains("width:90%", html);
        Assert.Contains("A nota foi limitada a 74", html);
    }

    [Fact]
    public void Category_not_evaluated_has_no_score_and_a_dashed_bar()
    {
        var html = HtmlReportWriter.Write(Typical());
        var usage = Regex.Match(html, "<li>\n<span class=\"name\">Uso no relatório.*?</li>", RegexOptions.Singleline).Value;
        Assert.Contains("class=\"bar na\"", usage);
        Assert.Contains("Não avaliada", usage);
        Assert.Contains("Os visuais do relatório não foram analisados", usage);
        Assert.DoesNotContain("<strong>", usage);
        Assert.DoesNotContain("width:", usage);
    }

    [Fact]
    public void Partial_category_is_tagged()
    {
        var report = Typical(failures: [new RuleFailure("DAX005", "boom")]);
        report = report with
        {
            Score = report.Score with
            {
                Categories = [.. report.Score.Categories.Select(c => c.Category == Categories.Dax ? c with { Status = CategoryStatus.Partial } : c)],
            },
        };
        var html = HtmlReportWriter.Write(report);
        Assert.Contains("<span class=\"tag\">parcial</span>", html);
        Assert.Contains("Parcial: uma regra desta categoria não pôde ser avaliada", html);
        Assert.Contains("1 regra não foi avaliada porque deu erro ao rodar", html);
        Assert.Matches("<li><strong>DAX005</strong> \\([^)]+\\): <span class=\"muted\">detalhe técnico: boom</span></li>", html);
    }

    [Fact]
    public void No_cap_notice_without_critical_findings()
    {
        var report = Typical();
        var html = HtmlReportWriter.Write(report with { Score = report.Score with { CappedByError = false } });
        Assert.DoesNotContain("A nota foi limitada", html);
    }

    [Fact]
    public void Many_reasons_are_split_into_a_collapsed_list()
    {
        var reasons = Enumerable.Range(1, 11)
            .Select(i => new RuleDeduction($"DOC{i:000}", Categories.Documentation, Severity.Info, $"{i} itens", i, 1, false)).ToList();
        var report = Typical();
        var html = HtmlReportWriter.Write(report with { Score = report.Score with { Reasons = reasons } });
        Assert.Contains("<summary>Mais 3 motivos</summary>", html);
        Assert.Equal(11, Regex.Matches(html, "<span class=\"pts\">").Count);
    }

    [Fact]
    public void Rules_show_why_fix_example_and_affected_objects()
    {
        var html = HtmlReportWriter.Write(Typical());
        var ruins = Section(html, "ruins");
        Assert.Contains("<details class=\"rule\" id=\"r-DAX001\">", ruins);
        Assert.True(ruins.IndexOf("r-DAX001", StringComparison.Ordinal) < ruins.IndexOf("r-DOC001", StringComparison.Ordinal));
        Assert.Contains("Crítico</span><span class=\"cat\">DAX</span><span class=\"title\">1 medida sem formato</span>", ruins);
        Assert.Contains("<dt>Por que importa</dt><dd>Porque sim.</dd>", ruins);
        Assert.Contains("<dt>O que fazer</dt><dd>Corrija a expressão.</dd>", ruins);
        Assert.Contains("<dt>Exemplo</dt><dd><pre><code>Total = SUM ( Vendas[Valor] )</code></pre></dd>", ruins);
        Assert.Contains("<dt>Objetos afetados (7)</dt>", ruins);
        Assert.Contains("<li><span class=\"name\">[Medida 1]</span> <span class=\"type\">Medida · Clientes</span>", ruins);
        Assert.Contains("r-DAX010", Section(html, "melhorias"));
        Assert.Contains("<summary>2 regras sem nenhum achado</summary>", Section(html, "bons"));
    }

    [Fact]
    public void Empty_lists_say_so()
    {
        var report = Typical() with { Problems = [], Improvements = [], GoodPoints = [] };
        var html = HtmlReportWriter.Write(report);
        Assert.Contains("Nenhum problema encontrado.", Section(html, "ruins"));
        Assert.Contains("Nenhuma melhoria sugerida.", Section(html, "melhorias"));
        Assert.Contains("Nenhum ponto bom para mostrar", Section(html, "bons"));
        Assert.Contains("Nenhum achado.", Section(html, "detalhe"));
        Assert.DoesNotContain("<table", html);
        Assert.DoesNotContain("<section id=\"observacoes\"", html);
    }

    [Fact]
    public void No_score_when_nothing_was_evaluated()
    {
        var report = Typical() with
        {
            Score = Score(null, categories: [.. ScoreRules.Weights.Select(w => Category(w.Category, null, CategoryStatus.NotEvaluated))], reasons: []),
        };
        var html = HtmlReportWriter.Write(report);
        Assert.Contains(">—</text>", html);
        Assert.Contains("<p class=\"band\">Sem nota</p>", html);
        Assert.Contains("Nenhuma categoria pôde ser avaliada neste modelo.", html);
        Assert.Contains("Nenhum desconto", html);
        Assert.Equal(4, Occurrences(html, "Não avaliada"));
    }

    [Fact]
    public void Detail_table_has_one_row_per_finding_with_filter_data()
    {
        var html = HtmlReportWriter.Write(Typical());
        var detail = Section(html, "detalhe");
        Assert.Equal(10, Occurrences(detail, "<tr data-sev="));
        Assert.Contains("<tr data-sev=\"3\" data-cat=\"DAX\" data-table=\"Vendas\">", detail);
        Assert.Contains("<tr data-sev=\"0\" data-cat=\"DAX\" data-table=\"Vendas\">", detail);
        Assert.Contains("<span class=\"sev s-improve\">Melhoria</span>", detail);
        Assert.Contains("<option value=\"3\">Crítico</option><option value=\"2\">Atenção</option><option value=\"0\">Melhoria</option>", detail);
        Assert.Contains("<option value=\"Clientes\">Clientes</option><option value=\"Vendas\">Vendas</option>", detail);
        Assert.Contains("<p id=\"f-count\" aria-live=\"polite\" class=\"muted\">Mostrando todos os 10 achados</p>", detail);
        Assert.DoesNotContain("aria-sort=", detail);
        Assert.Equal(5, Occurrences(detail, "<button type=\"button\" disabled>"));
        Assert.Contains("id=\"f-limpar\"", detail);
        Assert.Contains("id=\"f-busca\"", detail);
    }

    [Fact]
    public void Rules_whose_count_failed_are_listed_in_observations()
    {
        var obs = Section(HtmlReportWriter.Write(Typical() with { Uncounted = [new RuleFailure("DOC003", "<x>")] }), "observacoes");
        Assert.Contains("1 regra não encontrou nada, mas não foi possível saber se havia o que examinar neste modelo; por isso ela não aparece em O que já está bom:", obs);
        Assert.Contains("<strong>DOC003</strong>", obs);
        Assert.Contains("<span class=\"muted\">detalhe técnico: &lt;x&gt;</span>", obs);
        var two = Section(HtmlReportWriter.Write(Typical(failures: [new RuleFailure("MOD002", "x")]) with { Uncounted = [new RuleFailure("DOC003", "a"), new RuleFailure("DAX001", "b")] }), "observacoes");
        Assert.Contains("1 regra não foi avaliada", two);
        Assert.Contains("2 regras não encontraram nada, mas não foi possível saber se havia o que examinar neste modelo; por isso elas não aparecem em O que já está bom:", two);
        Assert.Equal(2, Occurrences(two, "<ul>"));
        Assert.DoesNotContain("não foi possível saber", Section(HtmlReportWriter.Write(Typical(measuresToFormat: 1)), "observacoes"));
    }

    [Fact]
    public void Formatter_line_and_failures_go_to_observations()
    {
        var html = HtmlReportWriter.Write(Typical(measuresToFormat: 1, failures: [new RuleFailure("MOD002", "x"), new RuleFailure("DOC003", "y")]));
        var obs = Section(html, "observacoes");
        Assert.Contains("1 medida mudaria com o formatador (Formatar DAX no app).", obs);
        Assert.Contains("2 regras não foram avaliadas", obs);

        Assert.Contains("5 medidas mudariam com o formatador", HtmlReportWriter.Write(Typical(measuresToFormat: 5)));
        Assert.DoesNotContain("formatador (Formatar", HtmlReportWriter.Write(Typical(measuresToFormat: 0)));
    }

    // ---- Output format ----

    [Fact]
    public void Output_has_no_carriage_returns()
    {
        Assert.DoesNotContain('\r', HtmlReportWriter.Write(Hostile()));
        Assert.DoesNotContain('\r', HtmlReportWriter.Write(Typical(Layout)));
    }

    [Fact]
    public void Output_is_deterministic_and_does_not_depend_on_the_current_culture()
    {
        var report = Typical(Layout, measuresToFormat: 1234);
        var first = HtmlReportWriter.Write(report);
        Assert.Equal(first, HtmlReportWriter.Write(report));

        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(first, HtmlReportWriter.Write(report));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Assert.Equal(first, HtmlReportWriter.Write(report));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
        Assert.Contains("1.234 medidas mudariam", first);
    }

    /// <summary>Any change of text or markup changes the golden file: review the diff, then regenerate with PBIQ_UPDATE_GOLDEN=1.</summary>
    [Fact]
    public void Small_report_matches_the_golden_file()
    {
        var typical = Typical(Layout, measuresToFormat: 3);
        var html = HtmlReportWriter.Write(typical with { Problems = [.. typical.Problems, Light()] }, new HtmlReportOptions(InlineAssets: false));
        Assert.Contains(HtmlReportWriter.CssMarker, html);
        Assert.Contains(HtmlReportWriter.JsMarker, html);

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable("PBIQ_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, html);
        }
        Assert.True(File.Exists(path), $"Golden file missing: {path}. Run with PBIQ_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path).Replace("\r\n", "\n");
        Assert.Equal(expected, html);
    }

    private static string GoldenPath([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "..", "Fixtures", "html", "report-small.golden.html");

    [Theory]
    [InlineData(29, 100, " · 29% do que foi avaliado")] // 0.29 * 100 is 28.999… in double
    [InlineData(999, 1000, " · 99% do que foi avaliado")]
    [InlineData(3, 1000, " · menos de 1% do que foi avaliado")]
    public void Reasons_say_the_part_of_the_model_with_the_problem(int count, int all, string expected)
    {
        var typical = Typical(Layout);
        var reason = new RuleDeduction("DOC002", Categories.Documentation, Severity.Warning, "medidas sem formato", count, 5, false, (double)count / all);
        Assert.Contains("medidas sem formato" + expected, HtmlReportWriter.Write(typical with { Score = typical.Score with { Reasons = [reason] } }));
        Assert.DoesNotContain("do que foi avaliado<", HtmlReportWriter.Write(typical with { Score = typical.Score with { Reasons = [reason with { Severity = Severity.Error }] } }));
    }

    [Fact]
    public void Five_thousand_findings_take_less_than_two_seconds()
    {
        var rules = Enumerable.Range(1, 25)
            .Select(i => Rule($"DAX{i:000}", Categories.Dax, (Severity)(i % 3), example: "x = 1")).ToList();
        var summaries = rules.Select(r => new RuleSummary(r,
            Enumerable.Range(1, 200).Select(i => Finding(r, ObjectTypes.Column, $"Tabela {i % 40}", $"Coluna {i} & <x>")).ToList())).ToList();
        var report = Typical() with { Problems = summaries };

        HtmlReportWriter.Write(Typical()); // warm-up (resources, JIT)
        var watch = Stopwatch.StartNew();
        var html = HtmlReportWriter.Write(report);
        watch.Stop();

        Assert.Equal(5000 + 2, Occurrences(html, "<tr data-sev="));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Took {watch.Elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public void Real_builder_output_is_written()
    {
        var run = Analysis.ScoreFixtures.Run(false, Analysis.ScoreFixtures.F("DOC001", 3, ObjectTypes.Measure));
        var report = QualityReportBuilder.Build(Analysis.ScoreFixtures.WithMeasures, null, run, 0, Meta);
        var html = HtmlReportWriter.Write(report);
        Assert.Contains("<section id=\"ruins\"", html);
        Assert.Contains("Visuais não analisados", html);
        Assert.Contains($"Regras avaliadas: {report.RulesEvaluated} de {report.RulesTotal}", html);
    }

    /// <summary>PBIQ_WRITE_SAMPLES=1 writes sample reports to artifacts/html (ignored by git) to look at in a browser.</summary>
    [EnvironmentFact("PBIQ_WRITE_SAMPLES")]
    public void Writes_sample_reports_when_asked()
    {
        var dir = Path.Combine(Path.GetDirectoryName(GoldenPath())!, "..", "..", "..", "..", "artifacts", "html");
        Directory.CreateDirectory(dir);
        var rules = Enumerable.Range(1, 25)
            .Select(i => Rule($"DAX{i:000}", Categories.Dax, (Severity)(i % 3), example: "Total =\n    SUM ( Vendas[Valor] )")).ToList();
        var big = Typical(Layout) with
        {
            Problems = [.. rules.Select(r => new RuleSummary(r,
                Enumerable.Range(1, 80).Select(i => Finding(r, ObjectTypes.Column, $"Tabela {i % 40}", $"Coluna {i}")).ToList()))],
        };
        File.WriteAllText(Path.Combine(dir, "typical.html"), HtmlReportWriter.Write(Typical(Layout, measuresToFormat: 3)));
        File.WriteAllText(Path.Combine(dir, "no-layout.html"), HtmlReportWriter.Write(Typical(failures: [new RuleFailure("MOD002", "Erro")])));
        File.WriteAllText(Path.Combine(dir, "hostile.html"), HtmlReportWriter.Write(Hostile()));
        File.WriteAllText(Path.Combine(dir, "empty.html"), HtmlReportWriter.Write(Typical() with { Problems = [], Improvements = [], GoodPoints = [], Score = Score(100, reasons: []) }));
        File.WriteAllText(Path.Combine(dir, "big.html"), HtmlReportWriter.Write(big));
    }

    // ---- Review round 1 (QA, dev-senior, designer-ui) ----

    [Fact]
    public void Usage_not_evaluated_with_visuals_does_not_claim_there_are_no_visuals()
    {
        var report = Typical(Layout, failures: [new RuleFailure("USO001", "x")]);
        report = report with
        {
            Score = report.Score with
            {
                Categories = [.. report.Score.Categories.Select(c => c.Category == Categories.Usage
                    ? Category(Categories.Usage, null, CategoryStatus.NotEvaluated) : c)],
            },
        };
        var html = HtmlReportWriter.Write(report);
        Assert.DoesNotContain("não tem visuais", html);
        Assert.Contains("As regras de Uso no relatório não puderam rodar (veja Observações)", html);
        Assert.Contains("ou nenhuma das suas regras pôde rodar", html);
    }

    [Fact]
    public void Other_categories_not_evaluated_are_announced_in_the_header()
    {
        var report = Typical(Layout);
        report = report with
        {
            Score = report.Score with
            {
                Categories = [.. report.Score.Categories.Select(c => c.Category is Categories.Dax or Categories.Documentation
                    ? Category(c.Category, null, CategoryStatus.NotEvaluated) : c)],
            },
        };
        var header = HtmlReportWriter.Write(report).Split("</header>")[0];
        Assert.Contains("As categorias DAX e Documentação não foram avaliadas e não entram na nota.", header);
    }

    [Fact]
    public void Notices_carry_an_icon_and_a_hidden_level_word()
    {
        var html = HtmlReportWriter.Write(Typical());
        Assert.Matches("<p class=\"notice warn\"><svg class=\"icon\"[^>]*>.*?</svg><span class=\"sr\">Atenção: </span><span>Visuais não analisados", html);
        Assert.Matches("<p class=\"notice crit\"><svg class=\"icon\"[^>]*>.*?</svg><span class=\"sr\">Crítico: </span><span>A nota foi limitada", html);
    }

    [Theory]
    [InlineData(8, null)]
    [InlineData(9, "Mais 1 motivo")]
    [InlineData(10, "Mais 2 motivos")]
    public void Reasons_collapse_only_beyond_the_visible_limit(int count, string? summary)
    {
        var reasons = Enumerable.Range(1, count)
            .Select(i => new RuleDeduction($"DOC{i:000}", Categories.Documentation, Severity.Info, $"{i} itens", i, 1, false)).ToList();
        var report = Typical();
        var html = HtmlReportWriter.Write(report with { Score = report.Score with { Reasons = reasons } });
        if (summary is null) Assert.DoesNotContain("<details class=\"more\">", html);
        else Assert.Contains($"<summary>{summary}</summary>", html);
    }

    [Fact]
    public void Singular_texts()
    {
        var report = Typical() with { Problems = [Summary(Rule("DAX001", Categories.Dax, Severity.Error), 1)], Improvements = [], GoodPoints = ["Ok"] };
        var html = HtmlReportWriter.Write(report);
        Assert.Contains(">Mostrando 1 achado</p>", html);
        Assert.Contains("<summary>1 regra sem nenhum achado</summary>", html);
        Assert.Contains("'Mostrando 1 achado'", Assets.Js);
    }

    [Fact]
    public void Whole_model_and_missing_targets_are_written_without_repetition()
    {
        var rule = Rule("MOD001", Categories.Model, Severity.Warning);
        var report = Typical() with
        {
            Problems = [new RuleSummary(rule, [Finding(rule, ObjectTypes.Model, null, "Modelo"), Finding(rule, ObjectTypes.Model, null, "x") with { Target = null }])],
        };
        var html = HtmlReportWriter.Write(report);
        Assert.DoesNotContain("Modelo <span class=\"kind\">Modelo</span>", html);
        Assert.Contains("<li><span class=\"name\">Modelo</span> <span class=\"detail\">", html);
        Assert.Contains("<li><span class=\"name\">(sem objeto)</span>", html);
        Assert.Contains("<td data-label=\"Objeto\">(sem objeto)</td>", html);
    }

    [Theory]
    [InlineData(@"C:\Users\ana\OneDrive\Vendas.pbix", "Vendas.pbix")]
    [InlineData(@"C:\Users\ana\Projetos\Vendas.Report\", "Vendas.Report")]
    [InlineData("/home/ana/Vendas.Report/definition", "definition")]
    [InlineData("Vendas.pbix", "Vendas.pbix")]
    [InlineData(" ", "(caminho desconhecido)")]
    [InlineData(null, "(caminho desconhecido)")]
    public void Header_shows_only_the_layout_name_never_the_user_folder(string? path, string expected)
    {
        Assert.Equal(expected, HtmlReportWriter.LayoutName(path));
        var html = HtmlReportWriter.Write(Typical(Layout with { Path = path! }));
        Assert.Contains($"Layout lido: {expected} · ", html);
        Assert.DoesNotContain(@"\ana\", html);
        Assert.DoesNotContain("/ana/", html);
    }

    [Fact]
    public void Empty_version_and_path_do_not_leave_broken_text()
    {
        var report = Typical(Layout with { Path = "", SavedAt = default }) with { Meta = Meta with { ToolVersion = " ", FileName = "" } };
        var html = HtmlReportWriter.Write(report);
        Assert.Contains("PbiQuality (versão desconhecida) · Regras", html);
        Assert.Contains("Gerado neste computador pelo PbiQuality (versão desconhecida), sem usar a internet.", html);
        Assert.Contains("Layout lido: (caminho desconhecido) · .pbix (layout antigo) · 3 páginas", html);
        Assert.Contains("<h1>Relatório de qualidade – modelo sem nome</h1>", html);
        Assert.DoesNotContain("01/01/0001", html);
    }

    [Fact]
    public void Failures_show_the_rule_title_from_the_catalog()
    {
        var info = RuleCatalog.All[0].Info;
        var html = HtmlReportWriter.Write(Typical(failures: [new RuleFailure(info.Id, "boom"), new RuleFailure("XYZ999", "falhou")]));
        Assert.Contains($"<li><strong>{info.Id}</strong> (", html);
        Assert.Contains("<li><strong>XYZ999</strong>: <span class=\"muted\">detalhe técnico: falhou</span></li>", html);
    }

    // ---- Phase 6: light adjustments and band name ----

    private static RuleSummary Light(string id = "MOD010") => Summary(Rule(id, Categories.Model, Severity.Info), 2);

    [Fact]
    public void Visuals_without_fields_give_the_same_reason_as_the_app_even_if_a_usage_rule_failed()
    {
        var report = Typical(Layout with { FieldUses = 0 }, failures: [new RuleFailure("USO001", "x")]);
        report = report with
        {
            Score = report.Score with
            {
                Categories = [.. report.Score.Categories.Select(c => c.Category == Categories.Usage
                    ? Category(Categories.Usage, null, CategoryStatus.NotEvaluated) : c)],
            },
        };
        var html = HtmlReportWriter.Write(report);
        Assert.Contains("O relatório lido não tem visuais com campos: a categoria Uso no relatório não entra na nota.", html);
        Assert.Contains("O relatório lido não tem visuais com campos; fica fora da média.", html);
    }

    [Fact]
    public void Without_good_points_the_not_applicable_line_still_shows()
    {
        var html = HtmlReportWriter.Write(Typical() with { GoodPoints = [], RulesNotApplicable = 2 });
        Assert.Contains("2 regras não se aplicam a este modelo", Section(html, "bons"));
    }

    [Fact]
    public void Leve_and_melhoria_are_gray_with_their_own_icons_never_the_link_color()
    {
        var html = HtmlReportWriter.Write(Typical() with { Problems = [.. Typical().Problems, Light()] });

        Assert.Contains("<span class=\"sev s-light\">Leve</span>", html);
        Assert.Contains("<span class=\"sev s-improve\">Melhoria</span>", html);
        Assert.DoesNotContain("s-info", html);
        Assert.Matches(@"\.s-light, \.s-improve \{ color: var\(--text-2\); \}", Assets.Css);
    }

    [Theory]
    [InlineData(FindingKind.Problem, Severity.Error, "Crítico", 3)]
    [InlineData(FindingKind.Problem, Severity.Warning, "Atenção", 2)]
    [InlineData(FindingKind.Problem, Severity.Info, "Leve", 1)]
    [InlineData(FindingKind.Improvement, Severity.Info, "Melhoria", 0)]
    [InlineData(FindingKind.Improvement, Severity.Warning, "Melhoria", 0)]
    public void Each_kind_and_severity_has_one_word_and_rank(FindingKind kind, Severity severity, string word, int rank)
    {
        Assert.Equal(word, Labels.Group(kind, severity));
        Assert.Equal(rank, Labels.GroupRank(kind, severity));
    }

    [Fact]
    public void The_report_says_leve_and_melhoria_never_sugestao()
    {
        var html = HtmlReportWriter.Write(Typical() with { Problems = [.. Typical().Problems, Light()] });

        Assert.DoesNotContain("Sugestão", html);
        Assert.Contains("<option value=\"1\">Leve</option><option value=\"0\">Melhoria</option>", html);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "1 regra não se aplica a este modelo: não havia o que examinar, então não conta como ponto bom.")]
    [InlineData(3, "3 regras não se aplicam a este modelo: não havia o que examinar, então não contam como ponto bom.")]
    public void Good_points_say_how_many_rules_did_not_apply(int count, string? expected)
    {
        var html = HtmlReportWriter.Write(Typical() with { RulesNotApplicable = count });
        var good = Section(html, "bons");

        if (expected is null) Assert.DoesNotContain("não se aplica", good);
        else Assert.Contains(expected, good);
    }

    [Fact]
    public void Light_rules_get_their_own_subgroup_after_the_serious_ones()
    {
        var report = Typical() with { Problems = [.. Typical().Problems, Light()] };
        var ruins = Section(HtmlReportWriter.Write(report), "ruins");
        Assert.Contains("<div class=\"subgroup\" role=\"group\" aria-labelledby=\"ruins-leves\">", ruins);
        Assert.Contains("<h3 id=\"ruins-leves\">Ajustes leves <span class=\"count\">1 regra</span></h3>", ruins);
        Assert.Contains("Descontam pouco: 1 ponto por objeto, até 5 por regra, e menos em modelos grandes.", ruins);
        var group = ruins.IndexOf("class=\"subgroup\"", StringComparison.Ordinal);
        Assert.True(ruins.IndexOf("id=\"r-DOC001\"", StringComparison.Ordinal) < group);
        Assert.True(ruins.IndexOf("id=\"r-MOD010\"", StringComparison.Ordinal) > group);
    }

    [Fact]
    public void Without_light_rules_there_is_no_subgroup()
    {
        var ruins = Section(HtmlReportWriter.Write(Typical()), "ruins");
        Assert.DoesNotContain("subgroup", ruins);
        Assert.DoesNotContain("Ajustes leves", ruins);
    }

    [Fact]
    public void Only_light_rules_say_there_is_nothing_serious()
    {
        var ruins = Section(HtmlReportWriter.Write(Typical() with { Problems = [Light(), Light("MOD007")] }), "ruins");
        Assert.Contains("Nenhum problema crítico ou de atenção. Só ajustes leves", ruins);
        Assert.DoesNotContain("subgroup", ruins);
        Assert.Contains("id=\"r-MOD010\"", ruins);
        Assert.Contains("id=\"r-MOD007\"", ruins);
    }

    [Fact]
    public void Light_rules_still_appear_in_the_full_table()
    {
        static int Rows(QualityReport r) => Section(HtmlReportWriter.Write(r), "detalhe").Split("<tr data-sev=").Length - 1;
        Assert.Equal(Rows(Typical()) + 2, Rows(Typical() with { Problems = [.. Typical().Problems, Light()] }));
    }

    [Fact]
    public void A_group_of_measures_has_every_name_and_the_shared_dax()
    {
        var rule = RuleCatalog.All.Single(r => r.Info.Id == "DAX011").Info;
        var finding = new Finding(rule.Id, rule.Category, rule.Kind, rule.Severity, rule.Singular, "SUM ( v[x] )", new ObjectRef("Measure", "v", "a"))
        {
            Members = ["[a]", "[b]", "[c]", "[<d>]"], Dax = "SUM ( v[x] ) -- <b>",
        };
        var html = HtmlReportWriter.Write(Typical() with { Improvements = [new RuleSummary(rule, [finding])] });

        Assert.Contains("[a], [b], [c] e [&lt;d&gt;]", html);
        Assert.Contains(">4 medidas<", html);
        Assert.Contains("<summary>Ver o DAX em comum</summary><pre><code>SUM ( v[x] ) -- &lt;b&gt;</code></pre></details>", html);
        Assert.Contains("1 grupo de medidas com o mesmo DAX", html);
        Assert.Contains("[a], [b], [c] e [&lt;d&gt;]", Section(html, "detalhe"));
    }

    [Fact]
    public void A_crowded_page_says_its_report_its_visuals_and_that_the_limit_is_a_reference()
    {
        var rule = RuleCatalog.All.Single(r => r.Info.Id == "USO006").Info;
        var finding = new Finding(rule.Id, rule.Category, rule.Kind, rule.Severity, rule.Singular, "16 visuais", new ObjectRef("Page", "Vendas.pbix", "Home"))
        {
            Breakdown = ["Cartão: 13", "Matriz: 3"],
        };
        var html = HtmlReportWriter.Write(Typical() with { Improvements = [new RuleSummary(rule, [finding, finding])] });

        Assert.Contains(" (Vendas.pbix)<", html);
        Assert.Contains("<summary>Ver os visuais da página</summary><p>Cartão: 13 · Matriz: 3</p>", html);
        Assert.Equal(2, html.Split("é uma referência, não uma regra").Length);
        Assert.DoesNotContain("<option value=\"Vendas.pbix\">", html); // a report is not a table
    }

    [Fact]
    public void The_lowest_band_is_never_called_critical()
    {
        Assert.Equal("Insuficiente", Labels.Band(ScoreBand.Insufficient));
        var html = HtmlReportWriter.Write(Typical() with { Score = Score(40) });
        Assert.Contains("Insuficiente</p>", Section(html, "nota"));
        Assert.Contains("(faixa abaixo de 50)", html);
        Assert.DoesNotContain("Crítico</p>", Section(html, "nota"));
    }

    [Fact]
    public void Every_band_class_used_by_the_bars_exists_in_the_stylesheet()
    {
        var html = HtmlReportWriter.Write(Typical() with { Score = Score(40, categories:
        [
            Category(Categories.Usage, 95), Category(Categories.Dax, 80), Category(Categories.Model, 60), Category(Categories.Documentation, 40),
        ]) });
        foreach (var css in new[] { "b-excellent", "b-good", "b-attention", "b-insufficient" })
        {
            Assert.Contains($"class=\"bar {css}\"", Section(html, "nota"));
            Assert.Matches($@"\.{css}\s*[,{{]", Assets.Css);
        }
    }

    [Fact]
    public void Band_texts_follow_the_scoring_rule()
    {
        Assert.Equal((90, 100), HtmlReportWriter.BandLimits(ScoreBand.Excellent));
        Assert.Equal((75, 89), HtmlReportWriter.BandLimits(ScoreBand.Good));
        Assert.Equal((50, 74), HtmlReportWriter.BandLimits(ScoreBand.NeedsAttention));
        Assert.Equal((0, 49), HtmlReportWriter.BandLimits(ScoreBand.Insufficient));
        Assert.Contains("Faixas: 90 a 100 Excelente, 75 a 89 Bom, 50 a 74 Precisa de atenção, abaixo de 50 Insuficiente.", HtmlReportWriter.Write(Typical()));
    }

    [Theory]
    [InlineData("a { }</style><script>")]
    [InlineData("x = 1; <!-- y")]
    public void Assets_that_would_end_their_element_are_refused(string text) =>
        Assert.Throws<InvalidOperationException>(() => Assets.Validate("t", text));

    [Fact]
    public void Assets_are_ascii_with_lf_line_endings()
    {
        Assert.Equal("a\nb\nc", Assets.Validate("t", "a\r\nb\rc"));
        Assert.True(Assets.Js.All(c => c < 128), "report.js must be ASCII (its CSP hash depends on the exact bytes)");
        Assert.True(Assets.Css.All(c => c < 128), "report.css must be ASCII");
        var print = Assets.Css[Assets.Css.IndexOf("@media print", StringComparison.Ordinal)..];
        Assert.Contains("#f-vazio", print);
        Assert.Contains(".filters", print);
    }

    private static string Footer(string html) => html[html.IndexOf("<footer>", StringComparison.Ordinal)..html.IndexOf("</footer>", StringComparison.Ordinal)];

    private static string Section(string html, string id)
    {
        var start = html.IndexOf($"<section id=\"{id}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Section {id} not found");
        var end = html.IndexOf("</section>", start, StringComparison.Ordinal);
        return html[start..end];
    }
}
