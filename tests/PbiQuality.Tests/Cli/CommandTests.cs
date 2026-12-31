using System.IO;
using System.Security.Cryptography;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Cli;
using PbiQuality.Core;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.Cli;

/// <summary>The command from the arguments to the exit code, on a small project in a temporary folder.</summary>
public sealed class CommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pbiq & ção ").FullName;
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();

    public CommandTests()
    {
        Write(@"proj\Vendas.pbip", """{ "artifacts": [ { "report": { "path": "Vendas.Report" } } ] }""");
        Report("Vendas", "Total");
        Write(@"proj\Vendas.SemanticModel\definition\database.tmdl", "database\n\tcompatibilityLevel: 1606\n");
        Write(@"proj\Vendas.SemanticModel\definition\model.tmdl", "model Model\n\tculture: pt-BR\n\nref table Vendas\n");
        Write(ModelFile,
            "table Vendas\n\n\tmeasure Total = SUM ( Vendas[Valor] )\n\t\tformatString: #,0\n\n\tmeasure Extra = IFERROR ( [Total], 0 )\n\t\tformatString: #,0\n\n"
            + "\tcolumn Valor\n\t\tdataType: double\n\t\tsummarizeBy: none\n\t\tsourceColumn: Valor\n\n\tpartition Vendas = m\n\t\tmode: import\n\t\tsource = let x = 1 in x\n");
    }

    private const string ModelFile = @"proj\Vendas.SemanticModel\definition\tables\Vendas.tmdl";

    public void Dispose() => Directory.Delete(_root, true);

    private string At(string path) => Path.Combine(_root, path);
    private string Data(string folder) => At(Path.Combine("dados", folder));

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllText(At(path), text);
    }

    private void Report(string name, string measure, string model = "Vendas", string kind = "Measure")
    {
        Write($@"proj\{name}.Report\definition.pbir", $$"""{ "version": "4.0", "datasetReference": { "byPath": { "path": "../{{model}}.SemanticModel" } } }""");
        Write($@"proj\{name}.Report\definition\pages\p1\page.json", """{ "name": "p1", "displayName": "Início" }""");
        Write($@"proj\{name}.Report\definition\pages\p1\visuals\v1\visual.json",
            $$"""{ "name": "v1", "visual": { "visualType": "card", "query": { "queryState": { "Values": { "projections": [ { "field": { "{{kind}}": { "Expression": { "SourceRef": { "Entity": "Vendas" } }, "Property": "{{measure}}" } } } ] } } } } }""");
    }

    private Task<int> Run(params string[] args) => new Command(_out, _error, new IgnoreStore(Data("ignored")), new ReportListStore(Data("report-lists")),
        new ReportService(), () => new DateTime(2026, 12, 28, 10, 0, 0), "9.9.9").RunAsync(args);

    private string Everything => _out + "\n" + _error;

    private Dictionary<string, string> Tree() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
        .ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f).Ticks + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

    private Task Ignore(string rule, string table, string name) => new IgnoreStore(Data("ignored")).ChangeAsync(At(@"proj\Vendas.pbip"),
        _ => [new IgnoredFinding(rule, new ObjectRef("Measure", table, name), "motivo", new DateTime(2026, 12, 1))]);

    [Fact]
    public async Task Says_the_score_and_what_was_not_evaluated_and_changes_nothing()
    {
        await Ignore("DAX003", "Vendas", "Extra");
        var before = Tree();

        Assert.Equal(ExitCodes.Ok, await Run(At("proj")));

        var lines = _out.ToString().TrimEnd().Split(Environment.NewLine);
        Assert.Equal("PbiQuality 9.9.9 · Vendas.pbip", lines[0]);
        Assert.Equal("Lido dos arquivos do projeto, sem o Power BI Desktop.", lines[1]);
        Assert.Matches(@"^Nota \d+ \(.+, parcial\) · Uso no relatório \d+ · DAX \d+ \(parcial\) · Modelo \d+ · Documentação \d+$", lines[2]);
        Assert.Matches(@"^0 críticos · \d+ de atenção · \d+ leves? · \d+ melhorias?$", lines[3]);
        Assert.StartsWith("1 achado ignorado não entra na nota.", lines[4]);
        Assert.Equal("Não avaliado sem o Power BI Desktop: erros nas medidas.", lines[5]);
        Assert.Equal(6, lines.Length);
        Assert.Equal("", _error.ToString());
        Assert.Equal(before, Tree());
    }

    [Theory]
    [InlineData("proj")]
    [InlineData(@"proj\Vendas.pbip")]
    [InlineData(@"proj\VENDAS.PBIP")]
    [InlineData("proj\\\"")] // "C:\…\proj\" as Windows hands it over
    public async Task The_ignored_findings_are_the_ones_of_the_window(string project)
    {
        await Ignore("DAX003", "Vendas", "Extra");
        await Run(At(project));
        Assert.Contains("1 achado ignorado", Everything);

        _out.GetStringBuilder().Clear();
        await Run(At(project), "--sem-ignorados");
        Assert.DoesNotContain("ignorado", Everything);
    }

    [Fact]
    public async Task A_damaged_list_of_ignored_findings_is_said_and_left_alone()
    {
        await Ignore("DAX003", "Vendas", "Extra");
        File.WriteAllText(Directory.GetFiles(Data("ignored")).Single(), "{ estragado");
        var before = Tree();

        Assert.Equal(ExitCodes.Ok, await Run(At("proj")));
        Assert.Contains("os achados ignorados neste computador não foram usados (a lista guardada está danificada)", _error.ToString());
        Assert.DoesNotContain("Nenhum achado ignorado", _out.ToString());
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task The_html_goes_where_asked_and_replaces_only_a_report()
    {
        var html = At(@"saída nova\Vendas & cia.html");
        Assert.Equal(ExitCodes.Ok, await Run(At("proj"), "--html", html));
        Assert.Contains("Lido dos arquivos do projeto", File.ReadAllText(html));
        Assert.Contains($"Relatório: {html}", _out.ToString());
        Assert.Equal(ExitCodes.Ok, await Run(At("proj"), "--html=" + html));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(html)!));

        File.WriteAllText(html, "<html>meu site</html>");
        Assert.Equal(ExitCodes.HtmlNotSaved, await Run(At("proj"), "--html", html));
        Assert.Equal("<html>meu site</html>", File.ReadAllText(html));
        Assert.Contains("já existe e não é um relatório do PbiQuality", _error.ToString());
    }

    [Theory]
    [InlineData(@"proj\Vendas.Report\x.html", "não pode ficar dentro da pasta Vendas.Report")]
    [InlineData(@"proj\Vendas.SemanticModel\definition\x.html", "não pode ficar dentro da pasta Vendas.SemanticModel")]
    [InlineData("proj", "é uma pasta")]
    [InlineData(@"proj\Vendas.pbip", "não é um relatório do PbiQuality")]
    [InlineData(@"proj\Vendas.pbip\x.html", "Não foi possível gravar x.html")]
    public async Task The_html_never_touches_the_project(string path, string expected)
    {
        var before = Tree();
        Assert.Equal(ExitCodes.HtmlNotSaved, await Run(At("proj"), "--html", At(path)));
        Assert.Contains(expected, _error.ToString());
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task The_html_never_enters_the_project_through_a_link()
    {
        // A junction needs no permission, unlike a symbolic link.
        var link = At("atalho");
        using (var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, At(@"proj\Vendas.Report")])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!) await make.WaitForExitAsync();
        Assert.True(Directory.Exists(link));

        Assert.Equal(ExitCodes.HtmlNotSaved, await Run(At("proj"), "--html", At(@"atalho\sub\x.html")));
        Assert.Contains("não pode ficar dentro da pasta Vendas.Report", _error.ToString());
        Directory.Delete(link);
    }

    [Fact]
    public void A_file_that_appeared_during_the_analysis_is_kept()
    {
        var html = HtmlFile.Check(At("a.html"));
        File.WriteAllText(html, "meu");
        Assert.Throws<HtmlFileException>(() => HtmlFile.Save(html, "novo"));
        Assert.Equal("meu", File.ReadAllText(html));
    }

    [Fact]
    public async Task The_limits_asked_for_decide_the_exit_code()
    {
        Assert.Equal(ExitCodes.Ok, await Run(At("proj"), "--falhar-abaixo-de", "0", "--falhar-com-critico"));
        Assert.Contains("Erros nas medidas só aparecem com o Power BI Desktop.", _out.ToString());
        Assert.Equal(ExitCodes.Failed, await Run(At("proj"), "--falhar-abaixo-de", "100"));
        Assert.Matches(@"Reprovado: a nota \d+ está abaixo de 100\.", _error.ToString());

        Report("Vendas", "Sumiu");
        _error.GetStringBuilder().Clear();
        Assert.Equal(ExitCodes.Ok, await Run(At("proj")));
        Assert.Equal(ExitCodes.Failed, await Run(At("proj"), "--falhar-com-critico"));
        Assert.Equal("Reprovado: 1 problema crítico (USO005).", _error.ToString().Trim());
    }

    [Fact]
    public async Task Another_report_of_the_model_counts_and_the_ones_of_the_window_are_mentioned()
    {
        Report("Diretoria", "Extra");
        await new ReportListStore(Data("report-lists")).ChangeAsync(At(@"proj\Vendas.pbip"), c => c.With(At(@"proj\Diretoria.Report")));

        Assert.Equal(ExitCodes.Ok, await Run(At(@"proj\Vendas.pbip"), "--html", At("a.html")));
        Assert.Contains("mais 1 relatório na lista. O que só ele usa aparece aqui como não usado: indique com --relatorio.", _out.ToString());
        Assert.Contains("id=\"r-USO002\"", File.ReadAllText(At("a.html")));

        _out.GetStringBuilder().Clear();
        Assert.Equal(ExitCodes.Ok, await Run(At(@"proj\Vendas.pbip"), "--html", At("a.html"), "--relatorio", At(@"proj\Diretoria.Report"), "--relatorio", At(@"proj\Vendas.Report")));
        Assert.DoesNotContain("na lista", _out.ToString());
        Assert.DoesNotContain("id=\"r-USO002\"", File.ReadAllText(At("a.html")));
        Assert.Contains("2 relatórios lidos", File.ReadAllText(At("a.html")));
    }

    [Fact]
    public async Task A_report_that_cannot_be_read_never_passes()
    {
        Report("Outro", "Total", model: "Outro");
        Directory.CreateDirectory(At(@"proj\Outro.SemanticModel"));

        Assert.Equal(ExitCodes.NotRead, await Run(At(@"proj\Vendas.pbip"), "--relatorio", At(@"proj\Outro.Report"), "--html", At("a.html")));
        Assert.Contains("Não foi possível ler o relatório Outro.Report: ele usa outro modelo (Outro.SemanticModel)", _error.ToString());
        Assert.Equal(ExitCodes.NotRead, await Run(At(@"proj\Vendas.pbip"), "--relatorio", At("nada.pbix")));
        Assert.Contains("nada.pbix", _error.ToString());
        Assert.False(File.Exists(At("a.html")));
    }

    [Fact]
    public async Task Only_the_model_leaves_the_usage_out()
    {
        Assert.Equal(ExitCodes.Ok, await Run(At(@"proj\Vendas.SemanticModel")));
        Assert.Contains("Uso no relatório não avaliada", _out.ToString());
        Assert.Contains("Nenhum relatório lido: o uso no relatório não foi avaliado.", _out.ToString());
        Assert.Contains("Achados ignorados não usados", _out.ToString());
        Assert.DoesNotContain("Nenhum achado ignorado", _out.ToString());
    }

    [Fact]
    public async Task The_queries_are_judged_without_showing_what_is_written_in_them()
    {
        Write(@"proj\Vendas.SemanticModel\definition\expressions.tmdl",
            "expression SenhaApi = \"S3gredo\" meta [IsParameterQuery=true, Type=\"Text\"]\n\tlineageTag: 1\n\nexpression Quebrada = let a = \"S3gredo\n\tlineageTag: 2\n");
        Assert.Equal(ExitCodes.Ok, await Run(At("proj"), "--html", At("a.html")));
        Assert.Contains("1 consulta do Power Query não pôde ser lida: os problemas dela não foram verificados.", _out.ToString());
        var html = File.ReadAllText(At("a.html"));
        Assert.Contains("1 consulta com senha ou chave escrita", html);
        Assert.DoesNotContain("S3gredo", _out.ToString() + _error + html);
    }

    [Fact]
    public async Task What_cannot_be_read_is_explained()
    {
        Write("a.pbix", "");
        Assert.Equal(ExitCodes.NotRead, await Run(At("a.pbix")));
        Assert.Contains("só o Power BI Desktop abre o modelo", _error.ToString());

        File.AppendAllText(At(ModelFile), "\n\tcoisaerrada x\n");
        Assert.Equal(ExitCodes.NotRead, await Run(At("proj")));
        Assert.Matches(@"Não foi possível ler o modelo: tables\\Vendas\.tmdl, linha \d+: esta linha não pôde ser entendida\.", _error.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Theory]
    [InlineData("Falta o projeto", "--falhar-com-critico")]
    [InlineData("Opção desconhecida: --hmtl.", "p", "--hmtl", "x")]
    [InlineData("Opção desconhecida: --sem-ignorados=1.", "p", "--sem-ignorados=1")]
    [InlineData("Falta o valor de --html.", "p", "--html")]
    [InlineData("Falta o valor de --html.", "p", "--html", "--sem-ignorados")]
    [InlineData("Falta o valor de --html.", "p", "--html=")]
    [InlineData("--html aparece mais de uma vez.", "p", "--html", "a", "--html", "b")]
    [InlineData("precisa de um número inteiro de 0 a 100, não \"101\"", "p", "--falhar-abaixo-de", "101")]
    [InlineData("precisa de um número inteiro de 0 a 100, não \"-1\"", "p", "--falhar-abaixo-de", "-1")]
    [InlineData("precisa de um número inteiro de 0 a 100, não \"7,5\"", "p", "--falhar-abaixo-de", "7,5")]
    [InlineData("Só um projeto por vez", "C:\\meus", "projetos")]
    [InlineData("Tire a barra do fim do caminho entre aspas", "C:\\a b\" --html C:\\c", "d.html")]
    public async Task A_wrong_option_is_explained(string expected, params string[] args)
    {
        Assert.Equal(ExitCodes.BadOption, await Run(args));
        Assert.Contains(expected, _error.ToString());
        Assert.Contains("pbiq --ajuda", _error.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Theory]
    [InlineData("--ajuda", ExitCodes.Ok, "Códigos de saída")]
    [InlineData("--help", ExitCodes.Ok, "Códigos de saída")]
    [InlineData("--versao", ExitCodes.Ok, "PbiQuality 9.9.9")]
    [InlineData("--version", ExitCodes.Ok, "PbiQuality 9.9.9")]
    [InlineData(null, ExitCodes.BadOption, "Uso:")]
    public async Task Help_and_version(string? arg, int code, string expected)
    {
        Assert.Equal(code, await Run(arg is null ? [] : [arg]));
        Assert.Contains(expected, _out.ToString());
    }

    [Theory]
    [InlineData(@"p1\visuals\v2\visual.json", """{ "name": "v2", "name": "v2", "visual": { "visualType": "card" } }""")]
    [InlineData(@"p1\page.json", """{ "name": "p1", "displayName": "Início \ud83d" }""")]
    public async Task What_only_fails_when_opened_is_a_part_not_read(string file, string json)
    {
        Write($@"proj\Vendas.Report\definition\pages\{file}", json);

        Assert.Equal(ExitCodes.Ok, await Run(At("proj")));
        Assert.Contains("1 parte do relatório não pôde ser lida: campos usados nelas podem aparecer como não usados.", _out.ToString());
        Assert.Equal("", _error.ToString());
    }

    [Fact]
    public async Task A_report_with_nothing_read_does_not_make_everything_unused()
    {
        Write(@"proj\Vendas.Report\definition\pages\p1\visuals\v1\visual.json", """{ "name": "v1", "name": "v1", "visual": { "visualType": "card" } }""");

        Assert.Equal(ExitCodes.NotRead, await Run(At("proj")));
        Assert.Equal("Não foi possível ler o relatório Vendas.Report: nenhum visual pôde ser lido. O formato do arquivo pode ser novo para esta versão.", _error.ToString().Trim());
    }

    [Fact]
    public async Task A_bug_has_its_own_code()
    {
        var command = new Command(_out, _error, new IgnoreStore(Data("ignored")), new ReportListStore(Data("report-lists")), new Broken(), () => default, "1");
        Assert.Equal(ExitCodes.Unexpected, await command.RunAsync([At("proj")]));
        Assert.Contains("Erro inesperado (InvalidOperationException): bug", _error.ToString());
    }

    [Fact]
    public async Task A_rule_that_failed_never_passes()
    {
        var command = new Command(_out, _error, new IgnoreStore(Data("ignored")), new ReportListStore(Data("report-lists")), new ReportService(), () => default, "1",
            (context, accepted, meta) =>
            {
                var (run, report) = QualityEvaluation.Of(context, accepted, meta);
                return new QualityEvaluation(run with { Failures = [new RuleFailure("DAX001", "x")] }, report);
            });
        Assert.Equal(ExitCodes.NotRead, await command.RunAsync([At("proj"), "--falhar-abaixo-de", "0"]));
        Assert.Contains("1 regra não pôde ser avaliada: DAX001.", _error.ToString());
    }

    private sealed class Broken : IReportService
    {
        public string? Locate(PowerBiInstance instance) => null;
        public Task<ReportTarget> ResolveAsync(string path, string? own) => Task.FromResult(new ReportTarget(path));
        public Task<ReportUsage> ReadAsync(string path, CancellationToken cancellationToken = default) => throw new InvalidOperationException("bug");
    }
}
