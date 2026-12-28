using System.Collections.Concurrent;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

public static class Categories
{
    public const string Dax = "DAX";
    public const string Model = "MOD";
    public const string Documentation = "DOC";
    public const string Usage = "USO";
}

/// <summary>Static description of a rule. Titles are pt-BR: "<n> medidas sem formato".</summary>
/// <param name="Singular">Title for one object, without the number: "medida sem formato".</param>
/// <param name="Plural">Title for several objects: "medidas sem formato".</param>
/// <param name="Ok">Shown when the rule finds nothing: "Todas as medidas têm formato".</param>
/// <param name="Why">Why it matters (pt-BR, shown in the detail).</param>
/// <param name="Fix">What to do (pt-BR).</param>
/// <param name="Example">Optional DAX example of the fix.</param>
/// <param name="NeedsReport">Evaluated only when the report usage is known.</param>
/// <param name="NeedsAllReports">Not evaluated either while a report of the list could not be read: what only that report uses would be a finding.</param>
/// <param name="Population">The objects the rule examines. <paramref name="Ok"/> is a good point only when there is at least one:
/// "Todas as medidas têm formato" says nothing in a model without measures. It must have every object a finding can be about:
/// the score weighs the findings against it.</param>
/// <param name="Revision">Raised when the rule starts to find something else or changes severity or kind: findings of two
/// revisions are not compared.</param>
/// <param name="Reference">For a rule with a limit: says that the number is a reference and what to do when it does not fit (pt-BR).</param>
/// <param name="NeedsStorage">Evaluated only when the sizes of the tables are known: they arrive after the first results, or never.</param>
/// <param name="NeedsDesktop">Looks at something only the open model has (errors and types of the measures): not evaluated from project files.</param>
/// <param name="ReadsColumnTypes">Looks at the types of the columns, which project files do not always have: see <see cref="RuleContext.Untyped"/>.</param>
/// <param name="ReadsQueries">Looks at the Power Query queries: not evaluated when they were not read, and in part when one could not be understood.</param>
public sealed record RuleInfo(
    string Id,
    string Category,
    Severity Severity,
    string Singular,
    string Plural,
    string Ok,
    string Why,
    string Fix,
    string? Example = null,
    FindingKind Kind = FindingKind.Problem,
    bool NeedsReport = false,
    RulePopulation Population = RulePopulation.Unspecified,
    int Revision = 1,
    bool NeedsAllReports = false,
    string? Reference = null,
    bool NeedsStorage = false,
    bool NeedsDesktop = false,
    bool ReadsColumnTypes = false,
    bool ReadsQueries = false);

public interface IRule
{
    RuleInfo Info { get; }

    /// <summary>One finding per affected object (or one for the whole model).</summary>
    IEnumerable<Finding> Evaluate(RuleContext context);
}

/// <summary>Base class: rules build findings through <see cref="Hit"/>, so every finding carries the rule's data.</summary>
public abstract class Rule : IRule
{
    public abstract RuleInfo Info { get; }
    public abstract IEnumerable<Finding> Evaluate(RuleContext context);

    protected Finding Hit(ObjectRef? target, string detail) =>
        new(Info.Id, Info.Category, Info.Kind, Info.Severity, Info.Singular, detail, target, Info.Fix);

    protected static ObjectRef Measure(MeasureSnapshot m) => new(ObjectTypes.Measure, m.Table, m.Name);
    protected static ObjectRef Column(ColumnSnapshot c) => new(ObjectTypes.Column, c.Table, c.Name);
    protected static ObjectRef Table(TableSnapshot t) => new(ObjectTypes.Table, null, t.Name);
    protected static ObjectRef Relationship(RelationshipSnapshot r) => RelationshipRef(r);
    internal static ObjectRef RelationshipRef(RelationshipSnapshot r) =>
        new(ObjectTypes.Relationship, null, $"{r.FromTable}[{r.FromColumn}] → {r.ToTable}[{r.ToColumn}]");
    protected static ObjectRef WholeModel => new(ObjectTypes.Model, null, "Modelo");

    /// <summary>"a, b, c e mais 2" for the detail of a finding.</summary>
    protected static string NameList(IReadOnlyList<string> names) =>
        names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} e mais {names.Count - 3}";
}

