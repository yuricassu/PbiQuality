using System.Text.Json;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Mcp;

/// <summary>Takes each request of Claude to its window. Keeps nothing from one request to the next.</summary>
internal sealed class Relay(WindowClient client)
{
    /// <summary>Below the 60 seconds after which a client of the protocol usually gives up without saying why.</summary>
    public TimeSpan AnswerLimit { get; init; } = TimeSpan.FromSeconds(45);

    /// <summary>A window answers about itself at once, even while it reads the model.</summary>
    public TimeSpan ListLimit { get; init; } = TimeSpan.FromSeconds(5);

    /// <exception cref="OperationCanceledException">Claude gave up.</exception>
    public async Task<WindowAnswer> CallAsync(string tool, JsonElement arguments, CancellationToken cancellationToken)
    {
        try
        {
            if (tool == AssistTools.ListReports) return await ListAsync(arguments, cancellationToken).ConfigureAwait(false);
            return PipeOf(arguments) is { } pipe
                ? await client.AskAsync(pipe, tool, arguments, AnswerLimit, cancellationToken).ConfigureAwait(false)
                : WindowAnswer.Failed(WindowStatus.BadReport, tool);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested) { return WindowAnswer.Failed(WindowStatus.Unexpected, tool); }
    }

    private static string? PipeOf(JsonElement arguments)
    {
        if (!arguments.TryGetProperty(AssistTools.Report, out var report) || report.ValueKind != JsonValueKind.String) return null;
        try { return ListedReport.PipeOf(report.GetString()!); }
        catch (InvalidOperationException) { return null; } // half of a character: not a text
    }

    private async Task<WindowAnswer> ListAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var answers = await Task.WhenAll(client.Windows().Select(AskAsync)).ConfigureAwait(false);
        var reports = answers.Select(a => a.Report).OfType<ListedReport>().ToList();
        if (reports.Count > 0) return new(WindowStatus.Answered, JsonSerializer.Serialize(new ReportList(reports), AssistJson.Options));

        var failures = answers.Select(a => a.Answer).Where(a => a.Status is not (WindowStatus.Closed or WindowStatus.ThisOneClosed)).ToList(); // closed since it was found
        return failures.Find(a => a.CameFromAWindow) ?? failures.FirstOrDefault() ?? WindowAnswer.Failed(WindowStatus.Closed, AssistTools.ListReports);

        async Task<(WindowAnswer Answer, ListedReport? Report)> AskAsync(int window)
        {
            var answer = await client.AskAsync(AssistPipe.NameFor(window), AssistTools.ListReports, arguments, ListLimit, cancellationToken).ConfigureAwait(false);
            if (answer.IsError) return (answer, null);
            try
            {
                // The id is the one that was asked, whatever the answer says: it is what leads back to this window.
                if (JsonSerializer.Deserialize<ListedReport>(answer.Text, AssistJson.Options) is { } report) return (answer, report with { Report = ListedReport.IdOf(window) });
            }
            catch (JsonException) { }
            return (WindowAnswer.Failed(WindowStatus.NotUnderstood, AssistTools.ListReports), null);
        }
    }
}
