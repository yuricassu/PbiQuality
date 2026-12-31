using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.Analysis.Usage;
using PbiQuality.App.Services;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.App.ViewModels;

public enum ReportReadState
{
    Reading,
    Read,
    /// <summary>The file is not there any more.</summary>
    Missing,
    Unreadable,
}

/// <summary>One report of the list.</summary>
/// <param name="path">What is read: the file, or the ".Report" folder of a project.</param>
/// <param name="isOwn">The report of the Power BI file that is open.</param>
public sealed partial class ReportItem(string path, bool isOwn) : ObservableObject
{
    public string Path => path;
    public bool IsOwn => isOwn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoveName), nameof(RetryName), nameof(FindName))]
    private string _name = ReportNames.Of(path);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Detail), nameof(HasProblem), nameof(IsMissing), nameof(IsUnreadable), nameof(IsReading))]
    private ReportReadState _state = ReportReadState.Reading;

    public bool IsReading => State == ReportReadState.Reading;
    public bool IsMissing => State == ReportReadState.Missing;
    public bool IsUnreadable => State == ReportReadState.Unreadable;
    public bool HasProblem => State is ReportReadState.Missing or ReportReadState.Unreadable;

    /// <summary>What was read; null while reading and when it could not be.</summary>
    public ReportUsage? Report { get; private set; }

    public string? Problem { get; private set; }

    /// <summary>"Arquivo aberto · salvo em 15/12/2026 21:40 · 2 páginas, 9 visuais", or why it could not be read.</summary>
    public string Detail => State switch
    {
        ReportReadState.Reading => "Lendo…",
        ReportReadState.Read when Report is { } r => string.Join(" · ", new[]
        {
            IsOwn ? "arquivo aberto" : null,
            r.Format is ReportFormat.PbipPbir or ReportFormat.PbipLegacy ? "projeto PBIP" : null,
            r.SavedAt == default ? null : $"salvo em {r.SavedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}",
            $"{TableItem.Plural(r.PageCount, "página", "páginas")}, {TableItem.Plural(r.VisualCount, "visual", "visuais")}",
        }.OfType<string>()),
        ReportReadState.Missing => $"Não encontrado: {Problem}",
        _ => $"Não pôde ser lido: {Problem}",
    };

    // What a screen reader says: out of the row, "Remover" alone tells nothing.
    public string RemoveName => $"Remover {Name} da lista";
    public string RetryName => $"Tentar ler {Name} de novo";
    public string FindName => $"Procurar {Name} em outro lugar";
    public override string ToString() => $"{Name}, {Detail}";

    internal Task Reading { get; set; } = Task.CompletedTask;
    internal CancellationTokenSource Cancellation { get; private set; } = new();

    internal void Start()
    {
        Cancellation.Cancel(); // an earlier read of the same report does not count any more
        Cancellation = new();
        (Report, Problem) = (null, null);
        State = ReportReadState.Reading;
    }

    internal void Done(ReportUsage report)
    {
        Report = report;
        State = ReportReadState.Read;
    }

    internal void Failed(ReportReadState state, string problem)
    {
        Problem = problem;
        State = state;
    }
}

/// <summary>What was asked for in the list, for the page to put the focus back.</summary>
public enum ReportListChange { Added, Removed, ReadAgain, Shown }

/// <summary>The reports whose visuals count as use: the one of the open file and the ones the user added. The newest request wins.</summary>
public sealed partial class ReportsViewModel : ObservableObject
{
    private const int ReadsAtOnce = 2; // each may be a file of hundreds of MB

    private readonly IReportService _reports;
    private readonly IUserFiles _files;
    private readonly ReportList _list;
    private readonly SemaphoreSlim _gate = new(ReadsAtOnce);
    private ReportTarget? _own;
    private (ReportItem Item, int Index)? _removed;
    private int _version;

    public ReportsViewModel(IReportService reports, IUserFiles files, ReportList list) => (_reports, _files, _list) = (reports, files, list);

    public ObservableCollection<ReportItem> Items { get; } = [];

    [ObservableProperty] private bool _isExpanded;

    /// <summary>What the last request did; said once by screen readers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUndoRemove))]
    private string? _message;

    /// <summary>The message is about a report taken out of the list, which can come back.</summary>
    public bool CanUndoRemove => _removed is not null && Message is not null;

