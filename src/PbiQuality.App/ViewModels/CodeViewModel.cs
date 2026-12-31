using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Versions;
using PbiQuality.App.Services;
using PbiQuality.Files;
using PbiQuality.Files.Versions;

namespace PbiQuality.App.ViewModels;

/// <summary>One file in the list of the code that changed.</summary>
public sealed class CodeFileItem(CodeChange change)
{
    public CodeChange Change { get; } = change;
    public string Title => Change.Title;
    public string Caption => Change.Caption;
    public string Group => Change.IsMinor ? "Sem efeito no relatório" : Change.Group switch
    {
        CodeGroup.Model => "Modelo e medidas",
        CodeGroup.Queries => "Consultas",
        CodeGroup.Pages => "Páginas e visuais",
        _ => "Outros arquivos",
    };

    public string KindText => Change.Kind switch { ChangeKind.New => "Novo", ChangeKind.Removed => "Removido", _ => "Alterado" };
    /// <summary>What most files are is not said on the screen, only to a screen reader.</summary>
    public string Detail => Change.Kind == ChangeKind.Changed ? Caption : $"{KindText} · {Caption}";
    public string AddedText => Change.Diff is { IsWhole: false, Added: > 0 } ? $"+{Change.Diff.Added:N0}" : "";
    public string RemovedText => Change.Diff is { IsWhole: false, Removed: > 0 } ? $"−{Change.Diff.Removed:N0}" : "";

    /// <summary>Two files may have the same title: the path tells them apart.</summary>
    public string ToolTip => Change.Path is { } path ? $"{Title}\n{path}" : Title;

    public bool Matches(string term) => Title.ContainsText(term) || Caption.ContainsText(term) || Change.Path?.ContainsText(term) == true;

    public string AccessibleName => $"{Title}, {Caption}, {KindText}{(Change.Reason is null && !Change.Diff.IsWhole ? $", {TableItem.Plural(Change.Diff.Added, "linha entrou", "linhas entraram")}, {TableItem.Plural(Change.Diff.Removed, "saiu", "saíram")}" : "")}";
    public override string ToString() => AccessibleName;
}

/// <summary>
/// The code of the two versions, side by side in one column. It only has what <see cref="ICodeReader"/> gives, with the passwords hidden, and nothing here
/// goes to a file, to the clipboard or to another program. Use from the UI thread.
/// </summary>
public sealed partial class CodeViewModel : ObservableObject
{
    private readonly Func<CancellationToken, Task<CodeComparison>> _read;
    private CancellationTokenSource? _work;
    private List<CodeFileItem> _all = [];
    private List<CodeRow> _starts = [];

    /// <param name="read">Never on the UI thread.</param>
    /// <param name="daxOnlyText">Why there is only the DAX; null when there are the files.</param>
    /// <param name="compareAgain">For a report that was saved meanwhile.</param>
    public CodeViewModel(Func<CancellationToken, Task<CodeComparison>> read, string? daxOnlyText = null, ICommand? compareAgain = null) => (_read, DaxOnlyText, CompareAgainCommand) = (read, daxOnlyText, compareAgain);

    public string? DaxOnlyText { get; }
    public ICommand? CompareAgainCommand { get; }

    // ---- Reading ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFiles), nameof(EmptyTitle), nameof(IsEmpty))]
    private bool _isLoading;

    /// <summary>Why there is no code (pt-BR, whole sentences).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFiles), nameof(EmptyTitle), nameof(IsEmpty))]
    private string? _problem;

    /// <summary>The report was saved: reading again would show other files than the ones in the summary.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTryAgain))]
    private bool _isOutdated;
    public bool CanTryAgain => !IsOutdated;

    public bool HasFiles => !IsLoading && Problem is null && _all.Count > 0;
    public string? EmptyTitle => IsLoading || Problem is not null || _all.Count > 0 ? null : DaxOnlyText is null ? "O código é igual nas duas versões" : "Nenhum DAX mudou";

    /// <summary>Never throws: a failure is shown.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task LoadAsync()
    {
        using var work = new CancellationTokenSource();
        _work = work;
        (IsLoading, Problem, IsOutdated) = (true, null, false);
        SpokenText = "Lendo os arquivos…";
        try
        {
            var read = await _read(work.Token);
            work.Token.ThrowIfCancellationRequested();
            Show(read);
        }
        catch (OperationCanceledException) { Problem = "Leitura do código cancelada."; }
        catch (FilesChangedException) { (Problem, IsOutdated) = ("O relatório foi salvo no Power BI depois desta comparação. Compare de novo para ver o código do mesmo momento que o resumo.", CompareAgainCommand is not null); }
        // The message of any other could have a part of the text.
        catch (Exception ex) { Problem = ex is VersionException ? ex.Message : "O código não pôde ser lido. O resumo continua valendo."; }
        finally 
        {
            (_work, IsLoading) = (null, false);
            SpokenText = Problem is null ? SummaryName ?? EmptyTitle : null; // a problem says itself
        }
    }

