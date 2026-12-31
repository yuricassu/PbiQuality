using PbiQuality.App.Services;
using PbiQuality.Tom;

namespace PbiQuality.App.ViewModels;

/// <summary>The one measure of a backup of a proposal of Claude, next to the one in the model: another DAX, or a measure that did not exist.</summary>
/// <param name="isTrusted">The backup has the seal of this tool; without it, it is only shown.</param>
public sealed class MeasureBackupRow(RestoreMeasure plan, bool isTrusted, Action changed) : ValueRow(isTrusted && plan is { CanRestore: true, State: RestoreState.AsWritten }, changed)
{
    public RestoreMeasure Plan { get; } = plan;

    /// <summary>Restoring takes the measure out of the model: it did not exist.</summary>
    public bool Deletes => Plan.Saved.Created is not null;

    public override bool CanSelect => isTrusted && Plan.CanRestore;
    public override string Reference => $"[{Plan.Current?.Name ?? Plan.Saved.Name}]";
    private string Table => Plan.Current?.Table ?? Plan.Saved.Table;
    private string What => Deletes ? "Medida criada" : Plan.Saved.Deleted is not null ? "Medida excluída" : "DAX";
    public override string Caption => $"Tabela {OneLine(Table, 200)} · {What}";

    public override bool HasCurrent => Plan.Current is not null;
    public override string CurrentText => Plan.Current is null ? "" : string.IsNullOrWhiteSpace(Plan.Current.Expression) ? "(sem DAX)" : Plan.Current.Expression;
    public override bool IsCurrentEmpty => string.IsNullOrWhiteSpace(Plan.Current?.Expression);
    public override string NewText => Plan.Saved.Edit?.Before ?? Plan.Saved.Deleted?.Expression ?? "(a medida não existia)";
    public override bool IsNewEmpty => Deletes;
    public override string NewLabel => "No backup";
    public override bool CanCompare => !Deletes || base.CanCompare;
    public override string CompareText => HasCurrent ? base.CompareText : "Ver o texto do backup";
    public override string SelectName => Deletes ? $"Excluir {Reference}" : $"Restaurar {Reference}";

    /// <summary>Restoring would discard newer work.</summary>
    public override bool IsWarning => CanSelect && Plan.State == RestoreState.Changed;

    public override string? StateText =>
        !isTrusted ? "Este backup foi alterado ou é de outro computador: a ferramenta não restaura nada dele." + (Deletes ? "" : " O DAX está aqui, se você quiser copiar.")
        : !Plan.CanRestore ? ModelWriteFlow.WhyNot(Plan)
        : Deletes ? "Ainda está como a ferramenta criou. Antes deste backup ela não existia: restaurar exclui a medida."
        : IsWarning ? "Mudou depois deste backup. Restaurar descarta essa mudança."
        : "Ainda está como a ferramenta gravou. Os números mudam junto com o DAX.";

    public override string AccessibleName => $"{Reference}, tabela {Table}, {(What == "DAX" ? What : char.ToLowerInvariant(What[0]) + What[1..])}, {(HasCurrent ? $"atual {CurrentLine}, " : "")}no backup {NewLine}. {StateText}" + MarkText;
}
