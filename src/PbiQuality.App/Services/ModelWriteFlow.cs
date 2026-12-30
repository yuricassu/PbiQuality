using PbiQuality.Analysis.Suggestions;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>Why something was written: the texts and Desfazer depend on it.</summary>
public enum WriteKind
{
    /// <summary>New values, from the format page or from "Ajustar medidas".</summary>
    Write,

    /// <summary>Desfazer: there is nothing more to undo.</summary>
    Undo,

    /// <summary>The values of a backup. Can be undone.</summary>
    Restore,

    /// <summary>Columns deleted: the backup has their definition, and no values.</summary>
    Remove,

    /// <summary>
    /// One measure created, deleted or with another DAX, by the exception for what Claude proposes: the backup has it, and no values. A text that
    /// Claude proposed is a <see cref="Write"/> like any other.
    /// </summary>
    Proposal,
}

/// <summary>
/// What was written in this session. Lives in MainViewModel so it survives the reload that follows a write,
/// and drives the success message, Desfazer and the footer.
/// </summary>
/// <param name="Changes">What was applied, in the direction it was applied.</param>
public sealed record WriteBatch(
    string DatabaseId, IReadOnlyList<ModelChange> Changes, IReadOnlyList<SkippedChange> Skipped, string BackupPath, WriteKind Kind)
{
    public bool IsUndo => Kind == WriteKind.Undo;
}

/// <summary>The question asked before writing. Texts in pt-BR, from the page that writes.</summary>
public sealed record WriteConfirmation(string Title, string Message, string Primary);

/// <summary>Why nothing was written, in words for the user.</summary>
public sealed record WriteFailure(string Title, string Message, Exception? Detail);

/// <summary>
/// The only way a page writes to the model: confirmation, then backup, then the write (CLAUDE.md rule 2).
/// One per loaded model, shared by its pages, so two of them never write at the same time.
/// </summary>
public sealed partial class ModelWriteFlow(
    ModelSnapshot snapshot, PowerBiInstance instance, IModelService models, IBackupStore backups, IConfirmationService confirm, IColumnService? columns = null,
    IMeasureService? measures = null)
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

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase); // as ModelWriter finds them

    /// <summary>A number format in a date column, or any in a text one, is refused. A column that is not there is skipped by the write itself.</summary>
    private bool FitsColumn(ModelChange change) =>
        snapshot.Tables.FirstOrDefault(t => Same(t.Name, change.Table))?.Columns.FirstOrDefault(c => Same(c.Name, change.Name)) is not { } column
        || MeasureFormats.IsForColumn(column.DataType) && MeasureFormats.Resolve(change.After)?.IsDate == MeasureFormats.IsDate(column.DataType);

    private const string UnknownFormat = "Um dos formatos não é aceito pela ferramenta.";
    private static bool IsKnownFormat(string format) => MeasureFormats.Resolve(format)?.FormatString == format;

    /// <returns>Null when it was written or the user cancelled; otherwise the reason nothing was written.</returns>
    public async Task<WriteFailure?> RunAsync(
        IReadOnlyList<ModelChange> changes, WriteConfirmation question, WriteKind kind)
    {
        if (changes.Count == 0) return null;
        var nothing = kind == WriteKind.Write ? "Nada foi gravado" : "Nada foi restaurado";
        if (kind == WriteKind.Proposal) return new(nothing, "Uma proposta do Claude não é gravada por aqui.", null);
        // The last guard of rule 2, whoever asks: DAX is only written as another layout of the same formula.
        if (changes.Any(c => c.Property == ModelProperty.Expression && !DaxFormatter.SameCode(c.Before, c.After)))
            return new(nothing, "O DAX novo não é a mesma fórmula do atual. A ferramenta só grava a formatação.", null);
        if (kind == WriteKind.Write && !changes.All(c => c.IsOffered))
            return new(nothing, "Uma das alterações não é oferecida pela ferramenta.", null);
        // Pages only offer formats that passed the check; this holds for any other caller.
        if (kind == WriteKind.Write && changes.Any(c => c.Property is ModelProperty.FormatString or ModelProperty.ColumnFormatString && !IsKnownFormat(c.After)))
            return new(nothing, UnknownFormat, null);
        if (kind == WriteKind.Write && changes.Any(c => c.Property == ModelProperty.ColumnFormatString && !FitsColumn(c)))
            return new(nothing, "Um dos formatos não serve para o tipo da coluna.", null);
        if (_busy) return new(nothing, "Outra gravação ainda está em andamento.", null);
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
                return new(nothing, "Não foi possível abrir a confirmação.", ex);
            }
            return ok ? await WriteAsync(changes, kind) : null;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<WriteFailure?> WriteAsync(IReadOnlyList<ModelChange> changes, WriteKind kind)
    {
        WritingChanged?.Invoke(true);
        try
        {
            ProgressChanged?.Invoke("Salvando o backup…");
            string backupPath;
            try
            {
                backupPath = await backups.SaveAsync(NewBackup(changes, kind));
            }
            catch (Exception ex)
            {
                return new("Nada foi gravado", "Não foi possível salvar o backup. O modelo continua como estava.", ex);
            }

            ProgressChanged?.Invoke(kind != WriteKind.Write ? "Restaurando no modelo…" : "Gravando no modelo…");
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
            Written?.Invoke(new WriteBatch(snapshot.DatabaseId, result.Applied, result.Skipped, backupPath, kind));
            return null;
        }
        finally
        {
            WritingChanged?.Invoke(false);
        }
    }

    private ModelBackup NewBackup(IReadOnlyList<ModelChange> changes, WriteKind kind) => new(
        instance.FileName ?? snapshot.DatabaseName, instance.Server, snapshot.DatabaseId, DateTime.Now, BackupStore.ToolVersion, changes)
        { FilePath = ModelIdentity.PathOf(instance), Kind = kind };

    /// <summary>
    /// Restores what was written, starting from the values as read again after the write (the Desktop may store text
    /// with other line endings); an object that no longer holds the written value is left alone.
    /// </summary>
    public IReadOnlyList<ModelChange> UndoChanges(WriteBatch last)
    {
        var current = new ModelValues(snapshot);
        var undo = new List<ModelChange>();
        foreach (var c in last.Changes)
        {
            if (current.Find(c.Table, c.Name, c.Property) is { } now && (now.Table, now.Name) == (c.Table, c.Name) && SameValue(c.Property, now.Value, c.After))
                undo.Add(c with { Before = now.Value, After = c.Before });
        }
        return undo;
    }

    /// <summary>DAX and descriptions are compared without line ending differences; anything else must match exactly.</summary>
    internal static bool SameValue(ModelProperty property, string a, string b) =>
        property is ModelProperty.Expression || ChangeText.IsDescription(property) ? DaxFormatter.Normalize(a) == DaxFormatter.Normalize(b) : a == b;
}