    /// <summary>Raised when every report of the list was read or failed, with what to say about it once the page is updated. One subscriber: the page.</summary>
    public event Func<ReportsResult, Task>? Changed;

    /// <summary>The list changed and the button used may be gone. The index is of the row that was used.</summary>
    public event Action<ReportListChange, int>? FocusRequested;

    public ReportChoices Choices => _list.Choices;

    /// <summary>
    /// The files may have been saved since they were read: every report of the list again, before something is deleted because nothing uses it. Of the
    /// list, and not of the last analysis, which does not have one that is still being read.
    /// </summary>
    /// <returns>Null when there is no list.</returns>
    public async Task<UsageAnalysis?> ReadAgainAsync(ModelSnapshot model)
    {
        var (read, failed) = (new Dictionary<string, ReportUsage>(), new Dictionary<string, ReportFailure>());
        while (true)
        {
            // The list is free meanwhile: a report that comes counts too, and one that leaves does not.
            while (Items.FirstOrDefault(i => !read.ContainsKey(i.Path) && !failed.ContainsKey(i.Path))?.Path is { } path)
            {
                try { read[path] = await _reports.ReadAsync(path); }
                catch (Exception ex) { failed[path] = new(path, ex.Message); }
            }
            var paths = Items.Select(i => i.Path).ToList();
            if (paths.Count == 0) return null;
            List<ReportUsage> usages = [.. paths.Where(read.ContainsKey).Select(p => read[p])];
            List<ReportFailure> failures = [.. paths.Where(failed.ContainsKey).Select(p => failed[p])];
            var usage = await Task.Run(() => UsageAnalyzer.Analyze(model, usages, failures));
            if (Items.Select(i => i.Path).SequenceEqual(paths)) return usage;
        }
    }

    public bool HasItems => Items.Count > 0;
    public bool IsReading => Items.Any(i => i.IsReading);
    public bool HasProblems => FailedCount > 0;
    public int FailedCount => Items.Count(i => i.HasProblem);

    /// <summary>The user emptied the list; otherwise, an empty one means the report was not found.</summary>
    public bool IsEmptied => Items.Count == 0 && _own is not null;

    public string Header
    {
        get
        {
            var read = Items.Count(i => i.State == ReportReadState.Read);
            return IsReading ? $"Lendo os relatórios ({read} de {Items.Count})"
                : read == Items.Count ? $"Relatórios lidos ({read})"
                : $"Relatórios lidos ({read} de {Items.Count})";
        }
    }

    /// <summary>Always on screen, even with the list closed: what counts as use must be in sight.</summary>
    public string Names => string.Join(", ", Items.Select(i => i.HasProblem ? $"{i.Name} (não lido)" : i.Name));

    public string AccessibleHeader => $"{Header}: {Names}";

    /// <summary>Why the list may not be there next time, or null.</summary>
    public string? KeptText => _list.Warning ?? (_list.IsKept || Items.All(i => i.IsOwn) ? null
        : "O caminho deste arquivo não é conhecido: a lista vale só enquanto o PbiQuality estiver aberto.");

