using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Dax;
using PbiQuality.Tom;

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

/// <summary>What can be done with a backup of one measure (<see cref="ModelBackup.Measure"/>).</summary>
/// <param name="State">Changed also for a measure that the tool created: then it is not deleted.</param>
/// <param name="Current">As the model has it; null when it is not there.</param>
/// <param name="Back">What brings back how it was; null when nothing can. The open model still has the last word.</param>
public sealed record RestoreMeasure(MeasureWrite Saved, RestoreState State, MeasureSnapshot? Current, MeasureWrite? Back)
{
    public bool CanRestore => Back is not null;

    /// <summary>What is not as the tool created it, in pt-BR ("o DAX"): why a created measure is not deleted.</summary>
    public IReadOnlyList<string> Differences { get; init; } = [];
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

    /// <summary>The way back of one write of a measure. One that was deleted is not created again: its definition is in the backup.</summary>
    public static RestoreMeasure Plan(MeasureWrite saved, ModelSnapshot model)
    {
        if (saved.Edit is { } edit)
        {
            var measures = model.AllMeasures.Where(m => Same(m.Table, edit.Table) && Same(m.Name, edit.Name)).ToList();
            var now = measures.FirstOrDefault(m => (m.Table, m.Name) == (edit.Table, edit.Name)) ?? measures.FirstOrDefault();
            if (now is null || !string.IsNullOrEmpty(edit.LineageTag) && now.LineageTag != edit.LineageTag) return new(saved, RestoreState.Missing, null, null); // another one took the name
            // The exact text first: the two may differ only in the layout.
            var isAsWritten = now.Expression == edit.After;
            if (!isAsWritten && ModelWriteFlow.SameValue(ModelProperty.Expression, now.Expression, edit.Before)) return new(saved, RestoreState.AlreadyThere, now, null);
            var state = isAsWritten || ModelWriteFlow.SameValue(ModelProperty.Expression, now.Expression, edit.After) ? RestoreState.AsWritten : RestoreState.Changed;
            var back = new DaxEdit(now.Table, now.Name, now.LineageTag, now.Expression, edit.Before);
            return new(saved, state, now, back.IsValid ? new() { Edit = back } : null);
        }
        var known = (saved.Created ?? saved.Deleted)!;
        var there = model.AllMeasures.FirstOrDefault(m => m.LineageTag == known.LineageTag);
        return there is null ? new(saved, RestoreState.Missing, null, null)
            : saved.Created is null ? new(saved, RestoreState.AlreadyThere, there, null)
            : DifferencesOf(there, known).ToList() is { Count: > 0 } differences ? new(saved, RestoreState.Changed, there, null) { Differences = differences }
            : new(saved, RestoreState.AsWritten, there, new() { Deleted = known });
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>As far as a snapshot tells: <see cref="MeasureWriter"/> looks at every property.</summary>
    private static IEnumerable<string> DifferencesOf(MeasureSnapshot now, NewMeasure created)
    {
        if (now.Name != created.Name) yield return "o nome";
        if (!Same(now.Table, created.Table)) yield return "a tabela";
        if (!ModelWriteFlow.SameValue(ModelProperty.Expression, now.Expression, created.Expression)) yield return "o DAX";
        if ((now.FormatString ?? "") != created.FormatString || now.FormatStringExpression is not null) yield return "o formato";
        if ((now.DisplayFolder ?? "") != created.DisplayFolder) yield return "a pasta";
        if (!ModelWriteFlow.SameValue(ModelProperty.Description, now.Description ?? "", created.Description)) yield return "a descrição";
        if (now.IsHidden) yield return "a visibilidade";
        if (now.DetailRowsExpression is not null) yield return "as linhas de detalhes";
        if ((now.KpiTargetExpression ?? now.KpiStatusExpression ?? now.KpiTrendExpression) is not null) yield return "o KPI";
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
