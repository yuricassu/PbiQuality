using System.Text;
using System.Text.Json;

namespace PbiQuality.Files.Versions;

internal enum PackagePart
{
    /// <summary>The .pbip.</summary>
    Project,
    Report,
    Model,
}

/// <param name="Folder">The folder of the report or of the model, or the one the .pbip is in ("" for the top).</param>
/// <param name="Relative">The path in <paramref name="Folder"/>.</param>
internal readonly record struct PackagePlace(PackagePart Part, string Folder, string Relative);

/// <summary>
/// Which files of a project may leave this computer, or be accepted from another. What comes from there may have been changed by anyone: only what is in
/// memory is looked at, and no path is ever followed. The problems are in pt-BR, lower case, for the end of a sentence, and never repeat a name or a content.
/// </summary>
internal static class PackageRules
{
    public const int MaxFiles = 20_000;
    /// <summary>GitHub refuses larger ones.</summary>
    public const long MaxFileSize = 100L << 20;
    public const long MaxSize = 250L << 20;
    private const int MaxPathLength = 1000;
    /// <summary>A project has less than ten: thousands of files, each in hundreds of folders, would only take memory.</summary>
    private const int MaxDepth = 30;
    private const int MaxNameLength = 255;

    private const string ReportExtension = ".Report";
    private const string ModelExtension = ".SemanticModel";
    private const string OutsideName = "um nome de arquivo aponta para fora do projeto.";
    private const string BadName = "há um nome de arquivo que o Windows não aceita.";

