using PbiQuality.Analysis.Usage;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Dax;
using PbiQuality.Tom;

namespace PbiQuality.App.Services;

/// <summary>The last write of proposals of Claude, or what took it back. For the result, its Desfazer and the situation of each proposal.</summary>
/// <param name="Kind">Proposal, or Undo and Restore when something came back.</param>
public sealed record ProposalBatch(string DatabaseId, WriteKind Kind, string BackupPath)
{
    /// <summary>The ones that were written or, in an Undo, taken back. Empty in a Restore: a backup does not know them.</summary>
    public IReadOnlyList<Proposal> Proposals { get; init; } = [];

    /// <summary>What was written to one measure; null when it was a group of texts.</summary>
    public MeasureWrite? Measure { get; init; }

    /// <summary>A group of texts, as the pages that write them keep it; null when it was one measure.</summary>
    public WriteBatch? Texts { get; init; }

    public IReadOnlyList<ModelError> NewErrors { get; init; } = [];

    /// <summary>A measure that was deleted is not created again, and an Undo is not undone.</summary>
    public bool CanUndo => Kind is WriteKind.Proposal or WriteKind.Restore && Measure?.Deleted is null;
}

/// <summary>
/// What Claude proposed goes through the same gate as any other write, by the exception of CLAUDE.md rule 2: check, confirmation, backup and only then
/// the model. One measure at a time; only the texts go in a group.
/// </summary>
public sealed partial class ModelWriteFlow
{
    /// <summary>
    /// What the user said yes to, and the only thing that is written: a proposal that Claude sent again meanwhile is another one. There is no other way
    /// to have one than asking the user.
    /// </summary>
    public sealed class ApprovedProposal
    {
        private ApprovedProposal(MeasureWrite? measure, IReadOnlyList<ModelChange> texts) => (Measure, Texts) = (measure, texts);

        public MeasureWrite? Measure { get; }
        public IReadOnlyList<ModelChange> Texts { get; }

        /// <returns>Null when the user did not say yes.</returns>
        internal static async Task<ApprovedProposal?> AskAsync(IConfirmationService confirm, WriteConfirmation question, MeasureWrite? measure, IReadOnlyList<ModelChange> texts)
        {
            var approved = new ApprovedProposal(measure, [.. texts]);
            return await (measure?.Deleted is null
                ? confirm.ConfirmAsync(question.Title, question.Message, question.Primary, "Cancelar")
                : confirm.ConfirmDeletionAsync(question.Title, question.Message, question.Primary, "Cancelar")) ? approved : null;
        }
    }

    /// <summary>Raised after something was written; the window then reads the model again.</summary>
    public event Action<ProposalBatch>? ProposalsWritten;

    public bool CanWriteProposals => measures is not null;

    private const string NothingWritten = "Nada foi gravado", NothingRestored = "Nada foi restaurado", ChangedTexts = "Os valores mudaram no Power BI depois da gravação.";

    /// <summary>One DAX or one new measure.</summary>
    /// <param name="shown">What is on the screen.</param>
    /// <param name="last">
    /// What else has to be true: that Power BI still takes the DAX and that the proposal is still the one on the screen. Asked before the question and
    /// again right before the backup; its failure stops everything.
    /// </param>
    /// <exception cref="ArgumentException">It is a text: nothing was written.</exception>
    public async Task<ProposalWriteResult> WriteProposalAsync(Proposal shown, WriteConfirmation question, Func<Task<WriteFailure?>> last)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var write = WriteOf(shown.Change);
        var problem = ProblemOf([shown])
            ?? (DaxFragment.ProblemOf(write.Edit?.After ?? write.Created!.Expression) is not null ? "O DAX da proposta não é uma fórmula só." : null)
            ?? (write.Created is { FormatString.Length: > 0 } created && !IsKnownFormat(created.FormatString) ? UnknownFormat : null);
        if (problem is not null) return new([], [], new(NothingWritten, problem, null));

