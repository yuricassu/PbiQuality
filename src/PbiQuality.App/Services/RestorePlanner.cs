using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.App.Services;

/// <summary>What can be done with one value of a backup, compared with the open model.</summary>
public enum RestoreState
{
    /// <summary>The model still has the value the tool wrote: restoring loses nothing.</summary>
    AsWritten,

    /// <summary>Changed after the backup: restoring would discard newer work, so the user has to ask for it.</summary>
    Changed,

    /// <summary>The model already has the saved value.</summary>
    AlreadyThere,

    /// <summary>The saved DAX is another formula, and the tool only writes the layout of the same one (CLAUDE.md rule 2).</summary>
    OtherFormula,

    /// <summary>The measure now has a dynamic format, which a fixed one would replace.</summary>
    DynamicFormat,

    /// <summary>No measure with this name in this table.</summary>
    Missing,
}

/// <param name="Current">The value in the model; "" when the measure is missing.</param>
/// <param name="Saved">The value from before the write the backup was made for.</param>
public sealed record RestoreItem(string Table, string Name, MeasureProperty Property, string Current, string Saved, RestoreState State)
{
    public bool CanRestore => State is RestoreState.AsWritten or RestoreState.Changed;

    public MeasureChange ToChange() => CanRestore
        ? new(Table, Name, Current, Saved, Property)
        : throw new InvalidOperationException($"{State} is never restored.");
}

/// <summary>Compares a backup with the open model. Pure: what is chosen then goes through <see cref="MeasureWriteFlow"/>, like any write.</summary>
public static class RestorePlanner
{
    public static IReadOnlyList<RestoreItem> Plan(MeasureBackup backup, ModelSnapshot model)
    {
        // Names ignore case in Power BI: a measure whose name only changed in case is the same one. The exact name goes first.
        var measures = model.Tables.SelectMany(t => t.Measures).ToLookup(m => (m.Table.ToUpperInvariant(), m.Name.ToUpperInvariant()));
        return backup.Changes.Select(c =>
        {
            var same = measures[(c.Table.ToUpperInvariant(), c.Name.ToUpperInvariant())];
            if ((same.FirstOrDefault(m => m.Table == c.Table && m.Name == c.Name) ?? same.FirstOrDefault()) is not { } measure)
                return new RestoreItem(c.Table, c.Name, c.Property, "", c.Before, RestoreState.Missing);
            var current = MeasureChange.ValueOf(measure, c.Property);
            return new RestoreItem(measure.Table, measure.Name, c.Property, current, c.Before, StateOf(c, measure, current));
        }).ToList();
    }

    private static RestoreState StateOf(MeasureChange c, MeasureSnapshot measure, string current)
    {
        if (MeasureWriteFlow.SameValue(c.Property, current, c.Before)) return RestoreState.AlreadyThere;
        if (c.Property == MeasureProperty.FormatString && measure.FormatStringExpression is not null) return RestoreState.DynamicFormat;
        if (c.Property == MeasureProperty.Expression && !DaxFormatter.SameCode(current, c.Before)) return RestoreState.OtherFormula;
        return MeasureWriteFlow.SameValue(c.Property, current, c.After) ? RestoreState.AsWritten : RestoreState.Changed;
    }
}