    /// <summary>Starts over: the report of the open file, unless it was removed, and the ones added before.</summary>
    /// <param name="own">Null when it is not known.</param>
    /// <returns>True when this request is the one on the page.</returns>
    public async Task<bool> LoadAsync(string? own)
    {
        var version = Begin();
        foreach (var item in Items) item.Cancellation.Cancel();
        Items.Clear();
        await _list.LoadAsync();
        var target = own is null ? null : await ResolveAsync(own, null);
        var added = new List<ReportTarget>();
        foreach (var path in _list.Choices.Added) added.Add(await ResolveAsync(path, own));
        if (version != _version) return false;

        _own = target;
        if (target is not null && !_list.Choices.OwnRemoved) Items.Add(new ReportItem(target.Path, isOwn: true));
        foreach (var report in added)
        {
            if (Find(report.Path) is not null || SamePath(report.Path, target?.Path)) continue;
            Items.Add(new ReportItem(report.Path, isOwn: false));
        }
        var refused = added.Where(a => a.Problem is not null).ToDictionary(a => a.Path, a => a.Problem!, StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
        {
            if (refused.TryGetValue(item.Path, out var problem)) item.Failed(ReportReadState.Unreadable, problem);
            else StartReading(item);
        }
        return await FinishAsync(version, null);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AddAsync()
    {
        if (_files.PickReport() is not { } picked) return;
        var report = await ResolveAsync(picked, _own?.Path);
        if (Refuses(report, except: null)) return;

        var version = Begin();
        var isOwn = SamePath(report.Path, _own?.Path);
        var item = new ReportItem(report.Path, isOwn);
        Items.Insert(isOwn ? 0 : Items.Count, item);
        StartReading(item);
        Refresh();
        FocusRequested?.Invoke(ReportListChange.Added, Items.IndexOf(item));
        await _list.ChangeAsync(c => isOwn ? c with { OwnRemoved = false } : c.With(report.Path));
        await FinishAsync(version, () => item.HasProblem ? $"{item.Name} foi para a lista, mas não pôde ser lido." : $"{item.Name} adicionado.");
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RemoveAsync(ReportItem? item)
    {
        var index = item is null ? -1 : Items.IndexOf(item);
        if (index < 0) return;
        var version = Begin();
        var name = item!.Name;
        item.Cancellation.Cancel();
        Items.RemoveAt(index);
        Refresh();
        if (HasItems) FocusRequested?.Invoke(ReportListChange.Removed, index);
        await _list.ChangeAsync(c => item.IsOwn ? c with { OwnRemoved = true } : c.Without(item.Path));
        if (version == _version) _removed = (item, index);
        await FinishAsync(version, () => $"{name} removido da lista. O arquivo não foi alterado.");
        if (!HasItems) FocusRequested?.Invoke(ReportListChange.Removed, index); // now the page shows the button to choose a file
    }

    /// <summary>The report just removed goes back to its place.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task UndoRemoveAsync()
    {
        if (_removed is not { } removed || Find(removed.Item.Path) is not null) return;
        var version = Begin();
        var item = new ReportItem(removed.Item.Path, removed.Item.IsOwn);
        Items.Insert(Math.Min(removed.Index, Items.Count), item);
        StartReading(item);
        Refresh();
        FocusRequested?.Invoke(ReportListChange.Added, Items.IndexOf(item));
        await _list.ChangeAsync(c => item.IsOwn ? c with { OwnRemoved = false } : c.With(item.Path));
        await FinishAsync(version, () => $"{item.Name} voltou para a lista.");
    }

    /// <summary>From the warning: the list open, on the first report with a problem.</summary>
    [RelayCommand]
    private void ShowProblems()
    {
        IsExpanded = true;
        if (Items.FirstOrDefault(i => i.HasProblem) is { } item) FocusRequested?.Invoke(ReportListChange.Shown, Items.IndexOf(item));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RetryAsync(ReportItem? item)
    {
        if (item is null || !Items.Contains(item) || item.IsReading) return;
        var version = Begin();
        var target = await ResolveAsync(item.Path, item.IsOwn ? null : _own?.Path);
        if (!Items.Contains(item)) return;
        if (target.Problem is { } problem) item.Failed(ReportReadState.Unreadable, problem);
        else StartReading(item);
        Refresh();
        FocusRequested?.Invoke(ReportListChange.ReadAgain, Items.IndexOf(item));
        await FinishAsync(version, () => item.HasProblem ? $"{item.Name} ainda não pôde ser lido." : $"{item.Name} lido.");
    }

    /// <summary>The file was moved: the one picked takes its place.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FindAsync(ReportItem? item)
    {
        if (item is null || !Items.Contains(item) || _files.PickReport() is not { } picked) return;
        var report = await ResolveAsync(picked, _own?.Path);
        if (SamePath(report.Path, item.Path))
        {
            await RetryAsync(item);
            return;
        }
        if (Refuses(report, item) || Items.IndexOf(item) is var index && index < 0) return;

        var version = Begin();
        var found = new ReportItem(report.Path, SamePath(report.Path, _own?.Path));
        item.Cancellation.Cancel();
        Items[index] = found;
        StartReading(found);
        Refresh();
        FocusRequested?.Invoke(ReportListChange.ReadAgain, index);
        await _list.ChangeAsync(c =>
        {
            c = item.IsOwn ? c with { OwnRemoved = true } : c.Without(item.Path);
            return found.IsOwn ? c with { OwnRemoved = false } : c.With(found.Path);
        });
        await FinishAsync(version, () => found.HasProblem ? $"{found.Name} não pôde ser lido." : $"{found.Name} lido.");
    }

    /// <summary>The page is gone: nothing more is read for it.</summary>
    public void Cancel()
    {
        Begin();
        foreach (var item in Items) item.Cancellation.Cancel();
    }

    /// <summary>A new request: the earlier ones, and what was said about them, do not count any more.</summary>
    private int Begin()
    {
        _removed = null;
        Message = null;
        return ++_version;
    }

    /// <summary>Says why a report cannot enter the list; it stays as it was.</summary>
    private bool Refuses(ReportTarget report, ReportItem? except)
    {
        var problem = report.Problem is not null ? $"{ReportNames.Of(report.Path)} não entrou na lista: {report.Problem}"
            : Find(report.Path) is { } same && same != except ? $"{same.Name} já está na lista."
            : null;
        if (problem is null) return false;
        Say(problem);
        return true;
    }

    /// <summary>The same answer twice is said twice.</summary>
    internal void Say(string? message)
    {
        Message = null;
        Message = message;
    }

    private void StartReading(ReportItem item)
    {
        item.Start();
        item.Reading = ReadAsync(item, item.Cancellation.Token);
    }

    private async Task ReadAsync(ReportItem item, CancellationToken cancellation)
    {
        try
        {
            ReportUsage report;
            await _gate.WaitAsync(cancellation);
            try { report = await _reports.ReadAsync(item.Path, cancellation); }
            finally { _gate.Release(); }
            if (report.Uses.Count == 0 && report.UnreadableParts > 0)
                throw new ReportFileException("nenhum visual pôde ser lido. O formato do arquivo pode ser novo para esta versão.");
            if (!cancellation.IsCancellationRequested) item.Done(report);
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            // Removed, or being read again: nobody waits for this one.
        }
        catch (Exception ex)
        {
            // Any failure here (file, format or a bug) must not take down the rest of the window.
            item.Failed(ex is ReportFileException { IsMissing: true } ? ReportReadState.Missing : ReportReadState.Unreadable,
                ex is ReportFileException or FormatException ? ex.Message : $"erro inesperado ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>Waits for every report, also the ones of earlier requests: only the newest request goes on.</summary>
    private async Task<bool> FinishAsync(int version, Func<string>? message)
    {
        Refresh();
        foreach (var item in Items.ToList())
        {
            await item.Reading;
            if (version != _version) return false;
            OnPropertyChanged(nameof(Header));
        }
        if (version != _version) return false;
        // Nothing read: the reasons are what matters. Otherwise the header and the warning say it, and the list keeps its room.
        if (HasItems && FailedCount == Items.Count) IsExpanded = true;
        Refresh();
        if (Changed is { } changed)
            await changed(new ReportsResult(
                Items.Select(i => i.Report).OfType<ReportUsage>().ToList(),
                Items.Where(i => i.HasProblem).Select(i => new ReportFailure(i.Path, i.Problem!, i.IsMissing)).ToList(),
                message?.Invoke()));
        return version == _version;
    }

    private void Refresh()
    {
        var names = ReportNames.ByPath(Items.Select(i => i.Path).ToList());
        foreach (var item in Items) item.Name = names[item.Path];
        foreach (var name in new[] { nameof(HasItems), nameof(IsReading), nameof(FailedCount), nameof(HasProblems), nameof(IsEmptied), nameof(Header), nameof(Names), nameof(AccessibleHeader), nameof(KeptText) })
            OnPropertyChanged(name);
    }

    private async Task<ReportTarget> ResolveAsync(string path, string? own)
    {
        try { return await _reports.ResolveAsync(path, own); }
        catch (Exception) { return new ReportTarget(path); } // reading it says what is wrong
    }

    private ReportItem? Find(string path) => Items.FirstOrDefault(i => SamePath(i.Path, path));

    private static bool SamePath(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <param name="Message">What was asked for and done, to say together with the new numbers; null when the list was just read.</param>
public sealed record ReportsResult(IReadOnlyList<ReportUsage> Read, IReadOnlyList<ReportFailure> Failed, string? Message);
