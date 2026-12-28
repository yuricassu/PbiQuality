using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Usage;

public enum UsageStatus
{
    /// <summary>Appears in a visual, filter or bookmark.</summary>
    InReport,
    /// <summary>Not in the report itself, but used by something that is (DAX, sort by, hierarchy).</summary>
    Indirect,
    /// <summary>Needed by the model itself: relationship, RLS, table key or calculation group.</summary>
    ByModel,
    /// <summary>Only referenced by objects that are themselves unused.</summary>
    UnusedChain,
    /// <summary>Nothing refers to it.</summary>
    Unused,
}

public static class ObjectTypes
{
    public const string Table = "Table";
    public const string Column = "Column";
    public const string Measure = "Measure";
    public const string Relationship = "Relationship";
    public const string Model = "Model";
    public const string CalculationItem = "CalculationItem";
    /// <summary>A page of a report: its Table is the name of the report.</summary>
    public const string Page = "Page";
    /// <summary>A Power Query query; for a loaded one, it has the name of its table.</summary>
    public const string Query = "Query";
}

/// <param name="ReferencedBy">Objects whose DAX (or sort by / hierarchy) refers to this one.</param>
/// <param name="Reason">pt-BR explanation of the status.</param>
public sealed record ObjectUsage(
    ObjectRef Object,
    UsageStatus Status,
    bool IsHidden,
    IReadOnlyList<UsageLocation> Locations,
    IReadOnlyList<ObjectRef> ReferencedBy,
    string Reason)
{
    public bool IsUnused => Status is UsageStatus.Unused or UsageStatus.UnusedChain;
}

/// <summary>A report of the user's list that could not be read: what only it uses looks unused.</summary>
/// <param name="Problem">Why (pt-BR, shown to the user).</param>
/// <param name="IsMissing">The file is not there any more.</param>
public sealed record ReportFailure(string Path, string Problem, bool IsMissing = false);

/// <param name="reports">The reports that were read, in the order of the user's list.</param>
/// <param name="failed">The ones that could not be read.</param>
/// <param name="missingFields">Report fields that do not exist in the model (renamed or deleted after the file was saved).</param>
public sealed class UsageAnalysis(
    IReadOnlyList<ReportUsage> reports, IReadOnlyList<ReportFailure> failed,
    IReadOnlyList<ObjectUsage> objects, IReadOnlyList<FieldUse> missingFields)
{
    public IReadOnlyList<ReportUsage> Reports { get; } = reports;
    public IReadOnlyList<ReportFailure> Failed { get; } = failed;

    private readonly Dictionary<string, string> _names = ReportNames.ByPath([.. reports.Select(r => r.Path), .. failed.Select(f => f.Path)]);

    /// <summary>Short name of a report of the list, read or not; different from the others.</summary>
    public string NameOf(string path) => _names.GetValueOrDefault(path) ?? ReportNames.Of(path);

    /// <summary>There are reports, and every one of the list was read. When not, "unused" is not known: only "not used in the ones that were read".</summary>
    public bool IsComplete => Reports.Count > 0 && Failed.Count == 0;

    public int PageCount => Reports.Sum(r => r.PageCount);
    public int VisualCount => Reports.Sum(r => r.VisualCount);
    public int FieldUseCount => Reports.Sum(r => r.Uses.Count);
    public int UnreadableParts => Reports.Sum(r => r.UnreadableParts);

    public IReadOnlyList<ObjectUsage> Objects { get; } = objects;
    public IReadOnlyList<FieldUse> MissingFields { get; } = missingFields;

    /// <summary>
    /// Fewer than half of the fields of the report exist in the model: it is probably of another one. Only a hint, since an old
    /// file of the same model can look like that too, and a report with very few fields says nothing.
    /// </summary>
    public bool LooksForeign(ReportUsage report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var fields = report.Uses.Select(u => u.Field).Distinct().Count();
        if (fields < FewestFieldsToJudge) return false;
        var name = Reports.Count + Failed.Count > 1 ? NameOf(report.Path) : null;
        var missing = MissingFields.Where(m => m.Location.Report == name).Select(m => m.Field).Distinct().Count();
        return missing * 2 > fields;
    }

    private const int FewestFieldsToJudge = 5;

    private Dictionary<(string Type, string Table, string Name), ObjectUsage>? _index;

    public IEnumerable<ObjectUsage> Unused => Objects.Where(o => o.IsUnused);

    /// <summary>Finds an object; the table is ignored for measures (names are unique in the model).</summary>
    public ObjectUsage? Find(string type, string? table, string name)
    {
        _index ??= Objects
            .GroupBy(o => Key(o.Object.ObjectType, o.Object.Table, o.Object.Name))
            .ToDictionary(g => g.Key, g => g.First());
        return _index.GetValueOrDefault(Key(type, table, name));
    }

    private static (string, string, string) Key(string type, string? table, string name) =>
        (type, type == ObjectTypes.Measure ? "" : (table ?? "").ToUpperInvariant(), name.ToUpperInvariant());
}

