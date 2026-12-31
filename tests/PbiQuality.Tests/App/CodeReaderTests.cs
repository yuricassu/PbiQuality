using System.IO;
using PbiQuality.Analysis.Versions;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Files.Versions;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Files;

namespace PbiQuality.Tests.App;

/// <summary>From the files of the two sides to what is on the screen.</summary>
public sealed class CodeReaderTests : IDisposable
{
    private const string Table = "vendas.SemanticModel/definition/tables/Ação.tmdl";
    private const string Page = "vendas.Report/definition/pages/p1/page.json";
    private const string Pages = "vendas.Report/definition/pages/pages.json";
    private const string Visual = "vendas.Report/definition/pages/p1/visuals/v1/visual.json";

    private readonly string _root = Directory.CreateTempSubdirectory("pbiq-codereader-").FullName;
    private readonly CodeReader _reader;

    public CodeReaderTests() => _reader = new CodeReader(new VersionStore(Path.Combine(_root, "guardadas")));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly ReportSnapshot Report = new()
    {
        Format = ReportFormat.PbipPbir,
        Pages = [new PageSnapshot("p1", "Resumo") { Visuals = [new VisualSnapshot("v1", "Cartão", null)] }, new PageSnapshot("p2", "Início")],
    };

    private CodeSide Side(Dictionary<string, byte[]> project) => new(null, ProjectArchive.Of(project.WriteTo(Path.Combine(_root, Path.GetRandomFileName())))) { Report = Report };

    private Task<CodeComparison> Compare(Dictionary<string, byte[]> before, Dictionary<string, byte[]> after) => _reader.CompareAsync(Side(before), Side(after), default);

    private static List<CodeRow> Rows(CodeChange change) => CodeRow.Of(change, out _);

    [Fact]
    public async Task Shows_what_is_new_changed_and_gone()
    {
        const string theme = "vendas.Report/StaticResources/RegisteredResources/novo.json";
        var after = SampleProject.New().Without("vendas.SemanticModel/definition/tables/B b.tmdl").With(theme)
            .With(Table, "table 'Ação'\n\tcolumn Valor\n\tcolumn Novo\n").With(Page, """{ "name": "p1", "displayName": "Resumo", "width": 1280 }""");
        var read = await Compare(SampleProject.New(), after);

        Assert.Equal((SampleProject.New().Count - 3, 0, 0), (read.Same, read.LeftOutBefore, read.LeftOutAfter));
        Assert.Equal(["Ação|Changed|Model", "B b|Removed|Model", "Resumo|Changed|Pages", "novo.json|New|Pages"],
            read.Changes.Select(c => $"{c.Title}|{c.Kind}|{c.Group}").Order(StringComparer.Ordinal));
        var rows = Rows(read.Changes.Single(c => c.Title == "Ação"));
        Assert.Equal(["Linha 1: table 'Ação'", "Linha 2: column Valor", "Linha 3, entrou: column Novo"], rows.Select(r => r.AccessibleName));
        Assert.Equal(("", "", "+"), (rows[0].Sign, rows[1].Sign, rows[2].Sign));
        Assert.All(Rows(read.Changes.Single(c => c.Title == "B b")), r => Assert.Equal((CodeRowKind.Removed, "−"), (r.Kind, r.Sign)));
    }

    [Fact]
    public async Task A_visual_has_the_name_of_its_type_and_page()
    {
        var change = Assert.Single((await Compare(SampleProject.New(), SampleProject.New().With(Visual, """{ "name": "v1" }"""))).Changes);
        Assert.Equal(("Cartão", "Visual · Resumo", Visual), (change.Title, change.Caption, change.Path));
    }

    [Fact]
    public async Task What_changes_nothing_in_the_report_is_apart()
    {
        var before = SampleProject.New().With(Pages, "{\n  \"pageOrder\": [\"p2\", \"p1\"],\n  \"activePageName\": \"p1\"\n}");
        var after = before.With(Pages, "{\n  \"pageOrder\": [\"p2\", \"p1\"],\n  \"activePageName\": \"p2\"\n}").With(Table, "table 'Ação'\r\n\tcolumn Valor\r\n");
        var read = await Compare(before, after);
        Assert.Equal(2, read.Changes.Count);
        Assert.All(read.Changes, c => Assert.True(c.IsMinor));
        Assert.Contains("fim das linhas", read.Changes.Single(c => c.Title == "Ação").Reason);

        read = await Compare(before, before.With(Pages, "{\n  \"pageOrder\": [\"p1\", \"p2\"],\n  \"activePageName\": \"p2\"\n}"));
        Assert.False(Assert.Single(read.Changes).IsMinor);
    }

