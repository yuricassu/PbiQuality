using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>Writing and undoing: the texts come from <see cref="DetailsConfirmation"/> and the write from <see cref="MeasureWriteFlow"/>.</summary>
public sealed partial class MeasureDetailsViewModel
{
    private bool CanApply() => !IsWriting && HasToWrite;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (!HasToWrite) return;
        await RunAsync(
            _all.Where(i => i.WillWriteFormat).Select(i => MeasureChange.ForFormat(i.Measure, i.Choice!.FormatString))
                .Concat(_all.Where(i => i.WillWriteDescription).Select(i => MeasureChange.ForDescription(i.Measure, i.DescriptionToWrite))).ToList(),
            WriteKind.Write, DetailsConfirmation.ForWrite(_all, _snapshot, WhatText));
    }

    private async Task UndoAsync(WriteNotice notice)
    {
        var changes = _writes.UndoChanges(notice.Batch);
        if (changes.Count == 0)
        {
            ShowError("Nada a desfazer", $"{(notice.Property == MeasureProperty.FormatString ? "O formato" : "A descrição")} das medidas mudou no Power BI depois da gravação. Os valores originais continuam no backup.", null);
            return;
        }
        await RunAsync(changes, WriteKind.Undo,
            DetailsConfirmation.ForUndo(changes, notice.Property, notice.Batch.Changes.Count - changes.Count, _writes.BackupFolder));
    }

    private async Task RunAsync(IReadOnlyList<MeasureChange> changes, WriteKind kind, WriteConfirmation question)
    {
        var failure = await _writes.RunAsync(changes, question, kind);
        if (failure is not null) ShowError(failure.Title, failure.Message, failure.Detail);
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        try { _writes.OpenBackupFolder(_edits.LastBackupPath); }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta", ex.Message, null); }
    }
}
