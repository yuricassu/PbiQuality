using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.History;

/// <summary>Why the two scores say nothing about each other. When there is more than one reason, the first one is told.</summary>
public enum ScoreGap
{
    None,

    /// <summary>The calculation of the score changed with the version of the tool.</summary>
    CalculationChanged,

    /// <summary>One of the readings has no score.</summary>
    NoScore,

    ReportNotReadNow,
    ReportNotReadThen,

    /// <summary>The usage of the two readings came from different reports.</summary>
    OtherReport,

    /// <summary>The same report, with parts that could be read in only one of the readings.</summary>
    ReportPartlyRead,

    /// <summary>A rule failed or had nothing to evaluate in one of the readings, or changed with the version of the tool.</summary>
    OtherRules,
}

/// <summary>What changed from one reading of a file to another.</summary>
public sealed record ReadingComparison(Reading Previous, Reading Current)
{
    /// <summary>In the current reading and not in the previous one, not even ignored.</summary>
    public required IReadOnlyList<FindingKey> New { get; init; }

    /// <summary>The object is still there and the problem is not.</summary>
    public required IReadOnlyList<FindingKey> Resolved { get; init; }

    /// <summary>The problem went away with its object.</summary>
    public required IReadOnlyList<FindingKey> Removed { get; init; }

    /// <summary>Counted before, accepted by the user now.</summary>
    public required IReadOnlyList<FindingKey> Ignored { get; init; }

    /// <summary>Accepted before, counting again now.</summary>
    public required IReadOnlyList<FindingKey> Restored { get; init; }

    /// <summary>Rules that ran in only one of the readings, or not on the same terms: nothing is said about their findings.</summary>
    public required IReadOnlyList<string> NotCompared { get; init; }

    public required ScoreGap Gap { get; init; }

    /// <summary>Points gained (or lost); null when the scores cannot be compared (<see cref="Gap"/>).</summary>
    public int? ScoreChange => Gap == ScoreGap.None ? Current.Score - Previous.Score : null;

    public bool SameFindings => New.Count + Resolved.Count + Removed.Count + Ignored.Count + Restored.Count == 0;

    /// <summary>"Sem mudança": the scores can be compared, and neither they nor the findings changed.</summary>
    public bool IsSame => SameFindings && ScoreChange == 0;
}

/// <summary>Compares two readings of the same file. Only calls "resolved" what was looked for again and not found.</summary>
public static class ReadingComparer
{
    /// <summary>Its findings are about fields the model does not have: the object being missing is the problem, not its end.</summary>
    private const string MissingFieldRule = "USO005";

    /// <summary>
    /// The earlier reading worth comparing with: the most recent one that can be compared and is different, then one that is
    /// equal ("sem mudança desde"), then the most recent. One reading without the report does not hide the ones before it.
    /// </summary>
    /// <param name="readings">Oldest first.</param>
    /// <returns>Null when there is no earlier reading.</returns>
    public static Reading? Baseline(IReadOnlyList<Reading> readings, Reading current, RuleContext context)
    {
        ArgumentNullException.ThrowIfNull(readings);
        Reading? equal = null;
        foreach (var reading in readings.Reverse())
        {
            var comparison = Compare(reading, current, context);
            if (comparison.Gap != ScoreGap.None) continue;
            if (!comparison.IsSame) return reading;
            equal ??= reading;
        }
        return equal ?? readings.LastOrDefault();
    }

    /// <param name="context">The model of the current reading: tells a fixed object from a deleted one.</param>
    public static ReadingComparison Compare(Reading previous, Reading current, RuleContext context)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(context);

        var catalog = RuleCatalog.All.ToDictionary(r => r.Info.Id, r => r.Info, StringComparer.Ordinal);
        var then = previous.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var now = current.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var sameReport = SamePath(previous.ReportPath, current.ReportPath) && previous.ReportUnreadableParts == current.ReportUnreadableParts;

        bool IsCompared(string rule) =>
            then.TryGetValue(rule, out var a) && now.TryGetValue(rule, out var b) && ScoreRules.IsSameRule(a, b, context.Model)
            && a.Population is null == b.Population is null // counted in only one of them: the points are not on the same terms
            && catalog.TryGetValue(rule, out var info) && (!info.NeedsReport || sameReport);

        var notCompared = then.Keys.Union(now.Keys, StringComparer.Ordinal).Where(r => !IsCompared(r))
            .Order(StringComparer.Ordinal).ToList();
        IEnumerable<FindingKey> Of(IReadOnlyList<FindingKey> keys) => keys.Where(k => IsCompared(k.RuleId));

        var objects = new ModelObjects(context);
        var oldIds = previous.Findings.Concat(previous.Ignored).Where(k => k.ObjectId is not null)
            .Select(k => IdKey(k.Target, k.ObjectId!)).ToHashSet();
        var counting = new Index(Of(current.Findings), objects, oldIds);
        var accepted = new Index(Of(current.Ignored), objects, oldIds);
        // An object that already existed and took the name of a deleted one does not stand for it.
        bool StillThere(FindingKey key) => objects.Exists(key.Target, key.ObjectId)
            && (key.ObjectId is null || objects.KnowsId(key.Target, key.ObjectId)
                || objects.IdOf(key.Target) is not { } taker || !oldIds.Contains(IdKey(key.Target, taker)));