    [Theory]
    [InlineData("S3gredoVelho#1", "S3gredoNovo#2")]
    [InlineData("S3gredoVelho#1", null)]
    public async Task A_password_never_reaches_the_screen_and_the_line_says_it_changed(string old, string? now)
    {
        static string Query(string? password) => $"expression Fonte =\n\t\tlet\n\t\t\tFonte = Odbc.DataSource(\"dsn=x;pwd={password}\")\n\t\tin\n\t\t\tFonte\n";
        const string file = "vendas.SemanticModel/definition/expressions.tmdl";
        var note = $"table 'Ação'\n\t/// a senha antiga era {old}\n\tcolumn Valor\n";
        var read = await Compare(SampleProject.New().With(file, Query(old)), SampleProject.New().With(file, now is null ? "expression Outra = 1\n" : Query(now)).With(Table, note));

        var rows = read.Changes.SelectMany(Rows).ToList();
        Assert.NotEmpty(rows);
        var shown = string.Join('\n', rows.Select(r => $"{r.Text} {r.Note} {r.AccessibleName}")) + string.Join('\n', read.Changes.Select(c => $"{c} {c.Path} {c.Caption} {c.Reason}"));
        Assert.DoesNotContain("S3gredo", shown);
        Assert.Contains("••••", shown);
        if (now is null) return;
        var query = Rows(read.Changes.Single(c => c.Group == CodeGroup.Queries)).Where(r => r.Kind != CodeRowKind.Same).ToList();
        Assert.Equal([CodeRowKind.Removed, CodeRowKind.Added], query.Select(r => r.Kind));
        Assert.All(query, r => Assert.Equal("A senha desta linha mudou.", r.Note));
    }

    [Fact]
    public async Task What_cannot_be_shown_says_why()
    {
        const string image = "vendas.Report/StaticResources/RegisteredResources/logo.png", broken = "vendas.SemanticModel/definition/tables/Ação.tmdl";
        var after = SampleProject.New();
        after[image] = [1, 2, 3];
        after[broken] = [0x61, 0xE7];
        var read = await Compare(SampleProject.New(), after);
        Assert.Equal(2, read.Changes.Count);
        Assert.All(read.Changes, c =>
        {
            Assert.EndsWith("Só dá para dizer que mudou.", c.Reason);
            Assert.Empty(c.Before.Concat(c.After));
        });
    }

    [Fact]
    public async Task A_report_saved_after_the_summary_was_made_is_not_shown()
    {
        var (before, after) = (Side(SampleProject.New()), Side(SampleProject.New()));
        File.AppendAllText(after.Files!.Files[0].Path, " ");
        await Assert.ThrowsAsync<FilesChangedException>(() => _reader.CompareAsync(before, after, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _reader.CompareAsync(before, before, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Without_files_there_is_the_DAX_of_the_comparison()
    {
        var read = CodeReader.OfDax(new VersionDiff([
            new(ChangeImpact.Numbers, ChangeKind.Changed, ComparedObject.Measure, "Total", "Vendas") { Properties = [new("Expressão", "SUM(a)\n+ 1", "SUM(a)\r\n+ 2", IsDax: true), new("Pasta", "x", "y")] },
            new(ChangeImpact.Structure, ChangeKind.New, ComparedObject.Page, "Resumo"),
        ]));
        var change = Assert.Single(read.Changes);
        Assert.Equal(("Total", "Medida · Vendas · Expressão", null, ChangeKind.Changed), (change.Title, change.Caption, change.Path, change.Kind));
        Assert.Equal(["Linha 1: SUM(a)", "Linha 2 de antes, saiu: + 1", "Linha 2, entrou: + 2"], Rows(change).Select(r => r.AccessibleName));
    }

    [Theory]
    [InlineData("a.SemanticModel/model.bim", CodeGroup.Model, "Modelo inteiro")]
    [InlineData("a.SemanticModel/definition/expressions.tmdl", CodeGroup.Queries, "Consultas e parâmetros")]
    [InlineData("a.SemanticModel/definition/roles/Loja.tmdl", CodeGroup.Model, "Loja")]
    [InlineData("a.SemanticModel/diagramLayout.json", CodeGroup.Others, "diagramLayout.json")]
    [InlineData("a.Report/report.json", CodeGroup.Pages, "Páginas e visuais")]
    [InlineData("a.Report/definition/pages/x1/page.json", CodeGroup.Pages, "Página x1")]
    [InlineData("a.Report/definition/pages/x1/visuals/v/mobile.json", CodeGroup.Pages, "Visual v")]
    [InlineData("a.Report/definition/bookmarks/b1.bookmark.json", CodeGroup.Pages, "Indicador b1")]
    [InlineData("a.Report/definition/version.json", CodeGroup.Others, "version.json")]
    [InlineData("a.Report/.platform", CodeGroup.Others, ".platform")]
    [InlineData("a.pbip", CodeGroup.Others, "a.pbip")]
    public void Each_file_has_a_name_for_people(string path, CodeGroup group, string title)
    {
        var name = CodeNames.Of(path, _ => null);
        Assert.Equal((group, title), (name.Group, name.Title));
    }
}
