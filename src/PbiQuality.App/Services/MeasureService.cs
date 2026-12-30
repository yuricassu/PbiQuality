using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>Creating a measure, giving one another DAX and taking both back, in the model open in Power BI Desktop.</summary>
public interface IMeasureService
{
    /// <summary>Writes nothing.</summary>
    /// <returns>Why it cannot be written (pt-BR); empty when it can.</returns>
    Task<IReadOnlyList<string>> CheckAsync(PowerBiInstance instance, string databaseId, MeasureWrite write);

    /// <summary>The texts that would be left out now, since the model has another value. Writes nothing.</summary>
    Task<IReadOnlyList<SkippedChange>> CheckTextsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes);

    /// <summary>Only what the user said yes to, and after the backup. Not cancellable: TOM saves are atomic.</summary>
    Task<MeasureWriteResult> WriteAsync(PowerBiInstance instance, string databaseId, ModelWriteFlow.ApprovedProposal approved);
}

public sealed class MeasureService : IMeasureService
{
    public Task<IReadOnlyList<string>> CheckAsync(PowerBiInstance instance, string databaseId, MeasureWrite write) =>
        Task.Run(() => MeasureWriter.Check(instance.Server, databaseId, write));

    public Task<IReadOnlyList<SkippedChange>> CheckTextsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ModelChange> changes) =>
        Task.Run(() => MeasureWriter.CheckTexts(instance.Server, databaseId, changes));

    public Task<MeasureWriteResult> WriteAsync(PowerBiInstance instance, string databaseId, ModelWriteFlow.ApprovedProposal approved)
    {
        ArgumentNullException.ThrowIfNull(approved);
        var write = approved.Measure ?? throw new ArgumentException("What was approved is not a measure.", nameof(approved));
        return Task.Run(() => MeasureWriter.Write(instance.Server, databaseId, write));
    }
}
