using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;

namespace PbiQuality.Tom;

/// <summary>Raised when Power BI Desktop rejects the save; Message is user-facing (pt-BR). Nothing was written.</summary>
public sealed class ModelWriteException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Writes the properties of <see cref="ModelProperty"/>, and nothing else, to the model open in Power BI Desktop. Callers must show a preview, get the user's confirmation and save a backup first (CLAUDE.md rule 2).
/// </summary>
public static class ModelWriter
{
    public static ApplyResult Apply(string serverAddress, string databaseId, IReadOnlyList<ModelChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        using var server = new Server();
        var model = Open(server, serverAddress, databaseId);
        var result = ModelChangeApplier.Stage(model, changes);
        if (result.Applied.Count > 0) Save(model);
        return result;
    }

    /// <summary>A fresh connection for each write: none is kept open while the user looks at the preview.</summary>
    internal static Model Open(Server server, string serverAddress, string databaseId)
    {
        // Defense in depth for the "no network" rule: only the local Power BI Desktop instance.
        if (!serverAddress.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only localhost servers are allowed.", nameof(serverAddress));
        try
        {
            server.Connect($"Data Source={serverAddress}");
        }
        catch (Exception ex)
        {
            throw new ModelConnectionException(
                "Não foi possível falar com o Power BI Desktop. Ele pode ter sido fechado. Nada foi alterado.", ex);
        }

        // Strict: the database that was read, never a fallback to another one.
        return server.Databases.Find(databaseId)?.Model
            ?? throw new ModelConnectionException("O modelo lido não está mais aberto no Power BI Desktop. Leia de novo. Nada foi alterado.");
    }

    /// <summary>Once per write: everything or nothing.</summary>
    internal static void Save(Model model)
    {
        try
        {
            model.SaveChanges();
        }
        catch (Exception ex)
        {
            try { model.UndoLocalChanges(); } catch { /* the connection is discarded anyway */ }
            throw new ModelWriteException("O Power BI Desktop recusou a alteração. Nada foi gravado.", ex);
        }
    }
}

/// <summary>The pure part of writing: sets one property per change on an in-memory model, skipping what changed since the read.</summary>
internal static class ModelChangeApplier
{
    public static ApplyResult Stage(Model model, IReadOnlyList<ModelChange> changes)
    {
        // Checked before the first one is staged: all or nothing.
        if (changes.FirstOrDefault(c => !c.IsValid) is { } wrong)
            throw new ArgumentOutOfRangeException(nameof(changes), wrong.Property, "This property or this value is never written.");

        var applied = new List<ModelChange>();
        var skipped = new List<SkippedChange>();
        var kept = new Dictionary<Table, bool>(); // asked once per table: it looks at every column
        bool IsKept(Table table) => kept.TryGetValue(table, out var known) ? known : kept[table] = TomSnapshotMapper.IsKeptByPowerBi(table);

        foreach (var change in changes)
        {
            var target = Find(model, change);
            if (target is null)
                skipped.Add(new SkippedChange(change, SkipReason.NotFound));
            else if (target is not Measure && IsKept(target as Table ?? ((Column)target).Table))
                skipped.Add(new SkippedChange(change, SkipReason.Protected));
            else if (change.Property == ModelProperty.FormatString && ((Measure)target).FormatStringDefinition is not null)
                skipped.Add(new SkippedChange(change, SkipReason.DynamicFormat));
            else if (!IsAsRead(Read(target, change.Property), change))
                skipped.Add(new SkippedChange(change, SkipReason.ChangedSinceRead));
            else
            {
                Write(target, change);
                applied.Add(change);
            }
        }
        return new ApplyResult(applied, skipped);
    }

    private static MetadataObject? Find(Model model, ModelChange change)
    {
        var table = model.Tables.Find(change.Table);
        return ModelChange.KindOf(change.Property) switch
        {
            ModelObjectKind.Measure => table?.Measures.Find(change.Name),
            ModelObjectKind.Column => table?.Columns.Find(change.Name) is { Type: not ColumnType.RowNumber } column ? column : null,
            _ => table,
        };
    }

    private static string Read(MetadataObject target, ModelProperty property) => (property, target) switch
    {
        (ModelProperty.Expression, Measure m) => m.Expression ?? "",
        (ModelProperty.FormatString, Measure m) => m.FormatString ?? "",
        (ModelProperty.Description, Measure m) => m.Description ?? "",
        (ModelProperty.MeasureDisplayFolder, Measure m) => m.DisplayFolder ?? "",
        (ModelProperty.ColumnIsHidden, Column c) => c.IsHidden ? ModelChange.True : ModelChange.False,
        (ModelProperty.ColumnSummarizeBy, Column c) => c.SummarizeBy.ToString(),
        (ModelProperty.ColumnDescription, Column c) => c.Description ?? "",
        (ModelProperty.ColumnFormatString, Column c) => c.FormatString ?? "",
        (ModelProperty.TableDescription, Table t) => t.Description ?? "",
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "This property is never written."),
    };

    private static void Write(MetadataObject target, ModelChange change)
    {
        switch (change.Property, target)
        {
            case (ModelProperty.Expression, Measure m): m.Expression = change.After; break;
            case (ModelProperty.FormatString, Measure m): m.FormatString = change.After; break;
            case (ModelProperty.Description, Measure m): m.Description = change.After; break;
            case (ModelProperty.MeasureDisplayFolder, Measure m): m.DisplayFolder = change.After; break;
            case (ModelProperty.ColumnIsHidden, Column c): c.IsHidden = change.After == ModelChange.True; break;
            case (ModelProperty.ColumnSummarizeBy, Column c): c.SummarizeBy = Enum.Parse<AggregateFunction>(change.After); break;
            case (ModelProperty.ColumnDescription, Column c): c.Description = change.After; break;
            case (ModelProperty.ColumnFormatString, Column c): c.FormatString = change.After; break;
            case (ModelProperty.TableDescription, Table t): t.Description = change.After; break;
            default: throw new ArgumentOutOfRangeException(nameof(change), change.Property, "This property is never written.");
        }
    }

    /// <summary>The snapshot reads a blank format, folder or description as "no value", so any blank matches any blank there.</summary>
    private static bool IsAsRead(string current, ModelChange change) =>
        string.Equals(current, change.Before, StringComparison.Ordinal)
        || (change.Property != ModelProperty.Expression
            && string.IsNullOrWhiteSpace(current) && string.IsNullOrWhiteSpace(change.Before));
}
