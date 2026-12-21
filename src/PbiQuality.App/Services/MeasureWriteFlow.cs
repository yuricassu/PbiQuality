using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>
/// What was written in this session. Lives in MainViewModel so it survives the reload that follows a write,
/// and drives the success message, Desfazer and the footer.
/// </summary>
/// <param name="Changes">What was applied, in the direction it was applied.</param>
/// <param name="IsUndo">True when this write restored the originals (then there is nothing more to undo).</param>
public sealed record WriteBatch(
    string DatabaseId, IReadOnlyList<MeasureChange> Changes, IReadOnlyList<SkippedChange> Skipped, string BackupPath, bool IsUndo);

/// <summary>The question asked before writing. Texts in pt-BR, from the page that writes.</summary>
public sealed record WriteConfirmation(string Title, string Message, string Primary);

/// <summary>Why nothing was written, in words for the user.</summary>
public sealed record WriteFailure(string Title, string Message, Exception? Detail);

/// <summary>
/// The only way a page writes to the model: confirmation, then backup, then the write (CLAUDE.md rule 2).
/// One per loaded model, shared by its pages, so two of them never write at the same time.
/// </summary>
public sealed class MeasureWriteFlow(
    ModelSnapshot snapshot, PowerBiInstance instance, IModelService models, IBackupStore backups, IConfirmationService confirm)
{
    private bool _busy; // from the confirmation on; used on the UI thread only

    /// <summary>Raised after a write (even a partial one); the window then reads the model again.</summary>
    public event Action<WriteBatch>? Written;

    /// <summary>Raised when writing starts and ends, so the window can block reloading and closing meanwhile.</summary>
    public event Action<bool>? WritingChanged;

    /// <summary>What the write is doing now (pt-BR), for every page that shows it.</summary>
    public event Action<string>? ProgressChanged;

    public string BackupFolder => backups.Folder;

    public void OpenBackupFolder(string? selectFile) => backups.OpenFolder(selectFile);

    /// <returns>Null when it was written or the user cancelled; otherwise the reason nothing was written.</returns>
    public async Task<WriteFailure?> RunAsync(
        IReadOnlyList<MeasureChange> changes, WriteConfirmation question, bool isUndo)
    {
        if (changes.Count == 0) return null;
        if (_busy) return new(isUndo ? "Nada foi restaurado" : "Nada foi gravado", "Outra gravação ainda está em andamento.", null);
        _busy = true;
        try
        {
            bool ok;
            try
            {
                ok = await confirm.ConfirmAsync(question.Title, question.Message, question.Primary, "Cancelar");
            }
            catch (Exception ex)
            {
                return new(isUndo ? "Nada foi restaurado" : "Nada foi gravado", "Não foi possível abrir a confirmação.", ex);
            }
            return ok ? await WriteAsync(changes, isUndo) : null;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<WriteFailure?> WriteAsync(IReadOnlyList<MeasureChange> changes, bool isUndo)
    {
        WritingChanged?.Invoke(true);
        try
        {
            ProgressChanged?.Invoke("Salvando o backup…");
            string backupPath;
            try
            {
                backupPath = await backups.SaveAsync(new MeasureBackup(
                    instance.FileName ?? snapshot.DatabaseName, instance.Server, snapshot.DatabaseId, DateTime.Now,
                    BackupStore.ToolVersion, changes) { FilePath = ModelIdentity.PathOf(instance) });
            }
            catch (Exception ex)
            {
                return new("Nada foi gravado", $"Não foi possível salvar o backup ({ex.Message}). O modelo continua como estava.", ex);
            }

            ProgressChanged?.Invoke(isUndo ? "Restaurando no modelo…" : "Gravando no modelo…");
            ApplyResult result;
            try
            {
                result = await models.ApplyAsync(instance, snapshot.DatabaseId, changes);
            }
            catch (Exception ex) when (ex is ModelConnectionException or ModelWriteException)
            {
                return new("Nada foi gravado", ex.Message, ex.InnerException ?? ex);
            }
            catch (Exception ex)
            {
                return new("Nada foi gravado", "Erro inesperado ao gravar. O modelo continua como estava.", ex);
            }

            ProgressChanged?.Invoke("Lendo o modelo de novo…");
            Written?.Invoke(new WriteBatch(snapshot.DatabaseId, result.Applied, result.Skipped, backupPath, isUndo));
            return null;
        }
        finally
        {
            WritingChanged?.Invoke(false);
        }
    }

    /// <summary>
    /// Restores what was written, starting from the values as read again after the write (the Desktop may store text
    /// with other line endings); a measure that no longer holds the written value is left alone.
    /// </summary>
    public IReadOnlyList<MeasureChange> UndoChanges(WriteBatch last)
    {
        var current = snapshot.Tables.SelectMany(t => t.Measures).ToDictionary(m => (m.Table, m.Name));
        var undo = new List<MeasureChange>();
        foreach (var c in last.Changes)
        {
            if (!current.TryGetValue((c.Table, c.Name), out var measure)) continue;
            var now = MeasureChange.ValueOf(measure, c.Property);
            if (SameValue(c.Property, now, c.After)) undo.Add(c with { Before = now, After = c.Before });
        }
        return undo;
    }

    /// <summary>Text compared without line ending differences; a format string must match exactly.</summary>
    internal static bool SameValue(MeasureProperty property, string a, string b) =>
        property == MeasureProperty.FormatString ? a == b : DaxFormatter.Normalize(a) == DaxFormatter.Normalize(b);
}
