using System.Text.Json.Serialization;
using PbiQuality.Core.Model;

namespace PbiQuality.Core;

/// <summary>
/// The whole of CLAUDE.md rule 2: the only properties this tool may write. Each value names one property of one kind of
/// object, so no other pair can be asked for. A new value needs the user's approval of a new rule 2 first.
/// </summary>
/// <remarks>
/// The names go into the backup files. The first three keep the name and number they had when only measures were written;
/// the others say the object, so versions that do not know them refuse the file instead of taking one thing for another.
/// </remarks>
public enum ModelProperty
{
    /// <summary>Formatted DAX of a measure. First on purpose: backups saved before 1.1.0 have no property and mean this one.</summary>
    Expression,

    /// <summary>Static format string of a measure ("#,0.00").</summary>
    FormatString,

    /// <summary>Description of a measure.</summary>
    Description,

    /// <summary>"true" or "false". Only hiding is offered; showing again is left to Desfazer and Restaurar.</summary>
    ColumnIsHidden,

    /// <summary>Name of the default summarization ("Sum", "None"). Only "None" is offered.</summary>
    ColumnSummarizeBy,

    ColumnDescription,

    /// <summary>The name of the object is "" and the table is the object.</summary>
    TableDescription,

    /// <summary>Display folder of a measure ("Vendas\Margem"), only a text on the measure: no folder object exists.</summary>
    MeasureDisplayFolder,

    /// <summary>Format string of a column of numbers or dates.</summary>
    ColumnFormatString,
}

public enum ModelObjectKind
{
    Measure,
    Column,
    Table,
}

