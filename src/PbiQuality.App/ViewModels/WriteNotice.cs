using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// The result of the last write of one property, with its own Desfazer: undoing it leaves the others alone.
/// </summary>
public sealed class WriteNotice(WriteBatch batch, ModelProperty property, Func<bool> canUndo, Func<WriteNotice, Task> undo)
{
    private readonly bool _isFormat = ChangeText.IsFormat(property);
    private readonly (string One, string Many) _noun = ChangeText.Noun(ModelChange.KindOf(property));
    private readonly string _name = ChangeText.NameInside(property);
    private readonly string _o = ChangeText.IsMasculine(property) ? "o" : "a"; // the ending of what agrees with the name

    public WriteBatch Batch { get; } = batch;
    public ModelProperty Property { get; } = property;

    public bool CanUndo => Batch is { IsUndo: false, Changes.Count: > 0 };
    public IAsyncRelayCommand UndoCommand => _undo ??= new AsyncRelayCommand(() => undo(this), () => CanUndo && canUndo());
    private AsyncRelayCommand? _undo;

    public override string ToString() => Title;

    public string UndoText => Property switch
    {
        ModelProperty.FormatString => "Desfazer formatos",
        ModelProperty.Description => "Desfazer descrições",
        ModelProperty.ColumnIsHidden => "Desfazer visibilidade",
        ModelProperty.ColumnSummarizeBy => "Desfazer resumo",
        ModelProperty.ColumnDescription => "Desfazer descrições das colunas",
        ModelProperty.TableDescription => "Desfazer descrições das tabelas",
        ModelProperty.MeasureDisplayFolder => "Desfazer pastas",
        ModelProperty.ColumnFormatString => "Desfazer formatos das colunas",
        _ => throw new InvalidOperationException($"{Property} has no notice."),
    };
    public InfoBarSeverity Severity => Batch is { Changes.Count: > 0, Skipped.Count: 0 } ? InfoBarSeverity.Success : InfoBarSeverity.Warning;

    /// <summary>The write left every object without a value: before it, none of them had one.</summary>
    private bool RemovedAll => Batch.Changes.All(c => c.After.Length == 0);

    public string Title
    {
        get
        {
            var n = TableItem.Plural(Batch.Changes.Count, _noun.One, _noun.Many);
            var name = ChangeText.Property(Property);
            var none = _o == "o" ? "Nenhum" : "Nenhuma";
            return (Batch.Changes.Count, Batch.Kind, Property) switch
            {
                (0, WriteKind.Write, ModelProperty.ColumnIsHidden) => "Nenhuma coluna foi ocultada",
                (0, WriteKind.Write, _) => $"{none} {_name} foi gravad{_o}",
                (0, _, _) => $"{none} {_name} foi restaurad{_o}",
                (_, WriteKind.Undo, _) when _isFormat && RemovedAll => $"Formato removido de {n}",
                (_, WriteKind.Undo, _) => $"{name} desfeit{_o} em {n}",
                (_, WriteKind.Restore, _) => $"{name} restaurad{_o} do backup em {n}",
                (var count, _, ModelProperty.ColumnIsHidden) => count == 1 ? "1 coluna ocultada" : $"{count} colunas ocultadas",
                (_, _, ModelProperty.ColumnSummarizeBy) => $"Não resumir gravado em {n}",
                (_, _, ModelProperty.MeasureDisplayFolder) when RemovedAll => $"{n} fora de pasta",
                _ => Batch.Changes.All(c => c.Before.Length > 0) ? $"{name} trocad{_o} em {n}" : $"{name} gravad{_o} em {n}",
            };
        }
    }

    public string Message
    {
        get
        {
            var parts = new List<string>();
            var one = Batch.Changes.Count == 1;
            // The footer already asks to save the file in Power BI Desktop.
            if (Batch is { IsUndo: true, Changes.Count: > 0 })
                parts.Add(_isFormat && RemovedAll ? (one ? "Ela voltou a ficar sem formato." : "Elas voltaram a ficar sem formato.")
                    : (one ? "Ela voltou ao valor de antes." : "Elas voltaram ao valor de antes."));
            parts.AddRange(Skipped());
            if (Batch is { Kind: WriteKind.Write, Changes.Count: 0 }) parts.Add("Se havia uma gravação anterior, os valores originais dela continuam na pasta do backup.");
            return string.Join(" ", parts);
        }
    }

    private IEnumerable<string> Skipped()
    {
        int Count(SkipReason r) => Batch.Skipped.Count(s => s.Reason == r);
        var what = $"{_o} {_name}";
        var (one, many) = _noun;
        if (Count(SkipReason.DynamicFormat) is > 0 and var d)
            yield return TableItem.Plural(d, "medida foi pulada porque agora usa formato dinâmico.", "medidas foram puladas porque agora usam formato dinâmico.");
        if (Count(SkipReason.ChangedSinceRead) is > 0 and var c)
            yield return TableItem.Plural(c, $"{one} foi pulada porque {what} dela mudou no Power BI desde a leitura.", $"{many} foram puladas porque {what} delas mudou no Power BI desde a leitura.");
        if (Count(SkipReason.NotFound) is > 0 and var n)
        {
            var and = Property == ModelProperty.TableDescription ? "" : " e tabela";
            yield return TableItem.Plural(n, $"{one} foi pulada porque não existe mais com esse nome{and}.", $"{many} foram puladas porque não existem mais com esse nome{and}.");
        }
        if (Count(SkipReason.Protected) is > 0 and var p)
            yield return TableItem.Plural(p, $"{one} foi pulada porque o próprio Power BI mantém a tabela.", $"{many} foram puladas porque o próprio Power BI mantém a tabela.");
    }
}
