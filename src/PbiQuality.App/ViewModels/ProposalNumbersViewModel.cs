using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>A column that the numbers may be split by; without one, only the total.</summary>
public sealed record SplitColumn(string? Table, string? Name)
{
    public static SplitColumn None { get; } = new(null, null);
    public string Text => Name is null ? "Só o total" : $"{Table}[{Name}]";
    public override string ToString() => Text;
}

/// <summary>One value before and after, in words: "Mudou" and "Igual" never only in color. Without the value of before, neither of them: it is not known.</summary>
public sealed class ComparedLine(ComparedValue value, bool isNewMeasure)
{
    public const string Blank = "(vazio)";

    public string Label { get; } = value.Label.Length == 0 ? Blank : value.Label;
    public bool HasBefore => !isNewMeasure;
    public string Before { get; } = string.IsNullOrEmpty(value.Before) ? Blank : value.Before;
    public string After { get; } = value.After.Length == 0 ? Blank : value.After;
    public bool IsSame => value.IsSame;
    public bool IsCompared => isNewMeasure || value.IsCompared;

    /// <summary>Two different numbers that the format shows alike.</summary>
    public bool LooksSame => HasBefore && IsCompared && !value.IsSame && Before == After;

    public string StateText => isNewMeasure ? "" : !IsCompared ? "Não comparado" : value.IsSame ? "Igual" : "Mudou";
    public SymbolRegular Icon => !IsCompared ? SymbolRegular.Info20 : value.IsSame ? SymbolRegular.Checkmark20 : SymbolRegular.ArrowSwap20;

    public string AccessibleName => isNewMeasure ? $"{Label}: {After}" : $"{Label}: antes {Before}, depois {After}, {StateText.ToLowerInvariant()}";
    public override string ToString() => AccessibleName;
}

