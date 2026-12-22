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

    /// <summary>The write left every measure without a value: before it, none of them had one.</summary>
    private bool RemovedAll => Batch.Changes.All(c => c.After.Length == 0);

    public string Title
    {
        get
        {
            var n = TableItem.Plural(Batch.Changes.Count, "medida", "medidas");
            return (Batch.Changes.Count, Batch.Kind, _isFormat) switch
            {
                (0, WriteKind.Write, true) => "Nenhum formato foi gravado",
                (0, WriteKind.Write, false) => "Nenhuma descrição foi gravada",
                (0, _, true) => "Nenhum formato foi restaurado",
                (0, _, false) => "Nenhuma descrição foi restaurada",
                (_, WriteKind.Undo, true) => RemovedAll ? $"Formato removido de {n}" : $"Formato desfeito em {n}",
                (_, WriteKind.Undo, false) => $"Descrição desfeita em {n}",
                (_, WriteKind.Restore, true) => $"Formato restaurado do backup em {n}",
                (_, WriteKind.Restore, false) => $"Descrição restaurada do backup em {n}",
                (_, _, true) => Batch.Changes.All(c => c.Before.Length > 0) ? $"Formato trocado em {n}" : $"Formato gravado em {n}",
                (_, _, false) => Batch.Changes.All(c => c.Before.Length > 0) ? $"Descrição trocada em {n}" : $"Descrição gravada em {n}",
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
        var what = _isFormat ? "o formato" : "a descrição";
        if (Count(SkipReason.DynamicFormat) is > 0 and var d)
            yield return TableItem.Plural(d, "medida foi pulada porque agora usa formato dinâmico.", "medidas foram puladas porque agora usam formato dinâmico.");
        if (Count(SkipReason.ChangedSinceRead) is > 0 and var c)
            yield return TableItem.Plural(c, $"medida foi pulada porque {what} dela mudou no Power BI desde a leitura.", $"medidas foram puladas porque {what} delas mudou no Power BI desde a leitura.");
        if (Count(SkipReason.NotFound) is > 0 and var n)
            yield return TableItem.Plural(n, "medida foi pulada porque não existe mais com esse nome e tabela.", "medidas foram puladas porque não existem mais com esse nome e tabela.");
    }
}
