namespace PbiQuality.Tom;

// Numbers of the model: here, and not in the Core, so that PbiQuality.Assist, which answers Claude, cannot even name them.

/// <summary>One value of a measure, with the DAX it has and with the one proposed, already in the format of the measure.</summary>
/// <param name="Label">The value of the column that the user chose; "" for the total.</param>
/// <param name="Before">Null for a measure that does not exist yet.</param>
/// <param name="IsSame">Compared before the format: two different numbers may look the same.</param>
public sealed record ComparedValue(string Label, string? Before, string After, bool IsSame);

/// <param name="Total">Null when it was not calculated.</param>
/// <param name="Rows">The parts by a column, when one was asked for.</param>
/// <param name="HasMoreRows">Only the first ones are here.</param>
/// <param name="NotCalculated">Why there are no numbers (pt-BR); null when there are.</param>
public sealed record MeasureComparison(ComparedValue? Total, IReadOnlyList<ComparedValue> Rows, bool HasMoreRows, string? NotCalculated);
