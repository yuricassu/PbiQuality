using CommunityToolkit.Mvvm.ComponentModel;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>One unused column in "Excluir colunas": marked or not, and what the check said about it.</summary>
public sealed partial class ColumnRow(RemovalCandidate candidate, ObjectSize size, Action changed) : ObservableObject
{
    public ColumnSnapshot Column => candidate.Column;
    public string Name => Column.Name;
    public string Table => Column.Table;
    public string Reference => $"{Table}[{Name}]";
    public string? Expression => candidate.Status == RemovalStatus.FromQuery ? null : Column.Expression?.Trim();
    public bool IsCalculated => Column.Kind == ColumnKind.Calculated;
    public bool IsFromQuery => candidate.Status == RemovalStatus.FromQuery;
    public ObjectSize Size { get; } = size;
    public ColumnToRemove Wanted => new(Table, Name, Column.Expression ?? "");

    /// <summary>What the page is about first, then what is blocked, then what has to leave a query.</summary>
    public int Rank => candidate.Status switch { RemovalStatus.Candidate => 0, RemovalStatus.Blocked => 1, _ => 2 };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private bool _isSelected;
    partial void OnIsSelectedChanged(bool value) => changed();

    /// <summary>What the open model and the reports said; null before the check.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect), nameof(IsFree), nameof(StatusText), nameof(Reason), nameof(LineText), nameof(Icon), nameof(AccessibleName))]
    private ColumnCheck? _check;

    public bool IsFree => Check?.IsFree == true;
    public bool CanSelect => candidate.Status == RemovalStatus.Candidate && Check is not { IsFree: false };

    /// <summary>With an icon beside it: never only a colour. Never "safe": only what was found.</summary>
    public string StatusText => IsFromQuery ? "Sai pelo Power Query" : !CanSelect ? "Não pode ser excluída" : IsFree ? "Nenhum uso encontrado" : "Calculada, sem uso nos relatórios";

    public SymbolRegular Icon => IsFromQuery ? SymbolRegular.DatabaseArrowDown20 : !CanSelect ? SymbolRegular.Prohibited20 : IsFree ? SymbolRegular.CheckmarkCircle20 : SymbolRegular.Calculator20;

    public string? Reason => candidate.Reason ?? (Check is { IsFree: false } check ? string.Join(" ", check.Blocks) : null);

    /// <summary>What is blocked says why in the list itself.</summary>
    public string LineText => !CanSelect && !IsFromQuery && Reason is { } why ? $"{StatusText}: {char.ToLowerInvariant(why[0])}{why[1..]}" : StatusText;

    public string SelectName => $"Marcar {Reference} para excluir";
    public string AccessibleName => $"{Reference}{(Size.IsMeasured ? $", {Size.Text}" : "")}, {StatusText.ToLowerInvariant()}{(Reason is { } r ? $": {r}" : "")}{(CanSelect ? IsSelected ? ", marcada" : ", desmarcada" : "")}";
    public override string ToString() => AccessibleName;

    public bool Matches(string term) => Name.ContainsText(term) || Table.ContainsText(term);
}
