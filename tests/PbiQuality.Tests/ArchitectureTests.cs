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

    /// <summary>A package may use the network by itself: a new one is added here on purpose, never by accident.</summary>
    private static readonly Dictionary<string, string[]> Packages = new()
    {
        ["Tom"] = ["Microsoft.AnalysisServices.NetCore.retail.amd64", "Microsoft.Identity.Client", "System.Management"],
        ["App"] = ["CommunityToolkit.Mvvm", "WPF-UI"],
    };

    /// <summary>Names of XAML, the example of a rule, and GitHub, which has a check of its own.</summary>
    private static readonly string[] KnownAddresses = ["http://schemas.", "https://api.exemplo.com", "https://github.com/"];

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
        foreach (Match address in Addresses().Matches(text))
            if (!KnownAddresses.Any(k => address.Value.StartsWith(k, StringComparison.OrdinalIgnoreCase))) yield return $"{file}: {address.Value}";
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

            var packages = XDocument.Load(project).Descendants("PackageReference").Select(r => (string)r.Attribute("Include")!);
            Assert.Empty(packages.Except(Packages.GetValueOrDefault(NameOf(project), [])).Select(p => $"{NameOf(project)} -> {p}"));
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
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"credential-manager\", \"get\");")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push\", url, \"+\" + id + \":refs/heads/main\");")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push --force \" + url);")]
    [InlineData("PbiQuality.GitHub/X.cs", "var call = new HttpMessageInvoker(new SocketsHttpHandler());")]
    [InlineData("PbiQuality.App/X.cs", "Process p = new(); p.StartInfo.FileName = tool;")]
    [InlineData("PbiQuality.App/Installing/WindowsSteps.cs", "new ProcessStartInfo(\"cmd.exe\", \"/c git push origin\");")]
    [InlineData("PbiQuality.App/Views/X.xaml", "<Image Source=\"https://cdn.exemplo.com/a.png\" />")]
    [InlineData("PbiQuality.GitHub/X.cs", "const string Site = \"https://gitlab.com/\";")]
    [InlineData("PbiQuality.GitHub/X.cs", "const string Site = \"https://github.com.evil.example/\";")]
    public void A_violation_is_found(string file, string text) => Assert.NotEmpty(Problems(file, text));

    [Theory]
    [InlineData("PbiQuality.GitHub/GitRunner.cs", "var start = new ProcessStartInfo(git);")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push\", \"--porcelain\", url, $\"{id}:refs/heads/main\");")]
    [InlineData("PbiQuality.App/X.cs", "relative.Equals(\".git\"); // a git repository of the user")]
    public void What_is_allowed_is_not_a_violation(string file, string text) => Assert.Empty(Problems(file, text));

    [GeneratedRegex(@"\b(HttpClient|HttpMessageInvoker|SocketsHttpHandler|WebClient|WebRequest|HttpListener|TcpClient|UdpClient|Socket|System\.Net)\b")]
    private static partial Regex NetworkTypes();

    [GeneratedRegex(@"github\.com", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubSite();

    [GeneratedRegex(@"https?://[a-z0-9][^\s""'<]*", RegexOptions.IgnoreCase)]
    private static partial Regex Addresses();

    [GeneratedRegex(@"\bProcess\.Start\b|\bProcessStartInfo\b|\bStartInfo\b|\bnew Process\b|\bProcess\s+\w+\s*=\s*new\b")]
    private static partial Regex StartsPrograms();

    [GeneratedRegex(@"""([^""]*[\\/])?git(\.exe)?""|""[^""\n]*\bgit(\.exe)?\s+(push|fetch|pull|clone|ls-remote)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StartsGit();

    [GeneratedRegex(@"""(-f|--mirror|fill|get|archive|checkout|switch|restore|--no-verify)""|""\+|""[^""\n]*--force")]
    private static partial Regex ForbiddenGit();
}
