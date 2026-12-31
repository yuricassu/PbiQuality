using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Assist;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Dax;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>Asks Power BI for the numbers of a proposal, for the person only.</summary>
public delegate Task<MeasureComparison> CompareNumbers(ProposedChange change, string? table, string? column, CancellationToken cancellationToken);

/// <summary>
/// The proposals of this window, in its memory only: they end with it. It has two doors that do not know each other. By one, Claude reads what the window has read
/// and leaves a proposal (<see cref="IReportFacts"/>, <see cref="IProposalInbox"/>, <see cref="IDaxChecker"/>, called from the threads of the pipe). By the
/// other, the page writes, refuses and undoes (<see cref="IProposalReview"/>, on the UI thread, as everything else here).
/// </summary>
/// <param name="ui">The thread of the window.</param>
public sealed class ProposalDesk(ClaudeServices services, SynchronizationContext ui) : IProposalReview, IProposalInbox, IReportFacts, IDaxChecker
{
    private const string NothingWritten = "Nada foi gravado", NothingRestored = "Nada foi restaurado", StillReading = "O modelo ainda está sendo lido.",
        NotReadAgain = "O modelo foi gravado e ainda não foi lido de novo. Clique em Ler de novo.", ReadMeanwhile = "O modelo foi lido de novo enquanto a pergunta estava aberta.", IfChanged = "Se algo mudou no Power BI, clique em Ler de novo.";

    /// <summary>What Claude sends waits this long for the window, which may be busy.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>One reading of the model.</summary>
    private sealed record Opened(
        PowerBiInstance Instance, ModelSnapshot Model, ModelWriteFlow Writes, IDaxChecker Checker, CompareNumbers Numbers, Func<Task<UsageAnalysis?>> ReadReports, ProposalEffects Effects);

    private volatile Opened? _opened;
    private volatile ReportFacts? _current; // what Claude reads
    private volatile IReadOnlyList<Proposal> _all = []; // never changed in place: the pipe reads it
    private ReportFacts? _facts;
    private UsageAnalysis? _remadeWith;
    private bool _isRemade; // with this reading: without a report there is an impact too
    private ProposalBatch? _last;
    private int _reading, _count;
    private bool _isStale; // something was written since the reading

    /// <summary>Something of a proposal was written or taken back: the window reads the model again.</summary>
    public event Action<ProposalBatch>? Written;

    // ---- What the window reads ----

    /// <summary>The model is being read: until the end, Claude reads nothing and leaves nothing.</summary>
    public void Pause() => _current = null;

    /// <summary>The reading was cancelled, and the model on the screen is the one of before.</summary>
    /// <param name="isStale">Something was written since it was read: what is on the screen is not what the model has, and Claude would take it for that.</param>
    public void Resume(bool isStale)
    {
        _isStale = isStale;
        if (!isStale) _current = _facts;
    }

    /// <summary>
    /// The model was read. The proposals about what is as it was go on; the others are outdated. Claude only reads again after <see cref="Publish"/>.
    /// </summary>
    /// <param name="readReports">Reads every report of the list again.</param>
    /// <returns>False when it is another model: what the person let Claude read was the one of before.</returns>
    public bool SetModel(PowerBiInstance instance, ModelSnapshot model, ModelWriteFlow writes, Func<Task<UsageAnalysis?>> readReports)
    {
        var isSame = _opened is null || _opened.Model.DatabaseId == model.DatabaseId;
        _reading++;
        (_current, _facts, _remadeWith, _isRemade, _isStale) = (null, null, null, false, false);
        _opened = new(instance, model, writes, services.Checker(instance, model.DatabaseId), services.Numbers(instance, model.DatabaseId), readReports,
            new(new(instance.DisplayName, _reading, model, null, null, null)));
        writes.ProposalsWritten += OnWritten; // the same life as the reading
        if (!isSame) _last = null;

        var values = new ModelValues(model);
        _all = [.. _all.Select(p => p.Status != ProposalStatus.Waiting ? p
            : p.DatabaseId == model.DatabaseId && IsAsItWas(p.Change, model, values) ? p with { Reading = _reading } : p with { Status = ProposalStatus.Outdated })];
        Changed?.Invoke();
        return isSame;
    }

