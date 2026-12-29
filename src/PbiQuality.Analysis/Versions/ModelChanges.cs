using System.Globalization;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Versions;

internal sealed class ModelChanges
{
    private const string UnknownType = "Unknown"; // the files of a project do not have the type of what is calculated
    private readonly Changes _all;
    private readonly Renames _renames;
    private readonly ILookup<(string Table, string Name), (string Place, bool IsFormula)> _brokenFields;
    private readonly ILookup<string, (string Place, bool IsFormula)> _brokenTables;
    private readonly ILookup<string, (string Place, bool IsFormula)> _brokenMeasures;

    public ModelChanges(Changes all)
    {
        (_all, _renames) = (all, all.Renames);
        var broken = BrokenVisuals().Select(b => (b.Field, Place: (b.Place, IsFormula: false))).Concat(BrokenFormulas().Select(b => (b.Field, Place: (b.Place, IsFormula: true)))).Distinct().ToList();
        _brokenMeasures = broken.Where(b => b.Field.Kind == FieldKind.Measure).ToLookup(b => b.Field.Name, b => b.Place, StringComparer.OrdinalIgnoreCase);
        var others = broken.Where(b => b.Field.Kind != FieldKind.Measure).ToList();
        _brokenFields = others.ToLookup(b => (b.Field.Table, b.Field.Name), b => b.Place, Renames.Names);
        _brokenTables = others.ToLookup(b => b.Field.Table, b => b.Place, StringComparer.OrdinalIgnoreCase);
    }

    public void Compare()
    {
        CompareModel();
        CompareTables();
        CompareMeasures();
        CompareRelationships();
        CompareRoles();
        CheckAutomaticDates();
    }

    /// <summary>Fields the later report asks for that were in the earlier model and are not in the later one.</summary>
    private IEnumerable<(FieldRef Field, string Place)> BrokenVisuals()
    {
        if (_all.After.Report is not { } report) return [];
        var (then, now) = (_all.FieldsBefore, _all.FieldsAfter);
        var own = report.Measures.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Uses(report).Where(u => !u.Field.IsUnresolved && then.Has(u.Field) && !now.Has(u.Field) && !(u.Field.Kind == FieldKind.Measure && own.Contains(u.Field.Name)));
    }

