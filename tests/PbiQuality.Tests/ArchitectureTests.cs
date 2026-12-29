using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PbiQuality.Tests;

/// <summary>What CLAUDE.md says about who may depend on whom, use the network and start programs, read from the sources.</summary>
public partial class ArchitectureTests
{
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["Core"] = [],
        ["PowerQuery"] = ["Core"],
        ["Dax"] = ["Core"],
        ["ReportLayout"] = ["Core"],
        ["Tom"] = ["Core", "PowerQuery", "Dax"],
        ["Analysis"] = ["Core", "Dax", "ReportLayout"],
        ["Html"] = ["Core", "Analysis"],
        ["Files"] = ["Core", "ReportLayout"],
        ["GitHub"] = ["Core", "Files"],
        ["Cli"] = ["Core", "PowerQuery", "Dax", "ReportLayout", "Tom", "Analysis", "Html", "Files"],
        ["App"] = ["Core", "PowerQuery", "Dax", "ReportLayout", "Tom", "Analysis", "Html", "Files", "GitHub"],
    };

    /// <summary>They open a folder, a file, the Narrator, or are of the installer; none uses the network.</summary>
    private static readonly string[] StartPrograms =
    [
        "PbiQuality.App/Installing/WindowsSteps.cs",
        "PbiQuality.App/Services/BackupStore.cs",
        "PbiQuality.App/Services/Narrator.cs",
        "PbiQuality.App/Services/QualityReportStore.cs",
        "PbiQuality.App/Services/SnapshotStore.cs",
        "PbiQuality.GitHub/GitRunner.cs",
    ];

    private static string Sources([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"));

    private static IEnumerable<(string File, string Text)> Files() =>
        from path in Directory.EnumerateFiles(Sources(), "*.*", SearchOption.AllDirectories)
        let file = Path.GetRelativePath(Sources(), path).Replace('\\', '/')
        where Path.GetExtension(file) is ".cs" or ".xaml" && !file.Split('/').Any(p => p is "obj" or "bin")
        select (file, File.ReadAllText(path));

    /// <summary>What a source file may not do (one line each).</summary>
    private static IEnumerable<string> Problems(string file, string text)
    {
        var isGitHub = file.StartsWith("PbiQuality.GitHub/", StringComparison.Ordinal);
        if (NetworkTypes().Match(text) is { Success: true } type) yield return $"{file}: {type.Value}";
        if (!isGitHub && GitHubSite().IsMatch(text)) yield return $"{file}: github.com";
        if (StartsPrograms().IsMatch(text) && !StartPrograms.Contains(file)) yield return $"{file}: starts a program";
        if (!isGitHub && StartsGit().IsMatch(text)) yield return $"{file}: git";
        if (isGitHub && ForbiddenGit().Match(text) is { Success: true } argument) yield return $"{file}: {argument.Value}";
    }

    [Fact]
    public void Projects_reference_only_what_is_allowed()
    {
        var projects = Directory.EnumerateFiles(Sources(), "*.csproj", SearchOption.AllDirectories).ToList();
        Assert.Equal(Allowed.Keys.Order(), projects.Select(NameOf).Order());
        foreach (var project in projects)
        {
            var references = XDocument.Load(project).Descendants("ProjectReference").Select(r => NameOf((string)r.Attribute("Include")!));
            Assert.Empty(references.Except(Allowed[NameOf(project)]).Select(r => $"{NameOf(project)} -> {r}"));
        }

        static string NameOf(string path) => Path.GetFileNameWithoutExtension(path.Replace('\\', '/')).Replace("PbiQuality.", "");
    }

    [Fact]
    public void Only_the_GitHub_project_may_use_the_network()
    {
        var files = Files().ToList();
        Assert.True(files.Count > 100, "the sources were not found");
        Assert.Empty(files.SelectMany(f => Problems(f.File, f.Text)));
    }

    [Theory]
    [InlineData("PbiQuality.Files/X.cs", "using var c = new HttpClient();")]
    [InlineData("PbiQuality.GitHub/X.cs", "using System.Net.Http;")]
    [InlineData("PbiQuality.App/X.cs", "var url = \"https://github.com/ana/vendas\";")]
    [InlineData("PbiQuality.App/Views/X.xaml", "<Hyperlink NavigateUri=\"https://GitHub.com/ana\" />")]
    [InlineData("PbiQuality.Cli/X.cs", "Process.Start(\"notepad.exe\");")]
    [InlineData("PbiQuality.GitHub/X.cs", "var start = new ProcessStartInfo(git);")]
    [InlineData("PbiQuality.App/Services/BackupStore.cs", "Process.Start(new ProcessStartInfo(\"git.exe\"));")]
    [InlineData("PbiQuality.App/Services/BackupStore.cs", "Process.Start(\"git\", \"push\");")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push\", \"--force\", url);")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push\", \"--force-with-lease\", url);")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push\", url, $\"+{id}:refs/heads/main\");")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"credential\", \"fill\");")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"archive\", \"main\");")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"checkout\", \"main\");")]
    public void A_violation_is_found(string file, string text) => Assert.NotEmpty(Problems(file, text));

    [Theory]
    [InlineData("PbiQuality.GitHub/GitRunner.cs", "var start = new ProcessStartInfo(git);")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push\", \"--porcelain\", url, $\"{id}:refs/heads/main\");")]
    [InlineData("PbiQuality.App/X.cs", "relative.Equals(\".git\"); // a git repository of the user")]
    public void What_is_allowed_is_not_a_violation(string file, string text) => Assert.Empty(Problems(file, text));

    [GeneratedRegex(@"\b(HttpClient|WebClient|WebRequest|HttpListener|TcpClient|UdpClient|Socket|System\.Net)\b")]
    private static partial Regex NetworkTypes();

    [GeneratedRegex(@"github\.com", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubSite();

    [GeneratedRegex(@"\bProcess\.Start\b|\bProcessStartInfo\b|\bnew Process\b")]
    private static partial Regex StartsPrograms();

    [GeneratedRegex("\"(?:[^\"]*[\\\\/])?git(?:\\.exe)?\"", RegexOptions.IgnoreCase)]
    private static partial Regex StartsGit();

    [GeneratedRegex("\"(--force[^\"]*|-f|--mirror|fill|archive|checkout|switch|restore|--no-verify)\"|\"\\+(?=[^\"]*(:|refs/))")]
    private static partial Regex ForbiddenGit();
}
