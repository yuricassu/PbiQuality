using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Dax;
using PbiQuality.ReportLayout;

namespace PbiQuality.Assist;

/// <summary>
/// What a proposal reaches and what the rules would say of the model with it. From the same reading as the pages, and without asking Power BI: the window makes
/// it again after each new reading. One object serves for all the proposals of a reading. In a model of thousands of
/// measures each one takes tenths of a second: not on the thread of the window. It goes to the page and to Claude, except <see cref="OutsideReportsOf"/>.
/// </summary>
public sealed class ProposalEffects
{
    private const int MaxWarnings = 20;

    private readonly ReportFacts _facts;
    private readonly ReportLabels _labels;
    private readonly Lazy<UsageAnalysis> _usage;
    private readonly Lazy<DaxNames> _names;
    private volatile After? _last;
    private readonly Lazy<ILookup<(string Rule, ObjectRef? Target), Finding>> _allNow, _textsNow;

    public ProposalEffects(ReportFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        _facts = facts;
        _labels = new ReportLabels(facts.Usage);
        // Who uses whom is known without a report too.
        _usage = new(() => facts.Usage ?? Analyze(facts.Model));
        _names = new(() => new DaxNames(facts.Model));
        _allNow = new(() => Now(textsOnly: false));
        _textsNow = new(() => Now(textsOnly: true));

        // By object: a big model may have thousands of findings of the same rule. A group is about its first measure, which may be the one that left it.
        ILookup<(string, ObjectRef?), Finding> Now(bool textsOnly) => Run(facts.Model, facts.Usage, textsOnly).ToLookup(KeyOf);
    }

    /// <summary>Every report of the list was read whole: when not, there may be more than what is said.</summary>
    internal static bool IsComplete(UsageAnalysis? usage) =>
        usage is { IsComplete: true, UnreadableParts: 0 } && !usage.Reports.Any(r => r.MeasuresUnreadable);

    /// <summary>
    /// The measures, pages and visuals of "Não usados". A DAX reaches what depends on the measure, directly or not; a format, only where the measure itself is
    /// shown; a new measure, what already cites its name. A DAX is not complete either when a calculation item cites one of them: it may change any visual.
    /// Not said here, since this goes to Claude: that a filter of security does. <see cref="OutsideReportsOf"/> says both. The visuals are at least that many:
    /// two alike on a page, without a title, count as one.
    /// Null for a description or a folder, which change nothing in the reports.
    /// </summary>
    public ProposalImpact? ImpactOf(ProposedChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change switch
        {
            ProposedChange.Dax => Reach(_usage.Value, change.Name, throughMeasures: true),
            ProposedChange.Text { Change.Property: ModelProperty.FormatString } => Reach(_usage.Value, change.Name, throughMeasures: false),
            // A visual or a measure that is broken for the lack of this name.
            ProposedChange.Measure => Reach(AfterOf(change).Usage, change.Name, throughMeasures: true),
            _ => null,
        };
    }

