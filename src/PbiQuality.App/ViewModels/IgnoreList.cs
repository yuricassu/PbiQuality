using System.IO;
using PbiQuality.Analysis.Rules;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// The accepted findings of the loaded model, and where they are kept: in the file of this computer when the path of the
/// Power BI file is known, otherwise only while PbiQuality is open. Every page of the model shares it.
/// </summary>
/// <param name="path">Path of the Power BI file, or null when unknown (<see cref="ModelIdentity"/>).</param>
/// <param name="session">What was accepted in this session for a file without a path.</param>
/// <param name="keepInSession">Called with the new list when there is no path.</param>
/// <param name="declined">Files whose list the user chose not to copy.</param>
public sealed class IgnoreList(
    IIgnoreStore? store = null, string? path = null, IReadOnlyList<IgnoredFinding>? session = null,
    Action<IReadOnlyList<IgnoredFinding>>? keepInSession = null, ISet<string>? declined = null)
{
    private Task? _loading;

    public IReadOnlyList<IgnoredFinding> Entries { get; private set; } = session ?? [];

    /// <summary>The list outlives this session.</summary>
    public bool IsKept => store is not null && path is not null;

    /// <summary>Why the saved list is not being used (pt-BR), or null.</summary>
    public string? Warning { get; private set; }

    /// <summary>A list saved for a file with this name that is no longer where it was.</summary>
    public IgnoredFile? Moved { get; private set; }

    /// <summary>Reads the saved list once; never throws (see <see cref="Warning"/>).</summary>
    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        if (store is null || path is null) return;
        try
        {
            var saved = await store.LoadAsync(path); // a damaged list is said, never set aside by just opening the file
            if (Entries.Count > 0)
            {
                // Accepted while the path was not known: now it can be kept.
                var session = Entries;
                Entries = await store.ChangeAsync(path, list => IgnoreFilter.Merge(list, session));
                keepInSession?.Invoke([]);
            }
            else Entries = saved;
            if (Entries.Count == 0 && await store.FindMovedAsync(path) is { } moved && declined?.Contains(moved.File) != true) Moved = moved;
        }
        catch (UnreadableIgnoreFileException ex)
        {
            Warning = $"Não foi possível usar os achados ignorados deste arquivo: {ex.Message}. Todos os achados aparecem, e a lista não foi apagada.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning = $"Não foi possível ler a lista de achados ignorados ({ex.Message}). Todos os achados aparecem.";
        }
    }

    /// <summary>Saves a change made over the newest list. Throws when it cannot be saved: then nothing changed here either.</summary>
    public async Task ChangeAsync(Func<IReadOnlyList<IgnoredFinding>, IReadOnlyList<IgnoredFinding>> change)
    {
        if (IsKept)
        {
            Entries = await store!.ChangeAsync(path!, change);
            Warning = null;
        }
        else
        {
            var entries = Entries;
            Entries = await Task.Run(() => change(entries)); // there may be thousands
            keepInSession?.Invoke(Entries);
        }
        if (Entries.Count > 0) Moved = null;
    }

    /// <summary>"Agora não": not offered again in this session.</summary>
    public void DeclineMoved()
    {
        if (Moved is not null) declined?.Add(Moved.File);
        Moved = null;
    }

    /// <summary>Copies the list of the moved file; what was accepted here meanwhile wins.</summary>
    public Task AdoptMovedAsync() => Moved is { } moved
        ? ChangeAsync(list => IgnoreFilter.Merge(moved.Entries, list))
        : Task.CompletedTask;
}