/// <summary>Everything a rule may read. DAX is tokenized once per distinct text and cached.</summary>
public sealed class RuleContext
{
    /// <summary>Shared by every context of one model: runs with and without usage may overlap on worker threads.</summary>
    private sealed class DaxCache
    {
        public readonly ConcurrentDictionary<string, DaxExpression> Items = new(StringComparer.Ordinal);
        public int Parses;
    }

    private readonly DaxCache _dax;

    public RuleContext(ModelSnapshot model, UsageAnalysis? usage = null)
        : this(model, usage, null, new ModelIndex(model), new DaxCache())
    {
    }

    private RuleContext(ModelSnapshot model, UsageAnalysis? usage, StorageSnapshot? storage, ModelIndex index, DaxCache dax)
    {
        Storage = storage;
        Model = model;
        Usage = usage;
        Index = index;
        _dax = dax;
    }

    public ModelSnapshot Model { get; }

    /// <summary>Report usage; null when the report was not read (yet) or not found.</summary>
    public UsageAnalysis? Usage { get; }

    /// <summary>Rows and memory of each table; null when not known (yet).</summary>
    public StorageSnapshot? Storage { get; }

    public ModelIndex Index { get; }

    /// <summary>What is known about the Power Query queries; empty when they were not read.</summary>
    public IReadOnlyList<QueryFacts> Queries => Model.Queries ?? [];

    /// <summary>
    /// Columns whose type the project files do not say (calculated ones, usually). They are neither a number nor a date for the
    /// rules, so the rules that look at types say nothing about them. Always empty for a model open in the Desktop.
    /// </summary>
    public IEnumerable<ColumnSnapshot> Untyped => Model.Source != ModelSource.ProjectFiles ? [] : Index.Tables.SelectMany(t => t.Columns).Where(IsUntyped);

    /// <inheritdoc cref="Untyped"/>
    public bool IsUntyped(ColumnSnapshot? column) => Model.Source == ModelSource.ProjectFiles && column is { DataType: null or "" or "Unknown" };

    /// <summary>How many times an expression was tokenized (for tests of the cache).</summary>
    internal int ParseCount => Volatile.Read(ref _dax.Parses);

    /// <summary>Same model, index and DAX cache, with the report usage.</summary>
    public RuleContext WithUsage(UsageAnalysis? usage) => new(Model, usage, Storage, Index, _dax);

    /// <summary>Same model, usage, index and DAX cache, with the sizes.</summary>
    public RuleContext WithStorage(StorageSnapshot? storage) => new(Model, Usage, storage, Index, _dax);

    /// <summary>
    /// Tokens and calls of an expression. Cached by text only: resolving names depends on where the
    /// expression lives, so it is never cached here.
    /// </summary>
    public DaxExpression Dax(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return DaxExpression.Empty;
        return _dax.Items.GetOrAdd(expression, static (text, cache) =>
        {
            Interlocked.Increment(ref cache.Parses);
            return DaxExpression.Parse(text);
        }, _dax);
    }

    /// <summary>Visible and hidden measures of user tables (auto date tables excluded).</summary>
    public IEnumerable<MeasureSnapshot> Measures => Model.UserTables().SelectMany(t => t.Measures);

    /// <summary>Every DAX expression of the model that can call functions, with its owner table.</summary>
    public IEnumerable<(string Table, string? Expression)> AllExpressions()
    {
        foreach (var t in Model.UserTables())
        {
            yield return (t.Name, t.Expression);
            foreach (var c in t.Columns) yield return (t.Name, c.Expression);
            foreach (var m in t.Measures)
            {
                yield return (t.Name, m.Expression);
                yield return (t.Name, m.FormatStringExpression);
                yield return (t.Name, m.DetailRowsExpression);
                yield return (t.Name, m.KpiTargetExpression);
                yield return (t.Name, m.KpiStatusExpression);
                yield return (t.Name, m.KpiTrendExpression);
            }
            foreach (var i in t.CalculationItems)
            {
                yield return (t.Name, i.Expression);
                yield return (t.Name, i.FormatStringExpression);
            }
        }
        foreach (var p in Model.Roles.SelectMany(r => r.TablePermissions)) yield return (p.Table, p.FilterExpression);
    }
}

/// <summary>A rule that threw: the other rules still run and the UI says which one was not evaluated.</summary>
public sealed record RuleFailure(string RuleId, string Message);

