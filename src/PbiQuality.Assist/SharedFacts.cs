using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Report;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.ReportLayout;

namespace PbiQuality.Assist;

// The fields of the answers, all of them. Each one is in SharedWithClaude.Goes: a new field needs a line there first (CLAUDE.md rule 1). What is null is not sent.

internal sealed record SharedTable(string Name, string? Kind, bool? IsHidden, bool? HasSecurityFilter, string? Description);

internal sealed record SharedColumn(string Table, string Name, string Type, bool? IsHidden, string? Dax, string? Format, string? Folder, string? Description);

internal sealed record SharedCalculationItem(string Table, string Name, string Dax, string? FormatDax);

internal sealed record SharedRelationship(string From, string To, string Cardinality, bool? FiltersBothWays, bool? IsInactive);

internal sealed record SharedMeasureName(string Table, string Name);

internal sealed record SharedReport(string Name, bool WasRead, bool? HasUnreadParts);

internal sealed record SharedPage(string? Report, string Name, IReadOnlyList<string>? VisualTypes);

internal sealed record SharedMeasure(
    string Table, string Name, string? Type, bool? HasError, bool? IsHidden, string? Format, string? Folder, string? Description, string Dax, string? FormatDax,
    string? DetailRowsDax, string? KpiTargetDax, string? KpiStatusDax, string? KpiTrendDax, IReadOnlyList<string>? UsedBy, IReadOnlyList<string>? Pages, int? Visuals);

internal sealed record SharedNotFound(string Name);

internal sealed record SharedScore(string Name, int? Score, string? Band);

internal sealed record SharedDeduction(string Rule, string Title, int Points);

internal sealed record SharedRule(string Rule, string Severity, string Title, string Why, string HowToFix, string? Example, string? Reference);

internal sealed record SharedFinding(
    string Rule, string? ObjectType, string? Table, string? Name, string? Detail, IReadOnlyList<string>? Members, IReadOnlyList<string>? VisualTypes, string? Dax);

internal sealed record SharedProposal(
    string Id, int Revision, ProposalStatus Status, string Kind, string Table, string? Name, IReadOnlyList<string>? Warnings,
    int? DependentMeasures, IReadOnlyList<string>? UsedBy, IReadOnlyList<string>? Pages, int? Visuals, bool? UsageIsComplete);

/// <summary>The only place where what the window read becomes what Claude reads.</summary>
internal sealed class SharedFacts
{
    /// <summary>Of a proposal: with many of them over the same base measure, the names would be repeated by the thousand. The total goes too.</summary>
    private const int MaxUsers = 100;

    private const string Withheld = "Esta descrição não é enviada: parece ter uma senha.";

    private readonly ModelSnapshot _model;
    private readonly UsageAnalysis? _usage;
    private readonly ReportFacts _facts;
    private readonly ReportLabels _labels;
    private readonly Lazy<UsageAnalysis> _uses;
    private readonly Lazy<ILookup<string, string>> _items;

    public SharedFacts(ReportFacts facts)
    {
        _facts = facts;
        _model = facts.Model;
        _usage = facts.Usage is { Reports.Count: > 0 } ? facts.Usage : null;
        _labels = new ReportLabels(facts.Usage);
        _uses = new(() => facts.Usage ?? UsageAnalyzer.Analyze(facts.Model, [], [])); // who uses whom is known without a report too
        _items = new(() => ProposalEffects.CitedByItems(facts.Model).ToLookup(c => c.Measure, c => c.Item, StringComparer.OrdinalIgnoreCase));
    }

    public ReportFacts Facts => _facts;

    /// <summary>Without the folder, even if it came with one.</summary>
    public static string FileNameOf(ReportFacts facts) => PlainText.Clip(facts.FileName.Split('\\', '/')[^1], 260);

    /// <summary>Null when no report was read: then nothing is said about pages.</summary>
    public bool? UsageIsComplete => _usage is null ? null : ProposalEffects.IsComplete(_facts.Usage);