    /// <summary>What the pages know of the model that <see cref="SetModel"/> gave. Again each time it changes: another report, a finding ignored.</summary>
    public void Publish(UsageAnalysis? usage, IReadOnlyList<Finding>? findings, QualityScore? score)
    {
        if (_isStale || _opened is not { } opened) return;
        // What Claude read of the uses is of other reports: what it is sending now would come with their impact.
        if (_facts is { } last && !ReferenceEquals(last.Usage, usage)) _reading++;
        if (_facts is { } old && ReferenceEquals(old.Usage, usage) && ReferenceEquals(old.Findings, findings) && ReferenceEquals(old.Score, score)) return;
        _facts = new(opened.Instance.DisplayName, _reading, opened.Model, usage, findings, score);
        _current = _facts;
        if (_isRemade && ReferenceEquals(_remadeWith, usage)) return;
        (_remadeWith, _isRemade) = (usage, true);
        _opened = opened with { Effects = new(_facts) };
        _ = RemakeAsync(_opened);
    }

    /// <summary>The impact and the warnings again, with the new reading. In a big model it takes a while: beside everything else, and one by one.</summary>
    private async Task RemakeAsync(Opened opened)
    {
        foreach (var id in _all.Where(p => p.Status == ProposalStatus.Waiting).Select(p => p.Id).ToList())
        {
            if (Find(id) is not { Status: ProposalStatus.Waiting } seen) continue;
            ProposalImpact? impact;
            IReadOnlyList<string> warnings;
            try { (impact, warnings) = await Task.Run(() => (opened.Effects.ImpactOf(seen.Change), opened.Effects.WarningsOf(seen.Change))); }
            catch (Exception) { (impact, warnings) = (seen.Impact is { } old ? old with { IsComplete = false } : null, seen.Warnings); } // of the reading of before: there may be more
            if (!ReferenceEquals(_opened, opened)) return;
            if (Find(id) is not { Status: ProposalStatus.Waiting } now || now.Revision != seen.Revision || IsEqual(now.Impact, impact) && now.Warnings.SequenceEqual(warnings)) continue;
            Replace(now with { Impact = impact, Warnings = warnings });
            Changed?.Invoke();
        }
    }

    private static bool IsEqual(ProposalImpact? a, ProposalImpact? b) => a is null || b is null ? a is null && b is null
        : (a.Visuals, a.IsComplete) == (b.Visuals, b.IsComplete) && a.Measures.SequenceEqual(b.Measures) && a.Pages.SequenceEqual(b.Pages);

    /// <summary>The value is still the one of before, or the table of the new measure exists and its name is free.</summary>
    private static bool IsAsItWas(ProposedChange change, ModelSnapshot model, ModelValues values)
    {
        bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        return change switch
        {
            ProposedChange.Dax { Edit: var edit } => model.AllMeasures.Any(m => Same(m.Table, edit.Table) && Same(m.Name, edit.Name) && m.Expression == edit.Before
                && (string.IsNullOrEmpty(edit.LineageTag) || m.LineageTag == edit.LineageTag)),
            ProposedChange.Measure { Created: var created } => model.FindTable(created.Table) is { } table && !table.Columns.Any(c => Same(c.Name, created.Name))
                && !model.AllMeasures.Any(m => Same(m.Name, created.Name)),
            ProposedChange.Text { Change: var text } => values.Find(text.Table, text.Name, text.Property) is { } now
                && (now.Table, now.Name, now.Value) == (text.Table, text.Name, text.Before), // the undo of a text wants the name as it was
            _ => false,
        };
    }

    // ---- The door of Claude: threads of the pipe ----

    ReportFacts? IReportFacts.Current => _current;

    /// <summary>Those of the model of before are not told as if they were of this one.</summary>
    IReadOnlyList<Proposal> IProposalInbox.List() => _opened is { } opened ? [.. _all.Where(p => p.DatabaseId == opened.Model.DatabaseId)] : [];

    async Task<DaxProblem?> IDaxChecker.CheckAsync(ProposedChange change, CancellationToken cancellationToken) =>
        _opened is { } opened ? await opened.Checker.CheckAsync(change, cancellationToken).ConfigureAwait(false) : new(DaxProblemKind.NotChecked);