    /// <summary>Also when the comparison is closed.</summary>
    [RelayCommand]
    public void Cancel() => _work?.Cancel();

    private void Show(CodeComparison read)
    {
        _all = read.Changes.Select(c => new CodeFileItem(c)).OrderBy(f => f.Change.IsMinor).ThenBy(f => f.Change.Group).ToList();
        var shown = _all.Where(f => !f.Change.IsMinor).Select(f => f.Change.Diff).ToList();
        var (added, removed, most) = (shown.Sum(d => d.Added), shown.Sum(d => d.Removed), shown.Any(d => d.IsWhole) ? ", no máximo" : "");
        Summary = _all.Count == 0 ? null : shown.Count == 0 ? "Nenhuma mudança com efeito" : $"{(DaxOnlyText is null ? TableItem.Plural(shown.Count, "arquivo", "arquivos") : TableItem.Plural(shown.Count, "fórmula", "fórmulas"))}: +{added:N0} −{removed:N0}{most}";
        SummaryName = _all.Count == 0 ? null : shown.Count == 0 ? "Nenhuma mudança com efeito no relatório"
            : $"{(DaxOnlyText is null ? TableItem.Plural(shown.Count, "arquivo mudou", "arquivos mudaram") : TableItem.Plural(shown.Count, "fórmula mudou", "fórmulas mudaram"))}: {TableItem.Plural(added, "linha entrou", "linhas entraram")} e {TableItem.Plural(removed, "saiu", "saíram")}{most}";
        var minor = _all.Count - shown.Count;
        MinorText = minor == 0 ? null : $"Mostrar {minor} sem efeito";
        MinorHelp = minor == 0 ? null : $"{TableItem.Plural(minor, "arquivo em que só mudou", "arquivos em que só mudou")} o fim das linhas ou a página que estava aberta.";
        var leftOut = Math.Max(read.LeftOutBefore, read.LeftOutAfter);
        CountsText = read.Same + leftOut == 0 ? null : string.Join(" · ", new[] { read.Same > 0 ? TableItem.Plural(read.Same, "igual", "iguais") : null, leftOut > 0 ? $"{leftOut} fora da comparação" : null }.OfType<string>());
        CountsHelp = leftOut == 0 ? null
            : $"Ficaram de fora {TableItem.Plural(read.LeftOutBefore, "arquivo", "arquivos")} de Antes e {read.LeftOutAfter} de Depois, como consultas DAX salvas, scripts e visuais próprios: neles o PbiQuality não procura senhas.";
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(EmptyTitle));
        Apply();
    }

    // ---- The list of files ----

    [ObservableProperty] private string? _summary;
    [ObservableProperty] private string? _summaryName;
    [ObservableProperty] private string? _countsText;
    [ObservableProperty] private string? _countsHelp;
    [ObservableProperty] private string? _minorText;
    [ObservableProperty] private string? _minorHelp;

    [ObservableProperty] private bool _showsMinor;
    partial void OnShowsMinorChanged(bool value) => Apply();

    [ObservableProperty] private string _searchText = "";
    partial void OnSearchTextChanged(string value)
    {
        Apply();
        SpokenText = IsEmpty ? NoneText : null;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private IReadOnlyList<CodeFileItem> _files = [];
    public bool IsEmpty => HasFiles && Files.Count == 0;
    public string NoneText => SearchText.Trim().Length > 0 ? (DaxOnlyText is null ? "Nenhum arquivo encontrado com essa busca." : "Nenhuma fórmula encontrada com essa busca.")
        : "Só mudou o que não tem efeito no relatório. Para ver, marque a opção abaixo.";
    public string SearchHint => DaxOnlyText is null ? "Buscar arquivo" : "Buscar fórmula";
    public string ListName => DaxOnlyText is null ? "Arquivos que mudaram" : "Fórmulas que mudaram";

    /// <summary>Said by a screen reader, and not on the screen: what the eye sees change by itself.</summary>
    [ObservableProperty] private string? _spokenText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TooDifferentText))]
    private CodeFileItem? _selected;

    private void Apply()
    {
        var kept = Selected;
        var term = SearchText.Trim();
        Files = _all.Where(f => (ShowsMinor || !f.Change.IsMinor) && (term.Length == 0 || f.Matches(term))).ToList();
        OnPropertyChanged(nameof(NoneText));
        Selected = kept is not null && Files.Contains(kept) ? kept : Files.FirstOrDefault();
    }

    // ---- The lines of one file ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    private IReadOnlyList<CodeRow> _rows = [];
    public bool HasRows => Rows.Count > 0;

    /// <summary>Where the keyboard is, and where the next change is looked for from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    private CodeRow? _row;

    /// <summary>The row to bring into sight; true when the keyboard goes there too.</summary>
    public event Action<CodeRow, bool>? RowWanted;

    public string? TooDifferentText => Selected?.Change.Diff.IsWhole == true
        ? $"Mudou muita coisa: mais de {LineDiff.MaxDifferent:N0} linhas, somando as que saíram e as que entraram. Do primeiro ao último ponto diferente, tudo aparece como trocado, mesmo o que ficou igual." : null;

    public string? PositionText => _starts.Count == 0 ? null : $"Mudança {Math.Max(1, Current() + 1)} de {_starts.Count}";

    partial void OnSelectedChanged(CodeFileItem? value)
    {
        _starts = [];
        Rows = value is null or { Change.Reason: not null } ? [] : CodeRow.Of(value.Change, out _starts);
        Row = _starts.FirstOrDefault();
        OnPropertyChanged(nameof(PositionText));
        NextChangeCommand.NotifyCanExecuteChanged();
        PreviousChangeCommand.NotifyCanExecuteChanged();
        if (Row is { } row) RowWanted?.Invoke(row, false);
    }

    partial void OnRowChanged(CodeRow? value)
    {
        NextChangeCommand.NotifyCanExecuteChanged();
        PreviousChangeCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The change the row is in, or the last one above it; -1 before the first.</summary>
    private int Current()
    {
        if (Row is not { } row || !_at.TryGetValue(row, out var at)) return -1;
        var found = Array.BinarySearch(_startsAt, at);
        return found >= 0 ? found : ~found - 1;
    }

    /// <summary>Asked for many times at each key, and a file may have 100 thousand lines.</summary>
    private Dictionary<CodeRow, int> _at = [];
    private int[] _startsAt = [];
    partial void OnRowsChanged(IReadOnlyList<CodeRow> value)
    {
        _at = new Dictionary<CodeRow, int>(value.Count);
        for (var i = 0; i < value.Count; i++) _at.Add(value[i], i);
        _startsAt = _starts.Select(s => _at[s]).ToArray();
    }

    private CodeFileItem? Beside(int step)
    {
        for (var i = Files.TakeWhile(f => f != Selected).Count() + step; i >= 0 && i < Files.Count; i += step)
            if (Files[i].Change is { Reason: null, Diff.Changes.Count: > 0 }) return Files[i];
        return null;
    }

    private bool CanGoNext() => Current() + 1 < _starts.Count || Beside(1) is not null;
    private bool CanGoPrevious() => Current() > 0 || Beside(-1) is not null;

    /// <summary>In this file, or the first one of the next that has any.</summary>
    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextChange()
    {
        var next = Current() + 1;
        if (next < _starts.Count) Row = _starts[next];
        else if (Beside(1) is { } file)
        {
            Selected = file; // which goes to its first change
            SayFile();
        }
        else return;
        RowWanted?.Invoke(Row!, true);
    }

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void PreviousChange()
    {
        var current = Current();
        if (current > 0) Row = _starts[current - 1];
        else if (Beside(-1) is { } file)
        {
            Selected = file; // the changes are of this one from here on
            Row = _starts[^1];
            SayFile();
        }
        else return;
        RowWanted?.Invoke(Row!, true);
    }

    private void SayFile() => SpokenText = $"{Selected!.Title}, {PositionText?.ToLowerInvariant()}";

    /// <summary>Shows the equal lines in the place of the fold.</summary>
    [RelayCommand]
    private void Unfold(CodeRow? fold)
    {
        if (fold is not { IsFold: true } || Selected is null || !_at.TryGetValue(fold, out var at)) return;
        var lines = CodeRow.Unfold(Selected.Change, fold).ToList();
        Rows = [.. Rows.Take(at), .. lines, .. Rows.Skip(at + 1)];
        Row = lines[0];
        RowWanted?.Invoke(lines[0], true);
    }
}
