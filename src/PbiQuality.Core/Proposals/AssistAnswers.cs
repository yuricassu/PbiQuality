using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PbiQuality.Core.Proposals;

/// <summary>
/// What a window answers to <see cref="AssistTools.ListReports"/>, about itself. pbiq-mcp.exe asks every window, leaves out the ones that do not answer
/// in time, and gives Claude a <see cref="ReportList"/>. The other tools go to one window, and their answer passes as it is.
/// </summary>
/// <param name="Report">The id for the other tools: the process of the window. It becomes the name of the pipe only through <see cref="PipeOf"/>.</param>
/// <param name="FileName">Without the folder; null while there is no model.</param>
/// <param name="IsReady">False while the window is reading the model, or has none: the other tools answer with an error that says so.</param>
public sealed record ListedReport(string Report, string? FileName, bool IsReady)
{
    public static string IdOf(int processId) => processId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The pipe of an id that came from Claude; null when it cannot be one.</summary>
    public static string? PipeOf(string report) =>
        int.TryParse(report, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 && IdOf(id) == report ? AssistPipe.NameFor(id) : null;
}

public sealed record ReportList(IReadOnlyList<ListedReport> Reports);

/// <summary>How the answers are written for Claude.</summary>
public static class AssistJson
{
    /// <summary>"next_cursor", as the names of the arguments, and "ação" as it is: escaped, it would take six times the space. Never goes into HTML.</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };
}
