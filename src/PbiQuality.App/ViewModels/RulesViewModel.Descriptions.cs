using System.IO;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>The list of what has no description, to work on it outside the tool.</summary>
public sealed partial class RulesViewModel
{
    /// <summary>"Ver o que falta descrever": only documentation, on the first rule about descriptions with something pending.</summary>
    public void ShowMissingDescriptions()
    {
        ClearFilters();
        OnlyDoc = true;
        SelectedRule = Items.FirstOrDefault(r => r.IsAboutDescriptions) ?? SelectedRule;
    }

    /// <summary>What the list on screen shows, in the same order.</summary>
    [RelayCommand]
    private async Task ExportDescriptionsAsync()
    {
        if (SelectedRule is not { IsAboutDescriptions: true } rule || _files is null) return;
        var rows = SelectedObjects;
        if (_files.PickCsvDestination($"sem-descricao-{rule.Rule.Plural.Split(' ')[0]}.csv") is not { } path) return;
        try
        {
            await _files.WriteTextAsync(path, DescriptionsCsv(rows));
            ActionMessage = $"Exportado para {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ActionMessage = $"Não foi possível salvar: {ex.Message}";
        }
    }

    private readonly string? _fileName;

    /// <summary>For a spreadsheet of the whole model: what the rules say is missing or, with <paramref name="all"/>, every object that can be described.</summary>
    public IReadOnlyList<SheetTarget> DescriptionTargets(bool all)
    {
        var pending = _all.Where(r => r.IsAboutDescriptions).SelectMany(r => r.Objects).Where(o => o.Finding.Target is not null)
            .Select(o => new SheetTarget(o.Finding.Target!, o.Detail, o.IsInReport)).DistinctBy(t => t.Object).ToList();
        if (!all) return pending;
        var missing = pending.ToLookup(p => p.Object);
        var inReport = InReport(LastRunUsage);
        return DescriptionSheet.Objects(_baseContext.Model).Select(o => missing[o].FirstOrDefault() ?? new SheetTarget(o, "", inReport?.Invoke(o))).ToList();
    }

    private string DescriptionsCsv(IReadOnlyList<FindingRow> rows) => DescriptionSheet.Export(_baseContext.Model, _fileName,
        rows.Where(r => r.Finding.Target is not null).Select(r => new SheetTarget(r.Finding.Target!, r.Detail, r.IsInReport)));

    /// <summary>
    /// Tells whether a report that was read shows the object. Null when no report was read; its answer is null when the
    /// object is in none of them but another report of the list could not be read.
    /// </summary>
    private static Func<ObjectRef, bool?>? InReport(UsageAnalysis? usage)
    {
        if (usage is not { Reports.Count: > 0 }) return null;
        var direct = usage.Objects.Where(o => o.Locations.Count > 0).Select(o => o.Object).ToHashSet();
        var tables = direct.Select(o => o.Table ?? o.Name).ToHashSet();
        return o => (o.ObjectType == ObjectTypes.Table ? tables.Contains(o.Name) : direct.Contains(o)) ? true : usage.IsComplete ? false : null;
    }
}
