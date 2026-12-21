using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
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

    private string DescriptionsCsv(IReadOnlyList<FindingRow> rows)
    {
        var type = rows.FirstOrDefault()?.Finding.Target?.ObjectType; // one rule, one type of object
        var current = _baseContext.Model.Tables.SelectMany(t => type switch
        {
            ObjectTypes.Table => [(t.Name, t.Name, t.Description)],
            ObjectTypes.Column => t.Columns.Select(c => (t.Name, c.Name, c.Description)),
            _ => t.Measures.Select(m => (t.Name, m.Name, m.Description)),
        }).ToLookup(x => (x.Item1, x.Item2), x => x.Item3);

        var csv = new StringBuilder().AppendRow("Tabela", "Nome", "Tipo", "O que falta", "Descrição atual", "Usado nos relatórios lidos");
        foreach (var row in rows)
        {
            if (row.Finding.Target is not { } target) continue;
            csv.AppendRow(target.Table ?? target.Name, target.Name, row.Type, row.Detail, current[(target.Table ?? target.Name, target.Name)].FirstOrDefault() ?? "",
                row.IsInReport switch { true => "Sim", false => "Não", null => "" });
        }
        return csv.ToString();
    }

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
