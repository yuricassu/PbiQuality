using PbiQuality.App.Services;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;

namespace PbiQuality.Tests.App;

/// <summary>The proposals of Claude without Claude and without Power BI: what is there is a list, and what was asked is written down. Made up data only.</summary>
internal sealed class FakeReview : IProposalReview
{
    private readonly List<Proposal> _pending = [];

    public IReadOnlyList<Proposal> Pending => [.. _pending];
    public event Action? Changed;
    public IReadOnlyList<Proposal> LastWritten { get; set; } = [];

    public IReadOnlyList<Proposal> NotUndone { get; set; } = [];

    public List<string> Calls { get; } = [];
    public List<WriteConfirmation> Questions { get; } = [];
    public List<IReadOnlyList<Proposal>> Sent { get; } = [];
    public List<IReadOnlyList<Proposal>> Refused { get; } = [];
    public List<(Proposal Shown, string? Table, string? Column)> Compared { get; } = [];

    /// <summary>What the user answers.</summary>
    public bool Yes { get; set; } = true;
    public WriteFailure? Failure { get; set; }
    public Exception? Throws { get; set; }

    /// <summary>Ids of the texts whose value changed in the model.</summary>
    public Dictionary<string, string> Left { get; } = [];

    /// <summary>While the question is open.</summary>
    public Func<Task>? WhileAsking { get; set; }

    public Func<Proposal, CancellationToken, Task<ProposalLook>> Look { get; set; } = (_, _) => Task.FromResult(new ProposalLook([], null));
    public Func<Proposal, string?, string?, CancellationToken, Task<MeasureComparison>> Compare { get; set; } =
        (_, _, column, _) => Task.FromResult(new MeasureComparison(new("", "32,4%", "31,8%", false), column is null ? [] : [new("Norte", "30,0%", "30,0%", true), new("Sul", "35,0%", "33,0%", false)], false, null));

    public void Come(params Proposal[] proposals)
    {
        foreach (var proposal in proposals)
        {
            var at = _pending.FindIndex(p => p.Id == proposal.Id);
            if (at < 0) _pending.Add(proposal);
            else _pending[at] = proposal;
            Changed?.Invoke();
        }
    }

    /// <summary>The model was read again: the same proposals, seen with another reading.</summary>
    public void ReadAgain(Func<Proposal, ProposalStatus>? status = null)
    {
        for (var i = 0; i < _pending.Count; i++) _pending[i] = _pending[i] with { Reading = _pending[i].Reading + 1, Status = status?.Invoke(_pending[i]) ?? _pending[i].Status };
        Changed?.Invoke();
    }

    public Task<ProposalLook> LookAsync(Proposal shown, CancellationToken cancellationToken)
    {
        Calls.Add($"look {shown.Id}");
        return Look(shown, cancellationToken);
    }

    public void Refuse(IReadOnlyList<Proposal> shown)
    {
        Calls.Add("refuse");
        Refused.Add(shown);
        Remove(shown);
    }

    public Task<ProposalWriteResult> WriteAsync(Proposal shown, WriteConfirmation question)
    {
        Calls.Add($"write {shown.Id}");
        return WriteAsync([shown], question);
    }

    public Task<ProposalWriteResult> WriteTextsAsync(IReadOnlyList<Proposal> marked, WriteConfirmation question)
    {
        Calls.Add($"texts {string.Join(" ", marked.Select(p => p.Id))}");
        if (marked.Any(p => p.Change.ChangesNumbers)) throw new ArgumentException("One of them changes numbers.");
        return WriteAsync(marked, question);
    }

    /// <summary>As the window: what is not the revision that is here now is not written.</summary>
    private async Task<ProposalWriteResult> WriteAsync(IReadOnlyList<Proposal> shown, WriteConfirmation question)
    {
        Questions.Add(question);
        if (WhileAsking is { } asking) await asking();
        await Task.Yield();
        if (Throws is not null) throw Throws;
        if (!Yes) return ProposalWriteResult.Cancelled;
        if (Failure is not null) return ProposalWriteResult.Cancelled with { Failure = Failure };
        if (shown.Any(s => _pending.All(p => (p.Id, p.Revision) != (s.Id, s.Revision))))
            return ProposalWriteResult.Cancelled with { Failure = new("Nada foi gravado", "O Claude mandou outra versão desta proposta.", null) };
        Sent.Add(shown);
        var left = shown.Where(p => Left.ContainsKey(p.Id)).Select(p => new ProposalLeft(p, Left[p.Id])).ToList();
        var written = shown.Except(left.Select(l => l.Proposal)).ToList();
        if (written.Count > 0) LastWritten = written;
        Remove(written);
        ReadAgain(p => left.Any(l => l.Proposal.Id == p.Id) ? ProposalStatus.Outdated : p.Status);
        return new(written, left, null);
    }

    public Task<MeasureComparison> CompareAsync(Proposal shown, string? table, string? column, CancellationToken cancellationToken)
    {
        Compared.Add((shown, table, column));
        return Compare(shown, table, column, cancellationToken);
    }

    public async Task<WriteFailure?> UndoAsync(WriteConfirmation question)
    {
        Calls.Add("undo");
        Questions.Add(question);
        if (WhileAsking is { } asking) await asking();
        await Task.Yield();
        if (Throws is not null) throw Throws;
        if (!Yes) return null;
        if (Failure is not null) return Failure;
        LastWritten = [];
        ReadAgain();
        return null;
    }

