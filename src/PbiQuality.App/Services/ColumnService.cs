using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>Deleting calculated columns and bringing them back, in the model open in Power BI Desktop.</summary>
public interface IColumnService
{
    /// <summary>Looks for uses in the open model. Writes nothing.</summary>
    Task<IReadOnlyList<ColumnCheck>> CheckAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ColumnToRemove> columns);

    /// <summary>All of them or none (only after the check, the confirmation and the backup).</summary>
    Task<RemovalResult> RemoveAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns);

    Task<RecreationResult> RecreateAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns);
}

public sealed class ColumnService : IColumnService
{
    public Task<IReadOnlyList<ColumnCheck>> CheckAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<ColumnToRemove> columns) =>
        Task.Run(() => ColumnWriter.Check(instance.Server, databaseId, columns));

    public Task<RemovalResult> RemoveAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns) =>
        Task.Run(() => ColumnWriter.Remove(instance.Server, databaseId, columns));

    public Task<RecreationResult> RecreateAsync(PowerBiInstance instance, string databaseId, IReadOnlyList<RemovedColumn> columns) =>
        Task.Run(() => ColumnWriter.Recreate(instance.Server, databaseId, columns));
}
