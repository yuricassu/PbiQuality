using System.Text.Json.Serialization;

namespace PbiQuality.Core;

/// <summary>
/// The step that the tool put at the end of a Power Query query to take columns out (CLAUDE.md rule 2). Only names and fingerprints:
/// the text of the query is never kept. Saved as it is in the backups.
/// </summary>
/// <param name="Columns">Names in the query, which may not be those of the model.</param>
/// <param name="Print">Of what the step does. It can only be taken out while this is the same.</param>
/// <param name="Before">Of the whole query as it was before the step.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AddedStep(string Table, string Name, IReadOnlyList<string> Columns, string Print, string Before)
{
    /// <summary>What Power BI in Portuguese calls such a step, and who made it. The next ones get a number.</summary>
    public const string BaseName = "Colunas Removidas (PbiQuality)";

    /// <summary>A backup edited by hand may bring anything.</summary>
    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Table) && Name?.StartsWith(BaseName, StringComparison.Ordinal) == true
        && Columns is { Count: > 0 } && Columns.All(c => !string.IsNullOrEmpty(c)) && !string.IsNullOrEmpty(Print) && !string.IsNullOrEmpty(Before);

    /// <summary>The generated equality compares the lists by reference.</summary>
    public bool IsSame(AddedStep other) => (Table, Name, Print, Before) == (other.Table, other.Name, other.Print, other.Before) && Columns.SequenceEqual(other.Columns, StringComparer.Ordinal);
}
