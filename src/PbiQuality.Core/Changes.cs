namespace PbiQuality.Core;

/// <summary>A new expression for one measure. Before is the expression as read; it guards against overwriting edits made since.</summary>
public sealed record MeasureChange(string Table, string Name, string Before, string After)
{
    /// <summary>The same change the other way round (restoring the original).</summary>
    public MeasureChange Reverse() => this with { Before = After, After = Before };
}

public enum SkipReason
{
    /// <summary>The measure no longer exists (renamed, moved or deleted).</summary>
    NotFound,
    /// <summary>The expression in the model differs from the one shown in the preview.</summary>
    ChangedSinceRead,
}

public sealed record SkippedChange(MeasureChange Change, SkipReason Reason);

public sealed record ApplyResult(IReadOnlyList<MeasureChange> Applied, IReadOnlyList<SkippedChange> Skipped);
