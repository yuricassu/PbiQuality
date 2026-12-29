using System.Text.Json.Serialization;

namespace PbiQuality.Core;

// The exception of CLAUDE.md rule 2, apart from ModelChange on purpose: a change writes one property, and nothing that writes
// properties may delete. There is no "kind of object" here: these types only know columns, calculated or from a Power Query query.

/// <summary>A column that the user marked, as it was read.</summary>
/// <param name="Expression">Empty for one that comes from a query.</param>
public sealed record ColumnToRemove(string Table, string Name, string Expression)
{
    /// <summary>Its name in the query it comes from; null for a calculated one.</summary>
    public string? SourceColumn { get; init; }

    public string Reference => $"{Table}[{Name}]";
}

/// <summary>Everything needed to bring a deleted column back. Saved as it is in the backups.</summary>
/// <param name="Expression">The DAX, also inside the definition: here for people and to check the definition against. Empty for one that comes from a query.</param>
/// <param name="Definition">The column as the Tabular Object Model writes it, without dates nor state. Only PbiQuality.Tom reads it.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RemovedColumn(string Table, string Name, string Expression, string Definition)
{
    /// <summary>
    /// Its name in the query it comes from; null for a calculated one. Versions before 2.2.1 do not know it and refuse the backup whole.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceColumn { get; init; }

    [JsonIgnore] public bool IsFromQuery => SourceColumn is not null;
    [JsonIgnore] public string Reference => $"{Table}[{Name}]";

    /// <summary>A backup edited by hand may bring anything.</summary>
    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Table) && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Definition)
        && (SourceColumn is null ? !string.IsNullOrWhiteSpace(Expression) : SourceColumn.Length > 0 && Expression is "");
}

/// <summary>What the open model says about one marked column.</summary>
/// <param name="Definition">Null when something blocks it.</param>
/// <param name="Blocks">Why it cannot be deleted (pt-BR); empty when no use was found.</param>
public sealed record ColumnCheck(ColumnToRemove Column, RemovedColumn? Definition, IReadOnlyList<string> Blocks)
{
    public bool IsFree => Definition is not null && Blocks.Count == 0;
}

/// <summary>Something of the model that the engine cannot calculate.</summary>
/// <param name="Where">"medida [Margem]".</param>
public sealed record ModelError(string Where, string Message);

/// <param name="Blocked">Not empty: the model changed since the check, and nothing was deleted.</param>
/// <param name="NewErrors">What had no error before and has one now.</param>
public sealed record RemovalResult(IReadOnlyList<RemovedColumn> Removed, IReadOnlyList<ColumnCheck> Blocked, IReadOnlyList<ModelError> NewErrors);

/// <param name="Problem">Why it was not brought back (pt-BR).</param>
public sealed record SkippedColumn(RemovedColumn Column, string Problem);

/// <param name="Notes">What could not come back with a column (pt-BR).</param>
public sealed record RecreationResult(IReadOnlyList<RemovedColumn> Recreated, IReadOnlyList<SkippedColumn> Skipped, IReadOnlyList<string> Notes)
{
    /// <summary>The steps taken out of the queries.</summary>
    public IReadOnlyList<AddedStep> RemovedSteps { get; init; } = [];

    /// <summary>What had no error before and has one now, such as a column that needs another one that is gone.</summary>
    public IReadOnlyList<ModelError> NewErrors { get; init; } = [];
}
