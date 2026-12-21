namespace PbiQuality.Core;

/// <summary>What is kept of one reading of a file, to say later what changed. No DAX, no reasons: only names, ids and numbers.</summary>
public sealed record Reading
{
    public required DateTime ReadAt { get; init; }

    /// <summary>The window that read it: reading again replaces what the same window kept.</summary>
    public required string Session { get; init; }

    public required string ToolVersion { get; init; }

    /// <summary>Version of the score calculation: scores of different versions are not compared.</summary>
    public required int ScoreVersion { get; init; }

    public int? Score { get; init; }

    /// <summary>The score as if nothing had been ignored; null when nothing was.</summary>
    public int? ScoreWithIgnored { get; init; }

    public IReadOnlyList<CategoryReading> Categories { get; init; } = [];

    /// <summary>
    /// The rules behind the score, each with what it examined. Left out, and so never compared: improvements, which take no
    /// points; rules that failed; and those of a category without a score, except the critical ones, which hold the overall score.
    /// </summary>
    public IReadOnlyList<RuleReading> Rules { get; init; } = [];

    /// <summary>The report the usage came from, or all of them in one text; null when none was read. Written by the analysis (ReportSet).</summary>
    public string? ReportPath { get; init; }

    /// <summary>Parts of the report that could not be read: the fields used in them look unused.</summary>
    public int ReportUnreadableParts { get; init; }

    /// <summary>Findings that counted.</summary>
    public IReadOnlyList<FindingKey> Findings { get; init; } = [];

    /// <summary>Findings the user had accepted.</summary>
    public IReadOnlyList<FindingKey> Ignored { get; init; } = [];
}

/// <param name="Score">Null when the category was not evaluated.</param>
public sealed record CategoryReading(string Category, int? Score);

/// <param name="Revision">Of the rule: a rule that started to find something else is not compared.</param>
/// <param name="Population">What the rule examined; null when not known.</param>
public sealed record RuleReading(string Id, int Revision, int? Population);

/// <summary>One finding across readings: the object by its own id, which survives a rename, or by its name.</summary>
public sealed record FindingKey(string RuleId, ObjectRef Target, string? ObjectId = null);
