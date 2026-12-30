using System.IO;
using System.Text;
using PbiQuality.Files.Versions;

namespace PbiQuality.Tests.Files;

/// <summary>A made-up project, as the files of a package.</summary>
internal static class SampleProject
{
    public const string Pbip = "vendas.pbip";
    public const string Pbir = "vendas.Report/definition.pbir";

    /// <summary>TMDL and PBIR: line endings, a BOM, accents and bytes that are not text, to be seen byte by byte.</summary>
    public static Dictionary<string, byte[]> New() => new()
    {
        [Pbip] = Text("""{ "version": "1.0", "artifacts": [{ "report": { "path": "vendas.Report" } }] }"""),
        ["vendas.Report/.platform"] = Text("{}"),
        [Pbir] = Text("""{ "version": "4.0", "datasetReference": { "byPath": { "path": "../vendas.SemanticModel" } } }"""),
        ["vendas.Report/definition/report.json"] = Text("""{ "filterConfig": { "filters": [] } }"""),
        ["vendas.Report/definition/pages/pages.json"] = Text("""{ "pageOrder": ["p2", "p1"] }"""),
        ["vendas.Report/definition/pages/p1/page.json"] = Text("""{ "name": "p1", "displayName": "Resumo" }"""),
        ["vendas.Report/definition/pages/p1/visuals/v1/visual.json"] = Text("""
            { "name": "v1", "visual": { "visualType": "card", "query": { "queryState": { "Values": { "projections": [
              { "field": { "Column": { "Expression": { "SourceRef": { "Entity": "Ação" } }, "Property": "Valor" } } }] } } } } }
            """),
        ["vendas.Report/definition/pages/p2/page.json"] = Text("""{ "name": "p2", "displayName": "Início" }"""),
        ["vendas.Report/StaticResources/RegisteredResources/logo.png"] = [0, 255, 13, 10, 26, 128, 7],
        ["vendas.Report/StaticResources/SharedResources/BaseThemes/tema.json"] = Text("""{ "name": "tema" }"""),
        ["vendas.SemanticModel/.platform"] = Text("{}"),
        ["vendas.SemanticModel/definition.pbism"] = Text("""{ "version": "4.0" }"""),
        ["vendas.SemanticModel/diagramLayout.json"] = Text("{}"),
        ["vendas.SemanticModel/definition/model.tmdl"] = [0xEF, 0xBB, 0xBF, .. Text("model Model\r\n\tculture: pt-BR\r\n")],
        ["vendas.SemanticModel/definition/database.tmdl"] = Text("database\n\tcompatibilityLevel: 1567\n"),
        ["vendas.SemanticModel/definition/tables/Ação.tmdl"] = Text("table 'Ação'\n\tcolumn Valor\n"),
        ["vendas.SemanticModel/definition/tables/B b.tmdl"] = Text("table 'B b'\n"),
    };

    /// <summary>The older formats: model.bim and report.json.</summary>
    public static Dictionary<string, byte[]> Legacy()
    {
        var files = New().Where(f => !f.Key.Contains("/definition/")).ToDictionary();
        files["vendas.SemanticModel/model.bim"] = Text("""{ "name": "vendas", "model": {} }""");
        files["vendas.Report/report.json"] = Text("""
            {"sections":[{"name":"s1","displayName":"Página","visualContainers":[{"config":"{\"name\":\"v\",\"singleVisual\":{\"visualType\":\"card\",\"f\":{\"Column\":{\"Expression\":{\"SourceRef\":{\"Entity\":\"T\"}},\"Property\":\"c\"}}}}"}]}]}
            """);
        return files;
    }

    /// <summary>What Power BI and the user leave in the folders and must never go.</summary>
    public static readonly string[] LeftOut =
    [
        "vendas.SemanticModel/TMDLScripts/script.tmdl", "vendas.SemanticModel/DAXQueries/consulta.dax", "vendas.SemanticModel/.pbi/editorSettings.json",
        "vendas.SemanticModel/.pbi/cache.abf", "vendas.SemanticModel/outro.abf", "vendas.SemanticModel/definition/dados.abf", "vendas.SemanticModel/definition/.pbi/x.tmdl",
        "vendas.SemanticModel/definition/notas.txt", "vendas.SemanticModel/notas.tmdl", "vendas.Report/.pbi/localSettings.json", "vendas.Report/definition/notas.txt",
        "vendas.Report/StaticResources/RegisteredResources/atalho.lnk", "vendas.Report/StaticResources/desktop.ini", "vendas.Report/StaticResources/.pbi/a.json",
        "vendas.Report/StaticResources/0.pbip", "vendas.Report/StaticResources/0.pbix", "vendas.Report/StaticResources/0.pbit", "vendas.Report/StaticResources/definition.pbir",
        "vendas.Report/StaticResources/dados.xlsx", "vendas.Report/StaticResources/dados.csv", "vendas.Report/StaticResources/sem-extensao", ".git/vendas.pbip", ".git/vendas.Report/report.json",
        "vendas.Report/definition/pages/.git/config.json", "vendas.Report/model.bim", "vendas.SemanticModel/report.json", "leia-me.txt", "definition/model.tmdl",
    ];

    public static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    public static IReadOnlyList<PackageFile> Files(this Dictionary<string, byte[]> project) => project.Select(f => new PackageFile(f.Key, f.Value)).ToList();

    public static Dictionary<string, byte[]> With(this Dictionary<string, byte[]> project, string path, string text = "{}") => new(project) { [path] = Text(text) };

    public static Dictionary<string, byte[]> Without(this Dictionary<string, byte[]> project, params string[] paths) => project.Where(f => !paths.Contains(f.Key)).ToDictionary();

    /// <returns>The .pbip.</returns>
    public static string WriteTo(this Dictionary<string, byte[]> project, string folder)
    {
        foreach (var (path, content) in project)
        {
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, content);
        }
        return Path.Combine(folder, Pbip);
    }
}
