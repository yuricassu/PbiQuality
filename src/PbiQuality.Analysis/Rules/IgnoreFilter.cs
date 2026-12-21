using System.Security.Cryptography;
using System.Text;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

/// <summary>A finding together with the user's decision about it.</summary>
public sealed record IgnoredHit(Finding Finding, IgnoredFinding Entry);

/// <summary>
/// Takes what the user decided to accept out of the findings of a run, without losing it: the app, the score and the
/// HTML report all read the same filtered run, and each can still say what was left out.
/// </summary>
public static class IgnoreFilter
{
    /// <summary>Critical findings are never ignored: they are facts (a measure with an error, a broken visual).</summary>
    public static bool CanIgnore(Finding finding) => finding.Severity != Severity.Error && finding.Target is not null;

    /// <summary>The decisions to keep for these findings. The context must be of the model the findings came from.</summary>
    public static IReadOnlyList<IgnoredFinding> Create(IEnumerable<Finding> findings, RuleContext context, string reason, DateTime when)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        var objects = new ModelObjects(context);
        return findings.Select(f => !CanIgnore(f)
            ? throw new ArgumentException($"A finding of {f.RuleId} cannot be ignored.", nameof(findings))
            : new IgnoredFinding(f.RuleId, f.Target!, reason.Trim(), when)
            {
                ObjectId = objects.IdOf(f.Target!),
                DaxSignature = objects.SignatureFor(f),
                Members = f.Members,
            }).ToList();
    }

    /// <summary>Adds decisions to a list: a new one takes the place of the old one about the same finding.</summary>
    public static IReadOnlyList<IgnoredFinding> Merge(IReadOnlyList<IgnoredFinding> existing, IReadOnlyList<IgnoredFinding> added) =>
        [.. Without(existing, added), .. added];

    /// <summary>Takes decisions out of a list, recognizing them as <see cref="Apply"/> does.</summary>
    public static IReadOnlyList<IgnoredFinding> Without(IReadOnlyList<IgnoredFinding> existing, IReadOnlyList<IgnoredFinding> removed)
    {
        var gone = new Index(removed);
        return existing.Where(e => gone.Find(e.RuleId, e.Target, e.ObjectId).Count == 0).ToList();
    }

    /// <param name="run">The run as the engine returned it (never one already filtered).</param>
    public static RuleRun Apply(RuleRun run, RuleContext context, IReadOnlyList<IgnoredFinding> entries)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(context);
        if (entries.Count == 0) return run;

        var objects = new ModelObjects(context);
        var index = new Index(entries);
        var active = new List<Finding>();
        var ignored = new List<IgnoredHit>();
        var reopened = new List<IgnoredHit>();
        var used = new HashSet<IgnoredFinding>(ReferenceEqualityComparer.Instance);

        foreach (var finding in run.Findings)
        {
            var found = CanIgnore(finding) ? index.Find(finding.RuleId, finding.Target!, objects.IdOf(finding.Target!)) : [];
            if (found.Count == 0)
            {
                active.Add(finding);
                continue;
            }

            used.UnionWith(found);
            if (found.FirstOrDefault(e => StillHolds(e, finding, objects)) is { } entry)
            {
                ignored.Add(new IgnoredHit(finding, entry));
            }
            else
            {
                // The decision was about something else: the finding counts again, and the old reason stays at hand.
                active.Add(finding);
                reopened.Add(new IgnoredHit(finding, found[^1]));
            }
        }

        // Only a rule that ran can say its finding is gone (report rules wait for the report).
        var ran = run.Evaluated.Where(r => r.Severity != Severity.Error).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return run with
        {
            Findings = active,
            Ignored = ignored,
            Reopened = reopened,
            NoLongerFound = entries.Where(e => ran.Contains(e.RuleId) && !used.Contains(e)).ToList(),
        };
    }

    /// <summary>The DAX is the one accepted, and no object joined the ones accepted (fewer is fine).</summary>
    private static bool StillHolds(IgnoredFinding entry, Finding finding, ModelObjects objects) =>
        (entry.DaxSignature is null || entry.DaxSignature == objects.SignatureFor(finding))
        && (entry.Members is null || finding.Members is null
            || finding.Members.All(entry.Members.ToHashSet(StringComparer.OrdinalIgnoreCase).Contains));

    /// <summary>Decisions by object: by id when both sides have one, otherwise by name. An object deleted and created again has another id.</summary>
    private sealed class Index
    {
        private readonly ILookup<(string, string, string), IgnoredFinding> _byId;
        private readonly ILookup<(string, string, string, string), IgnoredFinding> _byName;

        public Index(IReadOnlyList<IgnoredFinding> entries)
        {
            _byId = entries.Where(e => e.ObjectId is not null).ToLookup(e => IdKey(e.RuleId, e.Target, e.ObjectId!));
            _byName = entries.ToLookup(e => NameKey(e.RuleId, e.Target));
        }

        public IReadOnlyList<IgnoredFinding> Find(string ruleId, ObjectRef target, string? id)
        {
            var byName = _byName[NameKey(ruleId, target)];
            return id is null ? byName.ToList() : [.. _byId[IdKey(ruleId, target, id)], .. byName.Where(e => e.ObjectId is null)];
        }

        private static (string, string, string) IdKey(string rule, ObjectRef o, string id) => (rule, o.ObjectType, id.ToUpperInvariant());

        private static (string, string, string, string) NameKey(string rule, ObjectRef o) =>
            (rule, o.ObjectType, (o.Table ?? "").ToUpperInvariant(), o.Name.ToUpperInvariant());
    }

    /// <summary>
    /// Ids of the objects of one model (the lineage tag, or the name of a relationship: a GUID the user never sees)
    /// and the DAX each one has. Built once per call: there may be thousands of findings.
    /// </summary>
    private sealed class ModelObjects
    {
        private readonly RuleContext _context;
        private readonly Dictionary<ObjectRef, string> _ids = [];
        private readonly Lazy<ILookup<ObjectRef, string?>> _dax;

        public ModelObjects(RuleContext context)
        {
            _context = context;
            _dax = new(() => DaxSources.All(context).ToLookup(s => s.Target, s => s.Dax));
            foreach (var t in context.Model.UserTables())
            {
                Add(new ObjectRef(ObjectTypes.Table, null, t.Name), t.LineageTag);
                foreach (var c in t.Columns) Add(new ObjectRef(ObjectTypes.Column, t.Name, c.Name), c.LineageTag);
                foreach (var m in t.Measures) Add(new ObjectRef(ObjectTypes.Measure, t.Name, m.Name), m.LineageTag);
            }
            foreach (var r in context.Model.UserRelationships()) Add(Rule.RelationshipRef(r), r.Name);
        }

        public string? IdOf(ObjectRef target) => _ids.GetValueOrDefault(target);

        public string? SignatureFor(Finding finding)
        {
            if (finding.Category != Categories.Dax || finding.Target is null) return null;
            var text = new StringBuilder();
            foreach (var dax in _dax.Value[finding.Target])
            {
                foreach (var token in _context.Dax(dax).Tokens)
                {
                    // As the formatter compares: the case of functions and keywords means nothing, the rest does.
                    text.Append(token.Kind == DaxTokenKind.Identifier ? token.Text.ToUpperInvariant() : token.Text).Append('\u0001');
                }
                text.Append('\u0002');
            }
            return text.Length == 0 ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        private void Add(ObjectRef target, string? id)
        {
            if (!string.IsNullOrWhiteSpace(id)) _ids.TryAdd(target, id);
        }
    }
}