    /// <summary>What the rules would find with the change and do not find now (pt-BR). Not said: that nobody uses a new measure.</summary>
    public IReadOnlyList<string> WarningsOf(ProposedChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var textsOnly = change is ProposedChange.Text;
        var (after, usage) = textsOnly || _facts.Usage is null ? (With(_facts.Model, change), _facts.Usage) : AfterOf(change);
        var now = (textsOnly ? _textsNow : _allNow).Value;
        var shared = new SharedFindings(after, usage);

        var warnings = Run(after, usage, textsOnly).Where(f => !(f.Category == Categories.Usage && IsChanged(f)) && !now[KeyOf(f)].Any(old => SaysTheSame(old, f)))
            .Select(Say).Distinct().ToList();
        return warnings.Count <= MaxWarnings ? warnings : [.. warnings.Take(MaxWarnings), $"E mais {warnings.Count - MaxWarnings} avisos."];

        bool IsChanged(Finding f) => f.Target is { } target && target.ObjectType == TypeOf(change)
            && string.Equals(target.Name, change.Name.Length == 0 ? change.Table : change.Name, StringComparison.OrdinalIgnoreCase)
            && (target.ObjectType != ObjectTypes.Column || string.Equals(target.Table, change.Table, StringComparison.OrdinalIgnoreCase));

        // Of the object that changes, another detail is another problem. A group that lost a measure is not a new one.
        bool SaysTheSame(Finding old, Finding f) => f.Members is { } members ? old.Members is { } others && members.All(m => others.Contains(m, StringComparer.OrdinalIgnoreCase))
            : old.Detail == f.Detail || !IsChanged(f);

        string Say(Finding f)
        {
            var members = shared.Share(f).Members; // only of a rule that was looked at
            var title = char.ToUpperInvariant(f.Title[0]) + f.Title[1..];
            // The type of a new measure is only known after it is written, and a text needs no format.
            if (change is ProposedChange.Measure && f.RuleId == "DOC002" && IsChanged(f)) return $"{title}: só importa se ela for um número ou uma data.";
            var detail = Observations.IsGroup(f.Target, members) ? $"{string.Join(", ", members!.Take(5))}{(members!.Count > 5 ? $" e mais {members.Count - 5}" : "")}." : shared.DetailOf(f);
            var where = IsChanged(f) || f.Target?.ObjectType == ObjectTypes.Model || Observations.IsGroup(f.Target, f.Members) ? "" : $" ({shared.DisplayOf(f)})";
            return detail is null ? $"{title}{where}." : $"{title}{where}: {detail}";
        }
    }

    private static string TypeOf(ProposedChange change) => change switch
    {
        ProposedChange.Text { Change.Property: var property } => ModelChange.KindOf(property) switch
        {
            ModelObjectKind.Column => ObjectTypes.Column,
            ModelObjectKind.Table => ObjectTypes.Table,
            _ => ObjectTypes.Measure,
        },
        _ => ObjectTypes.Measure,
    };

    private static (string, ObjectRef?) KeyOf(Finding f) => (f.RuleId, f.Members is null ? f.Target : null);

    private static IReadOnlyList<Finding> Run(ModelSnapshot model, UsageAnalysis? usage, bool textsOnly) =>
        RuleEngine.Run(new RuleContext(model, usage), RuleCatalog.All.Where(r => !textsOnly || r.Info.Category == Categories.Documentation)).Findings;

    private UsageAnalysis Analyze(ModelSnapshot model) => UsageAnalyzer.Analyze(model, _facts.Usage?.Reports ?? [], _facts.Usage?.Failed ?? []);

    /// <summary>The model with the change, and who uses what in it. The last one is kept: the impact, the warnings and the filters ask for the same.</summary>
    private (ModelSnapshot Model, UsageAnalysis Usage) AfterOf(ProposedChange change)
    {
        if (_last is { } last && ReferenceEquals(last.Change, change)) return (last.Model, last.Usage);
        var model = With(_facts.Model, change);
        var made = _last = new(change, model, Analyze(model));
        return (made.Model, made.Usage);
    }

    private sealed record After(ProposedChange Change, ModelSnapshot Model, UsageAnalysis Usage);

    private ProposalImpact Reach(UsageAnalysis usage, string measure, bool throughMeasures)
    {
        var reached = Reached(usage, measure, throughMeasures);
        var places = reached.SelectMany(o => o.Locations).Where(l => throughMeasures || l.Source != UsageSource.ReportMeasure).ToList();
        if (throughMeasures) places.AddRange(OfReportMeasures(usage, places));

        return new(
            reached.Where(o => o.Object.ObjectType == ObjectTypes.Measure && !Same(o.Object.Name, measure))
                .Select(o => $"{o.Object.Table}[{o.Object.Name}]").Order(StringComparer.OrdinalIgnoreCase).ToList(),
            places.Select(_labels.PageOf).OfType<string>().Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList(),
            places.Where(p => p.Source is UsageSource.Visual or UsageSource.VisualFilter).Select(p => (p.Report, p.Page, p.Visual)).Distinct().Count(),
            IsComplete(_facts.Usage) && !(throughMeasures && ItemsThatCite(reached).Any()));
    }

