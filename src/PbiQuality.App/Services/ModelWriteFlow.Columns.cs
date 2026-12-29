using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>The last time columns were deleted or brought back in this session. Lives in <see cref="EditSession"/>, for the result and its Desfazer.</summary>
/// <param name="Kind">Remove, or Undo and Restore when they came back.</param>
public sealed record ColumnBatch(string DatabaseId, WriteKind Kind, IReadOnlyList<RemovedColumn> Columns, string BackupPath)
{
    /// <summary>The steps written in the queries, or taken out of them when the columns came back.</summary>
    public IReadOnlyList<AddedStep> Steps { get; init; } = [];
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

    /// <summary>Power BI takes a moment to pass a change of a query on to its own Power Query: saved or refreshed at once, it was lost or gave an error.</summary>
    internal static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(6);

    /// <summary>For the tests, which do not wait.</summary>
    internal Func<Task> Settle { get; init; } = () => Task.Delay(SettleTime);

    /// <summary>Whether the project has changes of the Power Query editor that were saved without being applied: Power BI would drop ours. Null when it could not be looked at.</summary>
    internal Func<bool?> HasPendingQueries { get; init; } = () => false;

    internal const string PendingQueries = "O projeto tem alterações do Power Query que ainda não foram aplicadas. No Power BI, use Aplicar alterações ou Descartar, salve e confira de novo.";

    internal const string UnknownQueries = "Não foi possível conferir na pasta do projeto se há alterações do Power Query por aplicar. Salve no Power BI e confira de novo.";

    /// <returns>Why the columns from queries cannot be deleted now (pt-BR), or null.</returns>
    public async Task<string?> ProblemOfQueriesAsync() => await Task.Run(HasPendingQueries) switch { true => PendingQueries, null => UnknownQueries, false => null };

    /// <param name="last">What has to be true right before deleting; its failure stops everything.</param>
    /// <returns>Null when they were deleted or the user cancelled; otherwise the reason nothing was deleted.</returns>
    public Task<WriteFailure?> DeleteColumnsAsync(IReadOnlyList<RemovedColumn> marked, WriteConfirmation question, Func<Action<string>, Task<WriteFailure?>> last, long bytes = 0) =>
        RunColumnsAsync(marked, "Nada foi excluído", () => confirm.ConfirmDeletionAsync(question.Title, question.Message, question.Primary, "Cancelar"), async () =>
        {
            if (await last(text => ProgressChanged?.Invoke(text)) is { } failure) return failure;
            IReadOnlyList<AddedStep> steps = [];
            Fingerprint? print = null;
            if (marked.Any(c => c.IsFromQuery))
            {
                if (await ProblemOfQueriesAsync() is { } pending) return new("Nada foi excluído", pending, null);
                ProgressChanged?.Invoke("Preparando a etapa da consulta…");
                try { print = await Task.Run(backups.GetKey); }
                catch (Exception ex) { return new("Nada foi excluído", "Não foi possível preparar o backup. O modelo continua como estava.", ex); }
                steps = await Columns.PlanStepsAsync(instance, snapshot.DatabaseId, marked, print);
            }
            ProgressChanged?.Invoke("Salvando o backup…");
            string backupPath;
            try
            {
                backupPath = await backups.SaveAsync(NewBackup([], WriteKind.Remove) with { Removals = marked, Steps = steps.Count > 0 ? steps : null });
            }
            catch (Exception ex)
            {
                return new("Nada foi excluído", "Não foi possível salvar o backup. O modelo continua como estava.", ex);
            }
            ProgressChanged?.Invoke("Excluindo do modelo…");
            var result = await Columns.RemoveAsync(instance, snapshot.DatabaseId, marked, steps, print);
            if (result.Blocked.Count > 0)
                return new("Nada foi excluído", "O modelo mudou depois da conferência:\n" + string.Join("\n", result.Blocked.Select(b => $"{b.Column.Reference}: {string.Join(" ", b.Blocks)}")), null);
            IReadOnlyList<string> notes = steps.Count > 0 && !await SettledAsync(steps, print!)
                ? [$"Não deu para confirmar a etapa {(steps.Count == 1 ? $"na consulta {steps[0].Table}" : "nas consultas")}. Antes de salvar, veja em Transformar dados se ela está lá; se não estiver, use Desfazer."] : [];
            ProgressChanged?.Invoke("Lendo o modelo de novo para conferir…");
            ColumnsWritten?.Invoke(new(snapshot.DatabaseId, WriteKind.Remove, result.Removed, backupPath) { NewErrors = result.NewErrors, Bytes = bytes, Steps = steps, Notes = notes });
            return null;
        });

