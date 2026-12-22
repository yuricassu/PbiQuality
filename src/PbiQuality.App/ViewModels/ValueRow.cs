using CommunityToolkit.Mvvm.ComponentModel;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// One value of the model next to the one that may take its place, which the user marks or not: a backup and a spreadsheet
/// are compared the same way (Views/Controls/ValueComparison).
/// </summary>
public abstract partial class ValueRow(bool isSelected, Action changed) : ObservableObject
{
    [ObservableProperty] private bool _isSelected = isSelected;

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(AccessibleName));
        changed();
    }

    /// <summary>False: it is shown only to say why it is left out.</summary>
    public abstract bool CanSelect { get; }

    public abstract string Reference { get; }
    public abstract string Caption { get; }

    /// <summary>False when there is no object in the model to compare with.</summary>
    public abstract bool HasCurrent { get; }

    public abstract string CurrentText { get; }
    public abstract string NewText { get; }

    /// <summary>"(sem formato)" is about the value, not the value: the page shows it dimmed.</summary>
    public abstract bool IsCurrentEmpty { get; }
    public abstract bool IsNewEmpty { get; }

    /// <summary>Where the new value comes from: "No backup".</summary>
    public abstract string NewLabel { get; }

    /// <summary>Name of the check box.</summary>
    public abstract string SelectName { get; }

    /// <summary>Marking it would discard newer work.</summary>
    public abstract bool IsWarning { get; }
    public abstract string? StateText { get; }

    /// <summary>Text of one line for the row: the whole of it opens below.</summary>
    public string CurrentLine => OneLine(CurrentText, 200);
    public string NewLine => OneLine(NewText, 200);

    /// <summary>The row shows one line of each text: a longer one opens below it, to be read and copied.</summary>
    public virtual bool CanCompare => CurrentLine != CurrentText || NewLine != NewText || NewLine.Length > 60;
    public virtual string CompareText => HasCurrent ? "Comparar os textos" : "Ver o texto inteiro";
    [ObservableProperty] private bool _isExpanded; // kept while the list recycles its rows

    public abstract string AccessibleName { get; }
    protected string MarkText => CanSelect ? IsSelected ? " Marcada." : " Desmarcada." : "";
    public override string ToString() => AccessibleName;

    internal static string OneLine(string text, int max)
    {
        var line = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= max ? line : line[..(char.IsHighSurrogate(line[max - 2]) ? max - 2 : max - 1)] + "…";
    }
}
