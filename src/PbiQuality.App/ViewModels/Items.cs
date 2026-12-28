using CommunityToolkit.Mvvm.ComponentModel;
using PbiQuality.Analysis.Overview;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// Row models for lists and grids. Plain read-only wrappers around the snapshot.
/// Every row type overrides ToString: WPF gives it to screen readers as the name of the row.
/// </summary>
public sealed class ObservationItem(Observation observation)
{
    public string Title => observation.Title;
    public string Detail => observation.Detail;

    /// <summary>Rule to open on the rules page; null for notes that are not rules.</summary>
    public string? RuleId => observation.RuleId;
    public ObservationArea Area => observation.Area;
    public Severity Severity => observation.Severity;
    public bool IsInfo => Severity == Severity.Info;

    /// <summary>Rules always say their group in words; plain notes only when not informational.</summary>
    public bool ShowSeverityLabel => RuleId is not null || !IsInfo;

    public SymbolRegular Icon => Severity switch
    {
        Severity.Error => SymbolRegular.ErrorCircle24,
        Severity.Warning => SymbolRegular.Warning24,
        _ => RuleId is null ? SymbolRegular.Info24 : SymbolRegular.Wrench24,
    };

    /// <summary>Text equivalent of the icon color, so meaning never depends on color alone.</summary>
    /// Rules use the report's words (<see cref="Analysis.Report.Labels.Group"/>); plain notes are "Informação".
    public string SeverityLabel => RuleId is null && IsInfo ? "Informação" : Analysis.Report.Labels.Group(observation.Kind, Severity);

    public override string ToString() => ShowSeverityLabel ? $"{Title}, {SeverityLabel}" : Title;
}

/// <summary>A rule a measure breaks, for the measure detail.</summary>
public sealed record MeasureRuleItem(string RuleId, string Title, string Detail, SymbolRegular Icon, Severity Severity, string GroupLabel)
{
    /// <summary>"Medida sem formato" from the rule's singular title.</summary>
    public string Heading => Title.Length == 0 ? Title : char.ToUpperInvariant(Title[0]) + Title[1..];

    // Each one is itself: WPF keeps what screen readers see by equal item, and an equal one of another object would hide the button of this one.
    public bool Equals(MeasureRuleItem? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    /// <summary>"DOC002 · Atenção".</summary>
    public string Caption => $"{RuleId} · {GroupLabel}";

    public override string ToString() => $"{Heading}, {Caption}";
}

public sealed partial class ColumnItem(ColumnSnapshot c) : ObservableObject
{
    /// <summary>Known only after the model is read, or never.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Bytes))]
    private ObjectSize _size = ObjectSize.None;

    /// <summary>To sort the grid; what has no size counts as the smallest.</summary>
    public long Bytes => Size.Bytes ?? -1;

    public string Name => c.Name;
    public string DataType => Display.DataType(c.DataType);
    public string Kind => Display.ColumnKind(c.Kind);
    public string SummarizeBy => Display.SummarizeBy(c.SummarizeBy);
    public string Format => c.FormatString ?? "";
    public string Folder => c.DisplayFolder ?? "";
    public string SortBy => c.SortByColumn ?? "";
    public string Description => c.Description ?? "";
    public string Expression => Display.Dax(c.Expression);
    public bool IsHidden => c.IsHidden;
    public bool IsKey => c.IsKey;
    public bool IsCalculated => c.Kind == ColumnKind.Calculated;

    public override string ToString() => $"{Name}, {DataType}{(IsHidden ? ", oculta" : "")}";
}

public sealed class MeasureItem(MeasureSnapshot m)
{
    public string Table => m.Table;
    public string Name => m.Name;
    public string Expression { get; } = Display.Dax(m.Expression);
    public string Format => m.FormatString ?? (m.FormatStringExpression is null ? "" : "Dinâmico");
    public string FormatExpression => Display.Dax(m.FormatStringExpression);
    public string Folder => m.DisplayFolder ?? "";
    public string Description => m.Description ?? "";
    public string ErrorMessage => m.ErrorMessage ?? "";
    public string DetailRowsExpression => Display.Dax(m.DetailRowsExpression);
    public string KpiTarget => Display.Dax(m.KpiTargetExpression);
    public bool IsHidden => m.IsHidden;
    public bool HasError => m.ErrorMessage is not null;

    private bool? _canFormat;

    /// <summary>The format page would change this measure (computed on first use: formatting is not free).</summary>
    public bool CanFormat => _canFormat ??= new FormatItem(m, PbiQuality.Dax.DaxFormatter.Format(m.Expression)).IsFormatted; // same rule as the page

    /// <summary>Same criterion as DOC001: a description that only repeats the name or the DAX does not count.</summary>
    public bool HasDescription { get; } = DescriptionText.Problem(m, m.Description) is null;

    public bool HasFormatExpression => m.FormatStringExpression is not null;
    public bool HasDetailRows => m.DetailRowsExpression is not null;
    public bool IsKpi => m.KpiTargetExpression is not null || m.KpiStatusExpression is not null;

