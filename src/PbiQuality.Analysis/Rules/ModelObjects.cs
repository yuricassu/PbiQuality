using System.Security.Cryptography;
using System.Text;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Dax;

namespace PbiQuality.Analysis.Rules;

/// <summary>
/// Ids of the objects of one model (the lineage tag, or the name of a relationship: a GUID the user never sees)
/// and the DAX each one has. Built once per call: there may be thousands of findings.
/// </summary>
internal sealed class ModelObjects
{
    private readonly RuleContext _context;
    private readonly Dictionary<ObjectRef, string> _ids = [];
    private readonly HashSet<(string Type, string Id)> _knownIds = [];
    private readonly HashSet<(string, string, string)> _names = [];
    private readonly Lazy<ILookup<ObjectRef, string?>> _dax;

    public ModelObjects(RuleContext context)
    {
        _context = context;
        _dax = new(() => DaxSources.All(context).ToLookup(s => s.Target, s => s.Dax));
        var repeated = new HashSet<(string, string)>();
        foreach (var t in context.Model.UserTables())
        {
            Add(new ObjectRef(ObjectTypes.Table, null, t.Name), t.LineageTag);
            foreach (var c in t.Columns) Add(new ObjectRef(ObjectTypes.Column, t.Name, c.Name), c.LineageTag);
            foreach (var m in t.Measures) Add(new ObjectRef(ObjectTypes.Measure, t.Name, m.Name), m.LineageTag);
            foreach (var i in t.CalculationItems) Add(new ObjectRef(ObjectTypes.CalculationItem, t.Name, i.Name), null);
        }
        foreach (var r in context.Model.UserRelationships()) Add(Rule.RelationshipRef(r), r.Name);

        // Two objects with the same id (a script pasted twice): the id says nothing, the names do.
        foreach (var o in _ids.Where(kv => repeated.Contains(IdKey(kv.Key, kv.Value))).Select(kv => kv.Key).ToList()) _ids.Remove(o);
        _knownIds.ExceptWith(repeated);

        void Add(ObjectRef target, string? id)
        {
            _names.Add(NameKey(target));
            if (string.IsNullOrWhiteSpace(id) || !_ids.TryAdd(target, id)) return;
            if (!_knownIds.Add(IdKey(target, id))) repeated.Add(IdKey(target, id));
        }
    }

    public string? IdOf(ObjectRef target) => _ids.GetValueOrDefault(target);

    /// <summary>Some object of the model has this id now, whatever its name.</summary>
    public bool KnowsId(ObjectRef target, string id) => _knownIds.Contains(IdKey(target, id));

    /// <summary>The object is still in the model, by its id or by its name.</summary>
    public bool Exists(ObjectRef target, string? id) =>
        target.ObjectType == ObjectTypes.Model
        || (id is not null && KnowsId(target, id))
        || _names.Contains(NameKey(target));

    public string? SignatureFor(Finding finding)
    {
        if (finding.Category != Categories.Dax || finding.Target is null) return null;
        if (finding.Dax is not null) // a group: any of its measures gives the same signature
            return _context.Index.FindMeasure(finding.Target.Name) is { } measure ? Hash(DuplicateMeasures.KeyOf(_context, measure)) : null;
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
        return text.Length == 0 ? null : Hash(text.ToString());
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static (string, string) IdKey(ObjectRef o, string id) => (o.ObjectType, id.ToUpperInvariant());

    private static (string, string, string) NameKey(ObjectRef o) => (o.ObjectType, (o.Table ?? "").ToUpperInvariant(), o.Name.ToUpperInvariant());
}
