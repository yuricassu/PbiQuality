using System.Text;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.AnalysisServices.Tabular.Serialization;
using Microsoft.AnalysisServices.Tabular.Tmdl;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Tom;

/// <param name="Path">Relative to the "definition" folder: "tables\Vendas.tmdl".</param>
public sealed record ProjectDocument(string Path, string Text);

/// <summary>
/// The files of a project could not be understood; Message is user-facing (pt-BR), without the full path and without any
/// text of the files: the queries in them may have passwords.
/// </summary>
/// <param name="document">Relative to the "definition" folder, when known.</param>
public sealed class ProjectModelException(string message, string? document = null, int? line = null) : Exception(message)
{
    /// <summary>The files are right, and it is this tool that does not know what is in them.</summary>
    public bool IsNotSupported { get; init; }

    public string? Document { get; } = document;
    public int? Line { get; } = line;
}

/// <summary>Reads the model of a PBIP project from the text of its files, without Power BI Desktop. Touches no file: who calls it reads them.</summary>
public static class ProjectModelReader
{
    /// <summary>The current format: one .tmdl per table, in the "definition" folder.</summary>
    /// <exception cref="ProjectModelException">A file is not valid TMDL, or together they are not a model.</exception>
    /// <param name="print">To compare the queries with those of another moment.</param>
    public static ModelSnapshot FromTmdl(IEnumerable<ProjectDocument> documents, Fingerprint? print = null)
    {
        ArgumentNullException.ThrowIfNull(documents);
        return Read(() =>
        {
            var context = MetadataSerializationContext.Create(MetadataSerializationStyle.Tmdl);
            foreach (var d in documents)
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(d.Text));
                context.ReadFromDocument("./" + Path.ChangeExtension(d.Path, null).Replace('\\', '/'), stream);
            }
            return context.ToDatabase();
        }, print);
    }

    /// <summary>The older format: the whole model in "model.bim".</summary>
    /// <inheritdoc cref="FromTmdl" path="/exception"/>
    public static ModelSnapshot FromBim(string json, Fingerprint? print = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json)) throw new ProjectModelException("o arquivo model.bim está vazio.", "model.bim");
        try { return Read(() => JsonSerializer.DeserializeDatabase(json, null, Microsoft.AnalysisServices.CompatibilityMode.PowerBI), print, "model.bim: "); }
        catch (ProjectModelException) when (JsonProblem(json) is { } line)
        {
            throw new ProjectModelException($"model.bim, linha {line}: o arquivo não é um JSON válido.", "model.bim", line);
        }
    }

    /// <summary>The line where the text stops being JSON, which the library gives only inside its message; null when it is JSON.</summary>
    private static int? JsonProblem(string json)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return null;
        }
        catch (System.Text.Json.JsonException ex) { return (int)(ex.LineNumber ?? 0) + 1; }
    }

    /// <param name="file">Starts the message when only one file can be the cause.</param>
    private static ModelSnapshot Read(Func<Database> read, Fingerprint? print, string file = "")
    {
        Model model;
        try
        {
            model = read()?.Model ?? throw new ProjectModelException("os arquivos não têm um modelo.");
        }
        catch (TmdlFormatException ex)
        {
            var document = ex.Document?.Replace("./", "", StringComparison.Ordinal).Replace('/', '\\') + ".tmdl";
            if (ex.Document == "./functions")
                throw new ProjectModelException("o modelo tem funções DAX criadas pelo usuário (functions.tmdl), que o PbiQuality ainda não lê.", document, ex.Line) { IsNotSupported = true };
            // Neither the text of the line nor the exception, which carries it: the line may be of a query with a password.
            throw new ProjectModelException($"{document}, linha {ex.Line}: esta linha não pôde ser entendida.", document, ex.Line);
        }
        catch (Exception ex) when (ex is not ProjectModelException and not OutOfMemoryException)
        {
            // The library has several exception types, none documented for a broken project, and its messages may quote the files.
            throw new ProjectModelException($"{file}o modelo do projeto não pôde ser entendido ({ex.GetType().Name}).");
        }
        // Outside: a bug of ours is not a problem in the files of the user.
        return TomSnapshotMapper.Map(model, print) with { Source = ModelSource.ProjectFiles, Queries = TomQueryReader.Read(model, print) };
    }
}