    Proposal? IProposalInbox.Add(ProposedChange change, int reading, string reason, ProposalImpact? impact, IReadOnlyList<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(change);
        return OnWindow(() =>
        {
            if (_current?.Reading != reading || _opened is not { } opened) return null;
            var old = _all.FirstOrDefault(p => p.Status is ProposalStatus.Waiting or ProposalStatus.Outdated && KeyOf(p.Change) == KeyOf(change));
            if (old is { Status: ProposalStatus.Waiting } && old.Reason == reason && IsSame(old.Change, change))
            {
                // Sent again as it was: what the person is reading, marked or is about to write is still that.
                if (IsEqual(old.Impact, impact) && old.Warnings.SequenceEqual(warnings)) return old;
                var renewed = old with { Reading = reading, Impact = impact, Warnings = warnings };
                Replace(renewed);
                Changed?.Invoke();
                return renewed;
            }
            var proposal = new Proposal(old?.Id ?? $"p{++_count}", (old?.Revision ?? 0) + 1, opened.Model.DatabaseId, reading, change, reason, DateTimeOffset.Now) { Impact = impact, Warnings = warnings };
            if (old is null) _all = [.. _all, proposal];
            else Replace(proposal);
            Changed?.Invoke();
            return proposal;
        });
    }

    /// <summary>The mark of a new measure is another one each time.</summary>
    private static bool IsSame(ProposedChange a, ProposedChange b) =>
        a is ProposedChange.Measure { Created: var x } && b is ProposedChange.Measure { Created: var y } ? x with { LineageTag = y.LineageTag } == y : a == b;

    /// <summary>One thing of the model has one proposal at a time.</summary>
    private static (string, string, ModelProperty?) KeyOf(ProposedChange change) => change switch
    {
        ProposedChange.Text text => (change.Table.ToUpperInvariant(), change.Name.ToUpperInvariant(), text.Change.Property),
        _ => ("", change.Name.ToUpperInvariant(), null), // the name of a measure is only one in the whole model
    };

