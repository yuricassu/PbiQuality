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
    public string? Expression => Column.Expression?.Trim();
    public bool IsCalculated => Column.Kind == ColumnKind.Calculated;
    public bool IsFromQuery => Column.Kind == ColumnKind.Data;

    /// <summary>The user can take it out of the query, and the tool cannot.</summary>
    public bool IsByHand => candidate.Status == RemovalStatus.ByHand;

    /// <summary>The page says what happens to each kind in the title of its part of the list.</summary>
    public string Group => IsFromQuery ? "Do Power Query: saem do modelo, e a consulta ganha uma etapa" : IsCalculated ? "Colunas calculadas: saem só do modelo" : "Outras";
    public ObjectSize Size { get; } = size;
    public ColumnToRemove Wanted => new(Table, Name, Column.Expression ?? "") { SourceColumn = Column.SourceColumn };

    /// <summary>The groups, and in each one what can be marked first.</summary>
    public int Rank => (IsCalculated ? 0 : IsFromQuery ? 10 : 20) + candidate.Status switch { RemovalStatus.Candidate => 0, RemovalStatus.ByHand => 1, _ => 2 };
    public bool IsCandidate => candidate.Status == RemovalStatus.Candidate;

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
    public string StatusText => IsByHand ? "Só dá para tirar no Power Query" : !CanSelect ? "Não pode ser excluída" : IsFree ? "Nenhum uso encontrado" : IsFromQuery ? "Sem uso nos relatórios" : "Calculada, sem uso nos relatórios";

    public SymbolRegular Icon => !CanSelect && !IsByHand ? SymbolRegular.Prohibited20 : IsFree ? SymbolRegular.CheckmarkCircle20 : IsFromQuery ? SymbolRegular.DatabaseArrowDown20 : SymbolRegular.Calculator20;

    public string? Reason => candidate.Reason ?? (Check is { IsFree: false } check ? string.Join(" ", check.Blocks) : null);

    /// <summary>What deleting does besides the model; null when it is only the model.</summary>
    public string? Note => IsFromQuery && CanSelect ? $"Ao excluir, a consulta {Table} ganha no fim uma etapa que tira a coluna{(Column.SourceColumn is { } source && source != Name ? $", que lá se chama {source}" : "")}. O resto da consulta não muda." : null;

    /// <summary>What is blocked says why in the list itself.</summary>
    public string LineText => !CanSelect && Reason is { } why ? $"{StatusText}: {char.ToLowerInvariant(why[0])}{why[1..]}" : StatusText;

    public string SelectName => $"Marcar {Reference} para excluir";
    public string AccessibleName => $"{Reference}{(Size.IsMeasured ? $", {Size.Text}" : "")}, {(!IsFromQuery ? "" : CanSelect ? "do Power Query, a consulta muda ao excluir, " : "do Power Query, ")}{StatusText.ToLowerInvariant()}{(Reason is { } r ? $": {r}" : "")}{(CanSelect ? IsSelected ? ", marcada" : ", desmarcada" : "")}";
    public override string ToString() => AccessibleName;

    public bool Matches(string term) => Name.ContainsText(term) || Table.ContainsText(term);
}
