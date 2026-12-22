using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.Core;

namespace PbiQuality.App.ViewModels;

/// <summary>The format of the selected columns, with the same field the measures use. One field for numbers and one for dates.</summary>
public sealed partial class StructureViewModel
{
    public ObservableCollection<FormatGroup> Groups { get; } = [];

    private List<StructureItem> Formattable => Selection.Where(i => i.CanFormat).ToList();
    public bool ShowsFormat => Formattable.Count > 0;
    public bool CanStartFormat => Formattable.Any(i => !i.IsChangingFormat);
    public string StartFormatText => !IsMany ? Single?.HasFormat == true ? "Trocar formato" : "Escolher formato"
        : $"Escolher o formato de {TableItem.Plural(Formattable.Count, "coluna", "colunas")}";
    public bool CanClearFormat => Formattable.Any(i => i.IsChangingFormat);
    public string ClearFormatText => Formattable.Any(i => i.WillWriteFormat) ? "Limpar escolha" : "Cancelar troca";

    /// <summary>What the selected columns have now: "3 com Número inteiro · 1 sem formato".</summary>
    public string CurrentFormatsText
    {
        get
        {
            if (Single is { } one) return one.CanFormat ? one.CurrentFormatText : "";
            var groups = Formattable.GroupBy(i => i.FormatName).OrderByDescending(g => g.Count()).ToList();
            return string.Join(" · ", groups.Take(3).Select(g => $"{g.Count()} {(g.First().HasFormat ? $"com {g.Key}" : "sem formato")}"))
                + (groups.Count > 3 ? $" · e mais {TableItem.Plural(groups.Count - 3, "formato", "formatos")}" : "");
        }
    }

    [RelayCommand]
    private void StartFormat()
    {
        if (IsWriting) return;
        foreach (var i in Formattable) i.IsChangingFormat = true;
        BuildGroups();
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void ClearFormat()
    {
        if (IsWriting) return;
        var items = Formattable;
        var cleared = items.Count(i => i.WillWriteFormat);
        foreach (var i in items)
        {
            i.IsChangingFormat = false;
            SetFormat(i, null);
        }
        BuildGroups();
        Announcement = cleared == 0 ? null : $"Escolha de formato removida de {TableItem.Plural(cleared, "coluna", "colunas")}.";
        LeaveEmptyFilter();
        Refresh();
    }

    private void BuildGroups()
    {
        Groups.Clear();
        var kinds = Formattable.Where(i => i.IsChangingFormat).GroupBy(i => i.IsDate).OrderBy(g => g.Key).ToList();
        foreach (var g in kinds) Groups.Add(new FormatGroup(g.ToList(), kinds.Count > 1, ChooseFormat, TypeFormat));
    }

    private void ChooseFormat(IReadOnlyList<IFormatTarget> items, Func<IFormatTarget, MeasureFormat?> format)
    {
        if (IsWriting || items.Count == 0) return;
        foreach (var i in items.Cast<StructureItem>()) SetFormat(i, format(i));
        Announcement = format(items[0]) is { } chosen ? $"{chosen.Name} para {TableItem.Plural(items.Count, "coluna", "colunas")}." : null;
        // The list is not filtered again: a row that left it would take the field away while it is being used. See DropStaleRows.
        OnPropertyChanged(string.Empty);
        OnCanWriteChanged();
        foreach (var g in Groups) g.Refresh(); // not rebuilt: the field keeps the keyboard focus
    }

    /// <summary>One key typed in the box of the format. Like the description, it does not filter the list again.</summary>
    private void TypeFormat(IReadOnlyList<IFormatTarget> items, MeasureFormat? format)
    {
        if (IsWriting) return;
        foreach (var i in items.Cast<StructureItem>()) SetFormat(i, format);
        Announcement = null;
        foreach (var name in TypingProperties) OnPropertyChanged(name);
        OnPropertyChanged(nameof(ClearFormatText));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void SetFormat(StructureItem item, MeasureFormat? format)
    {
        item.Choice = format;
        Edits.SetDraft(item.Table, item.Name, ModelProperty.ColumnFormatString, item.Choice?.FormatString, item.FormatString ?? "");
    }
}
