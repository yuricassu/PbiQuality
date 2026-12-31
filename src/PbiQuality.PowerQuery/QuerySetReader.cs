using System.Text.RegularExpressions;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.PowerQuery;

/// <summary>
/// One query on its way to be read. Its text can be put in and never taken out: servers, paths and passwords must not reach a
/// screen, a file or a message.
/// </summary>
public sealed class QueryText(string name, params string?[]? texts)
{
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    /// <summary>One per partition of the table; usually a single one.</summary>
    internal IReadOnlyList<string?> Texts { get; } = texts is null or [] ? [null] : texts.Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Loads a table of the model.</summary>
    public bool IsLoaded { get; init; }
    public string? LineageTag { get; init; }
    public string? Group { get; init; }
    public string? Mode { get; init; }

    /// <summary>Power BI makes the partitions of the table by itself, from a policy.</summary>
    public bool IsIncremental { get; init; }

    /// <summary>Partitions of the table, even with the same text.</summary>
    public int Partitions { get; init; } = 1;

    /// <summary>What an incremental refresh asks to know if there is something new. Only a password is looked for in it.</summary>
    public string? Polling { internal get; init; }

    public bool IsUsedByTables { get; init; }

    /// <summary>Power BI says that the result is a function.</summary>
    public bool IsKnownFunction { get; init; }

    /// <summary>Attributes Power BI keeps with a function made by "Combine files": they name the query it came from.</summary>
    public string? Attributes { internal get; init; }

    /// <summary>What the user wrote about it. Only a password is looked for in it.</summary>
    public string? Description { internal get; init; }

    public override string ToString() => $"{Name} (texto da consulta)";
}

