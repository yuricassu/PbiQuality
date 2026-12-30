using System.Text.Json.Serialization;

namespace PbiQuality.Core.Proposals;

// The exception of CLAUDE.md rule 2 for what Claude proposes, apart from ModelChange on purpose: ModelProperty stays the list of what the pages
// write, and a new meaning for a measure never passes for a formatted one.

/// <summary>A measure that does not exist yet. "No value" is "", as in <see cref="ModelChange"/>.</summary>
/// <param name="LineageTag">Made by the window, never by Claude: it is how Desfazer knows, later, the measure that this tool created.</param>
/// <remarks>Saved as it is in the backups: a field that a version does not know refuses the file.</remarks>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NewMeasure(string Table, string Name, string Expression, string LineageTag)
{
    public string FormatString { get; init; } = "";
    public string DisplayFolder { get; init; } = "";
    public string Description { get; init; } = "";

    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Table) && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Expression)
        && !string.IsNullOrWhiteSpace(LineageTag) && FormatString is not null && DisplayFolder is not null && Description is not null
        && new ModelChange(Table, Name, "", DisplayFolder, ModelProperty.MeasureDisplayFolder).IsOffered;
}

/// <summary>Another DAX, with another meaning, for a measure that exists.</summary>
/// <param name="Before">As the window read it, never as Claude sent it: the write is refused when the model has something else.</param>
/// <param name="LineageTag">Of the measure; null in older models.</param>
/// <remarks>Saved as it is in the backups: a field that a version does not know refuses the file.</remarks>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DaxEdit(string Table, string Name, string? LineageTag, string Before, string After)
{
    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Table) && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Before)
        && !string.IsNullOrWhiteSpace(After) && Before != After;

    /// <summary>The same edit the other way round (restoring the original).</summary>
    public DaxEdit Reverse() => this with { Before = After, After = Before };
}

/// <summary>One thing that Claude may propose. There is no other: nobody outside of this file can add a kind.</summary>
public abstract record ProposedChange
{
    private ProposedChange() { }

    public abstract string Table { get; }

    /// <summary>The measure or the column; "" when the object is the table.</summary>
    public abstract string Name { get; }

    /// <summary>It can change what the reports show: written one at a time, with the numbers on the screen.</summary>
    public bool ChangesNumbers => this is not Text;

    /// <summary>A description, or the format or the folder of a measure.</summary>
    public sealed record Text : ProposedChange
    {
        /// <summary>The only properties that Claude may propose a text for.</summary>
        public static IReadOnlySet<ModelProperty> Properties { get; } = new HashSet<ModelProperty>
        {
            ModelProperty.Description, ModelProperty.FormatString, ModelProperty.MeasureDisplayFolder,
            ModelProperty.ColumnDescription, ModelProperty.TableDescription,
        };

        /// <exception cref="ArgumentException">The change is of another property, or no page could write it.</exception>
        public Text(ModelChange change)
        {
            ArgumentNullException.ThrowIfNull(change);
            if (!Properties.Contains(change.Property) || !change.IsValid || !change.IsOffered)
                throw new ArgumentException($"{change.Property} cannot be proposed like this.", nameof(change));
            Change = change;
        }

        public ModelChange Change { get; }
        public override string Table => Change.Table;
        public override string Name => Change.Name;
    }

    public sealed record Dax : ProposedChange
    {
        /// <exception cref="ArgumentException">Something is missing, or nothing changes.</exception>
        public Dax(DaxEdit edit)
        {
            ArgumentNullException.ThrowIfNull(edit);
            Edit = edit.IsValid ? edit : throw new ArgumentException("The edit is not complete.", nameof(edit));
        }

        public DaxEdit Edit { get; }
        public override string Table => Edit.Table;
        public override string Name => Edit.Name;
    }

    public sealed record Measure : ProposedChange
    {
        /// <exception cref="ArgumentException">Something is missing.</exception>
        public Measure(NewMeasure created)
        {
            ArgumentNullException.ThrowIfNull(created);
            Created = created.IsValid ? created : throw new ArgumentException("The measure is not complete.", nameof(created));
        }

        public NewMeasure Created { get; }
        public override string Table => Created.Table;
        public override string Name => Created.Name;
    }
}
