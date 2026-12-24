using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using PbiQuality.Analysis.History;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

public enum HistoryState
{
    /// <summary>The final rule run has not ended, or there is no score to keep: nothing to say.</summary>
    Pending,

    /// <summary>The path of the Power BI file is not known, so its readings cannot be found again.</summary>
    UnknownPath,

    /// <summary>The list of ignored findings could not be used: everything counts, and that is not what changed.</summary>
    IgnoresNotApplied,

    /// <summary>No earlier reading of this file.</summary>
    First,

    Compared,

    /// <summary>The earlier readings exist and could not be read.</summary>
    Unreadable,
}

/// <param name="Comparison">Only when <see cref="HistoryState.Compared"/>.</param>
/// <param name="Problem">pt-BR, lower case: why the earlier readings could not be read.</param>
/// <param name="StartsAgain">Unreadable, but this reading was kept and the next one compares with it.</param>
/// <param name="SaveProblem">pt-BR, lower case: why this reading could not be kept.</param>
public sealed record HistoryStatus(
    HistoryState State, ReadingComparison? Comparison = null, string? Problem = null, bool StartsAgain = false, string? SaveProblem = null)
{
    public static HistoryStatus Pending { get; } = new(HistoryState.Pending);
}

/// <summary>What one window remembers about the readings of one file: the comparison stays on the same date until it closes.</summary>
public sealed class HistorySession
{
    /// <summary>Identifies what this window kept, so that reading again replaces it.</summary>
    public string Id { get; internal set; } = Guid.NewGuid().ToString("N");

    /// <summary>The readings from before this window; null until they are read.</summary>
    internal IReadOnlyList<Reading>? Earlier { get; set; }
    internal string? Problem { get; set; }
    internal Reading? Baseline { get; set; }

    /// <summary>The first reading ever of the file, until something changes: then it is the earlier one, and this window goes on as another.</summary>
    internal Reading? First { get; set; }

    /// <summary>The newest request, and the end of the line: readings are kept in the order they were made.</summary>
    internal int Version { get; set; }
    internal Task Queue { get; set; } = Task.CompletedTask;
}