/// <summary>
/// Decides which tables, columns and measures are used, by walking a dependency graph from the report's fields
/// (visuals, filters, bookmarks) and from what the model needs on its own (relationships, RLS, keys, calculation groups).
/// Auto date/time tables are left out: they are covered by their own observation.
/// </summary>
public static class UsageAnalyzer
{
    public static UsageAnalysis Analyze(ModelSnapshot model, ReportUsage report) => Analyze(model, [report], []);

    /// <summary>An object is used when any of the reports uses it.</summary>
    public static UsageAnalysis Analyze(ModelSnapshot model, IReadOnlyList<ReportUsage> reports, IReadOnlyList<ReportFailure> failed)
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(failed);
        var graph = new Graph(model);

        var status = new Dictionary<ObjectRef, UsageStatus>();
        var locations = new Dictionary<ObjectRef, List<UsageLocation>>();
        var byModelReason = new Dictionary<ObjectRef, string>();
        var missing = new List<FieldUse>();

        // 1. Report fields.
        var reportRoots = new List<ObjectRef>();
        void UsedIn(ObjectRef target, UsageLocation location)
        {
            if (!locations.TryGetValue(target, out var list)) locations[target] = list = [];
            if (!list.Contains(location)) list.Add(location);
            reportRoots.Add(target);
        }
        // With more than one in the list, even if only one was read, every place says its report.
        var names = reports.Count + failed.Count > 1 ? ReportNames.ByPath([.. reports.Select(r => r.Path), .. failed.Select(f => f.Path)]) : null;
        foreach (var report in reports)
        {
            // One report at a time: its own measures say nothing about a field missing in another report.
            var reportName = names?[report.Path];
            var ownMeasures = report.Measures.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var read in report.Uses)
            {
                var use = reportName is null ? read : read with { Location = read.Location with { Report = reportName } };
                var targets = graph.ResolveField(use.Field);
                // A measure created in the report is not in the model, and nothing is broken. When those could not be read, do not guess.
                var isOwnMeasure = (use.Field.Kind == FieldKind.Measure || use.Field.IsUnresolved) && (report.MeasuresUnreadable || ownMeasures.Contains(use.Field.Name));
                if (targets.Count == 0 && !isOwnMeasure) missing.Add(use);
                foreach (var target in targets) UsedIn(target, use.Location);
            }

