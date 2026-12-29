using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.App.ViewModels;

/// <summary>One deleted column of a backup: it can come back when its place is free.</summary>
public sealed class RemovedColumnRow : ValueRow
{
    public RemovedColumnRow(RemovedColumn column, ModelSnapshot model, Action changed, bool isTrusted = true) : base(true, changed)
    {
        Column = column;
        var table = model.FindTable(column.Table);
        var there = table?.Columns.FirstOrDefault(c => string.Equals(c.Name, column.Name, StringComparison.OrdinalIgnoreCase));
        IsThere = there?.Expression is { } now && now.Trim() == column.Expression.Trim();
        StateText = table is null ? "A tabela não existe mais neste modelo."
            : there is not null ? "Já existe uma coluna com esse nome. Ela não é substituída."
            : table.Measures.Any(m => string.Equals(m.Name, column.Name, StringComparison.OrdinalIgnoreCase)) ? "Já existe uma medida com esse nome nesta tabela. Ela não é substituída."
            : !isTrusted ? "Este backup foi alterado ou é de outro computador: a ferramenta não recria colunas dele. A fórmula está aqui se você quiser criar a coluna no Power BI."
            : null;
        CanSelect = StateText is null;
        StateText ??= "Volta com as mesmas propriedades, sem valores até você atualizar os dados no Power BI.";
        if (!CanSelect) IsSelected = false;
    }

    public RemovedColumn Column { get; }

    /// <summary>The model has the same column: nothing to do.</summary>
    public bool IsThere { get; }

    public override bool CanSelect { get; }
    public override string Reference => Column.Reference;
    public override string Caption => "Coluna calculada excluída";
    public override bool HasCurrent => false;
    public override string CurrentText => "";
    public override string NewText => Column.Expression.Trim();
    public override bool IsCurrentEmpty => true;
    public override bool IsNewEmpty => false;
    public override string NewLabel => "Expressão";
    public override string SelectName => $"Recriar {Reference}";
    public override bool IsWarning => false;
    public override string? StateText { get; }
    public override string AccessibleName => $"{Reference}, coluna calculada excluída, DAX {NewLine}. {StateText}" + MarkText;
}
