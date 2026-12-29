using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Files;
using PbiQuality.ReportLayout;
using PbiQuality.Tom;

namespace PbiQuality.Cli;

/// <param name="ReportProblem">Why its report could not be read (pt-BR); null when it was, or when the project has only the model.</param>
internal sealed record ComparedProject(ProjectLocation Location, VersionContent Content, string? ReportProblem);

/// <summary>Reads a project from its files. Writes nothing, not even the key of the fingerprints.</summary>
internal static class ProjectReader
{
    /// <exception cref="ProjectFileException"/>
    /// <exception cref="ProjectModelException"/>
    public static ModelSnapshot Model(ProjectLocation project, Fingerprint? print = null)
    {
        var (tmdl, bim) = ProjectFiles.ReadModel(project);
        return bim is not null ? ProjectModelReader.FromBim(bim, print) : ProjectModelReader.FromTmdl(tmdl.Select(f => new ProjectDocument(f.Path, f.Text)), print);
    }

    /// <param name="print">The same for the two sides: what different ones make cannot be compared.</param>
    /// <inheritdoc cref="Model" path="/exception"/>
    public static async Task<ComparedProject> ForComparisonAsync(ProjectLocation project, Fingerprint print)
    {
        var model = Model(project, print);
        ReportSnapshot? report = null;
        string? problem = null;
        if (project.ReportFolder is { } folder)
        {
            try { report = (await new ReportService().ReadAsync(folder, print, default)).Snapshot; }
            catch (Exception ex) when (ex is ReportFileException or FormatException) { problem = ex.Message; }
        }
        return new ComparedProject(project, VersionContent.Of(print, model, report), problem);
    }

    /// <summary>Whole sentences, for the user.</summary>
    public static string Explain(ProjectModelException ex) =>
        ex.IsNotSupported ? $"Não foi possível ler o modelo: {ex.Message}"
        : $"Não foi possível ler o modelo: {ex.Message} Corrija o arquivo, ou abra o projeto no Power BI Desktop e salve de novo.";
}