        var (isWritten, failure) = await RunMeasureAsync(write, question, WriteKind.Proposal, [shown], last);
        return new(isWritten ? [shown] : [], [], failure);
    }

    /// <summary>
    /// Descriptions, formats and folders, with one confirmation and one backup, written together. One whose value changed in the model stays out and is
    /// told; any other problem, in any of them, and none is written.
    /// </summary>
    /// <param name="last">As in <see cref="WriteProposalAsync"/>.</param>
    /// <exception cref="ArgumentException">One of them changes numbers: nothing was written.</exception>
    public async Task<ProposalWriteResult> WriteProposedTextsAsync(IReadOnlyList<Proposal> marked, WriteConfirmation question, Func<Task<WriteFailure?>> last)
    {
        ArgumentNullException.ThrowIfNull(marked);
        var group = marked.ToList();
        var changes = group.Select(p => (p.Change as ProposedChange.Text)?.Change ?? throw new ArgumentException("One of them changes numbers.", nameof(marked))).ToList();
        if (group.Count == 0) return ProposalWriteResult.Cancelled;
        var problem = ProblemOf(group)
            ?? (changes.Any(c => c.Property == ModelProperty.FormatString && !IsKnownFormat(c.After)) ? UnknownFormat : null)
            // The backup would not know which one is right.
            ?? (changes.DistinctBy(c => (c.Property, c.Table.ToUpperInvariant(), c.Name.ToUpperInvariant())).Count() < changes.Count ? "Duas das propostas mudam a mesma coisa." : null);
        if (problem is not null) return new([], [], new(NothingWritten, problem, null));

        Proposal Of(ModelChange change) => group[changes.IndexOf(change)];
        var (batch, skipped, failure) = await RunTextsAsync(changes, [], question, WriteKind.Write, last, written => written.Select(Of).ToList());
        // Nothing written and not all of them left out: the user cancelled, or there was a failure.
        return batch is null && skipped.Count < changes.Count ? ProposalWriteResult.Cancelled with { Failure = failure }
            : new(batch?.Proposals ?? [], skipped.Select(s => new ProposalLeft(Of(s.Change), WhyOf(s))).ToList(), failure);
    }

    /// <exception cref="ArgumentException">It is a text.</exception>
    internal static MeasureWrite WriteOf(ProposedChange change) => change switch
    {
        ProposedChange.Dax dax => new MeasureWrite { Edit = dax.Edit },
        ProposedChange.Measure measure => new MeasureWrite { Created = measure.Created },
        _ => throw new ArgumentException("A text goes in a group.", nameof(change)),
    };

    private string? ProblemOf(IReadOnlyList<Proposal> proposals) =>
        proposals.Any(p => p.DatabaseId != snapshot.DatabaseId) ? "A proposta é de outro modelo."
        : proposals.Any(p => p.Status != ProposalStatus.Waiting) ? "A proposta já foi decidida ou venceu." : null;

    internal static string WhyOf(SkippedChange skipped) => skipped.Reason switch
    {
        SkipReason.NotFound => "Não existe mais com esse nome no modelo.",
        SkipReason.DynamicFormat => "A medida agora usa formato dinâmico, que a ferramenta não troca.",
        SkipReason.Protected => "O próprio Power BI mantém esta tabela, e a ferramenta não a altera.",
        _ => "O valor mudou no Power BI desde a leitura.",
    };

    /// <summary>
    /// Takes back the last write of proposals, or a restored DAX. What changed since then stays as it is: of a group of texts, it is told in
    /// <see cref="WriteBatch.Skipped"/> of <see cref="ProposalBatch.Texts"/>.
    /// </summary>
    /// <param name="last">
    /// What else has to be true of what comes back to one measure: that Power BI takes the old DAX, which may use something that was renamed since. Asked
    /// before the question and again right before the backup; its failure stops everything.
    /// </param>
    /// <param name="readReports">Reads every report of the list again, to look for a measure that would be deleted.</param>
    /// <returns>Null when it was undone or the user cancelled; otherwise why nothing changed.</returns>
    public async Task<WriteFailure?> UndoProposalsAsync(
        ProposalBatch batch, WriteConfirmation question, Func<MeasureWrite, Task<WriteFailure?>> last, Func<Task<UsageAnalysis?>> readReports)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (!batch.CanUndo || batch.DatabaseId != snapshot.DatabaseId) return new(NothingRestored, "Não há uma gravação deste modelo para desfazer.", null);
        if (batch.Texts is { } texts)
        {
            var back = UndoChanges(texts);
            if (back.Count == 0) return new(NothingRestored, ChangedTexts, null);
            var changed = texts.Changes.Where(c => !back.Any(b => (b.Table, b.Name, b.Property) == (c.Table, c.Name, c.Property)))
                .Select(c => new SkippedChange(c with { Before = c.After, After = c.Before }, SkipReason.ChangedSinceRead)).ToList();
            var (undone, skipped, failure) = await RunTextsAsync(back, changed, question, WriteKind.Undo, () => Task.FromResult<WriteFailure?>(null),
                done => batch.Proposals.Where(p => p.Change is ProposedChange.Text { Change: var c } && done.Any(d => (d.Table, d.Name, d.Property) == (c.Table, c.Name, c.Property))).ToList());
            return failure ?? (undone is null && skipped.Count == texts.Changes.Count ? new(NothingRestored, ChangedTexts, null) : null);
        }
        var plan = RestorePlanner.Plan(batch.Measure!, snapshot);
        return plan is { State: RestoreState.AsWritten, Back: { } write }
            ? (await RunMeasureAsync(write, question, WriteKind.Undo, batch.Proposals, LookFor(write, last, readReports))).Failure
            : new(NothingRestored, WhyNot(plan), null);
    }

    /// <summary>
    /// Gives back the DAX of a backup, or deletes the measure that it says was created. The backup must have the seal of this tool: a file written by
    /// hand could otherwise put any DAX in the model, or point at any measure (CLAUDE.md rule 2).
    /// </summary>
    /// <remarks>With <see cref="BackupOrigin.Unknown"/>, who calls must first have the user say that the backup is of this model.</remarks>
    /// <param name="last">As in <see cref="UndoProposalsAsync"/>.</param>
    /// <param name="readReports">As in <see cref="UndoProposalsAsync"/>.</param>
    public async Task<WriteFailure?> RestoreMeasureAsync(
        BackupEntry from, WriteConfirmation question, Func<MeasureWrite, Task<WriteFailure?>> last, Func<Task<UsageAnalysis?>> readReports)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (!from.IsTrusted || from.Backup is not { IsProposal: true, Measure: { IsValid: true } saved }) return new(NothingRestored, "Este backup foi alterado ou é de outro computador.", null);
        if (from.Origin == BackupOrigin.OtherFile) return new(NothingRestored, "Este backup é de outro arquivo.", null);
        var plan = RestorePlanner.Plan(saved, snapshot);
        return plan.Back is { } write
            ? (await RunMeasureAsync(write, question, WriteKind.Restore, [], LookFor(write, last, readReports))).Failure
            : new(NothingRestored, WhyNot(plan), null);
    }

    internal static string WhyNot(RestoreMeasure plan) => plan.State switch
    {
        RestoreState.Missing when plan.Saved.Deleted is not null => $"A medida [{plan.Saved.Name}] foi excluída, e a ferramenta não a cria de novo. A definição dela está no backup.",
        RestoreState.Missing => $"A medida [{plan.Saved.Name}] não está mais nesta tabela do modelo: foi excluída, renomeada, movida ou trocada por outra com o mesmo nome.",
        RestoreState.AlreadyThere => $"A medida [{plan.Saved.Name}] já está como no backup.",
        _ when plan.Saved.Created is not null => $"A medida [{plan.Saved.Name}] mudou no Power BI depois de criada{(plan.Differences.Count == 0 ? "" : $" ({ChangeText.Join(plan.Differences)})")}. A ferramenta só exclui o que criou e ninguém mudou. Se não precisa dela, exclua no Power BI Desktop.",
        _ when string.IsNullOrWhiteSpace(plan.Current?.Expression) => $"A medida [{plan.Saved.Name}] está sem DAX no Power BI, e a ferramenta só troca um DAX por outro. O anterior está no backup.",
        _ => $"O DAX de [{plan.Saved.Name}] mudou no Power BI depois da gravação.",
    };

    // ---- Uses in the reports ----

    /// <summary>A visual without its measure is broken: what is in the reports of the list only they can tell.</summary>
    private Func<Task<WriteFailure?>> LookFor(MeasureWrite write, Func<MeasureWrite, Task<WriteFailure?>> last, Func<Task<UsageAnalysis?>> readReports) => async () =>
    {
        if (await last(write) is { } problem) return problem;
        if (write.Deleted is not { } created) return null;
        ProgressChanged?.Invoke("Conferindo os relatórios…");
        return UseInReports(await readReports(), created) is { } use ? new(NothingRestored, use, null) : null;
    };

    /// <returns>Why the measure cannot be deleted (pt-BR); null when no use was found and every report of the list was read whole.</returns>
    internal static string? UseInReports(UsageAnalysis? usage, NewMeasure created)
    {
        if (usage is null or { Reports.Count: 0, Failed.Count: 0 }) return "Nenhum relatório foi lido. Sem os visuais, não dá para conferir se algum usa a medida. Adicione o relatório em Não usados e tente de novo.";
        if (usage is { Failed.Count: 0 } && usage.Reports.FirstOrDefault(r => r.UnreadableParts > 0 || r.MeasuresUnreadable) is { } partial)
            return $"Uma parte do relatório {usage.NameOf(partial.Path)} não pôde ser lida. A medida pode estar em uso nela.";
        if (RemovalCandidates.ProblemOf(usage) is { } problem) return problem;
        return usage!.Find(ObjectTypes.Measure, created.Table, created.Name) switch
        {
            null => "Não deu para conferir a medida nos relatórios. Leia o modelo de novo.",
            { Locations: { Count: > 0 } places } =>
                $"A medida [{created.Name}] é usada em {string.Join(", ", places.Take(3).Select(l => l.Describe()))}{(places.Count > 3 ? $" e mais {places.Count - 3}" : "")}.",
            { Status: UsageStatus.Unused } => null,
            var use => use.ReferencedBy.Count == 0 ? use.Reason : $"A medida [{created.Name}] é usada por {string.Join(", ", use.ReferencedBy.Take(3).Select(r => UsageAnalyzer.Describe(r)))}.",
        };
    }

    // ---- Check, question, backup, write ----

    private async Task<(bool IsWritten, WriteFailure? Failure)> RunMeasureAsync(
        MeasureWrite write, WriteConfirmation question, WriteKind kind, IReadOnlyList<Proposal> proposals, Func<Task<WriteFailure?>> last)
    {
        var nothing = kind == WriteKind.Proposal ? NothingWritten : NothingRestored;
        ProposalBatch? done = null;
        var failure = await OneAtATimeAsync(nothing, async service =>
        {
            async Task<WriteFailure?> LookAsync(string before)
            {
                ProgressChanged?.Invoke("Conferindo o modelo aberto…");
                var blocks = await service.CheckAsync(instance, snapshot.DatabaseId, write);
                return blocks.Count > 0 ? new(nothing, before + string.Join("\n", blocks), null) : await last();
            }
            if (await WorkAsync(() => LookAsync("")) is { } problem) return problem;

            var (approved, unasked) = await AskAsync(nothing, question, write, []);
            return approved?.Measure is not { } measure ? unasked : await WorkAsync(async () =>
            {
                // Before the backup, so that none is left of what was not written. The write looks once more, over its own connection.
                if (await LookAsync(ChangedMeanwhile) is { } late) return late;
                var (path, unsaved) = await SaveBackupAsync(nothing, NewBackup([], WriteKind.Proposal) with { Measure = measure, TakenBackBy = kind == WriteKind.Proposal ? null : kind });
                if (path is null) return unsaved;
                ProgressChanged?.Invoke(kind == WriteKind.Proposal ? "Gravando no modelo…" : "Restaurando no modelo…");
                var (result, unknown) = await SendAsync(() => service.WriteAsync(instance, snapshot.DatabaseId, approved));
                if (result is null) return unknown;
                if (result.Blocks.Count > 0) return new(nothing, ChangedMeanwhile + string.Join("\n", result.Blocks), null);
                done = new(snapshot.DatabaseId, kind, path) { Proposals = proposals, Measure = measure, NewErrors = result.NewErrors };
                Tell(done);
                return null;
            });
        });
        return (done is not null, done is null ? failure : null); // written: what fails after that is not a failure of the write
    }

    private const string ChangedMeanwhile = "O modelo mudou depois da conferência:\n";

    /// <param name="left">What is already known to stay out, to be told with the rest.</param>
    /// <param name="proposalsOf">The proposals of what was written.</param>
    /// <returns>No batch and no failure: the user cancelled, or everything was left out.</returns>
    private async Task<(ProposalBatch? Batch, IReadOnlyList<SkippedChange> Skipped, WriteFailure? Failure)> RunTextsAsync(
        IReadOnlyList<ModelChange> changes, IReadOnlyList<SkippedChange> left, WriteConfirmation question, WriteKind kind, Func<Task<WriteFailure?>> last,
        Func<IReadOnlyList<ModelChange>, IReadOnlyList<Proposal>> proposalsOf)
    {
        var nothing = kind == WriteKind.Write ? NothingWritten : NothingRestored;
        // A DAX never goes this way: RunAsync, which looks at the formula, is not in it.
        if (changes.Any(c => !ProposedChange.Text.Properties.Contains(c.Property))) return (null, left, new(nothing, "Só descrições, formatos e pastas são gravados em grupo.", null));
        ProposalBatch? done = null;
        var skipped = left;
        var failure = await OneAtATimeAsync(nothing, async service =>
        {
            if (await WorkAsync(async () =>
                {
                    ProgressChanged?.Invoke("Conferindo o modelo aberto…");
                    skipped = [.. left, .. await service.CheckTextsAsync(instance, snapshot.DatabaseId, changes)];
                    return await last();
                }) is { } problem) return problem;
            var ready = changes.Except(skipped.Select(s => s.Change)).ToList();
            if (ready.Count == 0) return null;

            var (approved, unasked) = await AskAsync(nothing, question, null, ready);
            return approved is null ? unasked : await WorkAsync(async () =>
            {
                if (await last() is { } late) return late;
                var (path, unsaved) = await SaveBackupAsync(nothing, NewBackup(approved.Texts, kind));
                if (path is null) return unsaved;
                ProgressChanged?.Invoke(kind == WriteKind.Write ? "Gravando no modelo…" : "Restaurando no modelo…");
                var (result, unknown) = await SendAsync(() => models.ApplyAsync(instance, snapshot.DatabaseId, approved.Texts));
                if (result is null) return unknown;
                skipped = [.. skipped, .. result.Skipped];
                if (result.Applied.Count == 0) return null;
                done = new(snapshot.DatabaseId, kind == WriteKind.Write ? WriteKind.Proposal : kind, path)
                {
                    Proposals = proposalsOf(result.Applied),
                    Texts = new(snapshot.DatabaseId, result.Applied, skipped, path, kind),
                };
                Tell(done);
                return null;
            });
        });
        return (done, skipped, done is null ? failure : null); // as in RunMeasureAsync
    }

    private void Tell(ProposalBatch done)
    {
        ProgressChanged?.Invoke("Lendo o modelo de novo…");
        ProposalsWritten?.Invoke(done);
    }

    private async Task<(ApprovedProposal? Approved, WriteFailure? Failure)> AskAsync(string nothing, WriteConfirmation question, MeasureWrite? measure, IReadOnlyList<ModelChange> texts)
    {
        try { return (await ApprovedProposal.AskAsync(confirm, question, measure, texts), null); }
        catch (Exception ex) { return (null, new(nothing, "Não foi possível abrir a confirmação.", ex)); }
    }

    private async Task<(string? Path, WriteFailure? Failure)> SaveBackupAsync(string nothing, ModelBackup backup)
    {
        ProgressChanged?.Invoke("Salvando o backup…");
        try { return (await backups.SaveAsync(backup), null); }
        catch (Exception ex) { return (null, new(nothing, "Não foi possível salvar o backup. O modelo continua como estava.", ex)); }
    }

    /// <summary>An error that is not one of the known ones may have come after Power BI took the change: then nobody can say that nothing was written.</summary>
    private static async Task<(T? Result, WriteFailure? Failure)> SendAsync<T>(Func<Task<T>> write) where T : class
    {
        try { return (await write(), null); }
        catch (Exception ex) when (ex is not (ModelConnectionException or ModelWriteException))
        {
            return (null, new("Não foi possível confirmar a gravação", "Erro inesperado. Leia o modelo de novo para conferir. O backup foi salvo.", ex));
        }
    }

    /// <summary>The window neither closes nor reads the model again meanwhile. Not around the question, which may stay open for long.</summary>
    private async Task<WriteFailure?> WorkAsync(Func<Task<WriteFailure?>> work)
    {
        WritingChanged?.Invoke(true);
        try { return await work(); }
        finally { WritingChanged?.Invoke(false); }
    }

    private async Task<WriteFailure?> OneAtATimeAsync(string nothing, Func<IMeasureService, Task<WriteFailure?>> run)
    {
        if (measures is null) return new(nothing, "Esta janela não grava propostas do Claude.", null);
        if (_busy) return new(nothing, "Outra gravação ainda está em andamento.", null);
        _busy = true;
        try { return await run(measures); }
        catch (Exception ex) when (ex is ModelConnectionException or ModelWriteException) { return new(nothing, ex.Message, ex.InnerException ?? ex); }
        catch (Exception ex) { return new(nothing, "Erro inesperado. O modelo continua como estava.", ex); }
        finally { _busy = false; }
    }
}
