using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.ReportLayout;

/// <summary>What the tool reads of a file at one moment, to compare with another moment.</summary>
/// <param name="KeyId">Of the key that made the fingerprints; those of another key are not compared.</param>
/// <param name="Queries">Null when they could not be read.</param>
/// <param name="Report">Null when there is no report or it could not be read.</param>
public sealed record VersionContent(string KeyId, ModelSnapshot Model, IReadOnlyList<QuerySnapshot>? Queries, ReportSnapshot? Report)
{
    /// <param name="print">The one the model and the report were read with.</param>
    public static VersionContent Of(Fingerprint print, ModelSnapshot model, ReportSnapshot? report)
    {
        ArgumentNullException.ThrowIfNull(print);
        ArgumentNullException.ThrowIfNull(model);
        return new VersionContent(print.KeyId, model, model.Queries?.Select(QuerySnapshot.Of).ToList(), report);
    }
}
