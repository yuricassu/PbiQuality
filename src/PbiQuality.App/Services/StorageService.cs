using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>How much memory each table and column takes. Nice to have: the reading of the model never waits for it.</summary>
public interface IStorageService
{
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    /// <returns>Null when Power BI Desktop does not answer (in time) or refuses.</returns>
    Task<StorageSnapshot?> ReadAsync(PowerBiInstance instance, string databaseId, CancellationToken cancellationToken);
}

public sealed class StorageService : IStorageService
{
    /// <summary>Longer than connecting and the two queries can take, so that nothing is left running after giving up.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(12);

    public async Task<StorageSnapshot?> ReadAsync(PowerBiInstance instance, string databaseId, CancellationToken cancellationToken)
    {
        // A call that is running cannot be cancelled; on cancel its result is ignored.
        var read = Task.Run(StorageSnapshot? () =>
        {
            try { return StorageReader.Read(instance.Server, databaseId, QueryTimeout); }
            catch (ModelConnectionException) { return null; }
        }, CancellationToken.None);
        try { return await read.WaitAsync(Timeout, cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException) { return null; }
    }
}
