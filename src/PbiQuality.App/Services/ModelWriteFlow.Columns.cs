using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>The last time columns were deleted or brought back in this session. Lives in <see cref="EditSession"/>, for the result and its Desfazer.</summary>
/// <param name="Kind">Remove, or Undo and Restore when they came back.</param>
public sealed record ColumnBatch(string DatabaseId, WriteKind Kind, IReadOnlyList<RemovedColumn> Columns, string BackupPath)
{
    public IReadOnlyList<SkippedColumn> Skipped { get; init; } = [];
    public IReadOnlyList<ModelError> NewErrors { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>What the columns took in memory, or 0 when not known. The model as a whole also changes for other reasons.</summary>
    public long Bytes { get; init; }
}

/// <summary>Columns go through the same gate as any other write: one at a time, confirmation, backup and only then the model.</summary>
public sealed partial class ModelWriteFlow
{
    /// <summary>Raised after columns were deleted or brought back; the window then reads the model again.</summary>
    public event Action<ColumnBatch>? ColumnsWritten;

    public bool CanDeleteColumns => columns is not null;

    private IColumnService Columns => columns ?? throw new InvalidOperationException("This window does not delete columns.");

    public Task<IReadOnlyList<ColumnCheck>> CheckColumnsAsync(IReadOnlyList<ColumnToRemove> wanted) => Columns.CheckAsync(instance, snapshot.DatabaseId, wanted);

    /// <param name="last">What has to be true right before deleting; its failure stops everything.</param>
    /// <returns>Null when they were deleted or the user cancelled; otherwise the reason nothing was deleted.</returns>
    public Task<WriteFailure?> DeleteColumnsAsync(IReadOnlyList<RemovedColumn> marked, WriteConfirmation question, Func<Action<string>, Task<WriteFailure?>> last, long bytes = 0) =>
        RunColumnsAsync(marked, "Nada foi excluído", () => confirm.ConfirmDeletionAsync(question.Title, question.Message, question.Primary, "Cancelar"), async () =>
        {
            if (await last(text => ProgressChanged?.Invoke(text)) is { } failure) return failure;
            ProgressChanged?.Invoke("Salvando o backup…");
            string backupPath;
            try
            {
                backupPath = await backups.SaveAsync(NewBackup([], WriteKind.Remove) with { Removals = marked });
            }
            catch (Exception ex)
            {
                return new("Nada foi excluído", $"Não foi possível salvar o backup ({ex.Message}). O modelo continua como estava.", ex);
            }
            ProgressChanged?.Invoke("Excluindo do modelo…");
            var result = await Columns.RemoveAsync(instance, snapshot.DatabaseId, marked);
            if (result.Blocked.Count > 0)
                return new("Nada foi excluído", "O modelo mudou depois da conferência:\n" + string.Join("\n", result.Blocked.Select(b => $"{b.Column.Reference}: {string.Join(" ", b.Blocks)}")), null);
            ProgressChanged?.Invoke("Lendo o modelo de novo para conferir…");
            ColumnsWritten?.Invoke(new(snapshot.DatabaseId, WriteKind.Remove, result.Removed, backupPath) { NewErrors = result.NewErrors, Bytes = bytes });
            return null;
        });

    /// <summary>Brings back what was just deleted, in this session.</summary>
    public Task<WriteFailure?> UndoDeletionAsync(ColumnBatch last, WriteConfirmation question) => last is { Kind: WriteKind.Remove } && last.DatabaseId == snapshot.DatabaseId
        ? RecreateColumnsAsync(last.Columns, last.BackupPath, question, WriteKind.Undo)
        : Task.FromResult<WriteFailure?>(new("Nada foi restaurado", "Não há uma exclusão deste modelo para desfazer.", null));

    /// <summary>Brings back columns of a backup, which must have the seal of this tool: only what it deleted may be created (CLAUDE.md rule 2).</summary>
    public Task<WriteFailure?> RestoreColumnsAsync(BackupEntry from, IReadOnlyList<RemovedColumn> marked, WriteConfirmation question) =>
        from.IsTrusted && from.Backup is { IsRemoval: true, Removals: { } removals } && marked.All(removals.Contains)
            ? RecreateColumnsAsync(marked, from.Path, question, WriteKind.Restore)
            : Task.FromResult<WriteFailure?>(new("Nada foi restaurado", "Este backup foi alterado ou é de outro computador.", null));

    /// <summary>Nothing in the model is replaced, so there is no new backup: the one they come from stays.</summary>
    private Task<WriteFailure?> RecreateColumnsAsync(IReadOnlyList<RemovedColumn> marked, string backupPath, WriteConfirmation question, WriteKind kind) =>
        RunColumnsAsync(marked, "Nada foi restaurado", () => confirm.ConfirmAsync(question.Title, question.Message, question.Primary, "Cancelar"), async () =>
        {
            ProgressChanged?.Invoke("Recriando no modelo…");
            var result = await Columns.RecreateAsync(instance, snapshot.DatabaseId, marked);
            ProgressChanged?.Invoke("Lendo o modelo de novo…");
            ColumnsWritten?.Invoke(new(snapshot.DatabaseId, kind, result.Recreated, backupPath) { Skipped = result.Skipped, Notes = result.Notes, NewErrors = result.NewErrors });
            return null;
        });

    private async Task<WriteFailure?> RunColumnsAsync(IReadOnlyList<RemovedColumn> marked, string nothing, Func<Task<bool>> ask, Func<Task<WriteFailure?>> write)
    {
        if (marked.Count == 0) return null;
        if (!CanDeleteColumns) return new(nothing, "Esta janela não pode excluir nem recriar colunas.", null);
        if (marked.Any(c => !c.IsValid)) return new(nothing, "Uma das colunas não tem a definição completa.", null);
        if (_busy) return new(nothing, "Outra gravação ainda está em andamento.", null);
        _busy = true;
        try
        {
            bool ok;
            try { ok = await ask(); }
            catch (Exception ex) { return new(nothing, "Não foi possível abrir a confirmação.", ex); }
            if (!ok) return null;
            WritingChanged?.Invoke(true);
            try { return await write(); }
            catch (Exception ex) when (ex is ModelConnectionException or ModelWriteException) { return new(nothing, ex.Message, ex.InnerException ?? ex); }
            catch (Exception ex) { return new(nothing, "Erro inesperado. Leia o modelo de novo para conferir.", ex); }
            finally { WritingChanged?.Invoke(false); }
        }
        finally
        {
            _busy = false;
        }
    }
}