/// <summary>
/// The numbers of the measure with the DAX it has and with the one proposed, asked of Power BI for the person only. The total comes by itself, unless the
/// model asks another database; the parts, by a column that the person chooses. Use from the UI thread.
/// </summary>
/// <param name="compare">The proposal, the table and the column, or null for the total only.</param>
public sealed partial class ProposalNumbersViewModel(
    Func<Proposal, string?, string?, CancellationToken, Task<MeasureComparison>> compare, Func<TimeSpan, CancellationToken, Task> wait) : ObservableObject
{
    /// <summary>Going down the list with the arrows does not start a calculation for each one.</summary>
    private static readonly TimeSpan BeforeStarting = TimeSpan.FromMilliseconds(300);

    private Proposal? _proposal;
    private CancellationTokenSource? _running;
    private bool _isWanted;
    private IReadOnlyList<ColumnSnapshot> _columns = [];

    /// <summary>The end of a calculation, for a screen reader.</summary>
    public event Action<string>? Told;

    [ObservableProperty] private IReadOnlyList<SplitColumn> _splits = [SplitColumn.None];
    [ObservableProperty] private SplitColumn _split = SplitColumn.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNumbers), nameof(IsCompared), nameof(HasBefore), nameof(IsNewMeasure), nameof(ProblemTitle))]
    private ComparedLine? _total;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    private IReadOnlyList<ComparedLine> _rows = [];

    [ObservableProperty] private string? _rowsTitle;
    [ObservableProperty] private string? _rowsText;

    /// <summary>Some of what is on the screen changed and looks the same.</summary>
    [ObservableProperty] private string? _looksSameText;

    /// <summary>Why there are no numbers, or no parts.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProblemTitle))]
    private string? _problem;

    /// <summary>The total may be there without the parts; and after a cancel, nothing needs to be said of what is there.</summary>
    public string? ProblemTitle => Problem is null or Stopped ? null : HasNumbers ? "A quebra não foi calculada." : "Os números não foram calculados.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText), nameof(ButtonName), nameof(ButtonHelp))]
    private bool _isCalculating;

    /// <summary>The model asks the database it came from at each calculation: only with a click.</summary>
    [ObservableProperty] private bool _asksTheSource = true;

    /// <summary>A text changes no number.</summary>
    public bool IsOffered => _proposal is { Change.ChangesNumbers: true, Status: ProposalStatus.Waiting };
    public bool HasNumbers => Total is not null;

    /// <summary>The person sees whether the numbers change; for a new measure, its value.</summary>
    public bool IsCompared => Total?.IsCompared == true;
    public string Title => IsNewMeasure ? "Valor desta medida" : "Números antes e depois";
    public bool IsNewMeasure => _proposal?.Change is ProposedChange.Measure;
    public bool HasBefore => Total?.HasBefore == true;
    public bool HasRows => Rows.Count > 0;

    public void SetModel(ModelSnapshot model)
    {
        // Of any table, and not only of the one of the measure: a relationship is enough for the calculation to reach it.
        AsksTheSource = model.Tables.Any(t => t.StorageMode is "DirectQuery" or "DirectLake");
        _columns = [.. model.Tables.Where(t => !t.IsHidden && t.Kind is not (TableKind.AutoDate or TableKind.CalculationGroup or TableKind.FieldParameter))
            .SelectMany(t => t.Columns).Where(c => !c.IsHidden && c.DataType != "Binary")
            .OrderBy(c => c.Table, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];
        var chosen = Split;
        Splits = [SplitColumn.None, .. _columns.Select(c => new SplitColumn(c.Table, c.Name))];
        Split = Splits.Contains(chosen) ? chosen : SplitColumn.None;
    }

    /// <summary>Another proposal, or the same one after the model was read again.</summary>
    public void Open(Proposal? proposal)
    {
        Stop();
        _isWanted = false;
        if (proposal?.Id != _proposal?.Id) Split = SplitColumn.None;
        _proposal = proposal;
        Clear();
        Problem = null;
        OnPropertyChanged(nameof(IsOffered));
        OnPropertyChanged(nameof(IsNewMeasure));
        OnPropertyChanged(nameof(Title));
        ToggleCommand.NotifyCanExecuteChanged();
        if (IsOffered && !AsksTheSource) Start(BeforeStarting);
    }

    /// <summary>
    /// Nothing is asked of Power BI while the page is writing, since it answers one question at a time, nor while nobody is looking. What was running, or
    /// would start by itself, starts when this ends.
    /// </summary>
    public bool IsHeld
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            ToggleCommand.NotifyCanExecuteChanged();
            if (value)
            {
                _isWanted = IsCalculating;
                Stop();
                return;
            }
            if (!_isWanted || !IsOffered) return;
            _isWanted = false;
            if (AsksTheSource) Problem = Stopped; // only with another click
            else Start(BeforeStarting);
        }
    }

    private void Start(TimeSpan before)
    {
        if (IsHeld) _isWanted = true;
        else _ = RunAsync(before);
    }

    /// <summary>What is running ends, and what is on the screen stays.</summary>
    private void Stop()
    {
        var old = _running;
        _running = null; // first: what ends with the cancel must not be taken for an answer
        _ = old?.CancelAsync(); // it tells Power BI, and the window does not wait for that
        IsCalculating = false;
    }

    private const string Stopped = "Cálculo cancelado.";

    private bool CanToggle => IsOffered && !IsHeld;

    /// <summary>One button for both, so that the keyboard stays on it.</summary>
    public string ButtonText => IsCalculating ? "Cancelar" : "Calcular";
    public string ButtonName => IsCalculating ? "Cancelar o cálculo" : "Calcular os números";
    public string? ButtonHelp => IsCalculating ? null : "Calcula antes e depois, sem gravar";

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private void Toggle()
    {
        if (IsCalculating) Cancel();
        else Start(TimeSpan.Zero);
    }

    /// <summary>The one that is always in sight: a click that comes after the end never starts another.</summary>
    [RelayCommand]
    private void Cancel()
    {
        if (!IsCalculating) return;
        Stop();
        Problem = Stopped;
        Told?.Invoke(Stopped);
    }

    private void Clear() => (Total, Rows, RowsTitle, RowsText, LooksSameText) = (null, [], null, null, null);

    private async Task RunAsync(TimeSpan before)
    {
        var (proposal, split) = (_proposal!, Split);
        var running = new CancellationTokenSource(); // not disposed: it has no timer, and the cancel may still be telling Power BI
        _running = running;
        (IsCalculating, Problem) = (true, null);
        MeasureComparison? found = null;
        string? problem = null;
        try
        {
            if (before > TimeSpan.Zero) await wait(before, running.Token);
            found = await compare(proposal, split.Table, split.Name, running.Token);
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested) { return; }
        catch (Exception ex) { problem = $"Erro inesperado: {ex.Message}"; } // for the person only: none of this goes to Claude

        if (_running != running) return; // another one took its place
        _running = null;
        IsCalculating = false;
        Clear();
        if (found is not null) Show(found, split);
        Problem = problem ?? found!.NotCalculated ?? (Total is null ? "O Power BI não devolveu um valor." : null);
        Told?.Invoke(string.Join(" ", new[] { Total is null ? null : $"{Total.AccessibleName}.", RowsText, Problem is null ? null : $"{ProblemTitle} {Problem}" }.Where(t => t is not null)));
    }

    private void Show(MeasureComparison found, SplitColumn split)
    {
        var isNew = IsNewMeasure;
        Total = found.Total is { } total ? new(total with { Label = "Total" }, isNew) : null;
        Rows = [.. found.Rows.Select(r => new ComparedLine(r, isNew))];
        if (Rows.Count > 0)
        {
            RowsTitle = $"Por {split.Text}";
            var changed = Rows.Count(r => !r.IsSame);
            var shown = TableItem.Plural(Rows.Count, "linha mostrada", "linhas mostradas"); // never as if it was of all of them
            RowsText = (isNew, found.HasMoreRows) switch
            {
                (false, var hasMore) when Rows.All(r => !r.IsCompared) => $"Sem comparação: os valores de antes não foram calculados.{(hasMore ? $" {shown}. Há mais, e o total considera todas." : "")}",
                (true, false) => "",
                (true, true) => $"{shown}. Há mais, e o total considera todas.",
                (false, false) => $"{(changed == 0 ? "Igual em" : $"{(changed == 1 ? "Mudou" : "Mudaram")} {changed} de")} {TableItem.Plural(Rows.Count, "linha", "linhas")}.",
                _ => $"{shown}, com preferência para as que mudam: {(changed == 0 ? "nenhuma mudou" : $"{changed} {(changed == 1 ? "mudou" : "mudaram")}")}. Há mais, e o total considera todas.",
            };
        }
        else if (split.Name is not null && Total is not null && found.NotCalculated is null) RowsText = $"Nenhum valor em {split.Text}.";
        if (Rows.Append(Total).Any(l => l?.LooksSame == true)) LooksSameText = "Onde está escrito \"Mudou\" e os dois parecem iguais, a diferença fica depois das casas mostradas.";
    }
}
