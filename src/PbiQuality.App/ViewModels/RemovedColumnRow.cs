using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>One deleted column of a backup: it can come back when its place is free.</summary>
public sealed class RemovedColumnRow : ValueRow
{
    public RemovedColumnRow(RemovedColumn column, ModelSnapshot model, Action changed, bool isTrusted = true, AddedStep? step = null, IReadOnlyList<RemovedColumn>? together = null) : base(true, changed)
    {
        Column = column;
        var table = model.FindTable(column.Table);
        var there = table?.Columns.FirstOrDefault(c => string.Equals(c.Name, column.Name, StringComparison.OrdinalIgnoreCase));
        IsThere = there is not null && (column.IsFromQuery ? there.SourceColumn == column.SourceColumn : there.Expression is { } now && now.Trim() == column.Expression.Trim());
        var query = column.IsFromQuery ? model.Queries?.FirstOrDefault(q => q.Kind == QueryKind.Table && q.Name == column.Table) : null;
        var hasStep = step is not null && query?.Steps.Any(s => s.Name == step.Name) == true;
        StateText = table is null ? "A tabela não existe mais neste modelo."
            : there is not null ? "Já existe uma coluna com esse nome. Ela não é substituída."
            : table.Measures.Any(m => string.Equals(m.Name, column.Name, StringComparison.OrdinalIgnoreCase)) ? "Já existe uma medida com esse nome nesta tabela. Ela não é substituída."
            : !isTrusted ? "Este backup foi alterado ou é de outro computador: a ferramenta não recria colunas dele." + (column.IsFromQuery ? "" : " A fórmula está aqui se você quiser criar a coluna no Power BI.")
            : hasStep && query!.ResultStep != step!.Name ? query.ResultStep?.StartsWith(AddedStep.BaseName, StringComparison.Ordinal) == true
                ? "Outra exclusão desta tabela veio depois. Restaure primeiro a mais nova."
                : $"Há outra etapa depois de \"{step.Name}\", e a ferramenta não mexe nela. No Power BI, em Transformar dados, tire a coluna dessa etapa da consulta {column.Table} e use Fechar e aplicar: ela volta sozinha."
            : null;
        CanSelect = StateText is null;
        StateText ??= (!column.IsFromQuery ? "" : hasStep || query is null ? $"A etapa sai do fim da consulta{(together is { Count: > 0 } ? $", e {ChangeText.Join(together.Take(5).Select(c => c.Reference).ToList())}{(together.Count > 5 ? $" e mais {together.Count - 5}" : "")} {(together.Count == 1 ? "volta" : "voltam")} junto" : "")}. " : "A etapa já não está na consulta, que fica como está. ")
            + "Volta com as mesmas propriedades, sem valores até você atualizar os dados no Power BI.";
        if (!CanSelect) IsSelected = false;
    }

    public RemovedColumn Column { get; }

    /// <summary>The model has the same column: nothing to do.</summary>
    public bool IsThere { get; }

    public override bool CanSelect { get; }
    public override string Reference => Column.Reference;
    public override string Caption => Column.IsFromQuery ? "Coluna do Power Query excluída" : "Coluna calculada excluída";
    public override bool HasCurrent => false;
    public override string CurrentText => "";
    public override string NewText => Column.IsFromQuery ? $"{Column.SourceColumn}, da consulta {Column.Table}" : Column.Expression.Trim();
    public override bool IsCurrentEmpty => true;
    public override bool IsNewEmpty => false;
    public override string NewLabel => Column.IsFromQuery ? "Origem" : "Expressão";
    public override string SelectName => $"Recriar {Reference}";
    public override bool IsWarning => false;
    public override string? StateText { get; }
    public override string AccessibleName => $"{Reference}, {char.ToLowerInvariant(Caption[0])}{Caption[1..]}, {(Column.IsFromQuery ? "origem" : "DAX")} {NewLine}. {StateText}" + MarkText;
}