    /// <summary>The same for the formulas of the later model.</summary>
    private IEnumerable<(FieldRef Field, string Place)> BrokenFormulas()
    {
        var (then, now) = (_all.FieldsBefore, _all.FieldsAfter);
        var own = _all.After.Report?.Measures ?? [];
        var ownNames = own.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (dax, table, place, seesOwn) in Formulas(_all.After.Model).Select(f => (f.Dax, f.Table, f.Place, false)).Concat(own.Select(m => ((string?)m.Expression, m.Table, $"medida {m.Name}, do relatório", true))))
            foreach (var reference in DaxReferences.Extract(dax))
            {
                var (of, name) = (reference.Table ?? table, reference.Name);
                if (reference.Kind == DaxReferenceKind.Table)
                {
                    if (then.HasTable(of) && !now.HasTable(of)) yield return (new FieldRef(of, "", FieldKind.Column), place);
                    continue;
                }
                var (column, measure) = (new FieldRef(of, name!, FieldKind.Column), new FieldRef(of, name!, FieldKind.Measure));
                if (now.Has(column) || now.Has(measure) || seesOwn && ownNames.Contains(name!)) continue;
                if (then.Has(column)) yield return (column, place);
                else if (then.Has(measure)) yield return (measure, place);
            }
    }

    private static IEnumerable<(string? Dax, string Table, string Place)> Formulas(ModelSnapshot model)
    {
        foreach (var t in model.Tables)
        {
            yield return (t.Expression, t.Name, $"tabela {t.Name}");
            foreach (var c in t.Columns) yield return (c.Expression, t.Name, $"coluna {t.Name}[{c.Name}]");
            foreach (var i in t.CalculationItems) yield return (i.Expression, t.Name, $"item de cálculo {i.Name}");
            foreach (var m in t.Measures)
                foreach (var dax in new[] { m.Expression, m.DetailRowsExpression, m.FormatStringExpression, m.KpiTargetExpression, m.KpiStatusExpression, m.KpiTrendExpression })
                    yield return (dax, t.Name, $"medida {m.Name}");
        }
        foreach (var r in model.Roles)
            foreach (var p in r.TablePermissions) yield return (p.FilterExpression, p.Table, $"função {r.Name}");
    }

    private static IEnumerable<(FieldRef Field, string Place)> Uses(ReportSnapshot report)
    {
        foreach (var field in report.Filters.SelectMany(f => f.Fields)) yield return (field, "Filtro do relatório");
        foreach (var page in report.Pages)
        {
            foreach (var field in page.Filters.SelectMany(f => f.Fields)) yield return (field, $"Filtro da página {page.Name}");
            foreach (var visual in page.Visuals)
                foreach (var field in visual.Fields.Select(f => f.Field).Concat(visual.Filters.SelectMany(f => f.Fields)).Concat(visual.SortFields).Concat(visual.RuleFields ?? []))
                    yield return (field, $"{page.Name} › {ReportChanges.NameOf(visual)}");
        }
    }

    private void CompareModel()
    {
        var (b, a) = (_all.Before.Model, _all.After.Model);
        var change = _all.Open(ComparedObject.Model, "Opções do modelo", null, null);
        change.Add("Data/hora automática", b.AutoDateTimeEnabled, a.AutoDateTimeEnabled, ChangeImpact.Structure);
        change.Add("Desencorajar medidas implícitas", b.DiscourageImplicitMeasures, a.DiscourageImplicitMeasures);
        change.Add("Idioma", b.Culture, a.Culture);
        change.Close();
    }

    private void CompareTables()
    {
        foreach (var t in _all.Tables.Removed) AddOrRemove(ChangeKind.Removed, ComparedObject.Table, t.Name, null, Of(_brokenTables[t.Name]));
        foreach (var t in _all.Tables.New) AddOrRemove(ChangeKind.New, ComparedObject.Table, t.Name, null);
        foreach (var (b, a) in _all.Tables.Both)
        {
            var change = _all.Open(ComparedObject.Table, a.Name, null, b.Name);
            change.AddDax("Expressão", b.Expression, a.Expression, a.Name);
            change.AddDax("Expressão sem seleção", b.NoSelectionExpression, a.NoSelectionExpression, a.Name);
            change.AddDax("Expressão com várias seleções", b.MultipleOrEmptySelectionExpression, a.MultipleOrEmptySelectionExpression, a.Name);
            change.Add("Tabela de datas", IsDates(b), IsDates(a), ChangeImpact.Numbers);
            if (b.Precedence is { } old && a.Precedence is { } now) change.Add("Precedência", old.ToString(CultureInfo.InvariantCulture), now.ToString(CultureInfo.InvariantCulture), ChangeImpact.Numbers);
            if (HasOther(b.SourcePrint, a.SourcePrint)) change.Note("Origem dos dados", ChangeImpact.Numbers);
            if (HasOther(b.RefreshPrint, a.RefreshPrint)) change.Note("Atualização incremental", ChangeImpact.Numbers);
            change.Add("Tipo", KindOf(b.Kind), KindOf(a.Kind), ChangeImpact.Structure);
            change.Add("Modo de armazenamento", b.StorageMode, a.StorageMode, ChangeImpact.Structure);
            change.Add("Oculta", b.IsHidden, a.IsHidden);
            change.Add("Descrição", b.Description, a.Description);
            change.Close(b.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase) ? null : Of(_brokenTables[b.Name]));
            CompareHierarchies(b, a);
            CompareItems(b, a);
        }
        foreach (var (table, columns) in _all.Columns) CompareColumns(table, columns);
    }

    /// <summary>Only when both sides were read, and with the same key.</summary>
    private bool HasOther(string? before, string? after) => _all.CanComparePrints && before is not null && after is not null && before != after;

    private static bool IsDates(TableSnapshot table) => table.DataCategory == "Time";

    private static string KindOf(TableKind kind) => kind switch
    {
        TableKind.Calculated => "Calculada",
        TableKind.CalculationGroup => "Grupo de cálculo",
        TableKind.FieldParameter => "Parâmetro de campo",
        _ => "Carregada por consulta",
    };

    private void CompareColumns(TableSnapshot table, Pairing<ColumnSnapshot> columns)
    {
        foreach (var c in columns.Removed) AddOrRemove(ChangeKind.Removed, ComparedObject.Column, c.Name, table.Name, Of(_brokenFields[(c.Table, c.Name)]));
        foreach (var c in columns.New) AddOrRemove(ChangeKind.New, ComparedObject.Column, c.Name, table.Name);
        foreach (var (b, a) in columns.Both)
        {
            var change = _all.Open(ComparedObject.Column, a.Name, table.Name, b.Name);
            change.AddDax("Expressão", b.Expression, a.Expression, table.Name);
            if (b.DataType != UnknownType && a.DataType != UnknownType) change.Add("Tipo de dados", b.DataType, a.DataType, ChangeImpact.Numbers);
            if (b.SourceColumn is not null && a.SourceColumn is not null) change.Add("Coluna de origem", b.SourceColumn, a.SourceColumn, ChangeImpact.Numbers);
            change.Add("Chave", b.IsKey, a.IsKey, ChangeImpact.Structure);
            change.Add("Ordenar por", b.SortByColumn is null ? null : _renames.Column(b.Table, b.SortByColumn), a.SortByColumn);
            change.Add("Resumir por", Summary(b.SummarizeBy), Summary(a.SummarizeBy));
            change.Add("Formato", b.FormatString, a.FormatString);
            change.Add("Pasta", b.DisplayFolder, a.DisplayFolder);
            change.Add("Oculta", b.IsHidden, a.IsHidden);
            change.Add("Descrição", b.Description, a.Description);
            change.Close(Of(_brokenFields[(b.Table, b.Name)]));
        }
    }

    private static string Summary(string value) => value switch
    {
        "None" => "Não resumir",
        "Default" => "Padrão",
        "Sum" => "Soma",
        "Average" => "Média",
        "Min" => "Mínimo",
        "Max" => "Máximo",
        "Count" => "Contagem",
        "DistinctCount" => "Contagem distinta",
        _ => value,
    };

    private void CompareMeasures()
    {
        foreach (var m in _all.Measures.Removed) AddOrRemove(ChangeKind.Removed, ComparedObject.Measure, m.Name, m.Table, Of(_brokenMeasures[m.Name]), m.Expression);
        foreach (var m in _all.Measures.New) AddOrRemove(ChangeKind.New, ComparedObject.Measure, m.Name, m.Table, null, m.Expression);
        foreach (var (b, a) in _all.Measures.Both)
        {
            var change = _all.Open(ComparedObject.Measure, a.Name, a.Table, b.Name);
            change.AddDax("Expressão", b.Expression, a.Expression, a.Table);
            change.AddDax("Linhas de detalhe", b.DetailRowsExpression, a.DetailRowsExpression, a.Table, ChangeImpact.Organization);
            change.AddDax("Destino do KPI", b.KpiTargetExpression, a.KpiTargetExpression, a.Table);
            change.AddDax("Status do KPI", b.KpiStatusExpression, a.KpiStatusExpression, a.Table);
            change.AddDax("Tendência do KPI", b.KpiTrendExpression, a.KpiTrendExpression, a.Table);
            change.AddDax("Formato dinâmico", b.FormatStringExpression, a.FormatStringExpression, a.Table, ChangeImpact.Organization);
            change.Add("Formato", b.FormatString, a.FormatString);
            change.Add("Tabela", _renames.Table(b.Table), a.Table);
            change.Add("Pasta", b.DisplayFolder, a.DisplayFolder);
            change.Add("Oculta", b.IsHidden, a.IsHidden);
            change.Add("Descrição", b.Description, a.Description);
            if (_all.Before.Model.Source == ModelSource.Desktop && _all.After.Model.Source == ModelSource.Desktop) // the files of a project do not tell
                change.Add("Situação", State(b), State(a), ChangeImpact.Numbers);
            change.Close(Of(_brokenMeasures[b.Name]));
        }
    }

    private static string State(MeasureSnapshot m) => string.IsNullOrEmpty(m.ErrorMessage) ? "Sem erro" : "Com erro";

    private void CompareHierarchies(TableSnapshot b, TableSnapshot a)
    {
        var pairs = Pairing<HierarchySnapshot>.Of(b.Hierarchies, a.Hierarchies, _ => null, h => h.Name);
        foreach (var h in pairs.Removed) AddOrRemove(ChangeKind.Removed, ComparedObject.Hierarchy, h.Name, a.Name, Of(_brokenFields[(b.Name, h.Name)]));
        foreach (var h in pairs.New) AddOrRemove(ChangeKind.New, ComparedObject.Hierarchy, h.Name, a.Name);
        foreach (var (x, y) in pairs.Both)
        {
            var change = _all.Open(ComparedObject.Hierarchy, y.Name, a.Name, x.Name);
            change.Add("Níveis", string.Join(" › ", x.LevelColumns.Select(c => _renames.Column(b.Name, c))), string.Join(" › ", y.LevelColumns), ChangeImpact.Structure);
            change.Add("Oculta", x.IsHidden, y.IsHidden);
            change.Close();
        }
    }

    private void CompareItems(TableSnapshot b, TableSnapshot a)
    {
        var pairs = Pairing<CalculationItemSnapshot>.Of(b.CalculationItems, a.CalculationItems, _ => null, i => i.Name);
        foreach (var i in pairs.Removed) AddOrRemove(ChangeKind.Removed, ComparedObject.CalculationItem, i.Name, a.Name, null, i.Expression);
        foreach (var i in pairs.New) AddOrRemove(ChangeKind.New, ComparedObject.CalculationItem, i.Name, a.Name, null, i.Expression);
        foreach (var (x, y) in pairs.Both)
        {
            var change = _all.Open(ComparedObject.CalculationItem, y.Name, a.Name, x.Name);
            change.AddDax("Expressão", x.Expression, y.Expression, a.Name);
            change.AddDax("Formato dinâmico", x.FormatStringExpression, y.FormatStringExpression, a.Name, ChangeImpact.Organization);
            change.Close();
        }
    }

    /// <summary>By the two columns: the name of a relationship is a code that nobody sees.</summary>
    private void CompareRelationships()
    {
        var before = Relevant(_all.Before.Model);
        var after = Relevant(_all.After.Model);
        var old = before.ToHashSet<RelationshipSnapshot>(ReferenceEqualityComparer.Instance);
        var pairs = Pairing<RelationshipSnapshot>.Of(before, after, _ => null, r => old.Contains(r)
            ? Ends(_renames.Table(r.FromTable), _renames.Column(r.FromTable, r.FromColumn), _renames.Table(r.ToTable), _renames.Column(r.ToTable, r.ToColumn))
            : Ends(r.FromTable, r.FromColumn, r.ToTable, r.ToColumn));
        foreach (var r in pairs.Removed) _all.Found.Add(new Difference(ChangeImpact.Numbers, ChangeKind.Removed, ComparedObject.Relationship, NameOf(r)));
        foreach (var r in pairs.New) _all.Found.Add(new Difference(ChangeImpact.Numbers, ChangeKind.New, ComparedObject.Relationship, NameOf(r)));
        foreach (var (b, a) in pairs.Both)
        {
            var change = _all.Open(ComparedObject.Relationship, NameOf(a), null, null);
            change.Add("Ativo", b.IsActive, a.IsActive, ChangeImpact.Numbers);
            change.Add("Cardinalidade", Cardinality(b), Cardinality(a), ChangeImpact.Numbers);
            change.Add("Direção do filtro", Direction(b), Direction(a), ChangeImpact.Numbers);
            if (b.Options is not null && a.Options is not null && b.Options != a.Options) change.Note("Integridade referencial, junção por data ou filtro de segurança", ChangeImpact.Numbers);
            change.Close();
        }

        static List<RelationshipSnapshot> Relevant(ModelSnapshot model)
        {
            var automatic = model.Tables.Where(t => t.Kind == TableKind.AutoDate).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return model.Relationships.Where(r => !automatic.Contains(r.FromTable) && !automatic.Contains(r.ToTable)).ToList();
        }
        static string Ends(string fromTable, string from, string toTable, string to) => $"{fromTable}[{from}] → {toTable}[{to}]";
        static string NameOf(RelationshipSnapshot r) => Ends(r.FromTable, r.FromColumn, r.ToTable, r.ToColumn);
        static string Cardinality(RelationshipSnapshot r) => $"{Side(r.FromCardinality)} para {Side(r.ToCardinality)}";
        static string Side(string side) => side switch { "One" => "um", "Many" => "muitos", _ => side };
        static string Direction(RelationshipSnapshot r) => r.CrossFilteringBehavior switch { "OneDirection" => "Única", "BothDirections" => "Ambas", "Automatic" => "Automática", var other => other };
    }

    private void CompareRoles()
    {
        var pairs = Pairing<RoleSnapshot>.Of(_all.Before.Model.Roles, _all.After.Model.Roles, _ => null, r => r.Name);
        foreach (var r in pairs.Removed) _all.Found.Add(new Difference(ChangeImpact.Numbers, ChangeKind.Removed, ComparedObject.Role, r.Name));
        foreach (var r in pairs.New) _all.Found.Add(new Difference(ChangeImpact.Numbers, ChangeKind.New, ComparedObject.Role, r.Name));
        foreach (var (b, a) in pairs.Both)
        {
            var change = _all.Open(ComparedObject.Role, a.Name, null, b.Name);
            change.Add("Permissão", b.ModelPermission, a.ModelPermission, ChangeImpact.Numbers);
            var tables = Pairing<TablePermissionSnapshot>.Of(b.TablePermissions, a.TablePermissions, _ => null,
                p => b.TablePermissions.Contains(p, ReferenceEqualityComparer.Instance) ? _renames.Table(p.Table) : p.Table);
            foreach (var (x, y) in tables.Both.Select(p => ((TablePermissionSnapshot?)p.Before, (TablePermissionSnapshot?)p.After))
                         .Concat(tables.Removed.Select(p => ((TablePermissionSnapshot?)p, (TablePermissionSnapshot?)null)))
                         .Concat(tables.New.Select(p => ((TablePermissionSnapshot?)null, (TablePermissionSnapshot?)p))))
            {
                var table = y?.Table ?? _renames.Table(x!.Table);
                change.AddDax($"Filtro de {table}", x?.FilterExpression, y?.FilterExpression, table);
                change.Add($"Acesso a {table}", Access(x), Access(y), ChangeImpact.Numbers);
                change.Add($"Colunas bloqueadas em {table}", string.Join(", ", (x?.HiddenColumns ?? []).Select(c => _renames.Column(x!.Table, c)).Order(StringComparer.OrdinalIgnoreCase)),
                    string.Join(", ", (y?.HiddenColumns ?? []).Order(StringComparer.OrdinalIgnoreCase)), ChangeImpact.Numbers);
            }
            change.Close();
        }

        static string? Access(TablePermissionSnapshot? p) => p?.MetadataPermission switch { "None" => "Bloqueada", _ => null };
    }

    /// <summary>What is read of the report does not tell a visual that shows the date from one that shows its year: when the automatic year is gone, only says so.</summary>
    private void CheckAutomaticDates()
    {
        if (_all.After.Report is not { } report) return;
        var (then, now) = (WithAutomaticDate(_all.Before.Model), WithAutomaticDate(_all.After.Model));
        var asked = Uses(report).Select(u => (u.Field.Table, u.Field.Name)).ToHashSet(Renames.Names);
        var lost = _all.Columns.SelectMany(c => c.Pairs.Both).Where(c => then.Contains((c.Before.Table, c.Before.Name)) && !now.Contains((c.After.Table, c.After.Name)) && asked.Contains((c.After.Table, c.After.Name)))
            .Select(c => $"{c.After.Table}[{c.After.Name}]").ToList();
        if (lost.Count > 0) _all.SkipVisuals($"A data automática foi desligada em {string.Join(", ", lost)}: um visual que mostra o ano, o mês ou o dia dela pode ter quebrado, e isso não foi conferido.");

        static HashSet<(string, string)> WithAutomaticDate(ModelSnapshot model)
        {
            var automatic = model.Tables.Where(t => t.Kind == TableKind.AutoDate).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return model.Relationships.Where(r => automatic.Contains(r.ToTable)).Select(r => (r.FromTable, r.FromColumn)).ToHashSet(Renames.Names);
        }
    }

    private void AddOrRemove(ChangeKind kind, ComparedObject type, string name, string? table, Broken? broken = null, string? dax = null) =>
        _all.Found.Add(new Difference(broken?.Impact ?? ChangeImpact.Structure, kind, type, name, table)
        {
            BrokenVisuals = broken?.Visuals ?? [],
            BrokenFormulas = broken?.Formulas ?? [],
            Properties = string.IsNullOrEmpty(dax) ? [] : [kind == ChangeKind.New ? new PropertyChange("Expressão", null, dax, true) : new PropertyChange("Expressão", dax, null, true)],
        });

    private static Broken? Of(IEnumerable<(string Place, bool IsFormula)> places)
    {
        var all = places.Distinct().ToList();
        return all.Count == 0 ? null : new Broken(all.Where(p => !p.IsFormula).Select(p => p.Place).ToList(), all.Where(p => p.IsFormula).Select(p => p.Place).ToList());
    }
}
