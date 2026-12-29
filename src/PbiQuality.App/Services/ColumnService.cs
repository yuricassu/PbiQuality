using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>Deleting columns and bringing them back, in the model open in Power BI Desktop.</summary>
public interface IColumnService
{
    /// <summary>Looks for uses in the open model. Writes nothing.</summary>
    Task<IReadOnlyList<ColumnCheck>> CheckAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ColumnToRemove> columns);

    /// <summary>The steps that the queries of these columns would get. Writes nothing.</summary>
    Task<IReadOnlyList<AddedStep>> PlanStepsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, Fingerprint print);

    /// <summary>Whether Power BI has the steps now.</summary>
    Task<bool> HasStepsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<AddedStep> steps, Fingerprint print);

    /// <summary>All of them or none, with their steps (only after the check, the confirmation and the backup).</summary>
    Task<RemovalResult> RemoveAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print);

    Task<RecreationResult> RecreateAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print);
}

public sealed class ColumnService : IColumnService
{
    public Task<IReadOnlyList<ColumnCheck>> CheckAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ColumnToRemove> columns) =>
        Task.Run(() => ColumnWriter.Check(instance.Server, databaseId, columns));

    public Task<IReadOnlyList<AddedStep>> PlanStepsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, Fingerprint print) =>
        Task.Run(() => ColumnWriter.PlanSteps(instance.Server, databaseId, columns, print));

    public Task<bool> HasStepsAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<AddedStep> steps, Fingerprint print) =>
        Task.Run(() => ColumnWriter.HasSteps(instance.Server, databaseId, steps, print));

    public Task<RemovalResult> RemoveAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print) =>
        Task.Run(() => ColumnWriter.Remove(instance.Server, databaseId, columns, steps, print));

    public Task<RecreationResult> RecreateAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print) =>
        Task.Run(() => ColumnWriter.Recreate(instance.Server, databaseId, columns, steps, print));
}
