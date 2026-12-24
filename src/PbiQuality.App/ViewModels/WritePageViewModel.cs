using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// What the pages that write drafts have in common: the write in progress, its error, the result of the last writes with
/// their Desfazer, and the drafts whose object is gone. What can be chosen, and the question before writing, is of each page.
/// </summary>
public abstract partial class WritePageViewModel : ObservableObject
{
    private readonly ModelObjectKind[] _kinds;

    protected WritePageViewModel(ModelWriteFlow writes, EditSession edits, WritePage page)
    {
        (Writes, Edits) = (writes, edits);
        // Every property has a page, so no write is left without its result and its Desfazer.
        var properties = Enum.GetValues<ModelProperty>().Where(p => WritePages.Of(p) == page).ToArray();
        _kinds = properties.Select(ModelChange.KindOf).Distinct().ToArray();
        LastWrites = properties.Where(p => edits.LastWrite(p) is not null)
            .Select(p => new WriteNotice(edits.LastWrite(p)!, p, () => !IsWriting, UndoAsync)).ToList();
        // Only the most recent stays open: the list would lose its height to the others.
        var recent = LastWrites.OrderByDescending(w => edits.OrderOf(w.Property)).ThenByDescending(w => w.Severity == InfoBarSeverity.Warning).ToList();
        FirstWrites = recent.Take(1).ToList();
        MoreWrites = recent.Skip(FirstWrites.Count).ToList();
        var others = Enum.GetValues<ModelProperty>().Except(properties)
            .Where(p => recent.Count > 0 && edits.LastWrite(p)?.BackupPath == recent[0].Batch.BackupPath) // of the write on screen, not of an older one
            .Select(WritePages.Of).Distinct().Select(WritePages.NameOf).ToList();
        AlsoText = others.Count == 0 ? null : $"Esta gravação teve mais alterações. O resultado delas, com o Desfazer, está em {string.Join(" e em ", others)}.";

        // Same lifetime as the page. Blocks it while any page writes.
        writes.WritingChanged += writing =>
        {
            if (writing && !LoadFailed) ErrorTitle = ErrorMessage = ErrorDetail = null; // without its error, a page that failed would be blank
            IsWriting = writing;
            foreach (var w in LastWrites) w.UndoCommand.NotifyCanExecuteChanged();
        };
        writes.ProgressChanged += text => ProgressText = text;
    }

    protected ModelWriteFlow Writes { get; }
    protected EditSession Edits { get; }

    /// <summary>The page has nothing but its error to show.</summary>
    protected bool LoadFailed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _isWriting;

    partial void OnIsWritingChanged(bool value) => OnCanWriteChanged();

    /// <summary>A write began or ended: the commands of the page must be asked again.</summary>
    protected abstract void OnCanWriteChanged();

    public bool CanEdit => !IsWriting;

    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _errorDetail;

    // ---- Last writes: each property is undone apart ----

    public IReadOnlyList<WriteNotice> LastWrites { get; }
    public bool HasLastWrite => LastWrites.Count > 0;

    /// <summary>Always on screen: the most recent.</summary>
    public IReadOnlyList<WriteNotice> FirstWrites { get; }

    /// <summary>One click away, each with its own Desfazer.</summary>
    public IReadOnlyList<WriteNotice> MoreWrites { get; }
    public bool HasMoreWrites => MoreWrites.Count > 0;

    /// <summary>"Mais 3, 1 com aviso": on the line of the most recent.</summary>
    public string MoreWritesShort => $"Mais {MoreWrites.Count}{MoreWarnings}";

    private string MoreWarnings => MoreWrites.Count(w => w.Severity == InfoBarSeverity.Warning) is > 0 and var n ? $", {n} com aviso" : "";

    public string MoreWritesText
    {
        get
        {
            // One write may give several results: a format, a folder and a description.
            var what = LastWrites.Select(w => w.Batch.BackupPath).Distinct().Count() == 1 ? $"{TableItem.Plural(MoreWrites.Count, "resultado", "resultados")} desta gravação"
                : $"{TableItem.Plural(MoreWrites.Count, "gravação", "gravações")} nesta sessão";
            return $"Mais {what}{MoreWarnings}";
        }
    }

    /// <summary>A restore or a spreadsheet may write what belongs to several pages: each one shows its part and names the others.</summary>
    public string? AlsoText { get; }

    private async Task UndoAsync(WriteNotice notice)
    {
        var changes = Writes.UndoChanges(notice.Batch);
        if (changes.Count == 0)
        {
            ShowError("Nada a desfazer", $"{ChangeText.WithArticle(notice.Property)} das {ChangeText.Noun(ModelChange.KindOf(notice.Property)).Many} mudou no Power BI depois da gravação. Os valores originais continuam no backup.", null);
            return;
        }
        await RunAsync(changes, WriteKind.Undo,
            DetailsConfirmation.ForUndo(changes, notice.Property, notice.Batch.Changes.Count - changes.Count, Writes.BackupFolder));
    }

    protected async Task RunAsync(IReadOnlyList<ModelChange> changes, WriteKind kind, WriteConfirmation question)
    {
        var failure = await Writes.RunAsync(changes, question, kind);
        if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        try { Writes.OpenBackupFolder(Edits.LastBackupPath); }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta", ex.Message, null); }
    }

    // ---- Drafts whose object is gone ----

    private IReadOnlyList<LostDraft> Lost => Edits.LostDrafts.Where(l => _kinds.Contains(ModelChange.KindOf(l.Property))).ToList();

    public bool HasLost => Lost.Count > 0;

    private (string One, string Many) LostNoun =>
        Lost.Select(l => ModelChange.KindOf(l.Property)).Distinct().ToList() is [var kind] ? ChangeText.Noun(kind) : ("coluna ou tabela", "colunas ou tabelas");

    public string LostTitle => TableItem.Plural(Lost.Count, $"rascunho ficou sem {LostNoun.One}", $"rascunhos ficaram sem {LostNoun.One}");

    public string LostMessage =>
        string.Join("\n", Lost // all of them: no other place shows them
            .Select(l => $"{ChangeText.Reference(l.Table, l.Name, l.Property)}{ChangeText.Where(l.Table, l.Property)}: {ChangeText.Value(l.Property, l.Text)}"))
        + (Lost.Count == 1
            ? $"\nA {LostNoun.One} pode ter sido renomeada, movida ou excluída no Power BI."
            : $"\nAs {LostNoun.Many} podem ter sido renomeadas, movidas ou excluídas no Power BI.");

    [RelayCommand]
    private void DismissLost()
    {
        Edits.DismissLostDrafts(_kinds);
        OnPropertyChanged(nameof(HasLost));
    }

    protected void ShowError(string title, string message, Exception? detail)
    {
        ErrorTitle = title;
        ErrorMessage = message;
        ErrorDetail = detail is null ? null : $"{detail.GetType().Name}: {detail.Message}";
    }
}
