namespace PbiQuality.Tom;

// Numbers of the model: here, and not in the Core, so that PbiQuality.Assist, which answers Claude, cannot even name them.

/// <summary>One value of a measure, with the DAX it has and with the one proposed, already in the format of the measure.</summary>
/// <param name="Label">The value of the column that the user chose; "" for the total.</param>
/// <param name="Before">Null for a measure that does not exist yet; <see cref="MeasureValues.Broken"/>, <see cref="MeasureValues.TooSlow"/>
/// or <see cref="MeasureValues.NotKnown"/> when the DAX of the model was left out so that the new one could be calculated.</param>
/// <param name="IsSame">Compared before the format: two different numbers may look the same.</param>
public sealed record ComparedValue(string Label, string? Before, string After, bool IsSame)
{
    /// <summary>False when the DAX of the model works, or may work, and its value is not here: then nobody knows whether it changes, and <see cref="IsSame"/> is false.</summary>
    public bool IsCompared { get; init; } = true;
}

/// <param name="Total">Null when it was not calculated.</param>
/// <param name="Rows">The parts by a column, when one was asked for.</param>
/// <param name="HasMoreRows">There are more than <see cref="MeasureValues.MaxRows"/>: the ones that change stay before the others, still in the order of the column.</param>
/// <param name="NotCalculated">
/// Why there are no numbers (pt-BR), or, when there is a total, why there are no parts; null when there is all that was asked for. It may have data of the tables.
/// </param>
public sealed record MeasureComparison(ComparedValue? Total, IReadOnlyList<ComparedValue> Rows, bool HasMoreRows, string? NotCalculated);
