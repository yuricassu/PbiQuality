using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Assist;

/// <summary>
/// The six tools of <see cref="AssistTools"/>, over what the window read. They read and propose: from here nothing writes, approves nor changes a setting. What
/// goes into an answer is made by <see cref="SharedFacts"/>, and an exception never is. Several requests may run at the same time.
/// </summary>
public sealed class AssistAnswers(IReportFacts facts, IProposalInbox inbox, IDaxChecker checker, AssistLog log)
{
    private const int MaxNames = 500;
    private const string NotReady = "O PbiQuality ainda está lendo o modelo, ou não há um modelo aberto nele. Tente de novo em instantes.";
    private const string ReadAgain = "O modelo foi lido de novo. Chame read_model e use o número novo em \"reading\".";

    private readonly AnswerParts _parts = new();
    private volatile SharedFacts? _shared;

    /// <summary>The window of these answers.</summary>
    internal string Report { get; init; } = ListedReport.IdOf(Environment.ProcessId);

    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>For all the changes of a request, less than pbiq-mcp.exe waits. The ones that did not fit are said in the answer.</summary>
    internal TimeSpan ProposeLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Always an answer: what went wrong is an error with a text of ours. Only a cancellation comes out as an exception.</summary>
    public async Task<AssistResponse> AnswerAsync(AssistRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Version != AssistPipe.Version) return Error(request.Version > AssistPipe.Version
            ? "Esta janela é de uma versão mais antiga do PbiQuality. Feche-a, atualize o PbiQuality e abra de novo pelo Power BI."
            : "O pbiq-mcp.exe que o Claude abriu é de uma versão mais antiga do PbiQuality. Feche o aplicativo do Claude por completo e abra de novo.");
        if (AssistTools.All.FirstOrDefault(t => t.Name == request.Tool) is not { } tool) return Error("Esta ferramenta não existe nesta versão do PbiQuality.");
        try
        {
            var text = await AnswerAsync(tool.Name, request.Arguments, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            log.Add(new(Clock.GetLocalNow(), tool.Title));
            return new(AssistPipe.Version, text);
        }
        catch (RefusedException refused) { return Error(refused.Message); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return Error("O PbiQuality não conseguiu responder a este pedido. Nada foi gravado no modelo."); } // its message may have a path or data

        static AssistResponse Error(string message) => new(AssistPipe.Version, message, IsError: true);
    }