    private void Remove(IReadOnlyList<Proposal> gone)
    {
        _pending.RemoveAll(p => gone.Any(g => g.Id == p.Id));
        Changed?.Invoke();
    }

    // ---- Made up proposals ----

    public const string Before = "VAR Receita = SUM ( Vendas[Valor] )\nVAR Custo = SUM ( Vendas[Custo] )\nRETURN\n    ( Receita - Custo ) / Receita";
    public const string After = "VAR Receita = SUM ( Vendas[Valor] )\nVAR Custo = SUM ( Vendas[Custo] )\nRETURN\n    DIVIDE ( Receita - Custo, Receita )";

    private static Proposal Of(string id, ProposedChange change, int revision = 1) =>
        new(id, revision, "db", 1, change, "Divide sem erro quando a receita é zero.", new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));

    public static Proposal Dax(string id, string name = "Margem %", string after = After, int revision = 1) =>
        Of(id, new ProposedChange.Dax(new("Vendas", name, "tag-" + name, Before, after)), revision) with
        {
            Impact = new(["Vendas[Margem do mês]", "Vendas[Meta de margem]", "Vendas[Ranking]"], ["Resumo", "Lojas"], 4, true),
        };

    public static Proposal Measure(string id, string name = "Ticket médio") =>
        Of(id, new ProposedChange.Measure(new("Vendas", name, "DIVIDE ( [Receita], [Pedidos] )", "tag-" + id) { FormatString = "#,0.00", Description = "Receita dividida pelos pedidos." })) with
        {
            Impact = new([], [], 0, true),
        };

    public static Proposal Text(string id, string name = "Receita", string after = "Soma do valor das vendas.", string before = "", int revision = 1, ModelProperty property = ModelProperty.Description) =>
        Of(id, new ProposedChange.Text(new("Vendas", property == ModelProperty.TableDescription ? "" : name, before, after, property)), revision);

    public static ModelSnapshot Model(string mode = "Import") => new()
    {
        DatabaseId = "db", DatabaseName = "vendas", CompatibilityLevel = 1606,
        Tables =
        [
            new TableSnapshot
            {
                Name = "Vendas", StorageMode = mode,
                Columns = [Column("Vendas", "Região"), Column("Vendas", "Produto"), Column("Vendas", "Chave", isHidden: true)],
            },
            new TableSnapshot { Name = "Medidas", Kind = TableKind.Calculated },
            new TableSnapshot { Name = "Interna", IsHidden = true, StorageMode = "Import", Columns = [Column("Interna", "Código")] },
        ],
    };

    private static ColumnSnapshot Column(string table, string name, bool isHidden = false) => new() { Table = table, Name = name, DataType = "String", IsHidden = isHidden };
}

/// <summary>The link without a pipe.</summary>
internal sealed class FakeLink : IClaudeLink
{
    public ClaudeLinkState State { get; private set; }
    public IReadOnlyList<ClaudeReading> Readings { get; set; } = [];
    public event Action? Changed;

    public int TurnedOn { get; private set; }
    public string? Problem { get; set; }
    public Exception? Throws { get; set; }

    public event Action? Refused;
    public ClaudeReport? Report { get; private set; }
    public Func<bool>? MayRead { get; private set; }

    public async Task<string?> TurnOnAsync(ClaudeReport report, Func<bool> mayRead)
    {
        TurnedOn++;
        (Report, MayRead) = (report, mayRead);
        await Task.Yield();
        if (Throws is not null) throw Throws;
        if (Problem is not null) return Problem;
        (State, _) = (ClaudeLinkState.Waiting, Problem);
        Changed?.Invoke();
        return null;
    }

    public async Task TurnOffAsync()
    {
        State = ClaudeLinkState.Off;
        Changed?.Invoke();
        await Task.Yield();
        if (Throws is not null) throw Throws;
    }

    /// <summary>As the real one, when an answer is refused.</summary>
    public void Refuse()
    {
        State = ClaudeLinkState.Off;
        Changed?.Invoke();
        Refused?.Invoke();
    }

    public bool IsClosed { get; private set; }
    public void Close() => IsClosed = true;

    public void Read(DateTimeOffset at, string what)
    {
        State = ClaudeLinkState.Connected;
        Readings = [new(at, what, Report ??= new("Vendas")), .. Readings];
        Changed?.Invoke();
    }
}

internal sealed class FakeConsent : IClaudeConsentStore, IClaudeBlockStore
{
    public int? List { get; set; }
    public HashSet<string> Blocked { get; } = [];
    public Exception? Throws { get; set; }

    public int? Read() => List;
    public void Allow(int list) { Fail(); List = list; }
    public void Forget() { Fail(); List = null; }
    public bool IsBlocked(string? path, string? name) => path is not null ? Blocked.Contains(path) : Blocked.Any(b => name is null || System.IO.Path.GetFileNameWithoutExtension(b) == name);
    public void Block(string path) { Fail(); Blocked.Add(path); }
    public void Unblock(string path) { Fail(); Blocked.Remove(path); }
    private void Fail() { if (Throws is not null) throw Throws; }
}
