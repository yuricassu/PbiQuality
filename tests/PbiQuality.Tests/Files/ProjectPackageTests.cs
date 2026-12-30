using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using PbiQuality.Core;
using PbiQuality.Files;
using PbiQuality.Files.Versions;

namespace PbiQuality.Tests.Files;

/// <summary>What comes from another computer may have been changed by anyone.</summary>
public sealed class ProjectPackageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pbiq-package-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Refused(IReadOnlyList<PackageFile> files)
    {
        var message = Assert.Throws<VersionException>(() => ProjectPackage.FromRemote(files)).Message;
        Assert.StartsWith("Os arquivos que vieram do GitHub foram recusados, e nada foi guardado: ", message);
        Assert.EndsWith(".", message);
        return message;
    }

    private static string Refused(Dictionary<string, byte[]> project) => Refused(project.Files());

    [Fact]
    public void A_whole_project_is_accepted_as_it_came()
    {
        foreach (var project in new[] { SampleProject.New(), SampleProject.Legacy() })
        {
            var package = ProjectPackage.FromRemote(project.Files());
            Assert.Equal(project.Keys.Order(), package.Files.Select(f => f.Path).Order());
            Assert.All(package.Files, f => Assert.Equal(project[f.Path], f.Content));
            Assert.Equal(project.Values.Sum(c => c.Length), package.Size);
        }
    }

    [Theory]
    [InlineData("/vendas.Report/definition/a.json")]
    [InlineData("//servidor/pasta/vendas.Report/definition/a.json")]
    [InlineData(@"\\servidor\pasta\vendas.Report/definition/a.json")]
    [InlineData("C:/vendas.Report/definition/a.json")]
    [InlineData("C:vendas.Report/definition/a.json")]
    [InlineData("../vendas.Report/definition/a.json")]
    [InlineData("vendas.Report/definition/../../../a.json")]
    [InlineData("vendas.Report/definition/..")]
    [InlineData(@"vendas.Report/definition/..\..\..\a.json")]
    [InlineData(@"vendas.Report\definition\a.json")]
    [InlineData("vendas.Report/StaticResources/logo.png:oculto.json")]
    public void A_path_that_leads_out_is_refused(string path) =>
        Assert.Contains("aponta para fora do projeto", Refused(SampleProject.New().With(path)));

    [Theory]
    [InlineData("vendas.Report/definition/a\0.json")]
    [InlineData("vendas.Report/definition/a\n.json")]
    [InlineData("vendas.Report/definition/a\u007f.json")]
    [InlineData("vendas.Report/definition/CON")]
    [InlineData("vendas.Report/definition/con.json")]
    [InlineData("vendas.Report/definition/NUL.txt.json")]
    [InlineData("vendas.Report/definition/NUL .json")]
    [InlineData("vendas.Report/definition/aux/a.json")]
    [InlineData("vendas.Report/definition/LPT1.json")]
    [InlineData("vendas.Report/definition/com9.json")]
    [InlineData("vendas.Report/definition/COM\u00b9.json")]
    [InlineData("vendas.Report/definition/CONIN$.json")]
    [InlineData("vendas.Report/definition/a.json.")]
    [InlineData("vendas.Report/definition/a.json ")]
    [InlineData("vendas.Report/definition/pasta./a.json")]
    [InlineData("vendas.Report/definition/pasta /a.json")]
    [InlineData("vendas.Report/definition/.../a.json")]
    [InlineData("vendas.Report/definition/./a.json")]
    [InlineData("vendas.Report/definition//a.json")]
    [InlineData("vendas.Report/definition/")]
    [InlineData("")]
    [InlineData("vendas.Report/definition/a?.json")]
    [InlineData("vendas.Report/definition/a*.json")]
    [InlineData("vendas.Report/definition/<a>.json")]
    [InlineData("vendas.Report/definition/a|b.json")]
    [InlineData("vendas.Report/definition/\"a\".json")]
    [InlineData("vendas.Report/definition/\ufffd.json")]
    public void A_name_that_Windows_does_not_take_is_refused(string path) =>
        Assert.Contains("que o Windows não aceita", Refused(SampleProject.New().With(path)));

    [Fact]
    public void Half_of_a_character_and_endless_names_are_refused()
    {
        Assert.Contains("que o Windows não aceita", Refused(SampleProject.New().With("vendas.Report/definition/" + '\ud800' + ".json"))); // xUnit would change it in an attribute
        Assert.Contains("que o Windows não aceita", Refused(SampleProject.New().With($"vendas.Report/definition/{new string('a', 251)}.json")));
        Assert.Contains("que o Windows não aceita", Refused(SampleProject.New().With($"vendas.Report/definition/{string.Concat(Enumerable.Repeat("pasta/", 200))}a.json")));
        string Deep(int folders) => $"vendas.Report/definition/{string.Concat(Enumerable.Repeat("a/", folders))}a.json";
        Assert.Contains("que o Windows não aceita", Refused(SampleProject.New().With(Deep(28))));
        ProjectPackage.FromRemote(SampleProject.New().With(Deep(27)).Files());
        ProjectPackage.FromRemote(SampleProject.New().With($"vendas.Report/definition/{new string('a', 250)}.json").Files());
    }

    [Theory]
    [InlineData("vendas.Report/definition/pages/p1/PAGE.json")] // the same file
    [InlineData("vendas.Report/Definition/outra.json")] // the same folder
    [InlineData("VENDAS.Report/definition/outra.json")]
    [InlineData("vendas.Report/definition/pages/P1/outra.json")]
    [InlineData("vendas.Report/definition/pages/p1/page.json/outra.json")] // a file that is a folder
    public void Names_that_are_one_for_Windows_are_refused(string path)
    {
        Assert.Contains("não consegue separar", Refused(SampleProject.New().With(path)));
        Assert.Contains("não consegue separar", Refused(SampleProject.New().With(path).Files().Reverse().ToList()));
    }

    [Fact]
    public void The_same_file_twice_is_refused() =>
        Assert.Contains("não consegue separar", Refused([.. SampleProject.New().Files(), new PackageFile(SampleProject.Pbip, [])]));

    [Fact]
    public void What_is_not_in_the_list_is_refused() =>
        Assert.All(SampleProject.LeftOut, path => Assert.Contains("não são de um projeto do Power BI", Refused(SampleProject.New().With(path))));

    [Fact]
    public void Too_many_or_too_large_is_refused()
    {
        var project = SampleProject.New().Files();
        Assert.Contains("passa de 100 MB", PackageRules.SizeProblem([1, PackageRules.MaxFileSize + 1]));
        Assert.Contains("passam de 250 MB", PackageRules.SizeProblem([PackageRules.MaxFileSize, PackageRules.MaxFileSize, PackageRules.MaxFileSize]));
        Assert.Null(PackageRules.SizeProblem([PackageRules.MaxFileSize, PackageRules.MaxFileSize]));
        Assert.Contains("mais de 20 mil", Refused([.. project, .. Enumerable.Range(0, PackageRules.MaxFiles).Select(i => new PackageFile($"vendas.Report/StaticResources/{i}.png", []))]));
    }

    public static TheoryData<string> Outside() => new()
    {
        @"\\servidor\pasta", "//servidor/pasta", @"\\?\C:\Windows", @"\\.\pipe\x", @"C:\Windows", "C:/Windows", "C:vendas", @"\Windows", "/Windows", "../../fora", @"..\..\fora",
        "../../../vendas.SemanticModel", "file://servidor/pasta", "https:vendas", " //servidor/pasta", ".. /.. /.. /x", "../NUL", "a\0b",
    };

    [Theory, MemberData(nameof(Outside))]
    public void What_points_out_of_the_project_is_refused(string reference)
    {
        var value = JsonSerializer.Serialize(reference);
        Assert.Contains("o relatório aponta para um lugar fora do projeto", Refused(SampleProject.New().With(SampleProject.Pbir, $$"""{ "datasetReference": { "byPath": { "path": {{value}} } } }""")));
        Assert.Contains("o arquivo .pbip aponta para um lugar fora do projeto", Refused(SampleProject.New().With(SampleProject.Pbip, $$"""{ "artifacts": [{ "report": { "path": {{value}} } }] }""")));
    }

    /// <summary>A pipe of this computer stands for the server: whoever only asks whether it exists connects to it.</summary>
    [Fact]
    public async Task What_points_out_is_never_reached()
    {
        var name = "pbiq-" + Guid.NewGuid().ToString("N");
        await using var trap = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var caught = trap.WaitForConnectionAsync();
        var value = JsonSerializer.Serialize(@"\\.\pipe\" + name);

        Refused(SampleProject.New().With(SampleProject.Pbir, $$"""{ "datasetReference": { "byPath": { "path": {{value}} } } }"""));
        Refused(SampleProject.New().With(SampleProject.Pbip, $$"""{ "artifacts": [{ "report": { "path": {{value}} } }] }"""));
        Refused(SampleProject.New().With($"//./pipe/{name}"));
        await Task.Delay(100);
        Assert.False(caught.IsCompleted);

        _ = File.Exists(@"\\.\pipe\" + name); // the trap works
        await caught.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("""{ "datasetReference": { "byPath": { "path": "..//./vendas.SemanticModel/" } } }""", null)]
    [InlineData("""{ "datasetReference": { "byPath": { "path": "..\\VENDAS.SemanticModel" }, "byConnection": null } }""", null)]
    [InlineData("""{ "datasetReference": { "byPath": { "path": "../outro.SemanticModel" } } }""", "pasta que não está nos arquivos")]
    [InlineData("""{ "datasetReference": { "byPath": { "path": "" } } }""", "pasta que não está nos arquivos")]
    [InlineData("""{ "datasetReference": { "byPath": { "path": 3 } } }""", "pasta que não está nos arquivos")]
    [InlineData("{}", "pasta que não está nos arquivos")]
    [InlineData("{ quebrado", "que se possa conferir")]
    [InlineData("", "que se possa conferir")]
    [InlineData("""{ "datasetReference": { "byPath": { "path": "\ud800" } } }""", "que se possa conferir")]
    // Another program may read the first of two, or not mind the case.
    [InlineData("""{ "datasetReference": { "byPath": { "path": "//servidor/a" }, "byPath": { "path": "../vendas.SemanticModel" } } }""", "fora do projeto")]
    [InlineData("""{ "datasetReference": { "byPath": { "Path": "//servidor/a", "path": "../vendas.SemanticModel" } } }""", "fora do projeto")]
    [InlineData("""{ "datasetReference": { "byConnection": { "connectionString": "Data Source=servidor" } } }""", "modelo publicado")]
    [InlineData("""{ "datasetReference": { "byPath": { "path": "../vendas.SemanticModel" }, "ByConnection": { "connectionString": "Data Source=servidor" } } }""", "modelo publicado")]
    public void The_model_of_the_report_is_the_one_in_the_files(string pbir, string? problem)
    {
        var project = SampleProject.New().With(SampleProject.Pbir, pbir);
        if (problem is null) ProjectPackage.FromRemote(project.Files());
        else Assert.Contains(problem, Refused(project));
    }

    [Theory]
    [InlineData("""{ "artifacts": [{ "report": { "path": "outro.Report" } }] }""", "pasta que não está nos arquivos")]
    [InlineData("""{ "artifacts": [{ "report": { "path": "vendas.Report" } }, { "report": { "path": "//servidor/a" } }] }""", "fora do projeto")]
    [InlineData("""{ "artifacts": [] }""", "pasta que não está nos arquivos")]
    [InlineData("[", "que se possa conferir")]
    public void The_report_of_the_project_is_the_one_in_the_files(string pbip, string problem) =>
        Assert.Contains(problem, Refused(SampleProject.New().With(SampleProject.Pbip, pbip)));

    [Fact]
    public void What_is_missing_is_said()
    {
        var project = SampleProject.New();
        Assert.Contains("falta o modelo", Refused(new Dictionary<string, byte[]>()));
        Assert.Contains("falta o modelo", Refused(project.Where(f => !f.Key.Contains(".SemanticModel/")).ToDictionary()));
        Assert.Contains("faltam os arquivos do modelo", Refused(project.Where(f => !f.Key.EndsWith(".tmdl")).ToDictionary()));
        Assert.Contains("falta o arquivo definition.pbism", Refused(project.Without("vendas.SemanticModel/definition.pbism")));
        Assert.Contains("falta o arquivo definition.pbir", Refused(project.Without(SampleProject.Pbir)));
        Assert.Contains("faltam os arquivos do relatório", Refused(project.Without("vendas.Report/definition/report.json")));
        Assert.Contains("aponta para uma pasta que não está", Refused(project.Where(f => !f.Key.Contains(".Report/")).ToDictionary()));
    }

    /// <summary>One of the two would go without being looked at.</summary>
    [Fact]
    public void Two_projects_or_two_formats_are_refused()
    {
        var project = SampleProject.New();
        Assert.Contains("mais de um projeto", Refused(project.With("outro.pbip")));
        Assert.Contains("mais de um projeto", Refused(project.With("outro.Report/report.json")));
        Assert.Contains("mais de um projeto", Refused(project.With("pasta/vendas.SemanticModel/definition/a.tmdl")));
        Assert.Contains("o modelo está em dois formatos", Refused(project.With("vendas.SemanticModel/model.bim")));
        Assert.Contains("o relatório está em dois formatos", Refused(project.With("vendas.Report/report.json")));
    }

    [Fact]
    public void A_project_without_the_pbip_and_one_with_only_the_model_are_accepted()
    {
        ProjectPackage.FromRemote(SampleProject.New().Without(SampleProject.Pbip).Files());
        var onlyModel = ProjectPackage.FromRemote(SampleProject.New().Where(f => f.Key.Contains(".SemanticModel/")).ToDictionary().Files());
        Assert.Null(onlyModel.ReadReport(Fingerprint.Temporary()));
        Assert.Equal(4, onlyModel.ReadModel().Tmdl.Count);
    }

    [Fact]
    public void The_report_may_be_in_another_folder()
    {
        var project = SampleProject.New().ToDictionary(f => f.Key.Contains(".SemanticModel/") ? f.Key : "relatórios/" + f.Key, f => f.Value)
            .With("relatórios/" + SampleProject.Pbir, """{ "datasetReference": { "byPath": { "path": "../../vendas.SemanticModel" } } }""");
        Assert.Equal(2, ProjectPackage.FromRemote(project.Files()).ReadReport(Fingerprint.Temporary())!.PageCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_read_from_memory_is_what_is_read_from_the_disk(bool legacy)
    {
        var project = legacy ? SampleProject.Legacy() : SampleProject.New();
        var file = project.WriteTo(_root);
        var package = ProjectPackage.FromRemote(project.Files().Reverse().ToList());

        var (tmdl, bim) = ProjectFiles.ReadModel(ProjectFiles.Locate(file));
        var fromMemory = package.ReadModel();
        Assert.Equal(tmdl, fromMemory.Tmdl);
        Assert.Equal(bim, fromMemory.Bim);
        Assert.Equal(legacy, bim is not null);

        var print = Fingerprint.Temporary();
        var expected = await new ReportService().ReadAsync(file, print, default);
        var report = package.ReadReport(print)!;
        Assert.NotEmpty(report.Uses);
        Assert.NotNull(report.Snapshot);
        Assert.Equal(("vendas.Report", default(DateTime)), (report.Path, report.SavedAt));
        Assert.Equal(JsonSerializer.Serialize(expected with { Path = report.Path, SavedAt = report.SavedAt }), JsonSerializer.Serialize(report));
    }

    [Fact]
    public void Text_with_another_encoding_is_read_as_from_the_disk()
    {
        var project = SampleProject.New();
        project["vendas.SemanticModel/definition/tables/Ação.tmdl"] = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("table 'Ação'\n")];
        project["vendas.SemanticModel/definition/tables/B b.tmdl"] = [.. "table 'B b"u8, 0xE7, .. "'\n"u8];
        var expected = ProjectFiles.ReadModel(ProjectFiles.Locate(project.WriteTo(_root))).Tmdl;
        Assert.Equal(expected, ProjectPackage.FromRemote(project.Files()).ReadModel().Tmdl);
    }

    [Fact]
    public void A_report_that_cannot_be_read_is_said_without_its_text()
    {
        var project = SampleProject.Legacy().With("vendas.Report/report.json", "CANARIO {");
        var error = Assert.Throws<VersionException>(() => ProjectPackage.FromRemote(project.Files()).ReadReport(Fingerprint.Temporary()));
        Assert.Equal("As páginas do relatório não puderam ser lidas.", error.Message);
    }

    [Fact]
    public void No_message_repeats_a_name_or_a_content()
    {
        Assert.DoesNotContain("CANARIO", Refused(SampleProject.New().With("vendas.Report/definition/CANARIO?.json")));
        Assert.DoesNotContain("CANARIO", Refused(SampleProject.New().With(SampleProject.Pbir, """{ "datasetReference": { "byPath": { "path": "//CANARIO/a" } } }""")));
        Assert.DoesNotContain("CANARIO", Refused(SampleProject.New().With(SampleProject.Pbir, "CANARIO")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_order_is_that_of_the_disk_also_with_other_names_of_pages(bool withOrder)
    {
        var project = SampleProject.New();
        foreach (var page in new[] { "p1-2", "p1 b", "P10" })
            project = project.With($"vendas.Report/definition/pages/{page}/page.json", $$"""{ "displayName": "{{page}}" }""")
                .With($"vendas.Report/definition/pages/{page}/visuals/v/visual.json", """{ "visual": { "visualType": "card", "f": { "Column": { "Expression": { "SourceRef": { "Entity": "T" } }, "Property": "c" } } } }""");
        if (!withOrder) project = project.Without("vendas.Report/definition/pages/pages.json");
        var print = Fingerprint.Temporary();
        var expected = await new ReportService().ReadAsync(project.WriteTo(_root), print, default);
        var report = ProjectPackage.FromRemote(project.Files().Reverse().ToList()).ReadReport(print)!;
        Assert.Equal(expected.Snapshot!.Pages.Select(p => p.Name), report.Snapshot!.Pages.Select(p => p.Name));
        Assert.Equal(JsonSerializer.Serialize(expected.Uses), JsonSerializer.Serialize(report.Uses));
    }

    [Theory]
    [InlineData("vendas.Report/definition/pages/p1/visuals/v1/visual.json", """{ "visual": { "visualType": "card", "visualContainerObjects": { "title": [] } } }""")]
    [InlineData("vendas.Report/definition/pages/p1/visuals/v1/visual.json", """{ "name": "CANARIO", "name": "b", "visual": { "visualType": "card", "visualType": "x" } }""")]
    [InlineData("vendas.Report/definition/pages/p1/page.json", """{ "displayName": "CANARIO", "displayName": "b" }""")]
    [InlineData("vendas.Report/definition/reportExtensions.json", """{ "entities": [], "entities": [{ "name": "CANARIO" }] }""")]
    [InlineData("vendas.Report/report.json", """{ "sections": [], "sections": [{ "name": "CANARIO" }] }""")]
    public void A_report_written_by_anyone_is_read_or_refused_in_our_words(string path, string text)
    {
        var project = (path.EndsWith("Report/report.json") ? SampleProject.Legacy() : SampleProject.New()).With(path, text);
        var error = Record.Exception(() => ProjectPackage.FromRemote(project.Files()).ReadReport(Fingerprint.Temporary()));
        if (error is not null) Assert.Equal("As páginas do relatório não puderam ser lidas.", Assert.IsType<VersionException>(error).Message);
    }
}
