using System.IO;
using PbiQuality.Analysis.Versions;
using PbiQuality.Files.Versions;
using PbiQuality.PowerQuery;
using PbiQuality.ReportLayout;

namespace PbiQuality.App.Services;

/// <summary>Where the code of one side comes from: a version, or the files the report of now was read from.</summary>
public sealed record CodeSide(VersionEntry? Version, CopySource? Files)
{
    /// <summary>Why there are no files (pt-BR, the end of a sentence that begins with the side); null when there are.</summary>
    public string? Missing { get; init; }

    /// <summary>To give names to the pages and visuals, whose files only have codes.</summary>
    public ReportSnapshot? Report { get; init; }

    public static CodeSide Of(VersionEntry version, ReportSnapshot? report) => new(version, null)
    {
        Report = report,
        Missing = version.Manifest?.Copy switch { null => "foi guardada sem a cópia dos arquivos", { Kind: CopyKind.Pbix } => Pbix, _ => null },
    };

    public static CodeSide Of(VersionReading reading) => new(null, reading.Copy)
    {
        Report = reading.Content.Report,
        Missing = !reading.IsProject ? Pbix : reading.Copy is null ? "não teve os arquivos lidos" : null,
    };

    private const string Pbix = "é um arquivo .pbix, que não tem código em texto";
}

/// <summary>In the order they are shown.</summary>
public enum CodeGroup { Model, Queries, Pages, Others }

/// <summary>One file, or one formula, that is not the same in the two sides.</summary>
/// <param name="Title">What it is: the table, the page, the visual.</param>
/// <param name="Path">With the passwords hidden; null for a formula.</param>
/// <param name="Reason">Why the lines are not shown (pt-BR, whole sentences); null when they are.</param>
public sealed record CodeChange(CodeGroup Group, ChangeKind Kind, string Title, string Caption, string? Path, IReadOnlyList<MaskedLine> Before, IReadOnlyList<MaskedLine> After, LineDiff Diff, string? Reason)
{
    /// <summary>Only the ends of the lines, or which page was open: nothing in the report changes.</summary>
    public bool IsMinor { get; init; }

    /// <summary>Never the lines.</summary>
    public override string ToString() => $"{Title} ({Kind})";
}

/// <param name="Same">How many files are in both sides, equal.</param>
public sealed record CodeComparison(IReadOnlyList<CodeChange> Changes, int Same, int LeftOutBefore, int LeftOutAfter);

public interface ICodeReader
{
    /// <exception cref="VersionException"/>
    /// <exception cref="FilesChangedException">The report was saved after it was compared.</exception>
    Task<CodeComparison> CompareAsync(CodeSide before, CodeSide after, CancellationToken cancellationToken);
}

/// <summary>
/// The only place that takes the text of the files, with the queries, from where it is read to where the passwords are hidden. From here on there is only
/// what may be shown, and only in the window.
/// </summary>
public sealed class CodeReader(IVersionCode code) : ICodeReader
{
    private const string LineEndsOnly = "Só mudou o jeito de marcar o fim das linhas. O texto é o mesmo.";