/// <summary>
/// A new value for one property of one object. Before is the value as read; it guards against overwriting edits made since.
/// "No value" is always "" here, never null. New code uses the factories, so the property is never forgotten.
/// </summary>
/// <remarks>
/// Saved as it is in the backups. A field this version does not know refuses the file: a later version may say with it that
/// the change is of another sort, and taking it for a plain new value would write the wrong thing.
/// </remarks>
/// <param name="Name">The measure or the column; "" when the object is the table.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ModelChange(
    string Table, string Name, string Before, string After, ModelProperty Property = ModelProperty.Expression)
{
    public const string True = "true", False = "false", NoSummary = "None";

    public static ModelChange ForFormat(MeasureSnapshot measure, string formatString) =>
        new(measure.Table, measure.Name, ValueOf(measure, ModelProperty.FormatString), formatString, ModelProperty.FormatString);

    public static ModelChange ForDescription(MeasureSnapshot measure, string description) =>
        new(measure.Table, measure.Name, ValueOf(measure, ModelProperty.Description), description, ModelProperty.Description);

    public static ModelChange ForDescription(ColumnSnapshot column, string description) =>
        new(column.Table, column.Name, ValueOf(column, ModelProperty.ColumnDescription), description, ModelProperty.ColumnDescription);

    public static ModelChange ForDescription(TableSnapshot table, string description) =>
        new(table.Name, "", ValueOf(table, ModelProperty.TableDescription), description, ModelProperty.TableDescription);

    public static ModelChange ForFolder(MeasureSnapshot measure, string folder) =>
        new(measure.Table, measure.Name, ValueOf(measure, ModelProperty.MeasureDisplayFolder), folder, ModelProperty.MeasureDisplayFolder);

    public static ModelChange ForFormat(ColumnSnapshot column, string formatString) =>
        new(column.Table, column.Name, ValueOf(column, ModelProperty.ColumnFormatString), formatString, ModelProperty.ColumnFormatString);

    public static ModelChange Hide(ColumnSnapshot column) =>
        new(column.Table, column.Name, ValueOf(column, ModelProperty.ColumnIsHidden), True, ModelProperty.ColumnIsHidden);

    public static ModelChange DoNotSummarize(ColumnSnapshot column) =>
        new(column.Table, column.Name, ValueOf(column, ModelProperty.ColumnSummarizeBy), NoSummary, ModelProperty.ColumnSummarizeBy);

    /// <summary>The kind of object a property belongs to.</summary>
    public static ModelObjectKind KindOf(ModelProperty property) => property switch
    {
        ModelProperty.Expression or ModelProperty.FormatString or ModelProperty.Description or ModelProperty.MeasureDisplayFolder => ModelObjectKind.Measure,
        ModelProperty.ColumnIsHidden or ModelProperty.ColumnSummarizeBy or ModelProperty.ColumnDescription
            or ModelProperty.ColumnFormatString => ModelObjectKind.Column,
        ModelProperty.TableDescription => ModelObjectKind.Table,
        _ => throw NotWritten(property),
    };

    /// <summary>The value as read, in the form Before and After use ("" for no value).</summary>
    public static string ValueOf(MeasureSnapshot measure, ModelProperty property) => property switch
    {
        ModelProperty.Expression => measure.Expression,
        ModelProperty.FormatString => measure.FormatString ?? "",
        ModelProperty.Description => measure.Description ?? "",
        ModelProperty.MeasureDisplayFolder => measure.DisplayFolder ?? "",
        _ => throw NotWritten(property),
    };

    /// <inheritdoc cref="ValueOf(MeasureSnapshot, ModelProperty)"/>
    public static string ValueOf(ColumnSnapshot column, ModelProperty property) => property switch
    {
        ModelProperty.ColumnIsHidden => column.IsHidden ? True : False,
        ModelProperty.ColumnSummarizeBy => column.SummarizeBy,
        ModelProperty.ColumnDescription => column.Description ?? "",
        ModelProperty.ColumnFormatString => column.FormatString ?? "",
        _ => throw NotWritten(property),
    };

    /// <inheritdoc cref="ValueOf(MeasureSnapshot, ModelProperty)"/>
    public static string ValueOf(TableSnapshot table, ModelProperty property) =>
        property == ModelProperty.TableDescription ? table.Description ?? "" : throw NotWritten(property);

    /// <summary>
    /// Whether a page may write this. Hiding, "None" and formats go one way only (CLAUDE.md rule 2); Desfazer and Restaurar, which
    /// bring back a value the object already had, do not ask.
    /// </summary>
    [JsonIgnore]
    public bool IsOffered => Property switch
    {
        ModelProperty.ColumnIsHidden => After == True,
        ModelProperty.ColumnSummarizeBy => After == NoSummary,
        // ";" puts a measure in two folders: kept when it is already there, never added.
        ModelProperty.MeasureDisplayFolder => After == DisplayFolder.Clean(After) && !After.Any(char.IsControl) && After.Count(c => c == ';') <= Before.Count(c => c == ';'),
        ModelProperty.ColumnFormatString => After.Length > 0,
        _ => Enum.IsDefined(Property),
    };

    private static readonly HashSet<string> Summaries = ["Default", "None", "Sum", "Min", "Max", "Count", "Average", "DistinctCount"];

    /// <summary>The object, the property and both values fit together. A backup edited by hand may bring anything.</summary>
    [JsonIgnore]
    public bool IsValid => Enum.IsDefined(Property) && Table.Length > 0
        && Name.Length == 0 == (KindOf(Property) == ModelObjectKind.Table) && IsValue(Before) && IsValue(After);

    private bool IsValue(string value) => Property switch
    {
        ModelProperty.ColumnIsHidden => value is True or False,
        ModelProperty.ColumnSummarizeBy => Summaries.Contains(value),
        _ => true,
    };

    /// <summary>The same change the other way round (restoring the original).</summary>
    public ModelChange Reverse() => this with { Before = After, After = Before };

    private static ArgumentOutOfRangeException NotWritten(ModelProperty property) =>
        new(nameof(property), property, "This property of this object is never written.");
}

public enum SkipReason
{
    /// <summary>The object no longer exists (renamed, moved or deleted).</summary>
    NotFound,
    /// <summary>The value in the model differs from the one shown in the preview.</summary>
    ChangedSinceRead,
    /// <summary>The measure has a dynamic format string (DAX): a static one must not replace it.</summary>
    DynamicFormat,
    /// <summary>Power BI keeps this object itself: a calculation group, a field parameter or an automatic date table.</summary>
    Protected,
}

public sealed record SkippedChange(ModelChange Change, SkipReason Reason);

public sealed record ApplyResult(IReadOnlyList<ModelChange> Applied, IReadOnlyList<SkippedChange> Skipped);
