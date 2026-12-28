using System.Text;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Versions;

internal enum DaxChange { Same, OnlyLooks, OnlyNames, Different }

/// <summary>What each table, column and measure of the earlier moment is called in the later one.</summary>
internal sealed class Renames
{
    private readonly Dictionary<string, string> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _oldTables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Table, string Column), string> _columns = new(Names);
    private readonly Dictionary<string, string> _measures = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _before;
    private readonly HashSet<string> _after;

    public static IEqualityComparer<(string Table, string Name)> Names { get; } = new NameComparer();

    public Renames(ModelSnapshot before, ModelSnapshot after, Pairing<TableSnapshot> tables,
        IEnumerable<(ColumnSnapshot Before, ColumnSnapshot After)> columns, Pairing<MeasureSnapshot> measures)
    {
        _before = before.Tables.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _after = after.Tables.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (b, a) in tables.Both) (_tables[b.Name], _oldTables[a.Name]) = (a.Name, b.Name);
        foreach (var (b, a) in columns) _columns[(b.Table, b.Name)] = a.Name;
        foreach (var (b, a) in measures.Both) _measures[b.Name] = a.Name;
    }

    public string Table(string name) => _tables.GetValueOrDefault(name, name);
    public string Column(string table, string name) => _columns.GetValueOrDefault((table, name), name);

    /// <summary>A field of the earlier report, as the later one would write it. A measure may live in any table, so its table stays out.</summary>
    public string Key(FieldRef field, bool isBefore) => field.Kind switch
    {
        FieldKind.Measure => $"[{(isBefore ? _measures.GetValueOrDefault(field.Name, field.Name) : field.Name)}]",
        // What names the target of a format does not say whether it is a column or a measure.
        FieldKind.Column when isBefore => $"{Table(field.Table)}[{(_columns.TryGetValue((field.Table, field.Name), out var column) ? column : _measures.GetValueOrDefault(field.Name, field.Name))}]",
        FieldKind.HierarchyLevel => $"{(isBefore ? Table(field.Table) : field.Table)}.{field.Name}.{field.Level}",
        _ => $"{field.Table}[{field.Name}]",
    };

    /// <param name="table">Current table of the object, for the columns written without theirs.</param>
    public DaxChange Compare(string? before, string? after, string table)
    {
        var now = Code(after, _after, table, isRenamed: false);
        var old = _oldTables.GetValueOrDefault(table, table);
        // The names first: the same text is another formula when a name in it went to another object.
        if (Code(before, _before, old, isRenamed: true) != now) return DaxChange.Different;
        if (string.Equals(DaxFormatter.Normalize(before ?? ""), DaxFormatter.Normalize(after ?? ""), StringComparison.Ordinal)) return DaxChange.Same;
        return Code(before, _before, old, isRenamed: false) == now ? DaxChange.OnlyLooks : DaxChange.OnlyNames;
    }

    /// <summary>The expression without spaces and comments, with each name written in one way.</summary>
    private string Code(string? dax, HashSet<string> tables, string own, bool isRenamed)
    {
        var tokens = DaxTokenizer.Tokenize(dax).Where(t => !t.IsTrivia).ToList();
        var variables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < tokens.Count; i++)
            if (tokens[i].Kind == DaxTokenKind.Identifier && tokens[i - 1].Kind == DaxTokenKind.Identifier && tokens[i - 1].Text.Equals("VAR", StringComparison.OrdinalIgnoreCase)) variables.Add(tokens[i].Text);

        var code = new StringBuilder();
        string? table = null; // of the name in brackets that comes next
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var isTable = token.Kind == DaxTokenKind.QuotedName
                || token.Kind == DaxTokenKind.Identifier && tables.Contains(token.Value) && !variables.Contains(token.Text) && !(i + 1 < tokens.Count && tokens[i + 1].Text == "(");
            if (isTable) Add('T', (isRenamed ? Table(token.Value) : token.Value).ToUpperInvariant());
            else if (token.Kind == DaxTokenKind.BracketName) Add('N', (isRenamed ? Renamed(table, token.Value) : token.Value).ToUpperInvariant());
            else if (token.Kind == DaxTokenKind.Identifier) Add('I', token.Text.ToUpperInvariant());
            else Add('X', token.Text);
            table = isTable ? token.Value : null;
        }
        return code.ToString();

        void Add(char kind, string text) => code.Append(kind).Append(text.Length).Append(':').Append(text);

        string Renamed(string? of, string name) =>
            of is not null && _columns.TryGetValue((of, name), out var column) ? column
            : _measures.TryGetValue(name, out var measure) ? measure
            : of is null ? Column(own, name) : name;
    }

    private sealed class NameComparer : IEqualityComparer<(string Table, string Name)>
    {
        public bool Equals((string Table, string Name) x, (string Table, string Name) y) =>
            x.Table.Equals(y.Table, StringComparison.OrdinalIgnoreCase) && x.Name.Equals(y.Name, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string Table, string Name) o) =>
            HashCode.Combine(o.Table.GetHashCode(StringComparison.OrdinalIgnoreCase), o.Name.GetHashCode(StringComparison.OrdinalIgnoreCase));
    }
}