            // What those measures refer to is needed by the report, even when no visual shows them.
            foreach (var measure in report.Measures)
            {
                var location = new UsageLocation(UsageSource.ReportMeasure, null, measure.Name, reportName);
                foreach (var target in graph.Resolve(measure.Expression, measure.Table)) UsedIn(target, location);
            }
        }

        foreach (var root in reportRoots) status[root] = UsageStatus.InReport;
        Spread(graph, reportRoots, status, UsageStatus.Indirect);

        // 2. What the model needs on its own.
        var modelRoots = graph.ModelRoots().Where(r => !status.ContainsKey(r.Object)).ToList();
        foreach (var (obj, reason) in modelRoots)
        {
            status.TryAdd(obj, UsageStatus.ByModel);
            byModelReason.TryAdd(obj, reason);
        }
        Spread(graph, modelRoots.Select(r => r.Object), status, UsageStatus.ByModel);

        // 3. Tables: used when anything in them is used, or DAX/relationships point at the table itself.
        foreach (var table in graph.Tables)
        {
            if (status.ContainsKey(table)) continue;
            var used = graph.ColumnsOf(table).Concat(graph.MeasuresOf(table)).Where(status.ContainsKey).ToList();
            if (used.Count > 0) status[table] = used.Select(u => status[u]).Min(); // InReport < Indirect < ByModel
        }

        // 4. Everything else is unused; it is a chain when something (also unused) still refers to it.
        var result = new List<ObjectUsage>();
        foreach (var obj in graph.AllObjects)
        {
            if (graph.BelongsToMeasureOnlyTable(obj)) continue; // a measures table is judged by its measures

            var referencedBy = graph.ReferencedBy(obj);
            var s = status.TryGetValue(obj, out var known) ? known
                : referencedBy.Count > 0 ? UsageStatus.UnusedChain
                : UsageStatus.Unused;

            result.Add(new ObjectUsage(
                obj, s, graph.IsHidden(obj),
                locations.TryGetValue(obj, out var l) ? l : [],
                referencedBy,
                Reason(obj, s, referencedBy.FirstOrDefault(status.ContainsKey), byModelReason.GetValueOrDefault(obj))));
        }

        return new UsageAnalysis(reports, failed, result, missing);
    }

    private static void Spread(Graph graph, IEnumerable<ObjectRef> roots, Dictionary<ObjectRef, UsageStatus> status, UsageStatus reached)
    {
        var queue = new Queue<ObjectRef>(roots);
        while (queue.Count > 0)
        {
            foreach (var dependency in graph.DependenciesOf(queue.Dequeue()))
            {
                if (status.TryAdd(dependency, reached)) queue.Enqueue(dependency);
            }
        }
    }

    /// <param name="keeper">A used object that refers to this one (never an unused one), when there is one.</param>
    private static string Reason(ObjectRef obj, UsageStatus status, ObjectRef? keeper, string? byModel) => status switch
    {
        UsageStatus.InReport => "Aparece no relatório.",
        UsageStatus.Indirect => keeper is not null ? $"Usado por {Describe(keeper)}." : "Usado por objetos do relatório.",
        UsageStatus.ByModel => byModel is not null ? $"Usado pelo modelo: {byModel}." : $"Usado pelo modelo, via {Describe(keeper)}.",
        UsageStatus.UnusedChain => "Usado só por objetos que também não são usados.",
        _ => obj.ObjectType switch
        {
            ObjectTypes.Measure => "Não aparece em visuais, filtros nem em outras medidas.",
            ObjectTypes.Table => "Nenhuma coluna ou medida usada, sem relacionamentos e sem referência em DAX.",
            _ => "Não aparece em visuais, filtros, DAX, relacionamentos, RLS nem ordenação.",
        },
    };

    public static string Describe(ObjectRef? obj) => obj switch
    {
        null => "outro objeto",
        { ObjectType: ObjectTypes.Measure } => $"[{obj.Name}]",
        { ObjectType: ObjectTypes.Table } => $"'{obj.Name}'",
        _ => $"'{obj.Table}'[{obj.Name}]",
    };

    /// <summary>Objects of the model and the edges "A needs B" between them.</summary>
    private sealed class Graph
    {
        private readonly ModelSnapshot _model;
        private readonly Dictionary<string, TableSnapshot> _tables = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MeasureSnapshot> _measures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<ObjectRef, HashSet<ObjectRef>> _edges = new();
        private readonly Dictionary<ObjectRef, List<ObjectRef>> _reverse = new();
        private readonly Dictionary<ObjectRef, bool> _hidden = new();
        private readonly Dictionary<(string Table, string Column), string> _columns = new();

        public Graph(ModelSnapshot model)
        {
            _model = model;
            foreach (var t in model.Tables.Where(t => t.Kind != TableKind.AutoDate))
            {
                _tables[t.Name] = t;
                foreach (var m in t.Measures) _measures.TryAdd(m.Name, m);
                foreach (var c in t.Columns) _columns.TryAdd((t.Name.ToUpperInvariant(), c.Name.ToUpperInvariant()), c.Name);
            }

            foreach (var t in _tables.Values)
            {
                var table = TableRef(t.Name);
                Tables.Add(table);
                _hidden[table] = t.IsHidden;

                // Columns of a calculated table (incl. field parameters) need the table's expression.
                foreach (var dep in Resolve(t.Expression, t.Name)) Edge(table, dep);

                // A field parameter works only with all its columns (display, hidden "Campos", order):
                // using one keeps the others.
                if (t.Kind == TableKind.FieldParameter)
                {
                    foreach (var c in t.Columns) Edge(table, ColumnRef(t.Name, c.Name));
                }

                foreach (var c in t.Columns)
                {
                    var col = ColumnRef(t.Name, c.Name);
                    _hidden[col] = c.IsHidden;
                    if (t.Expression is not null) Edge(col, table);
                    foreach (var dep in Resolve(c.Expression, t.Name)) Edge(col, dep);
                    if (c.SortByColumn is not null && FindColumn(t.Name, c.SortByColumn) is { } sortBy) Edge(col, sortBy);
                }

                foreach (var m in t.Measures)
                {
                    var measure = MeasureRef(m);
                    _hidden[measure] = m.IsHidden;
                    foreach (var expression in new[] { m.Expression, m.FormatStringExpression, m.DetailRowsExpression, m.KpiTargetExpression, m.KpiStatusExpression, m.KpiTrendExpression })
                    {
                        foreach (var dep in Resolve(expression, t.Name)) Edge(measure, dep);
                    }
                }
            }
        }

        public List<ObjectRef> Tables { get; } = [];

        public IEnumerable<ObjectRef> AllObjects => _hidden.Keys;

        public bool IsHidden(ObjectRef obj) => _hidden.GetValueOrDefault(obj);

        public IEnumerable<ObjectRef> ColumnsOf(ObjectRef table) =>
            _tables.TryGetValue(table.Name, out var t) ? t.Columns.Select(c => ColumnRef(t.Name, c.Name)) : [];

        public IEnumerable<ObjectRef> MeasuresOf(ObjectRef table) =>
            _tables.TryGetValue(table.Name, out var t) ? t.Measures.Select(MeasureRef) : [];

        /// <summary>A table that only hosts measures (no columns besides the hidden placeholder).</summary>
        public bool BelongsToMeasureOnlyTable(ObjectRef obj)
        {
            if (obj.ObjectType == ObjectTypes.Measure) return false;
            var name = obj.ObjectType == ObjectTypes.Table ? obj.Name : obj.Table;
            return name is not null && _tables.TryGetValue(name, out var t)
                   && t.Measures.Count > 0 && t.Columns.Count <= 1 && t.Columns.All(c => c.IsHidden);
        }

        public IReadOnlyCollection<ObjectRef> DependenciesOf(ObjectRef obj) =>
            _edges.TryGetValue(obj, out var deps) ? deps : [];

        public IReadOnlyList<ObjectRef> ReferencedBy(ObjectRef obj) =>
            _reverse.TryGetValue(obj, out var list) ? list : [];

        /// <summary>Objects the model needs regardless of the report, with the pt-BR reason.</summary>
        public IEnumerable<(ObjectRef Object, string Reason)> ModelRoots()
        {
            foreach (var r in _model.Relationships)
            {
                if (FindColumn(r.FromTable, r.FromColumn) is { } from) yield return (from, "relacionamento");
                if (FindColumn(r.ToTable, r.ToColumn) is { } to) yield return (to, "relacionamento");
            }

            foreach (var permission in _model.Roles.SelectMany(role => role.TablePermissions))
            {
                foreach (var dep in Resolve(permission.FilterExpression, permission.Table)) yield return (dep, "filtro de segurança (RLS)");
            }

            foreach (var t in _tables.Values)
            {
                foreach (var c in t.Columns.Where(c => c.IsKey)) yield return (ColumnRef(t.Name, c.Name), "chave da tabela");

                if (t.Kind != TableKind.CalculationGroup) continue;
                // A calculation group applies to any measure: hard to prove it unused.
                yield return (TableRef(t.Name), "grupo de cálculo");
                foreach (var c in t.Columns) yield return (ColumnRef(t.Name, c.Name), "grupo de cálculo");
                var expressions = t.CalculationItems.SelectMany(i => new[] { i.Expression, i.FormatStringExpression })
                    .Append(t.MultipleOrEmptySelectionExpression).Append(t.NoSelectionExpression);
                foreach (var dep in expressions.SelectMany(e => Resolve(e, t.Name))) yield return (dep, "grupo de cálculo");
            }
        }

        /// <summary>Model objects a report field points at; empty when it no longer exists.</summary>
        public IReadOnlyList<ObjectRef> ResolveField(FieldRef field)
        {
            // Table unknown (alias not resolved): conservatively, anything with this name may be the one used.
            if (field.IsUnresolved)
            {
                var name = field.Kind == FieldKind.HierarchyLevel ? field.Level ?? field.Name : field.Name;
                var matches = _tables.Values.Select(t => FindColumn(t.Name, name)).OfType<ObjectRef>().ToList();
                if (_measures.TryGetValue(name, out var anyMeasure)) matches.Add(MeasureRef(anyMeasure));
                return matches;
            }

            switch (field.Kind)
            {
                case FieldKind.Measure:
                    if (_measures.TryGetValue(field.Name, out var m)) return [MeasureRef(m)];
                    return FindColumn(field.Table, field.Name) is { } asColumn ? [asColumn] : [];

                case FieldKind.Column:
                    if (FindColumn(field.Table, field.Name) is { } column) return [column];
                    return _measures.TryGetValue(field.Name, out var asMeasure) ? [MeasureRef(asMeasure)] : [];

                case FieldKind.HierarchyLevel:
                    if (!_tables.TryGetValue(field.Table, out var t)) return [];
                    var hierarchy = t.Hierarchies.FirstOrDefault(h => h.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase));
                    if (hierarchy is null) return [];
                    var levels = hierarchy.LevelColumns.Where(l => field.Level is not null && l.Equals(field.Level, StringComparison.OrdinalIgnoreCase)).ToList();
                    // Level names may differ from column names: then count every level as used.
                    return (levels.Count > 0 ? levels : hierarchy.LevelColumns)
                        .Select(l => FindColumn(t.Name, l)).OfType<ObjectRef>().ToList();

                default:
                    return [];
            }
        }

        public IEnumerable<ObjectRef> Resolve(string? dax, string ownerTable)
        {
            if (string.IsNullOrWhiteSpace(dax)) yield break;

            foreach (var r in DaxReferences.Extract(dax))
            {
                switch (r.Kind)
                {
                    case DaxReferenceKind.Qualified:
                        if (FindColumn(r.Table!, r.Name!) is { } column) yield return column;
                        else if (_measures.TryGetValue(r.Name!, out var qm)) yield return MeasureRef(qm);
                        break;

                    case DaxReferenceKind.Unqualified:
                        if (_measures.TryGetValue(r.Name!, out var m)) yield return MeasureRef(m);
                        else if (FindColumn(ownerTable, r.Name!) is { } own) yield return own;
                        else
                        {
                            // Row context of an iterator over another table: any column with this name.
                            foreach (var t in _tables.Values)
                            {
                                if (FindColumn(t.Name, r.Name!) is { } any) yield return any;
                            }
                        }
                        break;

                    case DaxReferenceKind.Table:
                        if (_tables.TryGetValue(r.Table!, out var table)) yield return TableRef(table.Name);
                        break;
                }
            }
        }

        private ObjectRef? FindColumn(string table, string name)
        {
            if (!_tables.TryGetValue(table, out var t)) return null;
            return _columns.TryGetValue((t.Name.ToUpperInvariant(), name.ToUpperInvariant()), out var column) ? ColumnRef(t.Name, column) : null;
        }

        private void Edge(ObjectRef from, ObjectRef to)
        {
            if (from == to) return;
            if (!_edges.TryGetValue(from, out var set)) _edges[from] = set = [];
            if (!set.Add(to)) return;
            if (!_reverse.TryGetValue(to, out var list)) _reverse[to] = list = [];
            list.Add(from);
        }

        private static ObjectRef TableRef(string table) => new(ObjectTypes.Table, null, table);
        private static ObjectRef ColumnRef(string table, string column) => new(ObjectTypes.Column, table, column);
        private static ObjectRef MeasureRef(MeasureSnapshot m) => new(ObjectTypes.Measure, m.Table, m.Name);
    }
}
