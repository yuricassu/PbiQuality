using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;

namespace PbiQuality.Tom;

/// <summary>Raised when Power BI Desktop rejects the save; Message is user-facing (pt-BR). Nothing was written.</summary>
public sealed class ModelWriteException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Writes the expression, format string and description of measures, and nothing else, to the model open in Power BI
/// Desktop. Callers must show a preview, get the user's confirmation and save a backup first (CLAUDE.md rule 2).
/// </summary>
public static class ModelWriter
{
    public static ApplyResult Apply(string serverAddress, string databaseId, IReadOnlyList<MeasureChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        // Defense in depth for the "no network" rule: only the local Power BI Desktop instance.
        if (!serverAddress.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only localhost servers are allowed.", nameof(serverAddress));

        // A fresh connection: none is kept open while the user looks at the preview.
        using var server = new Server();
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
        var db = server.Databases.Find(databaseId)
            ?? throw new ModelConnectionException("O modelo lido não está mais aberto no Power BI Desktop. Leia de novo. Nada foi alterado.");

        var model = db.Model;
        var result = MeasureChangeApplier.Stage(model, changes);
        if (result.Applied.Count == 0) return result;

        try
        {
            model.SaveChanges(); // once: all measures or none
        }
        catch (Exception ex)
        {
            try { model.UndoLocalChanges(); } catch { /* the connection is discarded anyway */ }
            throw new ModelWriteException("O Power BI Desktop recusou a alteração. Nada foi gravado.", ex);
        }
        return result;
    }
}

/// <summary>The pure part of writing: sets one property per change on an in-memory model, skipping what changed since the read.</summary>
internal static class MeasureChangeApplier
{
    public static ApplyResult Stage(Model model, IReadOnlyList<MeasureChange> changes)
    {
        // Checked before the first one is staged: all or nothing.
        if (changes.FirstOrDefault(c => !Enum.IsDefined(c.Property)) is { } unknown)
            throw new ArgumentOutOfRangeException(nameof(changes), unknown.Property, "This property is never written.");

        var applied = new List<MeasureChange>();
        var skipped = new List<SkippedChange>();
        foreach (var change in changes)
        {
            var measure = model.Tables.Find(change.Table)?.Measures.Find(change.Name);
            if (measure is null)
                skipped.Add(new SkippedChange(change, SkipReason.NotFound));
            else if (change.Property == MeasureProperty.FormatString && measure.FormatStringDefinition is not null)
                skipped.Add(new SkippedChange(change, SkipReason.DynamicFormat));
            else if (!IsAsRead(Read(measure, change.Property), change))
                skipped.Add(new SkippedChange(change, SkipReason.ChangedSinceRead));
            else
            {
                Write(measure, change);
                applied.Add(change);
            }
        }
        return new ApplyResult(applied, skipped);
    }

    private static string Read(Measure measure, MeasureProperty property) => property switch
    {
        MeasureProperty.Expression => measure.Expression ?? "",
        MeasureProperty.FormatString => measure.FormatString ?? "",
        MeasureProperty.Description => measure.Description ?? "",
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "This property is never written."),
    };

    private static void Write(Measure measure, MeasureChange change)
    {
        switch (change.Property)
        {
            case MeasureProperty.Expression: measure.Expression = change.After; break;
            case MeasureProperty.FormatString: measure.FormatString = change.After; break;
            case MeasureProperty.Description: measure.Description = change.After; break;
            default: throw new ArgumentOutOfRangeException(nameof(change), change.Property, "This property is never written.");
        }
    }

    /// <summary>The snapshot reads a blank format or description as "no value", so any blank matches any blank there.</summary>
    private static bool IsAsRead(string current, MeasureChange change) =>
        string.Equals(current, change.Before, StringComparison.Ordinal)
        || (change.Property != MeasureProperty.Expression
            && string.IsNullOrWhiteSpace(current) && string.IsNullOrWhiteSpace(change.Before));
}
