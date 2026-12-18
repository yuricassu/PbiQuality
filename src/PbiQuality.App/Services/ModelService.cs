using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>Everything the UI needs from Power BI Desktop. Async so the window never freezes.</summary>
public interface IModelService
{
    Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync();
    Task<PowerBiInstance> DescribeAsync(ToolArguments args);
    Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken);

    /// <summary>Writes measure expressions, formats and descriptions (only after preview, confirmation and backup). Not cancellable: TOM saves are atomic.</summary>
    Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<MeasureChange> changes);
}

public sealed class ModelService : IModelService
{
    public Task<IReadOnlyList<PowerBiInstance>> FindInstancesAsync() =>
        Task.Run(PowerBiInstanceFinder.FindRunning);

    public Task<PowerBiInstance> DescribeAsync(ToolArguments args) =>
        Task.Run(() => PowerBiInstanceFinder.FindByPort(args.Port));

    public async Task<ModelSnapshot> ReadAsync(PowerBiInstance instance, CancellationToken cancellationToken)
    {
        // TOM calls cannot be cancelled; on cancel the UI simply stops waiting and ignores the result.
        var read = Task.Run(() => ModelReader.ReadSnapshot(new ToolArguments(instance.Server, null)), CancellationToken.None);
        await read.WaitAsync(cancellationToken).ConfigureAwait(false);
        return await read.ConfigureAwait(false);
    }

    public Task<ApplyResult> ApplyAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<MeasureChange> changes) =>
        Task.Run(() => ModelWriter.Apply(instance.Server, databaseId, changes));
}