    private async Task<string> AnswerAsync(string tool, JsonElement sent, CancellationToken cancellationToken)
    {
        const string table = "table", names = "names", changes = "changes";
        string[] known = tool switch
        {
            AssistTools.ListReports => [],
            AssistTools.ReadModel or AssistTools.ReadProposals => [AssistTools.Report, AssistTools.Cursor],
            AssistTools.ReadMeasures => [AssistTools.Report, AssistTools.Reading, table, names, AssistTools.Cursor],
            AssistTools.ProposeChanges => [AssistTools.Report, AssistTools.Reading, changes],
            _ => [AssistTools.Report, AssistTools.Reading, AssistTools.Cursor],
        };
        var arguments = new RequestArguments(sent, known);
        var read = facts.Current; // once: another reading may come meanwhile
        if (tool == AssistTools.ListReports)
            return JsonSerializer.Serialize(new ListedReport(Report, read is null ? null : SharedFacts.FileNameOf(read), read is not null), AssistJson.Options);

        if (arguments.Text(AssistTools.Report) != Report) throw new RefusedException("Este relatório não é o desta janela. Chame list_reports e use o id que vier.");
        var cursor = known.Contains(AssistTools.Cursor) ? arguments.OptionalText(AssistTools.Cursor) : null;
        if (tool == AssistTools.ReadProposals) return Proposals(cursor); // while the model is being read too

        if (read is null) throw new RefusedException(NotReady);
        if (known.Contains(AssistTools.Reading) && arguments.Number(AssistTools.Reading) != read.Reading) throw new RefusedException(ReadAgain);
        return tool switch
        {
            AssistTools.ReadModel => Model(read, cursor),
            AssistTools.ReadMeasures => Measures(read, arguments.OptionalText(table), arguments.OptionalTexts(names, MaxNames), cursor),
            AssistTools.ReadFindings => Findings(read, cursor),
            _ => await ProposeAsync(read, arguments.Items(changes, AssistTools.MaxChanges), cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>The same for every part of an answer: who uses whom is found only once.</summary>
    private SharedFacts Shared(ReportFacts read) => _shared is { } last && ReferenceEquals(last.Facts, read) ? last : _shared = new SharedFacts(read);

    private string Model(ReportFacts read, string? cursor)
    {
        var shared = Shared(read);
        List<AnswerItem> items =
        [
            .. shared.Reports().Select(r => AnswerItem.Of("reports", r)), .. shared.Tables().Select(t => AnswerItem.Of("tables", t)),
            .. shared.Columns().Select(c => AnswerItem.Of("columns", c)), .. shared.Relationships().Select(r => AnswerItem.Of("relationships", r)),
            .. shared.MeasureNames().Select(m => AnswerItem.Of("measures", m)), .. shared.CalculationItems().Select(i => AnswerItem.Of("calculation_items", i)),
            .. shared.Pages().Select(p => AnswerItem.Of("pages", p)),
        ];
        var header = Header(read, shared);
        header["file_name"] = SharedFacts.FileNameOf(read);
        header["totals"] = new JsonObject(items.CountBy(i => i.List).Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value)));
        return _parts.Take(AssistTools.ReadModel, header, items, cursor);
    }

    private string Measures(ReportFacts read, string? table, IReadOnlyList<string>? names, string? cursor)
    {
        if (table is not null && read.Model.FindTable(table) is null) throw new RefusedException($"A tabela \"{PlainText.Clip(table)}\" não existe no modelo.");
        var shared = Shared(read);
        var asked = names?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var measures = shared.Measures(table, asked).ToList();
        var header = Header(read, shared);
        header["total"] = measures.Count;
        return _parts.Take(AssistTools.ReadMeasures, header,
        [
            .. measures.Select(m => AnswerItem.Of("measures", shared.Measure(m))),
            .. (asked ?? []).Except(measures.Select(m => m.Name), StringComparer.OrdinalIgnoreCase).Select(n => AnswerItem.Of("not_found", new SharedNotFound(PlainText.Clip(n)))),
        ], cursor);
    }

    private string Findings(ReportFacts read, string? cursor)
    {
        if (read.Findings is not { } findings) throw new RefusedException("As regras ainda não terminaram de rodar. Tente de novo em instantes.");
        var shared = Shared(read);
        var header = Header(read, shared);
        header["total"] = findings.Count;
        return _parts.Take(AssistTools.ReadFindings, header,
        [
            .. shared.Scores().Select(s => AnswerItem.Of("score", s)), .. shared.Deductions().Select(d => AnswerItem.Of("points_lost", d)),
            .. shared.RulesOf(findings).Select(r => AnswerItem.Of("rules", r)), .. shared.Findings(findings).Select(f => AnswerItem.Of("findings", f)),
        ], cursor);
    }

    private string Proposals(string? cursor)
    {
        var proposals = inbox.List();
        return _parts.Take(AssistTools.ReadProposals, new JsonObject { [AssistTools.Report] = Report, ["total"] = proposals.Count },
            proposals.Select(p => AnswerItem.Of("proposals", SharedFacts.Proposal(p))), cursor);
    }

    private JsonObject Header(ReportFacts read, SharedFacts shared)
    {
        var header = new JsonObject { [AssistTools.Report] = Report, [AssistTools.Reading] = read.Reading };
        header["usage"] = shared.UsageIsComplete switch
        {
            null => "Nenhum relatório foi lido: não se sabe em que páginas cada medida aparece.",
            false => "Um relatório não pôde ser lido por inteiro: pode haver mais usos do que os ditos aqui.",
            _ => "Só contam os relatórios lidos pelo PbiQuality. Outros, ligados ao mesmo modelo, podem usar mais.",
        };
        return header;
    }

    /// <summary>What became of one change, by its place in the request.</summary>
    private sealed record ChangeAnswer(int Change, bool Accepted)
    {
        public string? Problem { get; init; }
        public string? Id { get; init; }
        public int? Revision { get; init; }
        public int? DependentMeasures { get; init; }
        public int? Pages { get; init; }
        public int? Visuals { get; init; }
        public bool? UsageIsComplete { get; init; }
        public IReadOnlyList<string>? Warnings { get; init; }
    }

    private async Task<string> ProposeAsync(ReportFacts read, IReadOnlyList<JsonElement> changes, CancellationToken cancellationToken)
    {
        using var clock = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        clock.CancelAfter(ProposeLimit);
        var checks = new ProposalChecks(read, checker);
        var effects = new ProposalEffects(read);
        var proposed = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in changes.Select(ProposalChecks.NameOfNewMeasure).OfType<string>()) proposed[name] = null;
        foreach (var p in inbox.List().Where(p => p is { Status: ProposalStatus.Waiting, Change: ProposedChange.Measure })) proposed[p.Change.Name] = p.Change.Table;

        var answers = new List<ChangeAnswer>();
        foreach (var asked in changes)
        {
            var number = answers.Count + 1;
            var isNew = ProposalChecks.NameOfNewMeasure(asked);
            try { answers.Add(await OneAsync(asked, number).ConfigureAwait(false)); }
            catch (RefusedException refused) { answers.Add(new(number, false) { Problem = refused.Message }); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                answers.Add(new(number, false) { Problem = "Não deu tempo de conferir esta mudança. Mande menos por vez." });
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                answers.Add(new(number, false) { Problem = "O PbiQuality não conseguiu conferir esta mudança." }); // the ones before it are already proposals
            }
            // Refused: nobody has to wait for it.
            if (isNew is not null && !answers[^1].Accepted && proposed.GetValueOrDefault(isNew) is null) proposed.Remove(isNew);
        }
        var text = Write(answers);
        return text.Length <= AssistTools.MaxAnswerLength ? text
            : Write(answers.Select(a => a.Warnings is null ? a : a with { Warnings = ["Veja os avisos em read_proposals."] }));

        async Task<ChangeAnswer> OneAsync(JsonElement asked, int number)
        {
            clock.Token.ThrowIfCancellationRequested();
            var (change, reason) = await checks.CheckAsync(asked, proposed, clock.Token).ConfigureAwait(false);
            var (impact, warnings) = (effects.ImpactOf(change), effects.WarningsOf(change));
            clock.Token.ThrowIfCancellationRequested(); // the user may have turned it off meanwhile
            if (inbox.Add(change, read.Reading, reason, impact, warnings) is not { } proposal) throw new RefusedException(ReadAgain);
            if (change is ProposedChange.Measure) proposed[change.Name] = change.Table;
            return new(number, true)
            {
                Id = proposal.Id, Revision = proposal.Revision, DependentMeasures = impact?.Measures.Count, Pages = impact?.Pages.Count, Visuals = impact?.Visuals, UsageIsComplete = impact?.IsComplete,
                Warnings = warnings.Count == 0 ? null : warnings,
            };
        }

        string Write(IEnumerable<ChangeAnswer> all) => JsonSerializer.Serialize(new
        {
            Report, read.Reading, Accepted = answers.Count(a => a.Accepted), Refused = answers.Count(a => !a.Accepted), Changes = all,
            Next = "Nada foi gravado no modelo. Quem decide é a pessoa, na janela do PbiQuality.",
        }, AssistJson.Options);
    }
}
