using System.IO;
using PbiQuality.App.Services;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// The reports the user chose for the loaded model, and where that is kept: in a file of this computer when the path of the
/// Power BI file is known, otherwise only while PbiQuality is open.
/// </summary>
/// <param name="path">Path of the Power BI file, or null when unknown (<see cref="ModelIdentity"/>).</param>
/// <param name="session">What was chosen in this session and could not be saved.</param>
/// <param name="keepInSession">Called with what only this session knows, or null when it is saved.</param>
public sealed class ReportList(
    IReportListStore? store = null, string? path = null, ReportChoices? session = null, Action<ReportChoices?>? keepInSession = null)
{
    private readonly SemaphoreSlim _oneChange = new(1); // in the order they were asked for
    private ReportChoices? _unsaved = session;

    public ReportChoices Choices { get; private set; } = session ?? ReportChoices.None;

    /// <summary>The list outlives this session.</summary>
    public bool IsKept => store is not null && path is not null && Warning is null;

    /// <summary>Why the saved list is not being used, or this one is not being saved (pt-BR), or null.</summary>
    public string? Warning { get; private set; }

    /// <summary>Reads the saved list; never throws (see <see cref="Warning"/>).</summary>
    public async Task LoadAsync()
    {
        if (store is null || path is null) return;
        try
        {
            var saved = await store.LoadAsync(path); // a damaged list is said, never set aside by just opening the file
            Choices = _unsaved?.And(saved) ?? saved;
            Warning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning = $"Não foi possível usar a lista de relatórios guardada para este arquivo: {ex.Message.TrimEnd('.')}.";
            return;
        }
        if (_unsaved is not null) await ChangeAsync(c => c); // chosen while it could not be saved
    }

    /// <summary>The change always counts in this session; when it cannot be saved, <see cref="Warning"/> says so.</summary>
    public async Task ChangeAsync(Func<ReportChoices, ReportChoices> change)
    {
        await _oneChange.WaitAsync();
        try { await SaveAsync(change); }
        finally { _oneChange.Release(); }
    }

    private async Task SaveAsync(Func<ReportChoices, ReportChoices> change)
    {
        var here = change(Choices);
        if (store is not null && path is not null)
        {
            try
            {
                // With earlier changes not saved yet, they go together with this one.
                Choices = await store.ChangeAsync(path, _unsaved is null ? change : saved => here.And(saved));
                _unsaved = null;
                Warning = null;
                keepInSession?.Invoke(null);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warning = $"A lista de relatórios não pôde ser guardada ({ex.Message.TrimEnd('.')}): vale só enquanto o PbiQuality estiver aberto.";
            }
        }
        Choices = _unsaved = here;
        keepInSession?.Invoke(here);
    }
}