    /// <summary>The measure and what uses it, directly or not. Without going through other measures, only the field parameters where it can be chosen.</summary>
    private List<ObjectUsage> Reached(UsageAnalysis usage, string measure, bool throughMeasures)
    {
        var seen = new HashSet<ObjectRef>();
        var found = new List<ObjectUsage>();
        if (usage.Find(ObjectTypes.Measure, null, measure) is { } start && seen.Add(start.Object)) found.Add(start);
        for (var i = 0; i < found.Count; i++)
            foreach (var user in found[i].ReferencedBy)
                if ((throughMeasures || IsOfFieldParameter(user)) && seen.Add(user) && usage.Find(user.ObjectType, user.Table, user.Name) is { } next) found.Add(next);
        return found;

        bool IsOfFieldParameter(ObjectRef o) => o.ObjectType != ObjectTypes.Measure
            && _facts.Model.FindTable(o.ObjectType == ObjectTypes.Table ? o.Name : o.Table ?? "") is { Kind: TableKind.FieldParameter };
    }

    /// <summary>
    /// What the model does with the measure, or with one that depends on it, outside of the visuals (pt-BR): a filter of security, which says who sees what, and
    /// the calculation items, which apply to any visual. For the window only: which filter uses it is never sent to Claude (CLAUDE.md rule 1).
    /// </summary>
    public IReadOnlyList<string> OutsideReportsOf(ProposedChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change switch
        {
            ProposedChange.Dax => OutsideReports(Reached(_usage.Value, change.Name, throughMeasures: true)).ToList(),
            ProposedChange.Measure => OutsideReports(Reached(AfterOf(change).Usage, change.Name, throughMeasures: true)).ToList(),
            _ => [],
        };
    }

    /// <summary>
    /// A name that does not exist in the model as it was read, or a circle, also one that goes through a calculated column, which Power BI only sees when it calculates
    /// (pt-BR). For the window, right before a write: when the proposal came, the others were not written yet.
    /// </summary>
    public string? DaxProblemOf(ProposedChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var dax = change switch { ProposedChange.Dax { Edit: var edit } => edit.After, ProposedChange.Measure { Created: var created } => created.Expression, _ => null };
        return dax is null ? null : _names.Value.ProblemOf(dax, change.Name, _ => false);
    }

    private IEnumerable<string> OutsideReports(IReadOnlyList<ObjectUsage> reached)
    {
        var cites = Citing(reached);
        return _facts.Model.Roles.SelectMany(r => r.TablePermissions).Where(p => cites(p.FilterExpression, p.Table)).Select(p => $"Filtro de segurança da tabela {p.Table}").Distinct()
            .Concat(ItemsThatCite(reached).Select(i => $"Item de cálculo {i}"));
    }

    private IEnumerable<string> ItemsThatCite(IReadOnlyList<ObjectUsage> reached)
    {
        var cites = Citing(reached);
        return ItemsOf(_facts.Model).Where(i => cites(i.Dax, i.Table)).Select(i => i.Item).Distinct();
    }

