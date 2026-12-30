using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PbiQuality.Files;

namespace PbiQuality.GitHub;

/// <summary>
/// The message of the commit of a version: a title for who reads it in GitHub, an empty line, and one line for each thing that comes back. What the user
/// wrote is in quotes (JSON), always in one line: it cannot look like another of these lines.
/// </summary>
internal static partial class VersionMessage
{
    private const int Format = 1;
    private const int MaxTitle = 200;
    private const string Prefix = "PbiQuality-";

    public static string Write(string report, RemoteVersionInfo info)
    {
        var lines = new List<string> { Title(report, info.Comment), "", Line("Format", Number(Format)), Line("Report", Quote(report)) };
        lines.Add(Line("CreatedAt", info.CreatedAt.ToString("O", CultureInfo.InvariantCulture)));
        if (info.Comment is not null) lines.Add(Line("Comment", Quote(info.Comment)));
        if (info.Score is { } score) lines.Add(Line("Score", Number(score)));
        lines.Add(Line("ScoreVersion", Number(info.ScoreVersion)));
        lines.Add(Line("Tool", Quote(info.ToolVersion)));
        return string.Join('\n', lines) + "\n";

        static string Line(string name, string value) => $"{Prefix}{name}: {value}";
        static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        static string Quote(string text) => JsonSerializer.Serialize(text, JsonFiles.Compact);
    }

    /// <summary>Null when the commit is not of a version, or is not exactly as <see cref="Write"/> makes it: anyone may have written it.</summary>
    /// <param name="content">The commit, as git keeps it.</param>
    public static RemoteVersion? Read(string id, ReadOnlySpan<byte> content)
    {
        var text = Encoding.UTF8.GetString(content);
        var end = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (end < 0 || AuthorPattern().Match(text[..end]) is not { Success: true } author) return null;

        var lines = text[(end + 2)..].TrimEnd('\n').Split('\n');
        if (lines.Length < 3 || lines[1].Length > 0) return null;
        var values = new Dictionary<string, string>();
        foreach (var line in lines.Skip(2))
        {
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (!line.StartsWith(Prefix, StringComparison.Ordinal) || colon < 0 || !values.TryAdd(line[Prefix.Length..colon], line[(colon + 2)..])) return null;
        }

        if (Number("Format") != Format || Unquote("Report") is not { } report || Unquote("Tool") is not { } tool || Number("ScoreVersion") is not { } scoreVersion) return null;
        if (!DateTimeOffset.TryParseExact(values.GetValueOrDefault("CreatedAt"), "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var createdAt)) return null;
        if (values.ContainsKey("Score") && Number("Score") is not (>= 0 and <= 100)) return null;
        if (values.ContainsKey("Comment") && Unquote("Comment") is null) return null;
        var info = new RemoteVersionInfo(createdAt, Unquote("Comment"), tool) { Score = Number("Score"), ScoreVersion = scoreVersion };
        return new RemoteVersion(id, report, info) { Author = OneLine(author.Groups[1].Value, 100) };

        int? Number(string name) => int.TryParse(values.GetValueOrDefault(name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

        string? Unquote(string name)
        {
            if (!values.TryGetValue(name, out var value)) return null;
            try { return JsonSerializer.Deserialize<string>(value); }
            catch (JsonException) { return null; }
        }
    }

    private static string Title(string report, string? comment) => OneLine(string.IsNullOrWhiteSpace(comment) ? report : $"{report}: {comment}", MaxTitle);

    /// <summary>Without what breaks a line or changes the direction of the text.</summary>
    private static string OneLine(string text, int length)
    {
        var line = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (line.Length >= length) return line.Append('…').ToString();
            var isPlain = Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
            line.Append(isPlain ? rune.ToString() : " ");
        }
        return line.ToString().Trim();
    }

    [GeneratedRegex(@"^author ([^<\n]+) <", RegexOptions.Multiline)]
    private static partial Regex AuthorPattern();
}
