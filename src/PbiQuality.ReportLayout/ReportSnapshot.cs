using System.Text.Json.Serialization;

namespace PbiQuality.ReportLayout;

/// <summary>
/// The pages and visuals of a report, to compare with those of another moment. Has names and fields; of the values chosen in a
/// filter and of the formatting, only fingerprints.
/// </summary>
public sealed record ReportSnapshot
{
    public required ReportFormat Format { get; init; }

    /// <summary>In the order they are shown.</summary>
    public IReadOnlyList<PageSnapshot> Pages { get; init; } = [];

    /// <summary>Filters of all pages.</summary>
    public IReadOnlyList<FilterSnapshot> Filters { get; init; } = [];
    public IReadOnlyList<BookmarkSnapshot> Bookmarks { get; init; } = [];
    public IReadOnlyList<ReportMeasure> Measures { get; init; } = [];

    /// <summary>Theme and settings of the report.</summary>
    public string? Look { get; init; }

    /// <summary>Pages, visuals or settings that could not be read: what is missing may be in them.</summary>
    public int UnreadableParts { get; init; }
}

/// <param name="Id">Given by Power BI; survives a rename.</param>
public sealed record PageSnapshot(string Id, string Name)
{
    public bool IsHidden { get; init; }
    public bool IsTooltip { get; init; }
    public IReadOnlyList<FilterSnapshot> Filters { get; init; } = [];
    public IReadOnlyList<VisualSnapshot> Visuals { get; init; } = [];

    /// <summary>Size, background and other settings of the page.</summary>
    public string? Look { get; init; }
}

/// <param name="Id">Given by Power BI; unique in the page.</param>
/// <param name="Type">Name in pt-BR; "Grupo" for a group.</param>
/// <param name="Title">Written by the user; null when it has none.</param>
public sealed record VisualSnapshot(string Id, string Type, string? Title)
{
    public string? Group { get; init; }
    public bool IsHidden { get; init; }
    public IReadOnlyList<VisualField> Fields { get; init; } = [];
    public IReadOnlyList<FilterSnapshot> Filters { get; init; } = [];

    /// <summary>Place and size: "x,y,z,width,height".</summary>
    public string? Position { get; init; }

    /// <summary>How the visual sorts its data; by which fields is apart.</summary>
    public string? Sort { get; init; }
    public IReadOnlyList<FieldRef> SortFields { get; init; } = [];

    /// <summary>Everything else: colors, texts, labels, actions; the fields it uses, as in a color by rule, are apart.</summary>
    public string? Look { get; init; }
    public IReadOnlyList<FieldRef> LookFields { get; init; } = [];

    /// <summary>Of those, the ones that give a value, as in a color by rule: without the field, the visual breaks. Null when not read; only in memory.</summary>
    [JsonIgnore] public IReadOnlyList<FieldRef>? RuleFields { get; init; }

    /// <summary>Fingerprints of the values calculated in the visual itself, as a percentage of the total. Null when not read; only in memory.</summary>
    [JsonIgnore] public IReadOnlyList<string>? Calculations { get; init; }
}

/// <param name="Role">Where the field is in the visual, in pt-BR when known: "Valores", "Legenda".</param>
/// <param name="Aggregation">"Soma", "Média"…; null when the field is used as it is.</param>
/// <param name="Label">The name the user gave it in this visual; null for its own.</param>
public sealed record VisualField(string Role, FieldRef Field, string? Aggregation = null, string? Label = null);

/// <param name="Type">In pt-BR: "seleção", "N primeiros", "período relativo"…</param>
/// <param name="Values">Of what was chosen, without the names of the fields.</param>
public sealed record FilterSnapshot(string Type, IReadOnlyList<FieldRef> Fields, string Values);

public sealed record BookmarkSnapshot(string Id, string Name, string State);
