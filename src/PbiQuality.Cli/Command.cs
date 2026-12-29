using System.Globalization;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Files;
using PbiQuality.Html;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;

namespace PbiQuality.Cli;

/// <summary>
/// The whole command. Only reads, except for the HTML the user asked for: the stores are asked for what the window kept, never
/// told to change it, and no history is written.
/// </summary>
/// <param name="output">What the user reads when it works.</param>
/// <param name="error">Why it did not.</param>
/// <param name="evaluate">Replaced in tests, for a rule that fails.</param>
public sealed class Command(
    TextWriter output, TextWriter error, IIgnoreStore ignores, IReportListStore reportLists, IReportService reports, Func<DateTime> clock, string version,
    Func<RuleContext, IReadOnlyList<IgnoredFinding>, ReportMetadata, QualityEvaluation>? evaluate = null)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <returns>One of <see cref="ExitCodes"/>. Never throws.</returns>
    public async Task<int> RunAsync(IReadOnlyList<string> args)
    {
        var help = "pbiq --ajuda";
        try
        {
            if (CompareOptions.AreIn(args))
            {
                help = "pbiq comparar --ajuda";
                if (CommandOptions.AsksHelp(args)) return Say(CompareOptions.Help, ExitCodes.Ok);
                if (!CommandOptions.AsksVersion(args)) return await new CompareCommand(output, error, version).RunAsync(CompareOptions.Parse(args));
            }
            if (CommandOptions.AsksHelp(args)) return Say(CommandOptions.Help, ExitCodes.Ok);
            if (CommandOptions.AsksVersion(args)) return Say($"PbiQuality {version}", ExitCodes.Ok);
            if (args.Count == 0) return Say(CommandOptions.Help, ExitCodes.BadOption);
            return await RunAsync(CommandOptions.Parse(args));
        }
        catch (CommandOptionException ex) { return Fail($"{ex.Message} Veja as opções com {help}.", ExitCodes.BadOption); }
        catch (HtmlFileException ex) { return Fail(ex.Message, ExitCodes.HtmlNotSaved); }
        catch (ProjectFileException ex) { return Fail(ex.Message, ExitCodes.NotRead); }
        catch (ProjectModelException ex) { return Fail(ProjectReader.Explain(ex), ExitCodes.NotRead); }
        catch (Exception ex) { return Fail($"Erro inesperado ({ex.GetType().Name}): {ex.Message}", ExitCodes.Unexpected); }
    }

    private async Task<int> RunAsync(CommandOptions options)
    {
        var project = ProjectFiles.Locate(options.Project);
        var html = options.Html is null ? null : HtmlFile.Check(options.Html);
        var model = ProjectReader.Model(project);

        output.WriteLine($"PbiQuality {version} · {Path.GetFileName(project.File)}");
        output.WriteLine(WithoutDesktop.ReadFrom + ".");

        if (await ReadReportsAsync(project, options.Reports) is not { } usages) return ExitCodes.NotRead;
        var usage = usages.Count == 0 ? null : UsageAnalyzer.Analyze(model, usages, []);
        var isWindowProject = project.File.EndsWith(".pbip", StringComparison.OrdinalIgnoreCase);
        var accepted = options.NoIgnored || !isWindowProject ? [] : await IgnoredAsync(project.File);

        var meta = new ReportMetadata(project.Name, clock(), version);
        var (run, report) = (evaluate ?? QualityEvaluation.Of)(new RuleContext(model, usage), accepted ?? [], meta);
        Summarize(run, report, usage, saysIgnored: !options.NoIgnored && isWindowProject && accepted is not null);
        if (!options.NoIgnored && !isWindowProject)
            output.WriteLine("Achados ignorados não usados: a janela os guarda pelo arquivo .pbip. Indique o .pbip para usá-los.");
        await WarnAboutOtherReportsAsync(project, options.Reports);
        if (html is not null)
        {
            HtmlFile.Save(html, HtmlReportWriter.Write(report));
            output.WriteLine($"Relatório: {html}");
        }
        return Judge(options, run, report);
    }

    /// <summary>The report of the project and the ones asked for; null when one cannot be read, after saying why.</summary>
    private async Task<IReadOnlyList<ReportUsage>?> ReadReportsAsync(ProjectLocation project, IReadOnlyList<string> others)
    {
        var read = new List<ReportUsage>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in others.Prepend(project.ReportFolder).OfType<string>())
        {
            string? problem;
            try
            {
                var target = await reports.ResolveAsync(Path.GetFullPath(path), project.ReportFolder);
                if (!paths.Add(target.Path)) continue;
                problem = target.Problem;
                if (problem is null)
                {
                    var usage = await reports.ReadAsync(target.Path);
                    if (usage.Uses.Count == 0 && usage.UnreadableParts > 0) problem = "nenhum visual pôde ser lido. O formato do arquivo pode ser novo para esta versão.";
                    else read.Add(usage);
                }
            }
            catch (Exception ex) when (ex is ReportFileException or FormatException or ArgumentException or NotSupportedException or PathTooLongException) { problem = ex.Message; }
            if (problem is null) continue;
            error.WriteLine($"Não foi possível ler o relatório {Path.GetFileName(Path.TrimEndingDirectorySeparator(path))}: {problem}");
            return null;
        }
        return read;
    }

    /// <summary>Null when the list cannot be read, after saying so: then every finding counts.</summary>
    private async Task<IReadOnlyList<IgnoredFinding>?> IgnoredAsync(string file)
    {
        try { return await ignores.LoadAsync(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Atenção: os achados ignorados neste computador não foram usados ({ex.Message.TrimEnd('.')}).");
            return null;
        }
    }

    /// <summary>The window reads the reports of its list; the command only what it is told. Said, because the results differ.</summary>
    private async Task WarnAboutOtherReportsAsync(ProjectLocation project, IReadOnlyList<string> asked)
    {
        int others;
        try
        {
            var kept = await reportLists.LoadAsync(project.File);
            others = kept.Added.Count(k => !asked.Any(a => string.Equals(Path.GetFullPath(a), k, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // only a hint
        if (others > 0)
            output.WriteLine($"Na janela, este projeto tem mais {Count(others, "relatório", "relatórios")} na lista. O que só {(others == 1 ? "ele usa" : "eles usam")} aparece aqui como não usado: indique com --relatorio.");
    }

    private void Summarize(RuleRun run, QualityReport report, UsageAnalysis? usage, bool saysIgnored)
    {
        var score = report.Score;
        var overall = score.Overall is { } value ? $"Nota {value} ({Labels.Band(ScoreRules.BandOf(value))}{(score.Categories.Any(c => c.Status == CategoryStatus.Partial) ? ", parcial" : "")})" : "Sem nota";
        output.WriteLine($"{overall} · " + string.Join(" · ", score.Categories.Select(c =>
            $"{Labels.Category(c.Category)} {(c.Score is { } s ? s.ToString(PtBr) : "não avaliada")}{(c.Status == CategoryStatus.Partial ? " (parcial)" : "")}")));

        var bySeverity = report.Problems.ToLookup(p => p.Rule.Severity, p => p.Count);
        output.WriteLine(string.Join(" · ",
            Count(bySeverity[Severity.Error].Sum(), "crítico", "críticos"),
            $"{N(bySeverity[Severity.Warning].Sum())} de atenção",
            Count(bySeverity[Severity.Info].Sum(), "leve", "leves"),
            Count(report.Improvements.Sum(i => i.Count), "melhoria", "melhorias")));

        if (saysIgnored)
        {
            output.WriteLine(report.Ignored.Count == 0 ? "Nenhum achado ignorado neste computador."
                : $"{Labels.IgnoredNote(report.Ignored.Count, score.Overall, report.ScoreWithIgnored?.Overall)}");
        }
        if (usage is null) output.WriteLine("Nenhum relatório lido: o uso no relatório não foi avaliado.");
        if (usage is { UnreadableParts: > 0 })
            output.WriteLine($"{Count(usage.UnreadableParts, "parte do relatório não pôde ser lida", "partes do relatório não puderam ser lidas")}: campos usados nelas podem aparecer como não usados.");
        if (report.Queries?.UnreadableText is { } unreadable) output.WriteLine(unreadable);
        if (run.NotEvaluated.Any(n => n.Reason == NotEvaluatedReason.NoQueries)) output.WriteLine("As consultas do Power Query não puderam ser lidas: nada foi verificado nelas.");
        if (report.WithoutDesktop is { Short.Count: > 0 } without)
            output.WriteLine($"{WithoutDesktop.Heading}: {string.Join(", ", without.Short)}.");
    }

    private int Judge(CommandOptions options, RuleRun run, QualityReport report)
    {
        if (run.Failures.Count > 0)
            return Fail($"{Count(run.Failures.Count, "regra não pôde ser avaliada", "regras não puderam ser avaliadas")}: {string.Join(", ", run.Failures.Select(f => f.RuleId))}.", ExitCodes.NotRead);

        var failed = false;
        if (options.FailUnder is { } limit)
        {
            if (report.Score.Overall is not { } score) return Fail("Não há nota para comparar com o limite: o modelo não tem o que avaliar.", ExitCodes.NotRead);
            if (score < limit)
            {
                failed = true;
                error.WriteLine($"Reprovado: a nota {score} está abaixo de {limit}.");
            }
        }
        if (options.FailOnCritical)
        {
            var critical = run.Findings.Where(f => f.Severity == Severity.Error).Select(f => f.RuleId).ToList();
            if (critical.Count > 0)
            {
                failed = true;
                error.WriteLine($"Reprovado: {Count(critical.Count, "problema crítico", "problemas críticos")} ({string.Join(", ", critical.Distinct())}).");
            }
            else output.WriteLine("Nenhum problema crítico no que foi avaliado. Erros nas medidas só aparecem com o Power BI Desktop.");
        }
        return failed ? ExitCodes.Failed : ExitCodes.Ok;
    }

    private int Say(string text, int code)
    {
        output.WriteLine(text);
        return code;
    }

    private int Fail(string text, int code)
    {
        error.WriteLine(text);
        return code;
    }

    private static string N(int value) => value.ToString("N0", PtBr);

    private static string Count(int value, string singular, string plural) => $"{N(value)} {(value == 1 ? singular : plural)}";
}
