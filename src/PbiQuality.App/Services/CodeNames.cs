using System.IO;

namespace PbiQuality.App.Services;

/// <summary>What a file with a code for a name is of.</summary>
/// <param name="File">Path of the file that has its name.</param>
public readonly record struct CodeId(string File, string? Page, string? Visual, string? Bookmark);

/// <summary>What each file of a project is, for who does not know its folders.</summary>
internal static class CodeNames
{
    /// <param name="path">As it is shown.</param>
    /// <param name="name">Gives the name of a page, visual or bookmark; null when it is not known.</param>
    public static (CodeGroup Group, string Title, string Caption) Of(string path, Func<CodeId, string?> name)
    {
        var parts = path.Split('/');
        var root = Array.FindIndex(parts, p => p.EndsWith(".SemanticModel", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".Report", StringComparison.OrdinalIgnoreCase));
        var file = parts[^1];
        var other = (CodeGroup.Others, file, "Arquivo do projeto");
        if (root < 0 || root == parts.Length - 1) return other;
        var folder = string.Join('/', parts[..(root + 1)]);
        var inside = parts[(root + 1)..];
        return parts[root].EndsWith(".Report", StringComparison.OrdinalIgnoreCase) ? OfReport(folder, inside, name) ?? other : OfModel(inside) ?? other;
    }

    private static (CodeGroup, string, string)? OfModel(string[] parts)
    {
        var title = Path.GetFileNameWithoutExtension(parts[^1]);
        return string.Join('/', parts).ToLowerInvariant() switch
        {
            "model.bim" => (CodeGroup.Model, "Modelo inteiro", "Tabelas, medidas e consultas num arquivo só"),
            "definition/expressions.tmdl" => (CodeGroup.Queries, "Consultas e parâmetros", "Power Query"),
            "definition/relationships.tmdl" => (CodeGroup.Model, "Relacionamentos", "Modelo"),
            "definition/model.tmdl" or "definition/database.tmdl" => (CodeGroup.Model, title.Equals("model", StringComparison.OrdinalIgnoreCase) ? "Configurações do modelo" : "Configurações do banco", "Modelo"),
            "definition/datasources.tmdl" => (CodeGroup.Queries, "Fontes de dados", "Power Query"),
            var path when parts.Length == 3 && path.StartsWith("definition/tables/", StringComparison.Ordinal) => (CodeGroup.Model, title, "Tabela: colunas, medidas e consulta"),
            var path when parts.Length == 3 && path.StartsWith("definition/roles/", StringComparison.Ordinal) => (CodeGroup.Model, title, "Função de segurança"),
            var path when parts.Length == 3 && path.StartsWith("definition/cultures/", StringComparison.Ordinal) => (CodeGroup.Model, title, "Idioma e perguntas em linguagem natural"),
            var path when path.StartsWith("definition/", StringComparison.Ordinal) => (CodeGroup.Model, title, "Modelo"),
            _ => null,
        };
    }

    private static (CodeGroup, string, string)? OfReport(string folder, string[] parts, Func<CodeId, string?> name)
    {
        string PageFile(string page) => $"{folder}/definition/pages/{page}/page.json";
        string PageName(string page) => name(new CodeId(PageFile(page), page, null, null)) ?? $"Página {page}";
        const StringComparison any = StringComparison.OrdinalIgnoreCase;
        switch (parts)
        {
            case ["report.json"]: return (CodeGroup.Pages, "Páginas e visuais", "Relatório inteiro num arquivo só");
            case [var d, "report.json"] when d.Equals("definition", any): return (CodeGroup.Pages, "Configurações do relatório", "Tema, filtros de todas as páginas e opções");
            case [var d, "pages", "pages.json"] when d.Equals("definition", any): return (CodeGroup.Pages, "Ordem das páginas", "Relatório");
            case [var d, "pages", var page, "page.json"] when d.Equals("definition", any): return (CodeGroup.Pages, PageName(page), "Página");
            case [var d, "pages", var page, "visuals", var visual, var file] when d.Equals("definition", any):
                var of = $"{folder}/definition/pages/{page}/visuals/{visual}/visual.json";
                return (CodeGroup.Pages, name(new CodeId(of, page, visual, null)) ?? $"Visual {visual}", file.Equals("mobile.json", any) ? $"Visual no celular · {PageName(page)}" : $"Visual · {PageName(page)}");
            case [var d, "bookmarks", "bookmarks.json"] when d.Equals("definition", any): return (CodeGroup.Pages, "Ordem dos indicadores", "Relatório");
            case [var d, "bookmarks", var file] when d.Equals("definition", any):
                var id = file.Split('.')[0];
                return (CodeGroup.Pages, name(new CodeId($"{folder}/definition/bookmarks/{file}", null, null, id)) ?? $"Indicador {id}", "Indicador");
            case ["StaticResources", ..]: return (CodeGroup.Pages, parts[^1], "Tema ou imagem");
            case [var d, ..] when d.Equals("definition", any) && !parts[^1].Equals("version.json", any): return (CodeGroup.Pages, parts[^1], "Relatório");
            default: return null;
        }
    }
}