/// <summary>Keeps each final reading of a file and says what changed since before this window opened. Use from the UI thread.</summary>
/// <param name="path">Path of the Power BI file, or null when unknown (<see cref="ModelIdentity"/>).</param>
/// <param name="readAt">When this model was read.</param>
public sealed partial class HistoryTracker(IHistoryStore? store, string? path, HistorySession session, DateTime readAt) : ObservableObject
{
    private bool _stopped;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line))]
    private HistoryStatus _status = HistoryStatus.Pending;

    /// <summary>What the quality card says, or null.</summary>
    public HistoryLine? Line => HistoryLine.From(Status, readAt);

    /// <summary>This model left the screen: nothing it still had to say counts.</summary>
    public void Stop() => _stopped = true;

    /// <summary>This result has findings the user had ignored: it is neither compared nor kept.</summary>
    public void SkipWithoutIgnores()
    {
        if (store is null || _stopped) return;
        session.Version++;
        Status = new HistoryStatus(path is null ? HistoryState.UnknownPath : HistoryState.IgnoresNotApplied);
    }

    /// <summary>Compares and keeps a final rule run; the newest one wins. Never throws: without history the rest still works.</summary>
    public Task UpdateAsync(RuleRun run, RuleContext context)
    {
        if (store is null || _stopped) return Task.CompletedTask;
        var version = ++session.Version;
        return session.Queue = AfterAsync(session.Queue, version, run, context);
    }

    private async Task AfterAsync(Task previous, int version, RuleRun run, RuleContext context)
    {
        try { await previous; }
        catch (Exception) { /* already told by the result it belongs to */ }
        bool IsNewest() => version == session.Version && !_stopped;
        void Show(HistoryStatus status)
        {
            if (IsNewest()) Status = status; // another request, or a list that could not be used, came while this one was being kept
        }

        if (!IsNewest()) return;
        try
        {
            if (run.Failures.Any(f => f.RuleId == RulesViewModel.EngineFailure))
            {
                Show(HistoryStatus.Pending);
                return;
            }
            var reading = await Task.Run(() => ReadingBuilder.Build(run, context, BackupStore.ToolVersion, session.Id, readAt));
            if (reading.Score is null) Show(HistoryStatus.Pending);
            else if (path is null) Show(new HistoryStatus(HistoryState.UnknownPath));
            else Show(await CompareAndKeepAsync(path, reading, context));
        }
        catch (Exception ex) // a bug here must not take the window down
        {
            try { Show(new HistoryStatus(HistoryState.Unreadable, Problem: $"ocorreu um erro inesperado ({ex.GetType().Name})")); }
            catch (Exception) { /* whoever shows the status failed: nothing else can be said */ }
        }
    }

    private async Task<HistoryStatus> CompareAndKeepAsync(string file, Reading reading, RuleContext context)
    {
        string? busy = null;
        if (session.Earlier is null)
        {
            try
            {
                // This window may already have kept one, when the first attempt to read failed.
                session.Earlier = (await store!.LoadAsync(file)).Where(r => r.Session != session.Id).ToList();
            }
            catch (UnreadableModelFileException ex)
            {
                (session.Earlier, session.Problem) = ([], Friendly(ex));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                busy = Friendly(ex); // the file is fine: the next result tries again
                session.First ??= reading; // and if it turns out to be empty, this was the first one
            }
        }

        if (session.Earlier is { Count: 0 })
        {
            // What is fixed right after the first reading must show too, now and the next time the file is opened.
            // The same rules may run again (the sizes arrived): a reading is not compared with itself.
            var isItself = session.First?.ReadAt == reading.ReadAt && ReadingComparer.SameContent(session.First, reading);
            if (!isItself && session.First is { } first && await Task.Run(() => ReadingComparer.Compare(first, reading, context)) is { Gap: ScoreGap.None })
            {
                session.Earlier = [first];
                session.Id = Guid.NewGuid().ToString("N");
                reading = reading with { Session = session.Id };
            }
            else session.First = reading;
        }

        var comparison = busy is null ? await Task.Run(() => Compare(reading, context)) : null;
        string? saveProblem = null;
        try
        {
            await store!.SaveAsync(file, reading);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            saveProblem = Friendly(ex);
        }

        return busy is not null ? new(HistoryState.Unreadable, null, busy, SaveProblem: saveProblem)
            : comparison is not null ? new(HistoryState.Compared, comparison, SaveProblem: saveProblem)
            : session.Problem is { } problem ? new(HistoryState.Unreadable, null, problem, StartsAgain: saveProblem is null, saveProblem)
            : new(HistoryState.First, SaveProblem: saveProblem);
    }

    /// <summary>The messages of .NET are technical and often in English; ours are not.</summary>
    private static string Friendly(Exception ex) => ex switch
    {
        UnreadableModelFileException or BusyModelFileException => ex.Message.TrimEnd('.'),
        UnauthorizedAccessException => "sem permissão na pasta do histórico",
        _ => "o Windows não deixou usar o arquivo do histórico",
    };

    /// <summary>
    /// With the same earlier reading as before, so that several fixes add up. Another one is chosen only while the two cannot
    /// be compared: the report may be found later, by hand.
    /// </summary>
    private ReadingComparison? Compare(Reading reading, RuleContext context)
    {
        var kept = session.Baseline is { } old ? ReadingComparer.Compare(old, reading, context) : null;
        if (kept?.Gap == ScoreGap.None) return kept;

        if (ReadingComparer.Baseline(session.Earlier!, reading, context) is not { } chosen) return kept;
        var comparison = ReadingComparer.Compare(chosen, reading, context);
        if (kept is not null && comparison.Gap != ScoreGap.None) return kept;
        session.Baseline = chosen;
        return comparison;
    }
}