        var known = new HashSet<FindingKey>();
        List<FindingKey> resolved = [], removed = [], ignored = [], restored = [];

        var isUnknown = false; // a query that can no longer be read: its problem is neither here nor gone
        foreach (var key in Of(previous.Findings))
        {
            if (counting.Find(key) is { } same) known.Add(same);
            else if (accepted.Find(key) is { } hit) ignored.Add(hit);
            else if (!objects.CanTell(key.RuleId, key.Target)) isUnknown = true;
            else if (key.RuleId == MissingFieldRule || StillThere(key)) resolved.Add(key);
            else removed.Add(key);
        }
        foreach (var key in Of(previous.Ignored))
        {
            if (counting.Find(key) is { } back && known.Add(back)) restored.Add(back);
        }

        return new ReadingComparison(previous, current)
        {
            New = Of(current.Findings).Where(k => !known.Contains(k)).ToList(),
            Resolved = resolved,
            Removed = removed,
            Ignored = ignored,
            Restored = restored,
            NotCompared = notCompared,
            Gap = GapOf(previous, current, notCompared.Count > 0 || isUnknown),
        };
    }

    /// <summary>
    /// Nothing worth keeping changed: same findings, decisions, rules, sizes, report and score. The date and the version
    /// of the tool do not count.
    /// </summary>
    public static bool SameContent(Reading a, Reading b) =>
        a.ScoreVersion == b.ScoreVersion && a.Score == b.Score && a.ScoreWithIgnored == b.ScoreWithIgnored
        && (a.ReportPath is null ? b.ReportPath is null : SamePath(a.ReportPath, b.ReportPath))
        && a.ReportUnreadableParts == b.ReportUnreadableParts
        && a.Categories.ToHashSet().SetEquals(b.Categories)
        && a.Rules.ToHashSet().SetEquals(b.Rules)
        && a.Findings.ToHashSet().SetEquals(b.Findings)
        && a.Ignored.ToHashSet().SetEquals(b.Ignored);

    private static ScoreGap GapOf(Reading previous, Reading current, bool otherRules) =>
        previous.ScoreVersion != current.ScoreVersion ? ScoreGap.CalculationChanged
        : previous.Score is null || current.Score is null ? ScoreGap.NoScore
        : (previous.ReportPath, current.ReportPath) switch
        {
            (null, null) => otherRules ? ScoreGap.OtherRules : ScoreGap.None,
            (_, null) => ScoreGap.ReportNotReadNow,
            (null, _) => ScoreGap.ReportNotReadThen,
            _ when !SamePath(previous.ReportPath, current.ReportPath) => ScoreGap.OtherReport,
            _ when previous.ReportUnreadableParts != current.ReportUnreadableParts => ScoreGap.ReportPartlyRead,
            _ => otherRules ? ScoreGap.OtherRules : ScoreGap.None,
        };

    private static bool SamePath(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static (string, string) IdKey(ObjectRef o, string id) => (o.ObjectType, id.ToUpperInvariant());

    /// <summary>Finds a finding of the previous reading among the current ones.</summary>
    private sealed class Index
    {
        private readonly ModelObjects _objects;
        private readonly HashSet<(string, string)> _oldIds;
        private readonly ILookup<(string Rule, (string, string) Object), FindingKey> _byId;
        private readonly ILookup<(string, string, string, string), FindingKey> _byName;

        /// <param name="oldIds">What the previous reading knew by id.</param>
        public Index(IEnumerable<FindingKey> keys, ModelObjects objects, HashSet<(string, string)> oldIds)
        {
            (_objects, _oldIds) = (objects, oldIds);
            var list = keys.ToList();
            _byId = list.Where(k => k.ObjectId is not null).ToLookup(k => (k.RuleId, IdKey(k.Target, k.ObjectId!)));
            _byName = list.ToLookup(NameKey);
        }

        public FindingKey? Find(FindingKey old)
        {
            if (old.ObjectId is not null && _byId[(old.RuleId, IdKey(old.Target, old.ObjectId))].FirstOrDefault() is { } same) return same;
            // By name, unless one of the two is known to be another object: the old one is still there under another name,
            // or the new one already existed and took the name.
            var free = old.ObjectId is null || !_objects.KnowsId(old.Target, old.ObjectId);
            return _byName[NameKey(old)].FirstOrDefault(k => k.ObjectId is null || (free && !_oldIds.Contains(IdKey(k.Target, k.ObjectId))));
        }

        private static (string, string, string, string) NameKey(FindingKey k) =>
            (k.RuleId, k.Target.ObjectType, (k.Target.Table ?? "").ToUpperInvariant(), k.Target.Name.ToUpperInvariant());
    }
}
