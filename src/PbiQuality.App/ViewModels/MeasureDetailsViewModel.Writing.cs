using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>Writing: the texts come from <see cref="DetailsConfirmation"/> and the write from <see cref="ModelWriteFlow"/>.</summary>
public sealed partial class MeasureDetailsViewModel
{
    private bool CanApply() => !IsWriting && HasToWrite;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (!HasToWrite) return;
        await RunAsync(
            _all.Where(i => i.WillWriteFormat).Select(i => ModelChange.ForFormat(i.Measure, i.Choice!.FormatString))
                .Concat(_all.Where(i => i.WillWriteDescription).Select(i => ModelChange.ForDescription(i.Measure, i.DescriptionToWrite)))
                .Concat(_all.Where(i => i.WillWriteFolder).Select(i => ModelChange.ForFolder(i.Measure, i.Folder!))).ToList(),
            WriteKind.Write, DetailsConfirmation.ForWrite(_all, _snapshot, WhatText));
    }
}
