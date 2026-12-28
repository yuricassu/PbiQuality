using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Overview;

/// <summary>Area of the app an observation points to (the page that shows the details).</summary>
public enum ObservationArea
{
    Model,
    Tables,
    Measures,
    Relationships,
    /// <summary>Objects not used by the report (phase 2).</summary>
    Usage,
    /// <summary>The rules page (phase 3).</summary>
    Rules,
    /// <summary>The Power Query page.</summary>
    Queries,
}

/// <summary>One line of the overview: a rule with findings, summarized.</summary>
public sealed record Observation(Severity Severity, string Title, string Detail, ObservationArea Area)
{
    /// <summary>Rule this line summarizes, to open it on the rules page.</summary>
    public string? RuleId { get; init; }

    public FindingKind Kind { get; init; } = FindingKind.Problem;
}

/// <summary>Overview lines, computed from the rules (single source of truth for problems).</summary>
public static class Observations
{
    private const int MaxNamesInDetail = 3;

    public static IReadOnlyList<Observation> From(ModelSnapshot snapshot, UsageAnalysis? usage = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return From(RuleSummary.From(RuleEngine.Run(new RuleContext(snapshot, usage))));
    }

    public static IReadOnlyList<Observation> From(IEnumerable<RuleSummary> summaries) =>
        summaries.Select(s => new Observation(s.Rule.Severity, s.Title, Detail(s), AreaOf(s)) { RuleId = s.Rule.Id, Kind = s.Rule.Kind }).ToList();

    /// <summary>"[a], [b], [c] e mais 2" or, for one model-wide finding, its detail.</summary>
    public static string Detail(RuleSummary s)
    {
        if (s.Count == 1 && s.Findings[0].Target?.ObjectType == ObjectTypes.Model) return s.Findings[0].Detail;
        return Names(s.Findings.Select(f => Display(f.Target, f.Members)));
    }

    /// <summary>A finding about a group of measures has the names of all of them: "[a], [b], [c] e mais 2".</summary>
    public static string Display(ObjectRef? target, IReadOnlyList<string>? members) =>
        IsGroup(target, members) ? Names(members!) : Display(target);

    /// <summary>Measures with the same DAX. The other findings with members are about a table or the whole model.</summary>
    public static bool IsGroup(ObjectRef? target, IReadOnlyList<string>? members) => members is not null && target?.ObjectType == ObjectTypes.Measure;

    public static string Display(ObjectRef? target) => target switch
    {
        null => "",
        { ObjectType: ObjectTypes.Measure } => $"[{target.Name}]",
        { ObjectType: ObjectTypes.Table or ObjectTypes.Relationship or ObjectTypes.Model } => target.Name,
        { ObjectType: ObjectTypes.Page, Table: not null } => $"{target.Name} ({target.Table})", // two reports may have a page with this name
        { Table: null } => target.Name,
        _ => $"{target.Table}[{target.Name}]",
    };

    private static ObservationArea AreaOf(RuleSummary s)
    {
        if (s.Findings[0].Target?.ObjectType == ObjectTypes.Page) return ObservationArea.Rules;
        if (s.Rule.Category == Categories.Usage) return ObservationArea.Usage;
        return s.Findings[0].Target?.ObjectType switch
        {
            ObjectTypes.Measure => ObservationArea.Measures,
            ObjectTypes.Column or ObjectTypes.Table => ObservationArea.Tables,
            ObjectTypes.Relationship => ObservationArea.Relationships,
            ObjectTypes.Query => ObservationArea.Queries,
            _ => ObservationArea.Rules,
        };
    }

    private static string Names(IEnumerable<string> names)
    {
        var all = names.Distinct().ToList();
        var shown = string.Join(", ", all.Take(MaxNamesInDetail));
        return all.Count > MaxNamesInDetail ? $"{shown} e mais {all.Count - MaxNamesInDetail}" : shown;
    }

    internal static string Plural(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";
}
