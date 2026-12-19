using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Core;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// The result of the last write of formats or of descriptions, with its own Desfazer: undoing one leaves the other alone.
/// </summary>
public sealed class WriteNotice(WriteBatch batch, MeasureProperty property, Func<bool> canUndo, Func<WriteNotice, Task> undo)
{
    private readonly bool _isFormat = property == MeasureProperty.FormatString;

    public WriteBatch Batch { get; } = batch;
    public MeasureProperty Property { get; } = property;

    public bool CanUndo => Batch is { IsUndo: false, Changes.Count: > 0 };
    public IAsyncRelayCommand UndoCommand => _undo ??= new AsyncRelayCommand(() => undo(this), () => CanUndo && canUndo());
    private AsyncRelayCommand? _undo;

    public override string ToString() => Title;

    public string UndoText => _isFormat ? "Desfazer formatos" : "Desfazer descrições";
    public InfoBarSeverity Severity => Batch is { Changes.Count: > 0, Skipped.Count: 0 } ? InfoBarSeverity.Success : InfoBarSeverity.Warning;

    public string Title
    {
        get
        {
            var n = TableItem.Plural(Batch.Changes.Count, "medida", "medidas");
            return (Batch.Changes.Count, Batch.IsUndo, _isFormat) switch
            {
                (0, true, true) => "Nenhum formato foi restaurado",
                (0, true, false) => "Nenhuma descrição foi restaurada",
                (0, false, true) => "Nenhum formato foi gravado",
                (0, false, false) => "Nenhuma descrição foi gravada",
                (_, true, true) => $"Formato removido de {n}",
                (_, true, false) => $"Descrição desfeita em {n}",
                (_, false, true) => $"Formato gravado em {n}",
                (_, false, false) => $"Descrição gravada em {n}",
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
                parts.Add(_isFormat ? (one ? "Ela voltou a ficar sem formato." : "Elas voltaram a ficar sem formato.")
                    : (one ? "Ela voltou a ficar como antes da gravação." : "Elas voltaram a ficar como antes da gravação."));
            parts.AddRange(Skipped());
            if (Batch is { IsUndo: false, Changes.Count: 0 }) parts.Add("Se havia uma gravação anterior, os valores originais dela continuam na pasta do backup.");
            return string.Join(" ", parts);
        }
    }

    private IEnumerable<string> Skipped()
    {
        int Count(SkipReason r) => Batch.Skipped.Count(s => s.Reason == r);
        var what = _isFormat ? "o formato" : "a descrição";
        if (Count(SkipReason.DynamicFormat) is > 0 and var d)
            yield return TableItem.Plural(d, "medida foi pulada porque agora usa formato dinâmico.", "medidas foram puladas porque agora usam formato dinâmico.");
        if (Count(SkipReason.ChangedSinceRead) is > 0 and var c)
            yield return TableItem.Plural(c, $"medida foi pulada porque {what} dela mudou no Power BI desde a leitura.", $"medidas foram puladas porque {what} delas mudou no Power BI desde a leitura.");
        if (Count(SkipReason.NotFound) is > 0 and var n)
            yield return TableItem.Plural(n, "medida foi pulada porque não existe mais com esse nome e tabela.", "medidas foram puladas porque não existem mais com esse nome e tabela.");
    }
}
