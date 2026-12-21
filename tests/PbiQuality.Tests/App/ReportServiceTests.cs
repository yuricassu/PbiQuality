using System.IO;
using PbiQuality.App.Services;
using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.App;

/// <summary>Finding and reading a PBIP project on disk (temporary folders, never a real project).</summary>
public sealed class ReportServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pbiq-pbip-" + Guid.NewGuid().ToString("N"));

    public ReportServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private const string Visual = """
        {"name":"a","visual":{"visualType":"card","query":{"queryState":{"Values":{"projections":[
          {"field":{"Measure":{"Expression":{"SourceRef":{"Entity":"medidas"}},"Property":"venda_total"}}}]}}}}}
        """;

    private void PbirReport(string folder)
    {
        Write($@"{folder}\definition\report.json", "{}");
        Write($@"{folder}\definition\pages\p1\page.json", """{"name":"p1","displayName":"Resumo"}""");
        Write($@"{folder}\definition\pages\p1\visuals\a\visual.json", Visual);
    }

    [Fact]
    public async Task The_file_the_folder_and_the_project_folder_are_the_same_report()
    {
        PbirReport(@"p\Vendas.Report");
        var pbip = Write(@"p\Vendas.pbip", "{}");
        var folder = Path.Combine(_root, "p", "Vendas.Report");
        var pbir = Write(@"p\Vendas.Report\definition.pbir", "{}");
        var service = new ReportService();

        foreach (var path in new[] { pbip, pbir, folder, folder + Path.DirectorySeparatorChar, Path.Combine(_root, "p") })
            Assert.Equal(new ReportTarget(folder), await service.ResolveAsync(path, null));
        Assert.Equal(folder, (await service.ReadAsync(pbir)).Path);
        Assert.Equal(new ReportTarget("nao existe.pbix"), await service.ResolveAsync("nao existe.pbix", pbip));
    }

    [Fact]
    public async Task Why_a_file_cannot_be_read_is_in_portuguese_and_without_its_folder()
    {
        async Task<ReportFileException> Fails(string path)
        {
            var ex = await Assert.ThrowsAsync<ReportFileException>(() => new ReportService().ReadAsync(path));
            Assert.DoesNotContain(_root, ex.Message);
            return ex;
        }
        var file = Write("Preso.pbix", "isto não é um zip");

        Assert.Equal("o arquivo está danificado ou não é um relatório do Power BI.", (await Fails(file)).Message);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal("outro programa está usando o arquivo. Feche-o e tente de novo.", (await Fails(file)).Message);
        var missing = await Fails(Path.Combine(_root, "Sumiu.pbix"));
        Assert.Equal((true, "o arquivo Sumiu.pbix não está mais neste lugar."), (missing.IsMissing, missing.Message));
    }

    [Fact]
    public async Task A_cancelled_reading_stops()
    {
        PbirReport("Vendas.Report");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportService().ReadAsync(Path.Combine(_root, "Vendas.Report"), new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task A_project_report_of_another_model_folder_is_refused()
    {
        void Report(string name, string reference)
        {
            PbirReport($"{name}.Report");
            Write($@"{name}.Report\definition.pbir", $$"""{"version":"4.0","datasetReference":{{reference}}}""");
        }
        Report("Vendas", """{"byPath":{"path":"../Vendas.SemanticModel"}}""");
        Report("Diretoria", """{"byPath":{"path":"../vendas.SemanticModel/"}}""");
        Report("Outro", """{"byPath":{"path":"../Outro.SemanticModel"}}""");
        Report("Publicado", """{"byConnection":{"connectionString":"x"}}""");
        Report("Estranho", "7");
        var service = new ReportService();
        async Task<string?> ProblemOf(string name, string own = "Vendas") =>
            (await service.ResolveAsync(Path.Combine(_root, name + ".Report"), Path.Combine(_root, own + ".Report"))).Problem;

        Assert.Equal("ele usa outro modelo (Outro.SemanticModel), não o que está aberto.", await ProblemOf("Outro"));
        Assert.Null(await ProblemOf("Diretoria"));
        Assert.Null(await ProblemOf("Publicado"));
        Assert.Null(await ProblemOf("Estranho"));
        Assert.Null(await ProblemOf("Outro", own: "Publicado")); // not known: not refused
    }

    [Fact]
    public void A_pbip_finds_the_report_folder_it_declares_even_with_another_name()
    {
        PbirReport(@"relatorios\Vendas 2026.Report");
        var pbip = Write("Vendas.pbip", """{"version":"1.0","artifacts":[{"report":{"path":"relatorios/Vendas 2026.Report"}}],"settings":{}}""");

        Assert.Equal(Path.Combine(_root, "relatorios", "Vendas 2026.Report"), ReportService.ReportFolder(pbip));
    }

    [Theory]
    [InlineData("""{"version":"1.0","artifacts":[{"report":{"path":"Nao existe.Report"}}]}""")]
    [InlineData("""{"version":"1.0"}""")]
    [InlineData("isto não é json")]
    public void A_pbip_falls_back_to_the_sibling_report_folder(string pbipText)
    {
        PbirReport("Vendas.Report");
        var pbip = Write("Vendas.pbip", pbipText);

        Assert.Equal(Path.Combine(_root, "Vendas.Report"), ReportService.ReportFolder(pbip));
    }

    [Fact]
    public void A_pbip_can_declare_an_absolute_report_folder()
    {
        var folder = Path.Combine(_root, "outra pasta", "X.Report");
        PbirReport(@"outra pasta\X.Report");
        var pbip = Write(@"projeto\Vendas.pbip",
            "{\"version\":\"1.0\",\"artifacts\":[{\"report\":{\"path\":" + System.Text.Json.JsonSerializer.Serialize(folder) + "}}]}");

        Assert.Equal(folder, ReportService.ReportFolder(pbip));
    }

    [Fact]
    public void A_pbip_can_declare_a_folder_above_its_own()
    {
        PbirReport(@"compartilhado\Vendas.Report");
        var pbip = Write(@"projeto\Vendas.pbip", """{"version":"1.0","artifacts":[{"report":{"path":"..\\compartilhado\\Vendas.Report"}}]}""");

        Assert.Equal(Path.Combine(_root, "compartilhado", "Vendas.Report"), ReportService.ReportFolder(pbip));
    }

    [Fact]
    public void An_invalid_declared_path_falls_back_to_the_sibling_folder()
    {
        PbirReport("Vendas.Report");
        var pbip = Write("Vendas.pbip", "{\"version\":\"1.0\",\"artifacts\":[{\"report\":{\"path\":\"a\\u0000b\"}}]}");

        Assert.Equal(Path.Combine(_root, "Vendas.Report"), ReportService.ReportFolder(pbip));
    }

    [Fact]
    public void A_pbip_without_any_report_folder_finds_nothing()
    {
        var pbip = Write("Vendas.pbip", """{"version":"1.0","artifacts":[{"report":{"path":"Vendas.Report"}}]}""");
        Assert.Null(ReportService.ReportFolder(pbip));
    }

    [Theory]
    [InlineData(@".pbi\localSettings.json", true)]
    [InlineData(@".pbi\cache\x.json", true)]
    [InlineData(@"definition\report.json", false)]
    [InlineData(@"definition\pages\p1\page.json", false)]
    [InlineData("report.json", false)]
    [InlineData(@".PBI\localSettings.json", true)]
    [InlineData(@"definition\pages\.pbi\x.json", true)]
    [InlineData(@".pbi2\x.json", false)]
    [InlineData("x.pbi.json", false)]
    public void Files_desktop_rewrites_on_open_are_local_state(string relative, bool expected) =>
        Assert.Equal(expected, ReportService.IsLocalState(relative));

    [Fact]
    public async Task Saved_at_ignores_files_desktop_rewrites_on_open()
    {
        PbirReport("Vendas.Report");
        var saved = new DateTime(2026, 11, 3, 10, 0, 0);
        foreach (var f in Directory.EnumerateFiles(Path.Combine(_root, "Vendas.Report"), "*", SearchOption.AllDirectories))
            File.SetLastWriteTime(f, saved);
        var opened = Write(@"Vendas.Report\.pbi\localSettings.json", """{"version":"1.0"}""");
        File.SetLastWriteTime(opened, new DateTime(2026, 12, 17, 9, 0, 0));
        var pbip = Write("Vendas.pbip", """{"version":"1.0","artifacts":[{"report":{"path":"Vendas.Report"}}]}""");

        var usage = await new ReportService().ReadAsync(pbip);

        Assert.Equal(saved, usage.SavedAt);
        Assert.Equal(ReportFormat.PbipPbir, usage.Format);
        Assert.Contains(usage.Uses, u => u.Field.Name == "venda_total");
        Assert.Equal((1, 1), (usage.PageCount, usage.VisualCount));
    }

    [Fact]
    public async Task A_file_that_is_gone_is_named_in_the_error()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pbix");
        var ex = await Assert.ThrowsAsync<ReportFileException>(() => new ReportService().ReadAsync(path));
        Assert.Contains(Path.GetFileName(path), ex.Message);
        Assert.DoesNotContain(".Report", ex.Message);
    }
}
