using System.Text;
using System.Text.Json;

namespace PbiQuality.Files;

/// <summary>That the user let Claude read the reports they open, in this account of Windows (CLAUDE.md rule 1). Every member blocks for the time of a small file.</summary>
public interface IClaudeConsentStore
{
    /// <summary>
    /// The number of the list of what goes that the user read and allowed; null when nothing is allowed. In doubt it is null: missing, damaged, of a newer
    /// PbiQuality or that cannot be read now. May be called from any thread, and before each answer.
    /// </summary>
    int? Read();

    /// <exception cref="IOException"/>
    /// <exception cref="UnauthorizedAccessException"/>
    void Allow(int list);

    /// <summary>From then on <see cref="Read"/> is null in every window.</summary>
    /// <exception cref="IOException"/>
    /// <exception cref="UnauthorizedAccessException"/>
    void Forget();
}

/// <param name="folder">Null for the one of the user. It goes with the tool: removing it always deletes this folder.</param>
public sealed class ClaudeConsentStore(string? folder = null) : IClaudeConsentStore
{
    /// <summary>In %LOCALAPPDATA%\PbiQuality.</summary>
    public const string FolderName = "claude";
    private const int CurrentVersion = 1;

    private readonly string _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", FolderName);
    private string File => Path.Combine(_folder, "autorizacao.json");

    private sealed record Consent(int Version, int List, DateTimeOffset At);

    public int? Read()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return JsonSerializer.Deserialize<Consent>(reader.ReadToEnd(), JsonFiles.Options) is { Version: CurrentVersion, List: > 0 } consent ? consent.List : null;
            }
            catch (Exception ex) when (ex is JsonException or FileNotFoundException or DirectoryNotFoundException) { return null; }
            // Another window may be putting it there in this very moment.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5) return null;
                Thread.Sleep(20);
            }
        }
    }

    public void Allow(int list)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(list);
        Directory.CreateDirectory(_folder);
        JsonFiles.ReplaceTextDurably(File, JsonSerializer.Serialize(new Consent(CurrentVersion, list, DateTimeOffset.Now), JsonFiles.Options));
    }

    public void Forget()
    {
        if (System.IO.File.Exists(File)) System.IO.File.Delete(File);
    }
}

/// <summary>The reports in which Claude never turns on by itself. Every member blocks for the time of a small file.</summary>
public interface IClaudeBlockStore
{
    /// <summary>In doubt it is true. May be called from any thread, and before each answer.</summary>
    /// <param name="path">Null when it is not known which file is open: then one with the same name is enough.</param>
    /// <param name="name">Of the open file, with or without the extension. Null when not even that is known: then any one that is blocked is enough.</param>
    bool IsBlocked(string? path, string? name);

    /// <exception cref="IOException"/>
    /// <exception cref="UnauthorizedAccessException"/>
    void Block(string path);

    /// <exception cref="IOException"/>
    /// <exception cref="UnauthorizedAccessException"/>
    void Unblock(string path);
}

/// <param name="File">Full path of the Power BI file.</param>
public sealed record ClaudeBlockFile(string File, DateTimeOffset At, int Version = ClaudeBlockFile.CurrentVersion) : IModelFile
{
    public const int CurrentVersion = 1;
}

/// <param name="folder">Null for the one of the user. Removing the tool only deletes it with the other data, if the user wants.</param>
public sealed class ClaudeBlockStore(string? folder = null) : IClaudeBlockStore
{
    /// <summary>In %LOCALAPPDATA%\PbiQuality.</summary>
    public const string FolderName = "claude-blocked";

    private readonly ModelFileStore<ClaudeBlockFile> _files = new(
        folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", FolderName),
        FolderName, ClaudeBlockFile.CurrentVersion, _ => true,
        "o registro deste relatório está danificado", "o registro deste relatório foi gravado por uma versão mais nova do PbiQuality");

    /// <summary>That there is a file is what counts, and not what it has: one that is damaged goes on blocking.</summary>
    public bool IsBlocked(string? path, string? name)
    {
        try { return path is not null ? _files.Exists(path) : name is not null ? _files.HasName(name) : _files.HasAny(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }

    public void Block(string path) => _files.Change(path, current => current ?? new ClaudeBlockFile(path, DateTimeOffset.Now));
    public void Unblock(string path) => _files.Remove(path);
}