    public Task<CodeComparison> CompareAsync(CodeSide before, CodeSide after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return Task.Run(async () =>
        {
            var now = await ReadAsync(after, cancellationToken).ConfigureAwait(false);
            var old = (await ReadAsync(before, cancellationToken).ConfigureAwait(false)).NamedLike(now);
            // Also the names of what is not text: a name may have a password.
            var (oldShown, nowShown) = ProjectTextMask.Hide(Texts(old), Texts(now), cancellationToken);
            var (oldSide, nowSide) = (new Side(old, oldShown, before.Report), new Side(now, nowShown, after.Report));

            var changes = new List<CodeChange>();
            var same = 0;
            foreach (var path in now.Files.Concat(old.Files).Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Compare(path, oldSide, nowSide, cancellationToken) is { } change) changes.Add(change);
                else same++;
            }
            return new CodeComparison(changes, same, old.LeftOut, now.LeftOut);
        }, cancellationToken);
    }

    private Task<ProjectCode> ReadAsync(CodeSide side, CancellationToken cancellationToken) =>
        side.Version is { } version ? code.ReadCodeAsync(version, cancellationToken) : code.ReadCodeAsync(side.Files ?? throw new VersionException("Os arquivos do relatório não foram lidos."), cancellationToken);

    private static List<ProjectText> Texts(ProjectCode code) => code.Files.Select(f => new ProjectText(f.Path, f.Text ?? "")).ToList();

    private sealed class Side(ProjectCode code, MaskedProject shown, ReportSnapshot? report)
    {
        private readonly Dictionary<string, (CodeFile File, MaskedFile Shown)> _files =
            code.Files.Zip(shown.Files).ToDictionary(f => f.First.Path, f => (f.First, f.Second), StringComparer.OrdinalIgnoreCase);

        public ReportSnapshot? Report => report;
        public (CodeFile File, MaskedFile Shown)? Find(string path) => _files.TryGetValue(path, out var found) ? found : null;
    }

    private static CodeChange? Compare(string path, Side before, Side after, CancellationToken cancellationToken)
    {
        var (old, now) = (before.Find(path), after.Find(path));
        if (old is { } o && now is { } n && o.File.Kind == n.File.Kind && (o.File.Kind == CodeFileKind.Text ? o.Shown.ContentMark == n.Shown.ContentMark : o.File.Print == n.File.Print)) return null;

        var (kind, side) = old is null ? (ChangeKind.New, after) : now is null ? (ChangeKind.Removed, before) : (ChangeKind.Changed, after);
        var shownPath = (now ?? old)!.Value.Shown.ShownPath;
        var (group, title, caption) = CodeNames.Of(shownPath, id => NameOf(id, side));
        var reason = new[] { now, old }.Select(f => f is { } file ? ReasonOf(file.File, file.Shown) : null).FirstOrDefault(r => r is not null);
        var (oldLines, newLines) = reason is null ? (LinesOf(old?.Shown), LinesOf(now?.Shown)) : ([], []);
        var diff = LineDiff.Of(oldLines.Select(Key).ToList(), newLines.Select(Key).ToList(), cancellationToken);
        var isSameText = reason is null && kind == ChangeKind.Changed && diff.Changes.Count == 0;
        return new CodeChange(group, kind, title, caption, shownPath, oldLines, newLines, diff, isSameText ? LineEndsOnly : reason)
        {
            IsMinor = isSameText || (reason is null && kind == ChangeKind.Changed && path.EndsWith("/pages/pages.json", StringComparison.OrdinalIgnoreCase) && diff.Changes.All(c =>
                oldLines.Skip(c.BeforeStart).Take(c.BeforeCount).Concat(newLines.Skip(c.AfterStart).Take(c.AfterCount)).All(l => l.Text.TrimStart().StartsWith("\"activePageName\"", StringComparison.Ordinal)))),
        };
    }

    /// <summary>What was hidden counts too: a line where only the password changed is another line.</summary>
    private static string Key(MaskedLine line) => line.SecretMark is null ? line.Text : $"{line.Text}\n{line.SecretMark}";

    /// <summary>The empty line after the last break is not a line for who reads.</summary>
    private static IReadOnlyList<MaskedLine> LinesOf(MaskedFile? file) => file is null ? [] : file.Lines is [.., { Text: "" }] lines ? lines.Take(lines.Count - 1).ToList() : file.Lines;

    private static string? ReasonOf(CodeFile file, MaskedFile shown) => file.Kind switch
    {
        CodeFileKind.NotText => "Este arquivo não é de texto. Só dá para dizer que mudou.",
        CodeFileKind.TooLarge => $"Este arquivo passa de {ProjectCode.MaxFileSize >> 20} MB e é grande demais para ser mostrado. Só dá para dizer que mudou.",
        CodeFileKind.Unreadable => "Este arquivo não está no formato de texto que o Power BI usa. Só dá para dizer que mudou.",
        _ => shown.HiddenReason,
    };

    /// <summary>
    /// The name of a page, visual or bookmark comes from the snapshot, where nothing was hidden: it is only used when the file, with the passwords hidden,
    /// still shows it.
    /// </summary>
    private static string? NameOf(CodeId id, Side side)
    {
        bool IsShown(string name) => side.Find(id.File) is { } file && file.Shown.Lines.Any(l => l.Text.Contains(name, StringComparison.Ordinal));
        if (id.Bookmark is { } bookmark) return side.Report?.Bookmarks.FirstOrDefault(b => b.Id == bookmark)?.Name is { } name && IsShown(name) ? name : null;
        var page = side.Report?.Pages.FirstOrDefault(p => p.Id == id.Page);
        if (id.Visual is null) return page is not null && IsShown(page.Name) ? page.Name : null;
        return page?.Visuals.FirstOrDefault(v => v.Id == id.Visual) is not { } visual ? null : visual.Title is { } title && IsShown(title) ? $"{title} ({visual.Type})" : visual.Type;
    }

    /// <summary>Without the files of one side, only the DAX, from the comparison itself.</summary>
    public static CodeComparison OfDax(VersionDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        var changes = new List<CodeChange>();
        foreach (var difference in diff.Differences)
            foreach (var property in difference.Properties.Where(p => p.IsDax))
            {
                var (before, after) = (Lines(property.Before), Lines(property.After));
                var kind = before.Count == 0 ? ChangeKind.New : after.Count == 0 ? ChangeKind.Removed : ChangeKind.Changed;
                var caption = string.Join(" · ", new[] { DifferenceTexts.TypeOf(difference.Object), difference.Where, property.Name }.OfType<string>());
                changes.Add(new CodeChange(CodeGroup.Model, kind, difference.Name, caption, null, before, after, LineDiff.Of(before.Select(Key).ToList(), after.Select(Key).ToList()), null));
            }
        return new CodeComparison(changes, 0, 0, 0);

        static List<MaskedLine> Lines(string? dax) => string.IsNullOrWhiteSpace(dax) ? [] : DifferenceTexts.Dax(dax).ReplaceLineEndings("\n").Split('\n').Select(l => new MaskedLine(l, null)).ToList();
    }
}