/// <summary>Turns the text of the queries of a model into facts. Never throws because of what a query says.</summary>
public static partial class QuerySetReader
{
    [GeneratedRegex(@"^(file:/*)?[A-Za-z]:[\\/]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LocalPath();

    /// <summary>The name of a computer in a step: 10.0.0.5, srv01.empresa.local, ana@empresa.</summary>
    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}\b|\w@\w|[\w-]\.(com|net|org|gov|local|corp|internal|lan|intranet)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Host();

    [GeneratedRegex(@"""+exemplarFormulaName""+\s*:\s*""+(?<name>[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex CombinedFrom();

    /// <param name="print">To compare the queries with those of another moment; without it, they get no fingerprint.</param>
    public static IReadOnlyList<QueryFacts> Read(IReadOnlyList<QueryText> queries, Fingerprint? print = null)
    {
        ArgumentNullException.ThrowIfNull(queries);
        var parsed = queries.Select(q => (Query: q, Parts: q.Texts.Select(t => MQuery.Parse(t)).ToList())).ToList();
        var names = queries.Select(q => q.Name).ToHashSet(StringComparer.Ordinal);
        // The value of the queries that are only a text: parameters, mostly.
        var literals = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (query, parts) in parsed)
            if (parts is [{ LiteralValue: { } value }]) literals[query.Name] = value;
        var parameters = parsed.Where(p => p.Parts is [{ IsParameter: true }]).Select(p => p.Query.Name).Concat(literals.Keys).ToHashSet(StringComparer.Ordinal);

        var asPaths = new HashSet<string>(StringComparer.Ordinal); // names given to functions that read files
        var facts = parsed.Select(p => ReadOne(p.Query, p.Parts, names, parameters, asPaths, print)).ToList();

        return facts.Select(f => literals.TryGetValue(f.Name, out var value) && LocalPath().IsMatch(value) && asPaths.Contains(f.Name) && f.Kind != QueryKind.Table
            ? f with { Hits = [.. f.Hits, new QueryHit(QueryHitKind.LocalPathParameter)] } : f).ToList();
    }

    private static QueryFacts ReadOne(QueryText query, List<MQuery?> parts, HashSet<string> names, HashSet<string> parameters, HashSet<string> asPaths, Fingerprint? print)
    {
        var first = parts[0];
        var kind = query.IsLoaded ? QueryKind.Table
            : first?.IsParameter == true ? QueryKind.Parameter
            : query.IsKnownFunction || first?.IsFunction == true ? QueryKind.Function
            : QueryKind.Unloaded;

        var hits = new List<QueryHit>();
        var uses = new List<string>();
        foreach (var part in parts.OfType<MQuery>())
        {
            var scan = new Scan(part, names, parameters, asPaths);
            hits.AddRange(scan.Hits());
            uses.AddRange(scan.References().Where(names.Contains));
        }
        var cites = uses.Where(u => u != query.Name).Distinct(StringComparer.Ordinal).ToList();
        var polling = string.IsNullOrWhiteSpace(query.Polling) ? null : MQuery.Parse(query.Polling);
        // Without the step: it is not one of the query that the user sees.
        if (polling is not null) hits.AddRange(new Scan(polling, names, parameters, []).Hits().Where(h => h.Kind == QueryHitKind.Secret).Select(_ => new QueryHit(QueryHitKind.Secret, null, SecretPlace.ChangeDetection)));
        if (first?.LiteralValue is { } value && Secrets.IsInParameter(query.Name, value)) hits.Add(new QueryHit(QueryHitKind.Secret, null, SecretPlace.ParameterValue));
        if (parts.OfType<MQuery>().Any(p => p.IsParameter && Options(p).Any(o => Secrets.IsInParameter(query.Name, o)))) hits.Add(new QueryHit(QueryHitKind.Secret, null, SecretPlace.ParameterOptions));
        if (new[] { query.Description, query.Attributes }.OfType<string>().Any(t => Secrets.InNote(t, names))) hits.Add(new QueryHit(QueryHitKind.Secret, null, SecretPlace.Description));
        if (query.Attributes is { } attributes)
            uses.AddRange(CombinedFrom().Matches(attributes).Select(m => m.Groups["name"].Value).Where(names.Contains));

        return new QueryFacts(kind, query.Name)
        {
            LineageTag = query.LineageTag,
            Group = query.Group,
            Mode = query.Mode,
            IsReadable = parts.All(p => p is not null) && (polling is not null || string.IsNullOrWhiteSpace(query.Polling)),
            IsIncremental = query.IsIncremental,
            Partitions = query.Partitions,
            End = first is null ? QueryEnd.Unknown : QueryStepEditor.EndOf(first),
            ResultStep = first is not null && QueryStepEditor.EndOf(first) == QueryEnd.Step
                ? StepOf(first, first.Steps.ToList().FindIndex(s => s.Name == first.Items[first.ResultStart!.Value].Value)).Name : null,
            Steps = first is null ? [] : first.Steps.Select((s, i) => StepOf(first, i) with { Print = print?.Of(first.Code(s.Start, s.End)) }).ToList(),
            Sources = parts.OfType<MQuery>().SelectMany(SourceFunctions.In).Distinct().ToList(),
            ReadsFiles = parts.OfType<MQuery>().Any(p => p.Items.Any(i => i.IsReference && SourceFunctions.ReadsPath(i.Value))),
            Uses = uses.Where(u => u != query.Name).Distinct(StringComparer.Ordinal).ToList(),
            Cites = cites,
            MayUseAny = parts.OfType<MQuery>().Any(p => p.Items.Any(i => i.IsReference && i.Value is "#shared" or "#sections" or "Expression.Evaluate")),
            IsUsedByTables = query.IsUsedByTables,
            Hits = hits.Distinct().ToList(),
            // What cannot be understood is compared as it is, except for the spaces: the files of a project indent the text.
            Print = print?.Of(string.Join('\n', parts.Select((p, i) => p is null ? Spaces().Replace(query.Texts[i] ?? "", " ").Trim() : p.Code(0, p.Items.Count)))),
        };
    }

    /// <summary>The texts of the list of a parameter and its default value: they stay there after the value is changed.</summary>
    private static IEnumerable<string> Options(MQuery parameter)
    {
        var field = "";
        foreach (var item in parameter.Items)
        {
            if (item.Role == MRole.Binding) field = item.Value;
            else if (item.Kind == MTokenKind.Text && field is "List" or "DefaultValue") yield return item.Value;
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static QueryStep StepOf(MQuery query, int index)
    {
        var name = query.Steps[index].Name;
        // Power BI names a step after the folder or address it opens: #"C:\Users\ana\vendas\_janeiro xlsx".
        var tells = name.Contains('\\') || name.Contains("://", StringComparison.Ordinal) || LocalPath().IsMatch(name) || Host().IsMatch(name) || Secrets.InText(name) is not null;
        return new QueryStep(index + 1, tells ? null : name);
    }

    private sealed class Scan(MQuery query, HashSet<string> names, HashSet<string> parameters, HashSet<string> asPaths)
    {
        private readonly Dictionary<string, MStep> _steps = query.Steps.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // Each step is followed once, however many times it is cited.
        private readonly Dictionary<string, bool> _localPath = new(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _dynamic = new(StringComparer.Ordinal);

        /// <summary>Names that are not steps of this query. A name of an inner let counts: better to see a use too many than to call a query unused.</summary>
        /// A step named after a query may still use it: in "Vendas = f(Vendas)", the second one is the query.
        public IEnumerable<string> References() => query.Items.Where((item, i) => item.IsReference
            && (!_steps.TryGetValue(item.Value, out var step) || i >= step.Start && i < step.End && !(i > 0 && query.Items[i - 1].Is("@")))).Select(i => i.Value);

        public IEnumerable<QueryHit> Hits()
        {
            var items = query.Items;
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Kind == MTokenKind.Text && Secrets.InText(items[i].Value) is { } place) yield return Secret(i, place);
                if (items[i].Role == MRole.Binding && i + 2 < items.Count && items[i + 2].Kind == MTokenKind.Text && Secrets.IsInField(items[i].Value, items[i + 2].Value))
                    yield return Secret(i + 2, SecretPlace.Field);

                if (!items[i].IsReference || i + 1 >= items.Count || !items[i + 1].Is("(")) continue;
                if (items[i].Value == "Text.ToBinary" && i + 2 < items.Count && items[i + 2].Kind == MTokenKind.Text
                    && Secrets.IsUserAndPassword(items[i + 2].Value) && items.Any(t => t.Kind == MTokenKind.Text && t.Value.Trim().Equals("Basic", StringComparison.OrdinalIgnoreCase)))
                    yield return Secret(i + 2, SecretPlace.Field);
                if (SourceFunctions.ReadsPath(items[i].Value) && HasLocalPath(query.Inside(i + 1))) yield return new QueryHit(QueryHitKind.LocalFile, StepAt(i));
                if (items[i].Value == "Web.Contents" && IsDynamic(query.FirstArgument(query.Inside(i + 1)))) yield return new QueryHit(QueryHitKind.DynamicAddress, StepAt(i));
            }
            foreach (var (text, position) in query.Comments)
                if (Secrets.InComment(text, names)) yield return new QueryHit(QueryHitKind.Secret, query.StepOfPosition(position) is { } s ? StepOf(query, s) : null, SecretPlace.Comment);
        }

        private QueryHit Secret(int item, SecretPlace place) => new(QueryHitKind.Secret, StepAt(item), place);

        private QueryStep? StepAt(int item) => query.StepOfItem(item) is { } s ? StepOf(query, s) : null;

        /// <summary>A path written there, or in a step that is only text. Remembers the parameters on the way.</summary>
        private bool HasLocalPath((int Start, int End) range, int depth = 0)
        {
            var found = false;
            for (var i = range.Start; i < range.End; i++)
            {
                var item = query.Items[i];
                if (item.Kind == MTokenKind.Text) found |= LocalPath().IsMatch(item.Value);
                else if (item.IsReference && _steps.TryGetValue(item.Value, out var step))
                {
                    if (_localPath.TryGetValue(item.Value, out var known)) found |= known;
                    else if (depth < 5 && query.Items[step.Start].Kind is MTokenKind.Text or MTokenKind.Name or MTokenKind.QuotedName && !IsCall(step.Start))
                        found |= _localPath[item.Value] = HasLocalPath((step.Start, step.End), depth + 1);
                }
                else if (item.IsReference) asPaths.Add(item.Value);
            }
            return found;
        }

        private bool IsCall(int item) => item + 1 < query.Items.Count && query.Items[item + 1].Is("(");

        /// <summary>
        /// Texts and parameters are known before the query runs; fields, other steps and other queries are not. A name alone that
        /// cannot be followed (the argument of a function) gets the benefit of the doubt.
        /// </summary>
        private bool IsDynamic((int Start, int End) range, int depth = 0)
        {
            if (range.End - range.Start == 1 && query.Items[range.Start] is { IsReference: true } only && !_steps.ContainsKey(only.Value)) return false;
            for (var i = range.Start; i < range.End; i++)
            {
                var item = query.Items[i];
                if (item.Role == MRole.Field) return true;
                if (!item.IsReference || parameters.Contains(item.Value)) continue;
                if (_steps.TryGetValue(item.Value, out var step))
                {
                    if (depth >= 5) return true;
                    if (!_dynamic.TryGetValue(item.Value, out var known)) known = _dynamic[item.Value] = IsDynamic((step.Start, step.End), depth + 1);
                    if (known) return true;
                }
                else if (!(item.Value.StartsWith("Text.", StringComparison.Ordinal) || item.Value.StartsWith("Uri.", StringComparison.Ordinal) || item.Value.StartsWith("Number.", StringComparison.Ordinal))) return true;
            }
            return false;
        }
    }
}
