using PbiQuality.Assist;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Files;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>What the window needs to work with Claude. Without it, it has no page for it.</summary>
/// <param name="Checker">For the model that was read, by its id: a DAX that is good for another one says nothing.</param>
/// <param name="Numbers">The same.</param>
/// <param name="Link">What turns the reading on; off when it is made.</param>
public sealed record ClaudeServices(
    IMeasureService Measures, Func<PowerBiInstance, string, IDaxChecker> Checker, Func<PowerBiInstance, string, CompareNumbers> Numbers, Func<ProposalDesk, SynchronizationContext, IClaudeLink> Link,
    IClaudeConsentStore Consent, IClaudeBlockStore Blocks)
{
    /// <summary>Shows the file that the user installs in Claude; null when PbiQuality is not installed.</summary>
    public Action? ShowExtension { get; init; }

    public static ClaudeServices Create() => new(
        new MeasureService(),
        (instance, databaseId) => new DaxChecker(instance.Server, databaseId),
        (instance, databaseId) => new MeasureValues(instance.Server, databaseId).CompareAsync,
        (desk, ui) => new ClaudeLink((log, mayRead) => new AssistServer(new AssistAnswers(desk, desk, desk, log), mayRead), ui),
        new ClaudeConsentStore(), new ClaudeBlockStore());
}