    /// <summary>"[Medida]" as referenced in DAX.</summary>
    public string Reference => $"[{m.Name}]";

    public override string ToString() => $"{Name}, tabela {Table}{(HasError ? ", com erro" : "")}{(IsHidden ? ", oculta" : "")}";

    public bool Matches(string term) =>
        Name.ContainsText(term)
        || Table.ContainsText(term)
        || Folder.ContainsText(term)
        || Expression.ContainsText(term);
}

public sealed class HierarchyItem(HierarchySnapshot h)
{
    public string Name => h.Name;
    public string Levels => string.Join(" › ", h.LevelColumns);

    public override string ToString() => $"{Name}: {Levels}";
}

public sealed partial class TableItem : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(Subtitle))]
    private ObjectSize _size = ObjectSize.None;

    public void ApplySizes(ModelSizes sizes)
    {
        Size = sizes.OfTable(Name);
        foreach (var column in Columns) column.Size = sizes.OfColumn(Name, column.Name);
    }

    public TableItem(TableSnapshot t)
    {
        Snapshot = t;
        Columns = t.Columns.Select(c => new ColumnItem(c)).ToList();
        Measures = t.Measures.Select(m => new MeasureItem(m)).ToList();
        Hierarchies = t.Hierarchies.Select(h => new HierarchyItem(h)).ToList();
        CalculationItems = t.CalculationItems.Select(i => $"{i.Name}: {Display.Dax(i.Expression)}").ToList();
    }

    public TableSnapshot Snapshot { get; }
    public string Name => Snapshot.Name;
    public TableKind KindValue => Snapshot.Kind;
    public string Kind => Display.TableKind(Snapshot.Kind);
    public string Storage => Display.StorageMode(Snapshot.StorageMode);
    public string Description => Snapshot.Description ?? "";
    public string Expression => Display.Dax(Snapshot.Expression);
    public bool IsHidden => Snapshot.IsHidden;
    public bool HasExpression => Snapshot.Expression is not null;
    public IReadOnlyList<ColumnItem> Columns { get; }
    public IReadOnlyList<MeasureItem> Measures { get; }
    public IReadOnlyList<HierarchyItem> Hierarchies { get; }
    public IReadOnlyList<string> CalculationItems { get; }

    /// <summary>"24 colunas · 12 medidas · 3,4 MB" for the list.</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { Plural(Columns.Count, "coluna", "colunas") };
            if (Measures.Count > 0) parts.Add(Plural(Measures.Count, "medida", "medidas"));
            if (Hierarchies.Count > 0) parts.Add(Plural(Hierarchies.Count, "hierarquia", "hierarquias"));
            if (Size.Bytes is not null) parts.Add(Size.Text);
            return string.Join(" · ", parts);
        }
    }

    public string Subtitle => string.Join(" · ", new[] { Kind, Storage, Size.Detail }.Where(p => p.Length > 0));

    public override string ToString() => $"{Name}, {Summary}{(IsHidden ? ", oculta" : "")}";

    public bool Matches(string term) =>
        Name.ContainsText(term)
        || Columns.Any(c => c.Name.ContainsText(term))
        || Measures.Any(m => m.Name.ContainsText(term));

    internal static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}

public sealed class RelationshipItem(RelationshipSnapshot r)
{
    public string From => $"{r.FromTable}[{r.FromColumn}]";
    public string To => $"{r.ToTable}[{r.ToColumn}]";
    public string Cardinality => Display.Cardinality(r);
    public string Direction => Display.Direction(r.CrossFilteringBehavior);
    public bool IsBidirectional => r.IsBidirectional;
    public bool IsManyToMany => r.IsManyToMany;
    public bool IsActive => r.IsActive;
    public string Status => r.IsActive ? "Ativo" : "Inativo";

    public override string ToString() => $"{From} para {To}, {Cardinality}, {Status}";
}

public sealed class RoleItem(RoleSnapshot role)
{
    public string Name => role.Name;
    public string Permission => role.ModelPermission switch
    {
        "Read" => "Leitura",
        "ReadRefresh" => "Leitura e atualização",
        "Administrator" => "Administrador",
        "None" => "Nenhuma",
        _ => role.ModelPermission,
    };

    public IReadOnlyList<RoleTableItem> Tables { get; } = role.TablePermissions.Select(p => new RoleTableItem(p)).ToList();
    public string Summary => TableItem.Plural(Tables.Count, "tabela com regra", "tabelas com regra");

    public override string ToString() => $"{Name}, {Summary}";
}

public sealed class RoleTableItem(TablePermissionSnapshot p)
{
    public string Table => p.Table;
    public string Filter => Display.Dax(p.FilterExpression);
    public bool HasFilter => p.FilterExpression is not null;
    public bool TableHidden => p.MetadataPermission == "None";
    public string HiddenColumns => string.Join(", ", p.HiddenColumns);
    public bool HasHiddenColumns => p.HiddenColumns.Count > 0;

    public override string ToString() => Table;
}