    /// <summary>Waits for Power BI and asks it again. Everything is already written: nothing here is a failure of the write.</summary>
    private async Task<bool> SettledAsync(IReadOnlyList<AddedStep> steps, Fingerprint print, bool there = true)
    {
        ProgressChanged?.Invoke("Terminando de gravar no Power BI. Espere alguns segundos antes de salvar ou atualizar…");
        await Settle();
        try
        {
            foreach (var step in steps)
                if (await Columns.HasStepsAsync(instance, snapshot.DatabaseId, [step], print) != there) return false;
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>What Power BI says about a query may quote it, and its text is never shown: only the kind of error is left.</summary>
    private static Exception DetailOf(Exception ex, IReadOnlyList<RemovedColumn> marked) =>
        marked.Any(c => c.IsFromQuery) ? new ModelWriteException($"{ex.GetType().Name}, código 0x{ex.HResult:X8}") : ex;

    /// <summary>Brings back what was just deleted, in this session.</summary>
    public Task<WriteFailure?> UndoDeletionAsync(ColumnBatch last, WriteConfirmation question) => last is { Kind: WriteKind.Remove } && last.DatabaseId == snapshot.DatabaseId
        ? RecreateColumnsAsync(last.Columns, last.Steps, last.BackupPath, question, WriteKind.Undo)
        : Task.FromResult<WriteFailure?>(new("Nada foi restaurado", "Não há uma exclusão deste modelo para desfazer.", null));

    /// <summary>Brings back columns of a backup, which must have the seal of this tool: only what it deleted may be created (CLAUDE.md rule 2).</summary>
    public Task<WriteFailure?> RestoreColumnsAsync(BackupEntry from, IReadOnlyList<RemovedColumn> marked, WriteConfirmation question) =>
        from.IsTrusted && from.Backup is { IsRemoval: true, Removals: { } removals } && marked.All(removals.Contains)
            ? RecreateColumnsAsync(marked, from.Backup.Steps ?? [], from.Path, question, WriteKind.Restore)
            : Task.FromResult<WriteFailure?>(new("Nada foi restaurado", "Este backup foi alterado ou é de outro computador.", null));

    /// <summary>Nothing in the model is replaced, so there is no new backup: the one they come from stays.</summary>
    private Task<WriteFailure?> RecreateColumnsAsync(IReadOnlyList<RemovedColumn> marked, IReadOnlyList<AddedStep> steps, string backupPath, WriteConfirmation question, WriteKind kind) =>
        RunColumnsAsync(marked, "Nada foi restaurado", () => confirm.ConfirmAsync(question.Title, question.Message, question.Primary, "Cancelar"), async () =>
        {
            Fingerprint? print = null;
            if (marked.Any(c => c.IsFromQuery))
            {
                if (await ProblemOfQueriesAsync() is { } pending) return new("Nada foi restaurado", pending, null);
                try { print = await Task.Run(backups.GetKey); }
                catch (Exception ex) { return new("Nada foi restaurado", "Não foi possível conferir o backup. O modelo continua como estava.", ex); }
            }
            ProgressChanged?.Invoke("Recriando no modelo…");
            var result = await Columns.RecreateAsync(instance, snapshot.DatabaseId, marked, steps, print);
            var notes = result.Notes;
            if (result.RemovedSteps.Count > 0 && !await SettledAsync(result.RemovedSteps, print!, there: false))
                notes = [.. notes, "Não deu para confirmar que a etapa saiu da consulta. Antes de salvar, veja em Transformar dados; se ela ainda estiver lá, tire-a e use Fechar e aplicar."];
            ProgressChanged?.Invoke("Lendo o modelo de novo…");
            ColumnsWritten?.Invoke(new(snapshot.DatabaseId, kind, result.Recreated, backupPath) { Skipped = result.Skipped, Notes = notes, NewErrors = result.NewErrors, Steps = result.RemovedSteps });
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
            catch (Exception ex) when (ex is ModelConnectionException or ModelWriteException) { return new(nothing, ex.Message, DetailOf(ex.InnerException ?? ex, marked)); }
            catch (Exception ex) { return new(nothing, "Erro inesperado. Leia o modelo de novo para conferir.", DetailOf(ex, marked)); }
            finally { WritingChanged?.Invoke(false); }
        }
        finally
        {
            _busy = false;
        }
    }
}
