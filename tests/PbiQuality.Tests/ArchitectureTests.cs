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
        ["Mcp"] = ["Core"],
        ["Assist"] = ["Core", "Dax", "Analysis"],
        ["Cli"] = ["Core", "PowerQuery", "Dax", "ReportLayout", "Tom", "Analysis", "Html", "Files"],
        ["App"] = ["Core", "PowerQuery", "Dax", "ReportLayout", "Tom", "Analysis", "Html", "Files", "GitHub", "Assist"],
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
        ["Mcp"] = ["ModelContextProtocol.Core"],
    };

    /// <summary>Names of XAML, the example of a rule, and GitHub, which has a check of its own.</summary>
    private static readonly string[] KnownAddresses = ["http://schemas.", "https://api.exemplo.com", "https://github.com/"];

    /// <summary>Who may write to a model, or send the engine a command: any command may be one that writes, without SaveChanges.</summary>
    private static readonly Dictionary<string, string[]> ReachTheModel = new()
    {
        ["SaveChanges"] = ["PbiQuality.Tom/ModelWriter.cs"],
        ["ExecuteReader"] = ["PbiQuality.Tom/StorageReader.cs", "PbiQuality.Tom/DaxQuery.cs"], // the second one, for any DAX: it escapes the text and sets the time limit
        ["Measures.Add"] = ["PbiQuality.Tom/MeasureWriter.cs"],
        ["Measures.Remove"] = ["PbiQuality.Tom/MeasureWriter.cs"],
    };

    /// <summary>The only one that takes the text of the files of a project to be masked, for the window (third exception about the text of the queries).</summary>
    private const string CodeReader = "PbiQuality.App/Services/CodeReader.cs";

    /// <summary>The two ends of the pipe with Claude. They open no file and see nothing that writes to a model.</summary>
    private static bool TalksToClaude(string file) => file.StartsWith("PbiQuality.Mcp/", StringComparison.Ordinal) || file.StartsWith("PbiQuality.Assist/", StringComparison.Ordinal);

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
        if (!TalksToClaude(file) && Pipes().Match(text) is { Success: true } pipe) yield return $"{file}: {pipe.Value}";
        if (Pipes().IsMatch(text) && (OtherComputer().IsMatch(text) || OpensPipe().Matches(Comments().Replace(text, "")).Any(p => !p.Value.Contains("PipeOptions.CurrentUserOnly", StringComparison.Ordinal))))
            yield return $"{file}: a pipe for another computer or user";
        if (TalksToClaude(file) && UsesFiles().Match(text) is { Success: true } use) yield return $"{file}: {use.Value}";
        if (file != CodeReader && !file.StartsWith("PbiQuality.PowerQuery/", StringComparison.Ordinal) && MasksText().Match(text) is { Success: true } mask) yield return $"{file}: {mask.Value}";
        if (!file.StartsWith("PbiQuality.PowerQuery/", StringComparison.Ordinal) && !file.StartsWith("PbiQuality.App/", StringComparison.Ordinal) && MaskedText().Match(text) is { Success: true } masked) yield return $"{file}: {masked.Value}";
        if (file.StartsWith("PbiQuality.Tom/", StringComparison.Ordinal))
        {
            foreach (Match command in ModelCommands().Matches(text))
                if (!ReachTheModel.GetValueOrDefault(command.Groups[1].Value, []).Contains(file)) yield return $"{file}: {command.Value}";
        }
        else
        {
            if (ModelLibrary().Match(text) is { Success: true } library) yield return $"{file}: {library.Value}";
            if (!file.StartsWith("PbiQuality.App/Services/", StringComparison.Ordinal) && Writers().Match(text) is { Success: true } writer) yield return $"{file}: {writer.Value}";
        }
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

    [Theory]
    [InlineData("Mcp", "Core")]
    [InlineData("Assist", "Core Dax ReportLayout Analysis")]
    public void What_talks_to_Claude_cannot_see_what_writes_to_a_model(string project, string all)
    {
        var seen = new HashSet<string>();
        void See(string name) { foreach (var other in Allowed[name]) if (seen.Add(other)) See(other); }
        See(project);
        Assert.Equal(all.Split(' ').Order(), seen.Order());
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
    [InlineData("PbiQuality.App/X.cs", "using System.IO.Pipes;")]
    [InlineData("PbiQuality.GitHub/X.cs", "new NamedPipeClientStream(name);")]
    [InlineData("PbiQuality.Assist/X.cs", "File.WriteAllText(path, dax);")]
    [InlineData("PbiQuality.Mcp/X.cs", "using var log = new StreamWriter(path);")]
    [InlineData("PbiQuality.Mcp/X.cs", "Process.Start(\"PbiQuality.exe\");")]
    [InlineData("PbiQuality.Mcp/X.cs", "new HttpClientTransport(options);")]
    [InlineData("PbiQuality.Mcp/X.cs", "new StdioClientTransport(options);")]
    [InlineData("PbiQuality.Mcp/X.cs", "using ModelContextProtocol.Client;")]
    [InlineData("PbiQuality.Mcp/X.cs", "new StreamableHttpServerTransport();")]
    [InlineData("PbiQuality.Mcp/X.cs", "var text = File.ReadAllText(path);")]
    [InlineData("PbiQuality.Mcp/X.cs", "new NamedPipeClientStream(\"servidor\", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);")]
    [InlineData("PbiQuality.Mcp/X.cs", "new NamedPipeClientStream(\".\", name, PipeDirection.InOut);")]
    [InlineData("PbiQuality.Assist/X.cs", "new NamedPipeServerStream(name);")]
    [InlineData("PbiQuality.Assist/X.cs", "new NamedPipeServerStream(name); // PipeOptions.CurrentUserOnly")]
    [InlineData("PbiQuality.Assist/X.cs", "new NamedPipeServerStream(name /* PipeOptions.CurrentUserOnly */);")]
    [InlineData("PbiQuality.Assist/X.cs", "new NamedPipeServerStream(a, PipeOptions.CurrentUserOnly); new NamedPipeServerStream(b);")]
    [InlineData("PbiQuality.Mcp/X.cs", "using NamedPipeClientStream pipe = new(\"servidor\", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);")]
    [InlineData("PbiQuality.Assist/X.cs", "new System.IO.Pipes.NamedPipeServerStream(name);")]
    [InlineData("PbiQuality.Assist/X.cs", "private NamedPipeServerStream Open(bool isFirst) => new(name);")]
    [InlineData("PbiQuality.Assist/X.cs", "private NamedPipeServerStream Pipe { get; } = new(name);")]
    [InlineData("PbiQuality.Assist/X.cs", "NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly, 0, 0, security);")]
    [InlineData("PbiQuality.Tom/ModelWriter.cs", "server.SendXmlaRequest(type, reader);")]
    [InlineData("PbiQuality.Tom/ModelWriter.cs", "database.Update(UpdateOptions.ExpandFull);")]
    [InlineData("PbiQuality.Tom/ModelWriter.cs", "database.Drop();")]
    [InlineData("PbiQuality.Tom/ColumnWriter.cs", "model.SaveChanges();")]
    [InlineData("PbiQuality.Tom/ModelWriter.cs", "server.ExecuteReader(text, out var errors);")]
    [InlineData("PbiQuality.Tom/StorageReader.cs", "server.Execute(command);")]
    [InlineData("PbiQuality.Tom/ModelWriter.cs", "table.Measures.Remove(measure);")]
    [InlineData("PbiQuality.Tom/ModelWriter.cs", "model.RequestRefresh(RefreshType.Full);")]
    [InlineData("PbiQuality.Assist/X.cs", "using Microsoft.AnalysisServices.Tabular;")]
    [InlineData("PbiQuality.App/X.cs", "using Microsoft.AnalysisServices.Tabular;")]
    [InlineData("PbiQuality.App/ViewModels/X.cs", "ModelWriter.Apply(server, id, changes);")]
    [InlineData("PbiQuality.Cli/X.cs", "MeasureWriter.Create(server, id, measure);")]
    [InlineData("PbiQuality.App/ViewModels/X.cs", "ProjectTextMask.Hide(before, after, ct);")]
    [InlineData("PbiQuality.App/Services/X.cs", "new ProjectText(path, text);")]
    [InlineData("PbiQuality.Cli/X.cs", "using static PbiQuality.PowerQuery.ProjectTextMask;")]
    [InlineData("PbiQuality.Cli/X.cs", "void Print(MaskedProject project) { }")]
    [InlineData("PbiQuality.Html/X.cs", "IReadOnlyList<MaskedLine> lines;")]
    [InlineData("PbiQuality.Assist/X.cs", "MaskedFile file;")]
    public void A_violation_is_found(string file, string text) => Assert.NotEmpty(Problems(file, text));

    [Theory]
    [InlineData("PbiQuality.GitHub/GitRunner.cs", "var start = new ProcessStartInfo(git);")]
    [InlineData("PbiQuality.GitHub/WorkRepository.cs", "Run(\"push\", \"--porcelain\", url, $\"{id}:refs/heads/main\");")]
    [InlineData("PbiQuality.App/X.cs", "relative.Equals(\".git\"); // a git repository of the user")]
    [InlineData("PbiQuality.Mcp/X.cs", "new NamedPipeClientStream(\".\", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);")]
    [InlineData("PbiQuality.Mcp/X.cs", "Directory.GetFiles(pipes);")]
    [InlineData("PbiQuality.Mcp/X.cs", "using ModelContextProtocol.Server; new StdioServerTransport(options);")]
    [InlineData("PbiQuality.Assist/X.cs", "new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);")]
    [InlineData("PbiQuality.Tom/DaxQuery.cs", "server.ExecuteReader(text, out var errors, properties, true);")]
    [InlineData("PbiQuality.Assist/X.cs", "using System.IO.Pipes;")]
    [InlineData("PbiQuality.Tom/ModelWriter.cs", "model.SaveChanges();")]
    [InlineData("PbiQuality.Tom/ColumnWriter.cs", "// all in one SaveChanges")]
    [InlineData("PbiQuality.Tom/MeasureWriter.cs", "table.Measures.Add(measure);")]
    [InlineData("PbiQuality.App/Services/X.cs", "ModelWriter.Apply(server, id, changes);")]
    [InlineData("PbiQuality.App/Services/CodeReader.cs", "ProjectTextMask.Hide([new ProjectText(path, text)], after, ct);")]
    [InlineData("PbiQuality.App/ViewModels/CodeViewModel.cs", "IReadOnlyList<MaskedLine> lines;")]
    public void What_is_allowed_is_not_a_violation(string file, string text) => Assert.Empty(Problems(file, text));

    [GeneratedRegex(@"\b(HttpClient|HttpMessageInvoker|SocketsHttpHandler|WebClient|WebRequest|HttpListener|TcpClient|UdpClient|Socket|System\.Net|ModelContextProtocol\.Client|McpClient\w*|\w+ClientTransport\w*|StreamableHttp\w*|Sse\w*Transport\w*)\b")]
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

    [GeneratedRegex(@"\bSystem\.IO\.Pipes\b|\b(Named|Anonymous)Pipe\w*")]
    private static partial Regex Pipes();

    /// <summary>The first argument has to be written there, and be this computer. "NamedPipeClientStream pipe = new(…)" is refused: the type goes after the new.</summary>
    [GeneratedRegex(@"\bnew\s+([\w.:]+[.:])?NamedPipeClientStream\s*\((?!\s*""\."")|\bNamedPipe\w+\??\s+\w+\s*(\([^)]*\)\s*|\{[^}]*\}\s*)?=>?\s*new\s*\(|\bNamedPipeServerStreamAcl\b")]
    private static partial Regex OtherComputer();

    /// <summary>To the end of the statement: each pipe has to say it, and not only one of the file.</summary>
    [GeneratedRegex(@"\bnew\s+([\w.:]+[.:])?NamedPipe\w+\s*\([^;]*")]
    private static partial Regex OpensPipe();

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"\bFile\.\w+|\b(FileStream|StreamWriter|StreamReader|FileInfo)\b|\bDirectory\.(Create|Delete|Move)\w*")]
    private static partial Regex UsesFiles();

    [GeneratedRegex(@"\b(SaveChanges|Execute\w*|(?:Send|Start)XmlaRequest|Request(?:Refresh|Merge\w*|Rename)|(?<=\.)(?:Update|Drop|Restore|Synchronize)|Measures\.(?:Add|Remove\w*|Clear|Insert))\s*\(")]
    private static partial Regex ModelCommands();

    [GeneratedRegex(@"\bProjectText(Mask)?\b")]
    private static partial Regex MasksText();

    [GeneratedRegex(@"\bMasked(Project|File|Line)\b")]
    private static partial Regex MaskedText();

    [GeneratedRegex(@"\bMicrosoft\.AnalysisServices\b")]
    private static partial Regex ModelLibrary();

    [GeneratedRegex(@"\b(Model|Column|Measure)Writer\b")]
    private static partial Regex Writers();
}