    private static readonly HashSet<string> ReservedNames = new(
        ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$", .. from port in new[] { "COM", "LPT" } from digit in "0123456789¹²³" select port + digit],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Themes, images and visuals from a file. Anything else could be data, another project, or something that Windows runs.</summary>
    private static readonly HashSet<string> ResourceExtensions = new(
        [".json", ".pbiviz", ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".svg", ".webp", ".tif", ".tiff", ".ico"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Where a file is in the project; null for one that is of neither the report nor the model.</summary>
    public static PackagePlace? PlaceOf(string path)
    {
        var parts = path.Split('/');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            PackagePart part;
            if (Ends(parts[i], ReportExtension)) part = PackagePart.Report;
            else if (Ends(parts[i], ModelExtension)) part = PackagePart.Model;
            else continue;
            return new PackagePlace(part, string.Join('/', parts[..(i + 1)]), string.Join('/', parts[(i + 1)..]));
        }
        return Ends(path, ".pbip") ? new PackagePlace(PackagePart.Project, string.Join('/', parts[..^1]), parts[^1]) : null;
    }

    /// <summary>
    /// The list of what may go: the unknown stays out. Of the model, all the text that may have a password is in what <see cref="ProjectPackage.ReadModel"/>
    /// gives; of the report, <see cref="ProjectPackage.ReadReport"/> skips the files it does not know.
    /// </summary>
    public static bool IsAllowed(string path)
    {
        if (PlaceOf(path) is not { } place) return false;
        var relative = place.Relative;
        if (path.Split('/').Any(p => Same(p, ".pbi") || Same(p, ".git"))) return false;
        return place.Part switch
        {
            PackagePart.Project => true,
            PackagePart.Report => Same(relative, ".platform") || Same(relative, "definition.pbir") || Same(relative, "report.json")
                || (IsIn(relative, "definition/") && Ends(relative, ".json"))
                || (IsIn(relative, "StaticResources/") && ResourceExtensions.Contains(Path.GetExtension(relative))),
            _ => Same(relative, ".platform") || Same(relative, "definition.pbism") || Same(relative, "model.bim") || Same(relative, "diagramLayout.json")
                || (IsIn(relative, "definition/") && Ends(relative, ".tmdl")),
        };
    }

    /// <summary>A visual kept in the report, which is code: it stays out.</summary>
    public static bool IsOwnVisual(string path) => PlaceOf(path) is { Part: PackagePart.Report } place && IsIn(place.Relative, "CustomVisuals/");

    /// <summary>Why this is not a whole project that can be read and opened safely; null when it is.</summary>
    public static string? Problem(IReadOnlyList<PackageFile> files) =>
        SizeProblem(files.Select(f => f.Content.LongLength)) ?? PathProblem(files.Select(f => f.Path)) ?? ProjectProblem(files);

    public static string? SizeProblem(IEnumerable<long> sizes)
    {
        var (count, total) = (0, 0L);
        foreach (var size in sizes)
        {
            if (++count > MaxFiles) return $"são mais de {MaxFiles / 1000} mil arquivos.";
            if (size is < 0 or > MaxFileSize) return $"um dos arquivos passa de {MaxFileSize >> 20} MB.";
            if ((total += size) > MaxSize) return $"os arquivos passam de {MaxSize >> 20} MB.";
        }
        return null;
    }

    private static string? PathProblem(IEnumerable<string> paths)
    {
        // How each file and each folder is written. For Windows, two spellings that differ only in case are the same one.
        var seen = new Dictionary<string, (string Path, bool IsFile)>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (path.Length > MaxPathLength) return BadName;
            if (path.StartsWith('/') || path.Contains('\\') || path.Contains(':')) return OutsideName;
            var parts = path.Split('/');
            if (parts.Length > MaxDepth) return BadName;
            if (parts.Contains("..")) return OutsideName;
            if (parts.Any(p => !IsName(p))) return BadName;
            if (!IsAllowed(path)) return "há arquivos que não são de um projeto do Power BI.";

            for (var length = path.IndexOf('/'); length > 0; length = path.IndexOf('/', length + 1))
            {
                var folder = path[..length];
                if (!seen.TryAdd(folder, (folder, false)) && seen[folder] != (folder, false)) return "há nomes que o Windows não consegue separar.";
            }
            if (!seen.TryAdd(path, (path, true))) return "há nomes que o Windows não consegue separar.";
        }
        return null;
    }

    /// <summary>Of one file or folder, that Windows would create exactly as it is written.</summary>
    private static bool IsName(string name) =>
        name.Length is > 0 and <= MaxNameLength
        && name[^1] is not ('.' or ' ') // Windows takes these out: it would be another name
        && !name.Any(c => char.IsControl(c) || c is '<' or '>' or '"' or '|' or '?' or '*' or ':' or '\\' or '/')
        && !name.EnumerateRunes().Contains(Rune.ReplacementChar) // it was not text, or half of a character
        && !ReservedNames.Contains(name.Split('.')[0].TrimEnd(' '));

    private static string? ProjectProblem(IReadOnlyList<PackageFile> files)
    {
        var places = files.Select(f => (File: f, Place: PlaceOf(f.Path)!.Value)).ToLookup(f => f.Place.Part);
        // With two, what is read here could be other than what Power BI opens.
        if (places.Any(p => p.Key == PackagePart.Project ? p.Count() > 1 : p.Any(f => f.Place.Folder != p.First().Place.Folder))) return "há mais de um projeto nos arquivos.";
        bool Has(PackagePart part, Func<string, bool> isIt) => places[part].Any(f => isIt(f.Place.Relative));

        if (!places[PackagePart.Model].Any()) return "falta o modelo, que fica numa pasta terminada em .SemanticModel.";
        var (isTmdl, isBim) = (Has(PackagePart.Model, r => IsIn(r, "definition/")), Has(PackagePart.Model, r => Same(r, "model.bim")));
        if (isTmdl && isBim) return "o modelo está em dois formatos, em model.bim e na pasta definition.";
        if (!isTmdl && !isBim) return "faltam os arquivos do modelo.";
        if (!Has(PackagePart.Model, r => Same(r, "definition.pbism"))) return "falta o arquivo definition.pbism do modelo.";
        var model = places[PackagePart.Model].First().Place.Folder;

        string? report = null;
        if (places[PackagePart.Report].Any())
        {
            report = places[PackagePart.Report].First().Place.Folder;
            var (isPbir, isLegacy) = (Has(PackagePart.Report, r => IsIn(r, "definition/")), Has(PackagePart.Report, r => Same(r, "report.json")));
            if (isPbir && isLegacy) return "o relatório está em dois formatos, em report.json e na pasta definition.";
            if (!isLegacy && !Has(PackagePart.Report, r => Same(r, "definition/report.json"))) return "faltam os arquivos do relatório.";
            var link = places[PackagePart.Report].FirstOrDefault(f => Same(f.Place.Relative, "definition.pbir"));
            if (link.File is null) return "falta o arquivo definition.pbir do relatório.";
            if (ReferenceProblem("o relatório", link.File, report, model) is { } wrongModel) return wrongModel;
        }
        return places[PackagePart.Project].FirstOrDefault() is { File: { } pbip, Place.Folder: var folder } ? ReferenceProblem("o arquivo .pbip", pbip, folder, report) : null;
    }

    /// <summary>Every "path" in the file must lead to <paramref name="target"/>: other programs may read it in ways this one does not (another case, a repeated key).</summary>
    /// <param name="who">For the sentence.</param>
    /// <param name="folder">Where the paths start.</param>
    private static string? ReferenceProblem(string who, PackageFile file, string folder, string? target)
    {
        try
        {
            using var document = JsonDocument.Parse(file.ReadText(), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var properties = Properties(document.RootElement).ToList();
            if (properties.Any(p => Same(p.Name, "byConnection") && p.Value.ValueKind != JsonValueKind.Null)) return $"{who} usa um modelo publicado, que não está nos arquivos.";
            var paths = properties.Where(p => Same(p.Name, "path") && p.Value.ValueKind == JsonValueKind.String).Select(p => Resolve(p.Value.GetString()!, folder)).ToList();
            if (paths.Contains(null)) return $"{who} aponta para um lugar fora do projeto.";
            return target is null || paths.Count == 0 || paths.Any(p => !Same(p!, target)) ? $"{who} aponta para uma pasta que não está nos arquivos." : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return $"{who} não diz o que abrir de um jeito que se possa conferir."; }
    }

    private static IEnumerable<JsonProperty> Properties(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => Properties(p.Value).Prepend(p)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Properties),
        _ => [],
    };

    /// <summary>Only text: nothing is asked of Windows, which would go to a server named in it. Null when it leads out of the project.</summary>
    private static string? Resolve(string reference, string folder)
    {
        if (reference.StartsWith('/') || reference.StartsWith('\\')) return null;
        var place = folder.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var part in reference.Split('/', '\\'))
        {
            if (part is "" or ".") continue;
            if (part == "..")
            {
                if (place.Count == 0) return null;
                place.RemoveAt(place.Count - 1);
            }
            else if (IsName(part)) place.Add(part);
            else return null;
        }
        return string.Join('/', place);
    }

    public static bool IsIn(string path, string folder) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    public static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private static bool Ends(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