/// <summary>Why a rule of the catalog did not run.</summary>
public enum NotEvaluatedReason
{
    NoReport,
    /// <summary>A report of the list could not be read.</summary>
    NotAllReports,
    /// <summary>The sizes are not known (yet).</summary>
    NoSizes,
    /// <summary>The model was read from project files, and the rule looks at something only the Desktop knows.</summary>
    NeedsDesktop,
    /// <summary>Same, but this model has nothing the rule would look at: nothing is hidden.</summary>
    NothingForDesktop,
    /// <summary>The Power Query queries were not read.</summary>
    NoQueries,
}

public sealed record NotEvaluatedRule(RuleInfo Rule, NotEvaluatedReason Reason);

/// <param name="Populations">How many objects each evaluated rule examined (<see cref="RuleInfo.Population"/>). A rule whose
/// count failed is missing. Null for runs built by hand: every rule then counts as having something to evaluate.</param>
public sealed record RuleRun(
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<RuleFailure> Failures,
    IReadOnlyList<RuleInfo> Evaluated,
    IReadOnlyDictionary<string, int>? Populations = null)
{
    /// <summary>
    /// Rules that ran, found nothing and whose population count threw: not praised, and the report says why.
    /// A rule with findings is not listed: it would not be praised anyway.
    /// </summary>
    public IReadOnlyList<RuleFailure> Uncounted { get; init; } = [];

    /// <summary>Rules that were skipped, and why. Not the ones that threw (<see cref="Failures"/>).</summary>
    public IReadOnlyList<NotEvaluatedRule> NotEvaluated { get; init; } = [];

    /// <summary>
    /// Rules that ran without knowing the type of <see cref="UntypedColumns"/> columns, or with <see cref="UnreadableQueries"/>: their findings hold, but finding nothing
    /// proves nothing, so they are never praised.
    /// </summary>
    public IReadOnlyList<RuleInfo> PartlyEvaluated { get; init; } = [];

    /// <inheritdoc cref="RuleContext.Untyped"/>
    public int UntypedColumns { get; init; }

    /// <summary>Power Query queries whose text could not be understood.</summary>
    public int UnreadableQueries { get; init; }

    /// <summary>Findings the user accepted (<see cref="IgnoreFilter"/>): not in <see cref="Findings"/>, not in the score.</summary>
    public IReadOnlyList<IgnoredHit> Ignored { get; init; } = [];

    /// <summary>Accepted findings about something that changed since (the DAX, or one more object): back in <see cref="Findings"/>, with the old reason here.</summary>
    public IReadOnlyList<IgnoredHit> Reopened { get; init; } = [];

    /// <summary>Accepted findings that do not show up any more (fixed, renamed without an id or deleted).</summary>
    public IReadOnlyList<IgnoredFinding> NoLongerFound { get; init; } = [];

    /// <summary>The run as if nothing had been ignored: what the second score is made of (the findings lose their order).</summary>
    public RuleRun IncludingIgnored() => Ignored.Count == 0 ? this
        : this with { Findings = [.. Findings, .. Ignored.Select(i => i.Finding)], Ignored = [], Reopened = [], NoLongerFound = [] };

    /// <summary>
    /// The rule examined at least one object. Unknown (count failed or population not declared) counts as no:
    /// a rule that found nothing is praised only when it had something to look at.
    /// </summary>
    public bool HasSomethingToEvaluate(string ruleId) =>
        Populations is null || (Populations.TryGetValue(ruleId, out var count) && count > 0);
}

