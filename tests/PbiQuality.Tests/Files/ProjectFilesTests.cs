using System.IO;

namespace PbiQuality.Tests.Files;

/// <summary>Every way of pointing at a project, on real (temporary) folders.</summary>
public sealed class ProjectFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pbiq & ção ").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    private void Write(string path, string text = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllText(At(path), text);
    }

    private void Project(string name, string model, bool pbip = true)
    {
        if (pbip) Write($"{name}.pbip", $$"""{ "artifacts": [ { "report": { "path": "{{name}}.Report" } } ] }""");
        Write($@"{name}.Report\definition.pbir", $$"""{ "datasetReference": { "byPath": { "path": "../{{model}}.SemanticModel" } } }""");
        Write($@"{model}.SemanticModel\definition\model.tmdl", "model Model\n");
        Write($@"{model}.SemanticModel\definition\tables\Ação.tmdl", "table 'Ação'\n");
    }

    private string Problem(string input) => Assert.Throws<ProjectFileException>(() => ProjectFiles.Locate(input)).Message;

    [Fact]
    public void The_file_the_folder_and_the_report_are_the_same_project()
    {
        Project("Vendas", "Base");
        var expected = new ProjectLocation(At("Vendas.pbip"), At("Base.SemanticModel"), At("Vendas.Report"));

        Assert.Equal(expected, ProjectFiles.Locate(At("Vendas.pbip")));
        Assert.Equal(expected, ProjectFiles.Locate(_root));
        Assert.Equal(expected, ProjectFiles.Locate(_root + "\\"));
        Assert.Equal(expected, ProjectFiles.Locate(At("Vendas.Report")));
        Assert.Equal(expected, ProjectFiles.Locate(At("Vendas.Report", "definition.pbir")));
        Assert.Equal("Vendas", expected.Name);
    }

    [Fact]
    public void Changes_of_the_editor_saved_without_being_applied_are_seen()
    {
        Project("Vendas", "Base");
        Assert.False(ProjectFiles.HasPendingQueries(At("Vendas.pbip")));
        Write(@"Base.SemanticModel\.pbi\unappliedChanges.json", "{}");
        Assert.True(ProjectFiles.HasPendingQueries(At("Vendas.pbip")));
        // Anything else does not tell.
        Assert.All(new[] { null, "", At("Vendas.pbix") }, file => Assert.False(ProjectFiles.HasPendingQueries(file)));
        // A project that cannot be looked at is not a project without changes.
        Assert.All(new[] { At("outro.pbip"), @"Z:\nao existe\a.pbip" }, file => Assert.Null(ProjectFiles.HasPendingQueries(file)));
    }

    [Fact]
    public void The_folder_of_the_model_has_no_report()
    {
        Project("Vendas", "Base");
        Assert.Equal(new ProjectLocation(At("Base.SemanticModel"), At("Base.SemanticModel"), null), ProjectFiles.Locate(At("Base.SemanticModel")));
    }

    [Fact]
    public void A_project_without_the_pbip_is_found_by_its_report()
    {
        Project("Vendas", "Base", pbip: false);
        Assert.Equal(new ProjectLocation(At("Vendas.Report"), At("Base.SemanticModel"), At("Vendas.Report")), ProjectFiles.Locate(_root));
    }

    [Fact]
    public void Two_projects_in_the_folder_ask_which_one()
    {
        Project("Vendas", "Base");
        Project("Diretoria", "Base");
        Assert.EndsWith("tem mais de um arquivo .pbip: Diretoria.pbip, Vendas.pbip. Indique qual deles ler.", Problem(_root));
    }

    [Theory]
    [InlineData("a.pbix", "Salvar como")]
    [InlineData("a.PBIT", "Salvar como")]
    [InlineData("a.txt", "não é um projeto do Power BI")]
    public void Another_file_is_explained(string name, string expected)
    {
        Write(name);
        Assert.Contains(expected, Problem(At(name)));
    }

    [Fact]
    public void What_is_not_there_is_explained_without_the_full_path()
    {
        Assert.Equal("nada.pbip não existe. Confira o caminho.", Problem(At("nada.pbip")));
        Assert.Contains("não tem um projeto do Power BI", Problem(_root));
        Assert.Contains("não é um caminho válido", Problem("a\0b"));

        Write("Só.pbip", "{}");
        Assert.Contains("Não encontramos as pastas do projeto Só.pbip", Problem(At("Só.pbip")));
        Write(@"Só.Report\definition.pbir", """{ "datasetReference": { "byPath": { "path": "../Sumiu.SemanticModel" } } }""");
        Assert.Equal("Não encontramos a pasta Sumiu.SemanticModel, o modelo que o relatório Só.Report usa.", Problem(At("Só.pbip")));
    }

    [Fact]
    public void A_published_model_is_explained()
    {
        Write("Fino.pbip", "{}");
        Write(@"Fino.Report\definition.pbir", """{ "datasetReference": { "byPath": null, "byConnection": { "connectionString": "x" } } }""");
        Assert.Contains("usa um modelo publicado", Problem(At("Fino.pbip")));
    }

    [Fact]
    public void The_model_is_read_as_text_in_either_format()
    {
        Project("Vendas", "Base");
        var project = ProjectFiles.Locate(_root);
        var (tmdl, bim) = ProjectFiles.ReadModel(project);
        Assert.Null(bim);
        Assert.Equal([("model.tmdl", "model Model\n"), (@"tables\Ação.tmdl", "table 'Ação'\n")], tmdl);

        Directory.Delete(At("Base.SemanticModel", "definition"), true);
        Assert.Contains("A pasta Base.SemanticModel não tem um modelo", Assert.Throws<ProjectFileException>(() => ProjectFiles.ReadModel(project)).Message);
        Write(@"Base.SemanticModel\model.bim", "{}");
        Assert.Equal("{}", ProjectFiles.ReadModel(project).Bim);
    }

    [Fact]
    public void A_file_held_by_another_program_is_explained()
    {
        Project("Vendas", "Base");
        using var held = new FileStream(At("Base.SemanticModel", "definition", "model.tmdl"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Contains("outro programa está usando", Assert.Throws<ProjectFileException>(() => ProjectFiles.ReadModel(ProjectFiles.Locate(_root))).Message);
    }

    /// <summary>The temporary folder itself is in no repository.</summary>
    [Fact]
    public void A_project_in_a_git_repository_is_seen()
    {
        Project(@"a\b\Vendas", "Base");
        Write(@"a\b\Vendas.pbip", """{ "artifacts": [ { "report": { "path": "Vendas.Report" } } ] }""");
        Write(@"a\b\Vendas.Report\definition.pbir", """{ "datasetReference": { "byPath": { "path": "../../../Base.SemanticModel" } } }""");
        var file = At("a", "b", "Vendas.pbip");
        Assert.False(ProjectFiles.IsInsideGit(file));

        foreach (var place in new[] { @"a\b", "a", "", @"a\b\Vendas.Report", "Base.SemanticModel" })
        {
            // A folder in a clone, and a file in a worktree or in a submodule.
            var git = At(place, ".git");
            Directory.CreateDirectory(git);
            Assert.True(ProjectFiles.IsInsideGit(file));
            Directory.Delete(git);
            File.WriteAllText(git, "gitdir: x");
            Assert.True(ProjectFiles.IsInsideGit(file));
            File.Delete(git);
        }

        Directory.CreateDirectory(At("a", "c", ".git"));
        Write(@"a\b\.gitignore");
        Assert.False(ProjectFiles.IsInsideGit(file)); // beside it is not above it
    }

    [Fact]
    public void Without_its_folders_only_where_the_file_is_counts()
    {
        Write(@"repo\.git\HEAD");
        Assert.True(ProjectFiles.IsInsideGit(At("repo", "sub", "a.pbix")));
        Assert.True(ProjectFiles.IsInsideGit(At("repo", "sumiu.pbip")));
        Assert.False(ProjectFiles.IsInsideGit(At("a.pbix")));
        Assert.False(ProjectFiles.IsInsideGit(@"Z:\nao existe\a.pbip"));
    }

    [Fact]
    public void A_link_to_a_folder_in_a_repository_is_followed()
    {
        Project(@"repo\Vendas", "Base");
        Directory.CreateDirectory(At("repo", ".git"));
        // A junction, unlike a symbolic link, needs no permission.
        using (var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{At("atalho")}\" \"{At("repo")}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!)
            make.WaitForExit();
        try { Assert.True(ProjectFiles.IsInsideGit(At("atalho", "Vendas.pbix"))); }
        finally { Directory.Delete(At("atalho")); }
    }
}
