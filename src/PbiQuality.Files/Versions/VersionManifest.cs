using System.Text.Json.Serialization;

namespace PbiQuality.Files.Versions;

/// <summary>The first thing read of a version kept on this computer, and the last one written: without it, there is no version.</summary>
public sealed record VersionManifest
{
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;

    /// <summary>Full path of the Power BI file.</summary>
    public required string File { get; init; }
    public required DateTime CreatedAt { get; init; }

    /// <summary>When the file it came from was saved in Power BI.</summary>
    public DateTime? SavedAt { get; init; }
    public string? Comment { get; init; }
    public required string ToolVersion { get; init; }

    /// <summary>The score on the screen at that moment; null when it was not of the same content.</summary>
    public int? Score { get; init; }

    /// <summary>Of the score calculation: scores of different versions are not compared.</summary>
    public int ScoreVersion { get; init; }

    public required string KeyId { get; init; }
    public int Tables { get; init; }
    public int Measures { get; init; }
    public int Pages { get; init; }

    /// <summary>False when the report could not be read: zero pages would say something else.</summary>
    public bool HasPages { get; init; }

    /// <summary>The copy of the files, when there is one.</summary>
    public CopyInfo? Copy { get; init; }

    /// <summary>The same version in GitHub: where it was sent, or where it came from. Null when it is only on this computer.</summary>
    public RemoteCopy? Remote { get; init; }
}

/// <param name="Repository">"dono/nome".</param>
/// <param name="Id">Of the commit.</param>
public sealed record RemoteCopy(string Repository, string Id)
{
    /// <summary>GitHub does not tell capital letters apart in an address.</summary>
    internal bool IsSame(RemoteCopy? other) => other is not null && Id == other.Id && string.Equals(Repository, other.Repository, StringComparison.OrdinalIgnoreCase);
}

public enum CopyKind
{
    /// <summary>The folders of a project, without data.</summary>
    Project,
    /// <summary>A .pbix, with the data of the tables.</summary>
    Pbix,
}

/// <param name="Size">Of the original files, in bytes.</param>
/// <param name="HasSecret">A query had a password or key written in it.</param>
/// <param name="IsUnchecked">A query could not be read: it may have one.</param>
public sealed record CopyInfo(CopyKind Kind, int Files, long Size, bool HasSecret, bool IsUnchecked = false);

/// <summary>One version in the list.</summary>
/// <param name="Manifest">Null when it cannot be read.</param>
/// <param name="Problem">Why it cannot be opened (pt-BR, whole sentence); null when it can.</param>
/// <param name="Size">What it takes on this computer, in bytes.</param>
public sealed record VersionEntry(string Folder, VersionManifest? Manifest, string? Problem, long Size)
{
    /// <summary>From the name of the folder, for a version that cannot be read.</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>A newer PbiQuality wrote it: it is not opened nor deleted here.</summary>
    [JsonIgnore] public bool IsNewer { get; init; }
}
