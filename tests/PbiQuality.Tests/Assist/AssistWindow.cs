using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Assist;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Tests.Assist;

internal sealed class FakeFacts(ReportFacts? current) : IReportFacts
{
    public Func<ReportFacts?> Read { get; set; } = () => current;
    public ReportFacts? Current => Read();
}

/// <summary>Keeps the proposals as <see cref="IProposalInbox"/> says.</summary>
internal sealed class FakeInbox(Func<int?> reading) : IProposalInbox
{
    private readonly List<Proposal> _all = [];
    public Action? BeforeAdd { get; set; }
    public Func<IReadOnlyList<Proposal>>? Listed { get; set; }

    public Proposal? Add(ProposedChange change, int asked, string reason, ProposalImpact? impact, IReadOnlyList<string> warnings)
    {
        BeforeAdd?.Invoke();
        lock (_all)
        {
            if (reading() != asked) return null;
            var old = _all.FindIndex(p => p.Status is ProposalStatus.Waiting or ProposalStatus.Outdated && KeyOf(p.Change) == KeyOf(change));
            var proposal = new Proposal(old < 0 ? $"p{_all.Count + 1}" : _all[old].Id, old < 0 ? 1 : _all[old].Revision + 1, "base", asked, change, reason, DateTimeOffset.UnixEpoch)
            { Impact = impact, Warnings = warnings };
            if (old < 0) _all.Add(proposal); else _all[old] = proposal;
            return proposal;
        }
    }

    public IReadOnlyList<Proposal> List() { if (Listed is not null) return Listed(); lock (_all) return [.. _all]; }

    private static string KeyOf(ProposedChange change) => $"{change.Table}|{change.Name}|{(change as ProposedChange.Text)?.Change.Property}".ToUpperInvariant();
}

internal sealed class FakeChecker(Func<ProposedChange, CancellationToken, Task<DaxProblem?>>? check = null) : IDaxChecker
{
    public List<ProposedChange> Asked { get; } = [];

    public Task<DaxProblem?> CheckAsync(ProposedChange change, CancellationToken cancellationToken)
    {
        lock (Asked) Asked.Add(change);
        return check is null ? Task.FromResult<DaxProblem?>(null) : check(change, cancellationToken);
    }

    public static FakeChecker That(DaxProblem problem) => new((_, _) => Task.FromResult<DaxProblem?>(problem));
}

/// <summary>A window with invented facts, asked as pbiq-mcp.exe would.</summary>
internal sealed class AssistWindow
{
    public const string Id = "4321";

    public AssistWindow(ReportFacts? facts, FakeChecker? checker = null, TimeSpan? limit = null)
    {
        Facts = new FakeFacts(facts);
        Inbox = new FakeInbox(() => facts?.Reading);
        Checker = checker ?? new FakeChecker();
        Answers = new AssistAnswers(Facts, Inbox, Checker, Log) { Report = Id, ProposeLimit = limit ?? TimeSpan.FromSeconds(30) };
    }

    public FakeFacts Facts { get; }
    public FakeInbox Inbox { get; }
    public FakeChecker Checker { get; }
    public AssistLog Log { get; } = new();
    public AssistAnswers Answers { get; }

    public static ReportFacts Read(ModelSnapshot model, int reading = 1) => new("Vendas.pbix", reading, model, null, null, null);

    public Task<AssistResponse> SendAsync(string tool, string arguments) =>
        Answers.AnswerAsync(new(AssistPipe.Version, tool, JsonDocument.Parse(arguments).RootElement.Clone()), default);

    /// <summary>With the id and, for the tools that ask for it, the reading.</summary>
    public Task<AssistResponse> AskAsync(string tool, JsonObject? more = null, int reading = 1)
    {
        var arguments = new JsonObject();
        if (tool != AssistTools.ListReports) arguments["report"] = Id;
        if (tool is AssistTools.ReadMeasures or AssistTools.ReadFindings or AssistTools.ProposeChanges) arguments["reading"] = reading;
        foreach (var (name, value) in more ?? []) arguments[name] = value?.DeepClone();
        return SendAsync(tool, arguments.ToJsonString());
    }

    /// <summary>Every part of an answer, each one checked: a whole JSON, within the limit.</summary>
    public async Task<IReadOnlyList<JsonObject>> ReadAllAsync(string tool, JsonObject? more = null)
    {
        var parts = new List<JsonObject>();
        string? cursor = null;
        do
        {
            var arguments = more?.DeepClone().AsObject() ?? [];
            if (cursor is not null) arguments["cursor"] = cursor;
            var response = await AskAsync(tool, arguments);
            Assert.False(response.IsError, response.Text);
            Assert.InRange(response.Text.Length, 2, AssistTools.MaxAnswerLength);
            parts.Add(JsonNode.Parse(response.Text)!.AsObject());
            cursor = (string?)parts[^1]["next_cursor"];
            Assert.True(parts.Count < 500, "It never ends.");
        }
        while (cursor is not null);
        return parts;
    }

    /// <summary>The items of a list, of all the parts, with the pieces of a big one put together.</summary>
    public static List<JsonObject> Items(IEnumerable<JsonObject> parts, string list)
    {
        var items = new List<JsonObject>();
        foreach (var item in parts.SelectMany(p => p[list]?.AsArray() ?? []).Select(i => i!.DeepClone().AsObject()))
        {
            if ((int?)item["part"] is null or 1) { items.Add(item); continue; }
            foreach (var (name, value) in item.Where(p => p.Key is not ("part" or "table" or "name" or "rule" or "id")))
            {
                if (value is JsonArray more && items[^1][name] is JsonArray list_) foreach (var v in more) list_.Add(v!.DeepClone());
                else if (value is JsonValue v && v.TryGetValue(out string? text) && items[^1][name] is { } start) items[^1][name] = (string)start! + text;
                else items[^1][name] = value?.DeepClone();
            }
        }
        return items;
    }

    public async Task<JsonObject> ProposeAsync(params JsonObject[] changes)
    {
        var response = await AskAsync(AssistTools.ProposeChanges, new JsonObject { ["changes"] = new JsonArray([.. changes]) });
        Assert.False(response.IsError, response.Text);
        Assert.InRange(response.Text.Length, 2, AssistTools.MaxAnswerLength);
        return JsonNode.Parse(response.Text)!.AsObject();
    }

    /// <summary>One change; the reason it was refused, or null.</summary>
    public async Task<string?> WhyNotAsync(JsonObject change)
    {
        var before = Inbox.List().Count;
        var one = Assert.Single((await ProposeAsync(change))["changes"]!.AsArray())!;
        var problem = (string?)one["problem"];
        Assert.Equal((bool)one["accepted"]!, problem is null);
        if (problem is not null) Assert.Equal(before, Inbox.List().Count);
        return problem;
    }

    public static JsonObject Change(string kind, string table, string? name, string value, string reason = "porque sim")
    {
        var change = new JsonObject { ["kind"] = kind, ["table"] = table, ["value"] = value, ["reason"] = reason };
        if (name is not null) change["name"] = name;
        return change;
    }

    public static JsonObject NewMeasure(string name, string dax, string table = "medidas") => Change(AssistTools.NewMeasureKind, table, name, dax);
    public static JsonObject NewDax(string name, string dax, string table = "medidas") => Change(AssistTools.MeasureDaxKind, table, name, dax);
}