    /// <summary>Either it is done in time or it is never done: Claude is not told that something failed and then finds it there.</summary>
    private T OnWindow<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var taken = 0; // by the window, or by who gave up
        ui.Post(_ =>
        {
            if (Interlocked.Exchange(ref taken, 1) != 0) return;
            try { done.SetResult(work()); }
            catch (Exception ex) { done.SetException(ex); }
        }, null);
        if (!done.Task.Wait(Patience) && Interlocked.Exchange(ref taken, 1) == 0) throw new TimeoutException("The window is busy.");
        return done.Task.GetAwaiter().GetResult();
    }

    // ---- The door of the page ----

    public IReadOnlyList<Proposal> Pending => [.. _all.Where(p => p.Status is ProposalStatus.Waiting or ProposalStatus.Outdated)];
    public event Action? Changed;

    /// <summary>Of a write that can be taken back in the model that is open.</summary>
    public IReadOnlyList<Proposal> LastWritten => _last is { CanUndo: true } last ? last.Proposals : [];

    public IReadOnlyList<Proposal> NotUndone { get; private set; } = [];

    private string? NotReady => _opened is null ? StillReading : _isStale ? NotReadAgain : null;

    private Proposal? Find(string id) => _all.FirstOrDefault(p => p.Id == id);
    private void Replace(Proposal proposal) => _all = [.. _all.Select(p => p.Id == proposal.Id ? proposal : p)];

    public async Task<ProposalLook> LookAsync(Proposal shown, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shown);
        if (_opened is not { } opened) return new([], StillReading);
        if (_isStale) return new([], NotReadAgain);
        var outside = await Task.Run(() => opened.Effects.OutsideReportsOf(shown.Change), cancellationToken).WaitAsync(cancellationToken);
        if (shown.Status != ProposalStatus.Waiting) return new(outside, null); // the page already says that it is outdated
        return new(outside, await ProblemOfAsync(opened, shown.Change, cancellationToken));
    }

    private async Task<string?> ProblemOfAsync(Opened opened, ProposedChange change, CancellationToken cancellationToken)
    {
        if (change is ProposedChange.Text { Change: var text })
            return (await services.Measures.CheckTextsAsync(opened.Instance, opened.Model.DatabaseId, [text]).WaitAsync(cancellationToken)) is [var skipped, ..] ? $"{ModelWriteFlow.WhyOf(skipped)} {IfChanged}" : null;
        var blocks = await services.Measures.CheckAsync(opened.Instance, opened.Model.DatabaseId, ModelWriteFlow.WriteOf(change)).WaitAsync(cancellationToken);
        return blocks.Count > 0 ? $"{string.Join("\n", blocks)} {IfChanged}" : await DaxProblemOfAsync(opened, change, cancellationToken);
    }

    /// <summary>As when it came: two that are good alone may be circular together, and Power BI does not see a circle that goes through a calculated column.</summary>
    private static async Task<string?> DaxProblemOfAsync(Opened opened, ProposedChange change, CancellationToken cancellationToken)
    {
        if (await Task.Run(() => opened.Effects.DaxProblemOf(change), cancellationToken).WaitAsync(cancellationToken) is { } problem) return problem;
        return await opened.Checker.CheckAsync(change, cancellationToken) switch
        {
            null => null,
            { Kind: DaxProblemKind.NotChecked } => "O Power BI não respondeu, e o DAX não foi conferido. Tente de novo.",
            { Kind: DaxProblemKind.Syntax } => "O Power BI não aceita este DAX: erro de sintaxe.",
            { Kind: DaxProblemKind.UnknownName } => "O Power BI não aceita este DAX: ele usa uma tabela, coluna, medida ou função que não existe.",
            { Kind: DaxProblemKind.Circular } => "O Power BI não aceita este DAX: referência circular.",
            _ => "O Power BI não aceita este DAX.",
        };
    }

    public Task<MeasureComparison> CompareAsync(Proposal shown, string? table, string? column, CancellationToken cancellationToken) =>
        _opened is { } opened ? opened.Numbers(shown.Change, table, column, cancellationToken) : Task.FromResult(new MeasureComparison(null, [], false, StillReading));

    public void Refuse(IReadOnlyList<Proposal> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        foreach (var one in shown)
            if (Find(one.Id) is { Status: ProposalStatus.Waiting or ProposalStatus.Outdated } now && now.Revision == one.Revision) Replace(now with { Status = ProposalStatus.Refused });
        Changed?.Invoke();
    }

    public async Task<ProposalWriteResult> WriteAsync(Proposal shown, WriteConfirmation question)
    {
        if (NotReady is not null || _opened is not { } opened) return ProposalWriteResult.Cancelled with { Failure = new(NothingWritten, NotReady ?? StillReading, null) };
        var result = await opened.Writes.WriteProposalAsync(shown, question, async () =>
            ChangedOf([shown], opened) ?? (await DaxProblemOfAsync(opened, shown.Change, CancellationToken.None) is { } problem ? new(NothingWritten, problem, null) : null));
        return WithErrors(result);
    }

    public async Task<ProposalWriteResult> WriteTextsAsync(IReadOnlyList<Proposal> marked, WriteConfirmation question) =>
        NotReady is not null || _opened is not { } opened ? ProposalWriteResult.Cancelled with { Failure = new(NothingWritten, NotReady ?? StillReading, null) }
            : WithErrors(await opened.Writes.WriteProposedTextsAsync(marked, question, () => Task.FromResult(ChangedOf(marked, opened))));

    private ProposalWriteResult WithErrors(ProposalWriteResult result) => result.Written.Count > 0 && _last is { NewErrors.Count: > 0 } last ? result with { NewErrors = last.NewErrors } : result;

    /// <summary>What the person said yes to is what was on the screen, and not what Claude sent meanwhile.</summary>
    private WriteFailure? ChangedOf(IReadOnlyList<Proposal> shown, Opened opened)
    {
        if (!ReferenceEquals(_opened?.Model, opened.Model)) return new(NothingWritten, ReadMeanwhile, null);
        foreach (var one in shown)
        {
            var now = Find(one.Id);
            if (now is { Status: ProposalStatus.Waiting } && now.Revision == one.Revision && now.Change == one.Change) continue;
            return new(NothingWritten, now is not null && now.Revision != one.Revision ? "O Claude mandou outra versão desta proposta." : "A proposta já foi decidida ou venceu.", null);
        }
        return null;
    }

    public async Task<WriteFailure?> UndoAsync(WriteConfirmation question)
    {
        if (NotReady is { } why) return new(NothingRestored, why, null);
        if (_opened is not { } opened || _last is not { CanUndo: true } last) return new(NothingRestored, "Não há uma gravação deste modelo para desfazer.", null);
        return await opened.Writes.UndoProposalsAsync(last, question, write => LookAtAsync(opened, write), opened.ReadReports);
    }

    /// <summary>"Restaurar de um backup": what a backup of one measure gives back, with the same checks as Desfazer.</summary>
    /// <param name="from">Of this model: when the backup does not say so, the user did.</param>
    public async Task<WriteFailure?> RestoreAsync(BackupEntry from, WriteConfirmation question)
    {
        if (NotReady is not null || _opened is not { } opened) return new(NothingRestored, NotReady ?? StillReading, null);
        return await opened.Writes.RestoreMeasureAsync(from, question, write => LookAtAsync(opened, write), opened.ReadReports);
    }

    /// <summary>Power BI has to take the DAX of before too: it may use something that was renamed since.</summary>
    private async Task<WriteFailure?> LookAtAsync(Opened opened, MeasureWrite write) =>
        !ReferenceEquals(_opened?.Model, opened.Model) ? new(NothingRestored, ReadMeanwhile, null)
        : write.Edit is { } edit && await DaxProblemOfAsync(opened, new ProposedChange.Dax(edit), CancellationToken.None) is { } problem ? new(NothingRestored, problem, null) : null;

    private void OnWritten(ProposalBatch batch)
    {
        if (batch.Kind is WriteKind.Proposal or WriteKind.Undo)
        {
            var status = batch.Kind == WriteKind.Undo ? ProposalStatus.Undone : ProposalStatus.Written;
            foreach (var one in batch.Proposals)
                if (Find(one.Id) is { } now && now.Revision == one.Revision) Replace(now with { Status = status });
            NotUndone = batch.Kind == WriteKind.Undo && _last is { } undone ? [.. undone.Proposals.Where(p => !batch.Proposals.Any(b => b.Id == p.Id))] : [];
            _last = batch.Kind == WriteKind.Undo ? null : batch;
            Changed?.Invoke();
        }
        else if (batch.Measure is { } back)
        {
            Settle(batch.DatabaseId, change => change switch
            {
                ProposedChange.Dax { Edit: var edit } when IsSame(edit.Table, edit.Name, back.Table, back.Name) =>
                    back.Edit is { } now && DaxFormatter.SameCode(now.After, edit.After), // formatted since, it is still the one of Claude
                ProposedChange.Measure { Created: var created } when created.LineageTag == back.Deleted?.LineageTag => false,
                _ => null,
            });
        }
        Written?.Invoke(batch);
    }

    /// <summary>Texts were restored or undone on their own page: they may be the ones that Claude proposed.</summary>
    public void OnTakenBack(WriteBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        Settle(batch.DatabaseId, change => change is ProposedChange.Text { Change: var text } && batch.Changes.FirstOrDefault(c => IsSame(c, text)) is { } now
            ? ModelWriteFlow.SameValue(text.Property, now.After, text.After) : null);
    }

    private static bool IsSame(ModelChange a, ModelChange b) => a.Property == b.Property && IsSame(a.Table, a.Name, b.Table, b.Name);

    private static bool IsSame(string table, string name, string otherTable, string otherName) =>
        string.Equals(table, otherTable, StringComparison.OrdinalIgnoreCase) && string.Equals(name, otherName, StringComparison.OrdinalIgnoreCase);

    /// <summary>After something was taken back, "written" or "undone" is what the model has now, and not what was done last to that proposal.</summary>
    /// <param name="isThere">Null: it was not touched.</param>
    private void Settle(string databaseId, Func<ProposedChange, bool?> isThere)
    {
        _all = [.. _all.Select(p => p.Status is ProposalStatus.Written or ProposalStatus.Undone && p.DatabaseId == databaseId && isThere(p.Change) is { } there
            ? p with { Status = there ? ProposalStatus.Written : ProposalStatus.Undone } : p)];
        // What is not there any more leaves the last write: its Desfazer is about the rest.
        if (_last is { } last && last.DatabaseId == databaseId && last.Proposals.Where(p => isThere(p.Change) != false).ToList() is var kept && kept.Count < last.Proposals.Count)
        {
            NotUndone = [];
            _last = kept.Count == 0 ? null : last with
            {
                Proposals = kept,
                Texts = last.Texts is { } texts ? texts with { Changes = [.. texts.Changes.Where(c => kept.Any(p => p.Change is ProposedChange.Text { Change: var text } && IsSame(c, text)))] } : null,
            };
        }
        Changed?.Invoke();
    }
}