    public IEnumerable<SharedTable> Tables()
    {
        var filtered = _model.Roles.SelectMany(r => r.TablePermissions).Where(p => !string.IsNullOrWhiteSpace(p.FilterExpression)).Select(p => p.Table)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The rule PQ001 looks for passwords there too: Power Query keeps the same text.
        var withPassword = (_model.Queries ?? []).Where(q => q.Hits.Any(h => h is { Kind: QueryHitKind.Secret, Place: SecretPlace.Description })).Select(q => q.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _model.UserTables().Select(t => new SharedTable(t.Name, KindOf(t.Kind), Yes(t.IsHidden), Yes(filtered.Contains(t.Name)),
            withPassword.Contains(t.Name) ? Withheld : DescriptionOf(t.Description)));
    }

    public IEnumerable<SharedColumn> Columns() => _model.UserTables().SelectMany(t => t.Columns).Select(c => new SharedColumn(
        c.Table, c.Name, c.DataType, Yes(c.IsHidden), c.Kind == ColumnKind.Calculated ? Some(c.Expression) : null, Some(c.FormatString), Some(c.DisplayFolder), DescriptionOf(c.Description)));

    public IEnumerable<SharedCalculationItem> CalculationItems() =>
        _model.UserTables().SelectMany(t => t.CalculationItems).Select(i => new SharedCalculationItem(i.Table, i.Name, i.Expression, Some(i.FormatStringExpression)));

    public IEnumerable<SharedRelationship> Relationships() => _model.UserRelationships().Select(r => new SharedRelationship(
        $"{r.FromTable}[{r.FromColumn}]", $"{r.ToTable}[{r.ToColumn}]", $"{Side(r.FromCardinality)}_to_{Side(r.ToCardinality)}", Yes(r.IsBidirectional), Yes(!r.IsActive)));

    public IEnumerable<SharedMeasureName> MeasureNames() => Measures(null, null).Select(m => new SharedMeasureName(m.Table, m.Name));

    /// <summary>For one that could not be read, only that: why may have its path.</summary>
    public IEnumerable<SharedReport> Reports() => (_facts.Usage?.Reports ?? []).Select(r => new SharedReport(_labels.Of(r.Path), true, Yes(r.UnreadableParts > 0 || r.MeasuresUnreadable)))
        .Concat((_facts.Usage?.Failed ?? []).Select(f => new SharedReport(_labels.Of(f.Path), false, null)));

    public IEnumerable<SharedPage> Pages()
    {
        var reports = _facts.Usage?.Reports ?? [];
        return reports.SelectMany(r => r.Pages.Select(p => new SharedPage(reports.Count > 1 ? _labels.Of(r.Path) : null, p.Name, Some(CountByType(p.DataVisuals)))));
    }

    public IEnumerable<MeasureSnapshot> Measures(string? table, IReadOnlySet<string>? names) =>
        _model.UserTables().Where(t => table is null || string.Equals(t.Name, table, StringComparison.OrdinalIgnoreCase))
            .SelectMany(t => t.Measures).Where(m => names is null || names.Contains(m.Name));

    /// <summary>Who uses it and where it is, as "Não usados" shows. Of its error, only that there is one.</summary>
    public SharedMeasure Measure(MeasureSnapshot m)
    {
        var usage = _uses.Value.Find(ObjectTypes.Measure, m.Table, m.Name);
        return new(m.Table, m.Name, Some(m.DataType), Yes(m.ErrorMessage is not null), Yes(m.IsHidden), Some(m.FormatString), Some(m.DisplayFolder), DescriptionOf(m.Description),
            m.Expression, Some(m.FormatStringExpression), Some(m.DetailRowsExpression), Some(m.KpiTargetExpression), Some(m.KpiStatusExpression), Some(m.KpiTrendExpression),
            Some([.. (usage?.ReferencedBy ?? []).Select(o => o.ObjectType == ObjectTypes.Table ? o.Name : $"{o.Table}[{o.Name}]"), .. _items.Value[m.Name]]),
            _usage is null ? null : usage?.Locations.Select(_labels.PageOf).OfType<string>().Distinct().ToList() ?? [],
            _usage is null ? null : usage?.Locations.Where(l => l.Source is UsageSource.Visual or UsageSource.VisualFilter).Select(l => (l.Report, l.Page, l.Visual)).Distinct().Count() ?? 0);
    }

    public IEnumerable<SharedScore> Scores() => _facts.Score is not { } score ? []
        : [new("Geral", score.Overall, score.Band is { } band ? Labels.Band(band) : null), .. score.Categories.Select(c => new SharedScore(Labels.Category(c.Category), c.Score, c.Band is { } b ? Labels.Band(b) : null))];

    public IEnumerable<SharedDeduction> Deductions() => (_facts.Score?.Reasons ?? []).Select(r => new SharedDeduction(r.RuleId, r.Title, r.Points));

    public IEnumerable<SharedRule> RulesOf(IReadOnlyList<Finding> findings)
    {
        var found = findings.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        return RuleCatalog.All.Select(r => r.Info).Where(r => found.Contains(r.Id)).Select(r => new SharedRule(
            r.Id, Labels.Group(r.Kind, r.Severity), r.Singular, r.Why, r.Fix, r.Example, r.Reference));
    }

    public IEnumerable<SharedFinding> Findings(IReadOnlyList<Finding> findings)
    {
        var shared = new SharedFindings(_model, _facts.Usage);
        return findings.Select(shared.Share);
    }

    public static SharedProposal Proposal(Proposal p)
    {
        var kind = p.Change switch
        {
            ProposedChange.Measure => AssistTools.NewMeasureKind,
            ProposedChange.Dax => AssistTools.MeasureDaxKind,
            ProposedChange.Text text => AssistTools.TextKinds.First(k => k.Value == text.Change.Property).Key,
            _ => "",
        };
        return new(p.Id, p.Revision, p.Status, kind, p.Change.Table, Some(p.Change.Name), Some(p.Warnings),
            p.Impact?.Measures.Count, Some(p.Impact?.Measures.Take(MaxUsers).ToList()), Some(p.Impact?.Pages), p.Impact?.Visuals, p.Impact?.IsComplete);
    }

    /// <summary>Free text, where someone may have written a password.</summary>
    private static string? DescriptionOf(string? text) => PlainText.MayHaveSecret(text) ? Withheld : Some(text);

    private static string? KindOf(TableKind kind) => kind switch
    {
        TableKind.Calculated => "calculated",
        TableKind.CalculationGroup => "calculation_group",
        TableKind.FieldParameter => "field_parameter",
        _ => null,
    };

    private static string Side(string cardinality) => cardinality == "Many" ? "many" : "one";

    private static List<string> CountByType(IReadOnlyList<string> visuals) =>
        visuals.GroupBy(v => v, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}: {g.Count()}").ToList();

    private static bool? Yes(bool value) => value ? true : null;
    private static string? Some(string? text) => string.IsNullOrEmpty(text) ? null : text;
    private static IReadOnlyList<string>? Some(IReadOnlyList<string>? list) => list is null or [] ? null : list;
}
