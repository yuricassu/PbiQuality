using System.Globalization;
using PbiQuality.Core.Model;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Versions;

/// <summary>
/// What changed from one moment of a file to another, by meaning and not by line. What one side does not know is said to be not
/// compared, never changed.
/// </summary>
public static class VersionComparer
{
    /// <summary>The same order on every computer, whatever its language.</summary>
    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), ignoreCase: true);

    public static VersionDiff Compare(VersionContent before, VersionContent after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var changes = new Changes(before, after);
        new ModelChanges(changes).Compare();
        new QueryChanges(changes).Compare();
        new ReportChanges(changes).Compare();
        return new VersionDiff(changes.Found.OrderBy(d => d.Impact).ThenBy(d => d.Object).ThenBy(d => d.Where, Names)
            .ThenBy(d => d.Name, Names).ToList())
        {
            NotCompared = changes.NotCompared,
            MayMissNumbers = changes.MayMissNumbers,
            MayMissBrokenVisuals = changes.MayMissVisuals || before.Report is null || after.Report is not { UnreadableParts: 0 },
            SharesNoTable = changes.Tables is { Both.Count: 0, Removed.Count: > 0, New.Count: > 0 },
            UpdatedByRename = changes.UpdatedByRename,
        };
    }
}

/// <summary>What still asks for something that is gone.</summary>
internal sealed record Broken(IReadOnlyList<string> Visuals, IReadOnlyList<string> Formulas)
{
    /// <summary>A formula with an error shows no number at all, wherever it is used.</summary>
    public ChangeImpact Impact => Formulas.Count > 0 ? ChangeImpact.Numbers : Visuals.Count > 0 ? ChangeImpact.Visuals : ChangeImpact.Structure;
}

/// <summary>What the parts of the comparison share.</summary>
internal sealed class Changes
{
    public Changes(VersionContent before, VersionContent after)
    {
        (Before, After) = (before, after);
        (FieldsBefore, FieldsAfter) = (new ModelFields(before.Model), new ModelFields(after.Model));
        Tables = Pairing<TableSnapshot>.Of(Visible(before.Model), Visible(after.Model), t => t.LineageTag, t => t.Name);
        Columns = Tables.Both.Select(t => (t.After, Pairing<ColumnSnapshot>.Of(t.Before.Columns, t.After.Columns, c => c.LineageTag, c => c.Name))).ToList();
        Measures = Pairing<MeasureSnapshot>.Of(before.Model.AllMeasures.ToList(), after.Model.AllMeasures.ToList(), m => m.LineageTag, m => m.Name);
        Renames = new Renames(before.Model, after.Model, Tables, Columns.SelectMany(c => c.Item2.Both), Measures);
    }

    public VersionContent Before { get; }
    public VersionContent After { get; }
    public Pairing<TableSnapshot> Tables { get; }
    public IReadOnlyList<(TableSnapshot Table, Pairing<ColumnSnapshot> Pairs)> Columns { get; }

    /// <summary>In the whole model: a measure keeps its id when it moves to another table.</summary>
    public Pairing<MeasureSnapshot> Measures { get; }
    public Renames Renames { get; }

    public List<Difference> Found { get; } = [];
    public List<string> NotCompared { get; } = [];
    public int UpdatedByRename { get; private set; }
    public bool MayMissNumbers { get; private set; }
    public bool MayMissVisuals { get; private set; }

    /// <summary>Says that something was left out, and that numbers may change because of it.</summary>
    public void SkipNumbers(string text)
    {
        NotCompared.Add(text);
        MayMissNumbers = true;
    }

    /// <summary>The same for a visual that may have broken.</summary>
    public void SkipVisuals(string text)
    {
        NotCompared.Add(text);
        MayMissVisuals = true;
    }

    public ModelFields FieldsBefore { get; }
    public ModelFields FieldsAfter { get; }

    /// <summary>The fingerprints of the two sides were made with the same key.</summary>
    public bool CanComparePrints => Before.KeyId == After.KeyId;

    /// <summary>The hidden date tables come and go with an option, which is compared by itself.</summary>
    private static List<TableSnapshot> Visible(ModelSnapshot model) => model.Tables.Where(t => t.Kind != TableKind.AutoDate).ToList();

    /// <summary>The changes of one object, found one by one; <see cref="Close"/> adds them as a single difference.</summary>
    public ObjectChange Open(ComparedObject type, string name, string? where, string? oldName) => new(this, type, name, where, oldName);

    public sealed class ObjectChange(Changes changes, ComparedObject type, string name, string? where, string? oldName)
    {
        private readonly List<(ChangeImpact Impact, PropertyChange Change)> _properties = [];
        private bool _onlyLooks = true;
        private bool _asksForMissing;

        public void Add(string property, string? before, string? after, ChangeImpact impact = ChangeImpact.Organization)
        {
            (before, after) = (Empty(before), Empty(after));
            if (string.Equals(before, after, StringComparison.Ordinal)) return;
            _properties.Add((impact, new PropertyChange(property, before, after)));
            _onlyLooks = false;
        }

        public void Add(string property, bool before, bool after, ChangeImpact impact = ChangeImpact.Organization) =>
            Add(property, before ? "Sim" : "Não", after ? "Sim" : "Não", impact);

        public void AddDax(string property, string? before, string? after, string table, ChangeImpact impact = ChangeImpact.Numbers)
        {
            switch (changes.Renames.Compare(before, after, table))
            {
                case DaxChange.Same: return;
                case DaxChange.OnlyNames: changes.UpdatedByRename++; return;
                case DaxChange.OnlyLooks: impact = ChangeImpact.Organization; break;
                default:
                    _onlyLooks = false;
                    if (string.Equals(before, after, StringComparison.Ordinal)) property += " (igual, mas os nomes agora são de outros objetos)";
                    break;
            }
            _properties.Add((impact, new PropertyChange(property, Empty(before), Empty(after), IsDax: true)));
        }

        /// <summary>A change with nothing to show side by side.</summary>
        public void Note(string property, ChangeImpact impact)
        {
            _properties.Add((impact, new PropertyChange(property, null, null)));
            _onlyLooks = false;
        }

        /// <summary>A field that the later model does not have, and that this did not already ask for in vain.</summary>
        public void Missing(string text)
        {
            Note(text, ChangeImpact.Visuals);
            _asksForMissing = true;
        }

        public void Close(Broken? broken = null)
        {
            var isRenamed = oldName is not null && !oldName.Equals(name, StringComparison.Ordinal);
            if (!isRenamed && _properties.Count == 0) return;
            var impact = _properties.Select(p => p.Impact).DefaultIfEmpty(ChangeImpact.Organization).Min();
            if (broken is not null && broken.Impact < impact) impact = broken.Impact;
            changes.Found.Add(new Difference(impact, isRenamed ? ChangeKind.Renamed : _onlyLooks ? ChangeKind.FormattingOnly : ChangeKind.Changed, type, name, where)
            {
                OldName = isRenamed ? oldName : null,
                Properties = _properties.OrderBy(p => p.Impact).Select(p => p.Change).ToList(),
                BrokenVisuals = broken?.Visuals ?? [],
                BrokenFormulas = broken?.Formulas ?? [],
                AsksForMissing = _asksForMissing,
            });
        }

        private static string? Empty(string? value) => string.IsNullOrEmpty(value) ? null : value;
    }
}
