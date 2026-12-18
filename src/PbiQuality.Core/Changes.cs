using PbiQuality.Core.Model;

namespace PbiQuality.Core;

/// <summary>The only measure properties this tool may write (CLAUDE.md rule 2).</summary>
public enum MeasureProperty
{
    /// <summary>Formatted DAX. First on purpose: backups saved before 1.1.0 have no property and mean this one.</summary>
    Expression,
    /// <summary>Static format string ("#,0.00").</summary>
    FormatString,
    Description,
}

/// <summary>
/// A new value for one property of one measure. Before is the value as read; it guards against overwriting edits made since.
/// "No value" is always "" here, never null. New code uses the factories, so the property is never forgotten.
/// </summary>
public sealed record MeasureChange(
    string Table, string Name, string Before, string After, MeasureProperty Property = MeasureProperty.Expression)
{
    public static MeasureChange ForFormat(MeasureSnapshot measure, string formatString) =>
        new(measure.Table, measure.Name, ValueOf(measure, MeasureProperty.FormatString), formatString, MeasureProperty.FormatString);

    public static MeasureChange ForDescription(MeasureSnapshot measure, string description) =>
        new(measure.Table, measure.Name, ValueOf(measure, MeasureProperty.Description), description, MeasureProperty.Description);

    /// <summary>The value as read, in the form Before and After use ("" for no value).</summary>
    public static string ValueOf(MeasureSnapshot measure, MeasureProperty property) => property switch
    {
        MeasureProperty.Expression => measure.Expression,
        MeasureProperty.FormatString => measure.FormatString ?? "",
        MeasureProperty.Description => measure.Description ?? "",
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, null),
    };

    /// <summary>The same change the other way round (restoring the original).</summary>
    public MeasureChange Reverse() => this with { Before = After, After = Before };
}

public enum SkipReason
{
    /// <summary>The measure no longer exists (renamed, moved or deleted).</summary>
    NotFound,
    /// <summary>The value in the model differs from the one shown in the preview.</summary>
    ChangedSinceRead,
    /// <summary>The measure has a dynamic format string (DAX): a static one must not replace it.</summary>
    DynamicFormat,
}

public sealed record SkippedChange(MeasureChange Change, SkipReason Reason);

public sealed record ApplyResult(IReadOnlyList<MeasureChange> Applied, IReadOnlyList<SkippedChange> Skipped);