public static class RuleEngine
{
    private static readonly IComparer<Finding> Order = Comparer<Finding>.Create((a, b) =>
    {
        var c = b.Severity.CompareTo(a.Severity);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.RuleId, b.RuleId);
        if (c != 0) return c;
        return string.Compare(a.Target?.ToString(), b.Target?.ToString(), StringComparison.CurrentCultureIgnoreCase);
    });

    /// <summary>Runs the rules; rules that need the report are skipped when the usage is unknown (or, for some, incomplete).</summary>
    public static RuleRun Run(RuleContext context, IEnumerable<IRule>? rules = null)
    {
        var findings = new List<Finding>();
        var failures = new List<RuleFailure>();
        var evaluated = new List<RuleInfo>();
        var populations = new Dictionary<string, int>(StringComparer.Ordinal);
        var uncounted = new List<RuleFailure>();
        var notEvaluated = new List<NotEvaluatedRule>();
        var untyped = context.Untyped.Count();
        var unreadable = context.Queries.Count(q => !q.IsReadable);

        foreach (var rule in rules ?? RuleCatalog.All)
        {
            if (WhyNot(rule.Info, context) is { } reason)
            {
                notEvaluated.Add(new NotEvaluatedRule(rule.Info, reason));
                continue;
            }
            List<Finding> hits;
            try
            {
                // Materialized first: a rule that throws halfway through must not leave half of its findings behind.
                hits = rule.Evaluate(context).ToList();
                findings.AddRange(hits);
                evaluated.Add(rule.Info);
            }
            catch (Exception ex)
            {
                failures.Add(new RuleFailure(rule.Info.Id, ex.Message));
                continue;
            }

            // Counted apart: a count that fails only hides the rule's "Ok", its findings stay.
            try
            {
                if (PopulationCounter.Count(rule.Info.Population, context) is { } count) populations[rule.Info.Id] = count;
            }
            catch (Exception ex)
            {
                // Unknown population: no good point for this rule; worth saying only when it found nothing.
                if (hits.Count == 0) uncounted.Add(new RuleFailure(rule.Info.Id, ex.Message));
            }
        }

        findings.Sort(Order);
        return new RuleRun(findings, failures, evaluated, populations)
        {
            Uncounted = uncounted,
            NotEvaluated = notEvaluated,
            UntypedColumns = untyped,
            UnreadableQueries = unreadable,
            PartlyEvaluated = evaluated.Where(r => (untyped > 0 && r.ReadsColumnTypes) || (unreadable > 0 && r.ReadsQueries)).ToList(),
        };
    }

    private static NotEvaluatedReason? WhyNot(RuleInfo rule, RuleContext context)
    {
        var fromFiles = context.Model.Source == ModelSource.ProjectFiles;
        // First: with the report read, these would still not run.
        if (fromFiles && (rule.NeedsDesktop || (rule.NeedsStorage && context.Storage is null)))
            return MayHideSomething(rule, context) ? NotEvaluatedReason.NeedsDesktop : NotEvaluatedReason.NothingForDesktop;
        if (rule.ReadsQueries && context.Model.Queries is null) return NotEvaluatedReason.NoQueries;
        if (rule.NeedsReport && context.Usage is null) return NotEvaluatedReason.NoReport;
        if (rule.NeedsAllReports && context.Usage is not { IsComplete: true }) return NotEvaluatedReason.NotAllReports;
        if (rule.NeedsStorage && context.Storage is null) return NotEvaluatedReason.NoSizes;
        return null;
    }

    /// <summary>Whether the Desktop could show a finding of this rule in this model.</summary>
    private static bool MayHideSomething(RuleInfo rule, RuleContext context) => rule.Id switch
    {
        "DAX008" => context.Measures.Any(),
        "DOC002" => context.Measures.Any(MeasureWithoutFormat.IsPending),
        "MOD011" => context.Index.Tables.SelectMany(t => t.Columns).Any(c => c.Kind == ColumnKind.Calculated),
        _ => true,
    };
}

/// <summary>Findings of one rule, as shown in the UI ("6 medidas sem formato").</summary>
public sealed record RuleSummary(RuleInfo Rule, IReadOnlyList<Finding> Findings)
{
    public int Count => Findings.Count;

    /// <summary>What the rule examined, for the size of the problem; null when not known.</summary>
    public int? Population { get; init; }

    public string Title => Count == 1 && Findings[0].Target?.ObjectType == ObjectTypes.Model
        ? Capitalize(Rule.Singular)
        : $"{Count} {(Count == 1 ? Rule.Singular : Rule.Plural)}";

    public static IReadOnlyList<RuleSummary> From(RuleRun run)
    {
        var byRule = run.Findings.GroupBy(f => f.RuleId).ToDictionary(g => g.Key, g => (IReadOnlyList<Finding>)g.ToList());
        return run.Evaluated
            .Where(r => byRule.ContainsKey(r.Id))
            .Select(r => new RuleSummary(r, byRule[r.Id]) { Population = run.Populations?.TryGetValue(r.Id, out var all) == true ? all : null })
            .OrderByDescending(s => s.Rule.Kind == FindingKind.Problem)
            .ThenByDescending(s => s.Rule.Severity)
            .ThenByDescending(s => s.Count)
            .ThenBy(s => s.Rule.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
