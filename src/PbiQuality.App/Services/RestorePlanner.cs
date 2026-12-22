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

    /// <summary>Power BI now keeps this table itself (<see cref="ModelValues.IsProtected"/>).</summary>
    Protected,

    /// <summary>No object with this name in this table.</summary>
    Missing,
}

/// <param name="Current">The value in the model; "" when the object is missing.</param>
/// <param name="Saved">The value from before the write the backup was made for.</param>
public sealed record RestoreItem(string Table, string Name, ModelProperty Property, string Current, string Saved, RestoreState State)
{
    public bool CanRestore => State is RestoreState.AsWritten or RestoreState.Changed;

    public ModelChange ToChange() => CanRestore
        ? new(Table, Name, Current, Saved, Property)
        : throw new InvalidOperationException($"{State} is never restored.");
}

/// <summary>Compares a backup with the open model. Pure: what is chosen then goes through <see cref="ModelWriteFlow"/>, like any write.</summary>
public static class RestorePlanner
{
    public static IReadOnlyList<RestoreItem> Plan(ModelBackup backup, ModelSnapshot model)
    {
        var values = new ModelValues(model); // a name that only changed in case is of the same object
        return backup.Changes.Select(c => values.Find(c.Table, c.Name, c.Property) is { } now
            ? new RestoreItem(now.Table, now.Name, c.Property, now.Value, c.Before, StateOf(c, now))
            : new RestoreItem(c.Table, c.Name, c.Property, "", c.Before, RestoreState.Missing)).ToList();
    }

    private static RestoreState StateOf(ModelChange c, FoundValue now)
    {
        var current = now.Value;
        if (ModelWriteFlow.SameValue(c.Property, current, c.Before)) return RestoreState.AlreadyThere;
        if (now.IsProtected) return RestoreState.Protected;
        if (c.Property == ModelProperty.FormatString && now.HasDynamicFormat) return RestoreState.DynamicFormat;
        if (c.Property == ModelProperty.Expression && !DaxFormatter.SameCode(current, c.Before)) return RestoreState.OtherFormula;
        return ModelWriteFlow.SameValue(c.Property, current, c.After) ? RestoreState.AsWritten : RestoreState.Changed;
    }
}