    /// <summary>Whether a DAX of this table cites one of the objects.</summary>
    private Func<string?, string, bool> Citing(IReadOnlyList<ObjectUsage> reached)
    {
        var measures = reached.Where(o => o.Object.ObjectType == ObjectTypes.Measure).Select(o => o.Object.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = reached.Where(o => o.Object.ObjectType != ObjectTypes.Measure).Select(o => o.Object.Table is { } table ? KeyOf(table, o.Object.Name) : KeyOf(o.Object.Name, null)).ToHashSet();
        return (dax, owner) => !string.IsNullOrWhiteSpace(dax) && DaxReferences.Extract(dax).Any(r =>
            others.Contains(KeyOf(r.Table ?? owner, r.Name)) || (MeasureOf(_facts.Model, r, owner) is { } measure && measures.Contains(measure)));

        static (string, string?) KeyOf(string table, string? name) => (table.ToUpperInvariant(), name?.ToUpperInvariant());
    }

    /// <summary>The name of the measure that is cited; null for a table and for a column, which may have the name of a measure.</summary>
    private static string? MeasureOf(ModelSnapshot model, DaxReference cited, string owner) =>
        cited.Name is { } name && model.FindTable(cited.Table ?? owner)?.Columns.Any(c => Same(c.Name, name)) != true ? name : null;

    /// <summary>The measures that calculation items cite: "Não usados" only says that a calculation group does.</summary>
    internal static IEnumerable<(string Measure, string Item)> CitedByItems(ModelSnapshot model) =>
        ItemsOf(model).SelectMany(i => DaxReferences.Extract(i.Dax).Select(r => MeasureOf(model, r, i.Table)).OfType<string>().Select(m => (m.ToUpperInvariant(), i.Item))).Distinct();

    private static IEnumerable<(string Table, string Item, string? Dax)> ItemsOf(ModelSnapshot model) => model.Tables.SelectMany(t =>
        t.CalculationItems.SelectMany(i => new[] { i.Expression, i.FormatStringExpression }.Select(dax => (t.Name, $"{t.Name}[{i.Name}]", (string?)dax)))
            .Append((t.Name, t.Name, t.MultipleOrEmptySelectionExpression)).Append((t.Name, t.Name, t.NoSelectionExpression)));

    /// <summary>A measure created in a report over this model has no visuals of its own in "Não usados", but what it shows changes too.</summary>
    private static List<UsageLocation> OfReportMeasures(UsageAnalysis usage, IReadOnlyList<UsageLocation> places)
    {
        var found = new List<UsageLocation>();
        foreach (var report in usage.Reports)
        {
            var name = usage.Reports.Count + usage.Failed.Count > 1 ? usage.NameOf(report.Path) : null;
            var reached = places.Where(p => p.Source == UsageSource.ReportMeasure && p.Report == name).Select(p => p.Visual ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (reached.Count == 0) continue;
            // One of them may use another.
            for (var before = 0; before != reached.Count;)
            {
                before = reached.Count;
                foreach (var own in report.Measures)
                    if (DaxReferences.Extract(own.Expression).Any(r => r.Name is not null && reached.Contains(r.Name))) reached.Add(own.Name);
            }
            found.AddRange(report.Uses.Where(u => u.Field.Kind == FieldKind.Measure && reached.Contains(u.Field.Name)).Select(u => u.Location with { Report = name }));
        }
        return found;
    }

    /// <summary>The model as it would be. What it changes is not there any more: the model as it is.</summary>
    private static ModelSnapshot With(ModelSnapshot model, ProposedChange change)
    {
        bool Is(string table, string name) => Same(table, change.Table) && Same(name, change.Name);
        return model with { Tables = model.Tables.Select(t => !Same(t.Name, change.Table) ? t : change switch
        {
            ProposedChange.Dax { Edit: var edit } => t with { Measures = [.. t.Measures.Select(m => Is(m.Table, m.Name) ? m with { Expression = edit.After, ErrorMessage = null } : m)] },
            ProposedChange.Measure { Created: var created } => t with { Measures = [.. t.Measures, new MeasureSnapshot
            {
                Table = t.Name, Name = created.Name, Expression = created.Expression, LineageTag = created.LineageTag,
                FormatString = OrNull(created.FormatString), DisplayFolder = OrNull(created.DisplayFolder), Description = OrNull(created.Description),
            }] },
            ProposedChange.Text { Change: var text } => text.Property switch
            {
                ModelProperty.TableDescription => t with { Description = OrNull(text.After) },
                ModelProperty.ColumnDescription => t with { Columns = [.. t.Columns.Select(c => Is(c.Table, c.Name) ? c with { Description = OrNull(text.After) } : c)] },
                _ => t with { Measures = [.. t.Measures.Select(m => !Is(m.Table, m.Name) ? m : text.Property switch
                {
                    ModelProperty.FormatString => m with { FormatString = OrNull(text.After) },
                    ModelProperty.MeasureDisplayFolder => m with { DisplayFolder = OrNull(text.After) },
                    _ => m with { Description = OrNull(text.After) },
                })] },
            },
            _ => t,
        }).ToList() };

        static string? OrNull(string text) => text.Length == 0 ? null : text;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
