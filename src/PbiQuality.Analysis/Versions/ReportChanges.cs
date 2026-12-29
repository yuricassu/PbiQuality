using PbiQuality.Dax;
using PbiQuality.ReportLayout;

namespace PbiQuality.Analysis.Versions;

internal sealed class ReportChanges(Changes all)
{
    private bool _comparesLooks;

    internal static string NameOf(VisualSnapshot visual) => visual.Title is null ? visual.Type : $"{visual.Title} ({visual.Type})";

    public void Compare()
    {
        if (all.Before.Report is not { } before || all.After.Report is not { } after)
        {
            // Two models without a report have no filter to compare.
            if (all.Before.Report is null && all.After.Report is null) all.NotCompared.Add(DifferenceTexts.NoPages);
            else all.SkipNumbers(DifferenceTexts.NoPages);
            return;
        }
        if (before.UnreadableParts + after.UnreadableParts > 0) all.SkipNumbers(DifferenceTexts.UnreadableParts);
        _comparesLooks = all.CanComparePrints && IsPbir(before) == IsPbir(after);
        if (!all.CanComparePrints) all.SkipNumbers("A formatação dos visuais e os valores dos filtros não podem ser comparados: uma das versões foi guardada em outro computador ou em outra conta do Windows.");
        else if (!_comparesLooks) all.SkipNumbers("A formatação dos visuais e os valores dos filtros não foram comparados: o formato do arquivo do relatório mudou entre as versões.");

        var report = all.Open(ComparedObject.ReportFilter, "Filtros de todas as páginas", null, null);
        CompareFilters(report, before.Filters, after.Filters);
        foreach (var field in Missing(before.Filters.SelectMany(f => f.Fields), after.Filters.SelectMany(f => f.Fields))) report.Missing($"Um filtro ainda pede um campo que não existe: {field}");
        report.Close();
        if (_comparesLooks && before.Look != after.Look) Say(ComparedObject.Report, "Relatório", null, "Tema ou configurações do relatório");

        ComparePages(before, after);
        CompareBookmarks(before, after);
        CompareMeasures(before, after);
    }

    private static bool IsPbir(ReportSnapshot report) => report.Format is ReportFormat.PbipPbir or ReportFormat.PbixPbir;

    private void Say(ComparedObject type, string name, string? where, string what)
    {
        var change = all.Open(type, name, where, null);
        change.Note(what, ChangeImpact.Organization);
        change.Close();
    }

    private void ComparePages(ReportSnapshot before, ReportSnapshot after)
    {
        var pages = Pairing<PageSnapshot>.Of(before.Pages, after.Pages, p => p.Id, p => p.Name);
        foreach (var p in pages.Removed) all.Found.Add(new Difference(ChangeImpact.Structure, ChangeKind.Removed, ComparedObject.Page, p.Name));
        foreach (var p in pages.New)
        {
            var missing = Missing([], p.Filters.SelectMany(f => f.Fields)).Select(f => $"Um filtro ainda pede um campo que não existe: {f}")
                .Concat(p.Visuals.SelectMany(v => Missing([], AskedBy(v)).Select(f => $"O visual {NameOf(v)} ainda pede um campo que não existe: {f}"))).ToList();
            all.Found.Add(new Difference(missing.Count > 0 ? ChangeImpact.Visuals : ChangeImpact.Structure, ChangeKind.New, ComparedObject.Page, p.Name)
                { Properties = missing.Select(m => new PropertyChange(m, null, null)).ToList(), AsksForMissing = missing.Count > 0 });
        }

        // Only the pages of both sides: a new one in the middle does not move the others.
        var order = after.Pages.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i, (IEqualityComparer<PageSnapshot>)ReferenceEqualityComparer.Instance);
        var positions = pages.Both.Select(p => order[p.After]).ToList();
        if (!positions.SequenceEqual(positions.Order())) Say(ComparedObject.Report, "Relatório", null, "Ordem das páginas");

        foreach (var (b, a) in pages.Both) ComparePage(b, a);
    }

    private void ComparePage(PageSnapshot before, PageSnapshot after)
    {
        var page = all.Open(ComparedObject.Page, after.Name, null, before.Name);
        CompareFilters(page, before.Filters, after.Filters);
        foreach (var field in Missing(before.Filters.SelectMany(f => f.Fields), after.Filters.SelectMany(f => f.Fields))) page.Missing($"Um filtro ainda pede um campo que não existe: {field}");
        page.Add("Oculta", before.IsHidden, after.IsHidden);
        page.Add("Dica de ferramenta", before.IsTooltip, after.IsTooltip);
        if (_comparesLooks && before.Look != after.Look) page.Note("Tamanho, fundo ou outra configuração da página", ChangeImpact.Organization);

        var visuals = Pairing<VisualSnapshot>.Of(before.Visuals, after.Visuals, v => v.Id, _ => "");
        foreach (var v in visuals.Removed) all.Found.Add(new Difference(ChangeImpact.Structure, ChangeKind.Removed, ComparedObject.Visual, NameOf(v), after.Name) { Properties = [.. FieldsOf(v, isNew: false)] });
        foreach (var v in visuals.New)
        {
            var missing = Missing([], AskedBy(v)).Select(f => new PropertyChange(AsksInVain + f, null, null)).ToList();
            all.Found.Add(new Difference(missing.Count > 0 ? ChangeImpact.Visuals : ChangeImpact.Structure, ChangeKind.New, ComparedObject.Visual, NameOf(v), after.Name)
                { Properties = [.. missing, .. FieldsOf(v, isNew: true)], AsksForMissing = missing.Count > 0 });
        }
        foreach (var (b, a) in visuals.Both) CompareVisual(b, a, after.Name);

        // Moving or painting many visuals is one thing to know, not many.
        var moved = visuals.Both.Count(v => v.Before.Position != v.After.Position);
        var painted = _comparesLooks ? visuals.Both.Count(v => v.Before.Look != v.After.Look || !SameFields(v.Before.LookFields, v.After.LookFields)) : 0;
        if (moved > 0) page.Note(moved == 1 ? "Posição ou tamanho de 1 visual" : $"Posição ou tamanho de {moved} visuais", ChangeImpact.Organization);
        if (painted > 0) page.Note(painted == 1 ? "Formatação de 1 visual" : $"Formatação de {painted} visuais", ChangeImpact.Organization);
        page.Close();
    }

    private const string AsksInVain = "Ainda pede um campo que não existe: ";

    private static IEnumerable<FieldRef> AskedBy(VisualSnapshot visual) =>
        visual.Fields.Select(f => f.Field).Concat(visual.Filters.SelectMany(f => f.Fields)).Concat(visual.SortFields).Concat(visual.RuleFields ?? []);

    /// <summary>
    /// What is asked for and the later model does not have, when it was not already so. A field that left the model is told in it, with all
    /// the visuals that ask for it, and not here.
    /// </summary>
    private List<string> Missing(IEnumerable<FieldRef> before, IEnumerable<FieldRef> after)
    {
        var already = before.Where(f => !Exists(f, all.FieldsBefore, all.Before.Report!)).Select(f => all.Renames.Key(f, true)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return after.Where(f => !Exists(f, all.FieldsAfter, all.After.Report!) && !IsToldInTheModel(f) && !IsUnknown(f) && !already.Contains(all.Renames.Key(f, false)))
            .Select(Describe).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        bool IsToldInTheModel(FieldRef field) => !field.IsUnresolved && all.FieldsBefore.Has(field) && !all.FieldsAfter.Has(field);

        // Only a level is missing, and the levels of the earlier side were not kept.
        bool IsUnknown(FieldRef field) => all.FieldsAfter.Finds(field) && !all.FieldsBefore.KnowsLevels;

        static bool Exists(FieldRef field, ModelFields model, ReportSnapshot report) => model.CanShow(field)
            || ((field.Kind == FieldKind.Measure || field.IsUnresolved) && report.Measures.Any(m => m.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Tells apart visuals of the same type without a title.</summary>
    private static IEnumerable<PropertyChange> FieldsOf(VisualSnapshot visual, bool isNew)
    {
        if (visual.Fields.Count > 0) yield return Side("Campos", Describe(visual.Fields));
        if (visual.Position?.Split(',') is [var x, var y, ..]) yield return Side("Lugar na página", $"{x} da esquerda, {y} do topo");

        PropertyChange Side(string name, string value) => isNew ? new PropertyChange(name, null, value) : new PropertyChange(name, value, null);
    }

    private bool SameFields(IEnumerable<FieldRef> before, IEnumerable<FieldRef> after) =>
        before.Select(f => all.Renames.Key(f, true)).Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(after.Select(f => all.Renames.Key(f, false)).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

    private void CompareVisual(VisualSnapshot before, VisualSnapshot after, string page)
    {
        var change = all.Open(ComparedObject.Visual, NameOf(after), page, null);
        CompareFilters(change, before.Filters, after.Filters);
        // Of an older version, the colors by rule are not known: one that already asked in vain would look new.
        foreach (var field in Missing(AskedBy(before), AskedBy(before.RuleFields is null ? after with { RuleFields = null } : after))) change.Missing(AsksInVain + field);
        if (!before.Fields.Select(f => Key(f, true)).SequenceEqual(after.Fields.Select(f => Key(f, false)), StringComparer.OrdinalIgnoreCase))
        {
            // The same field, now as an average: nothing else on the screen says that the number is another.
            var later = after.Fields.ToLookup(f => Key(f with { Aggregation = null }, false), f => f.Aggregation, StringComparer.OrdinalIgnoreCase);
            var hasOtherAggregation = before.Fields.ToLookup(f => Key(f with { Aggregation = null }, true), f => f.Aggregation, StringComparer.OrdinalIgnoreCase)
                .Any(old => old.Except(later[old.Key]).Any() && later[old.Key].Except(old).Any());
            change.Add("Campos", Describe(before.Fields), Describe(after.Fields), hasOtherAggregation ? ChangeImpact.Numbers : ChangeImpact.Structure);
        }
        else if (!before.Fields.Select(f => f.Label).SequenceEqual(after.Fields.Select(f => f.Label)))
            change.Add("Nome exibido dos campos", Labels(before), Labels(after));
        if (_comparesLooks && before.Calculations is { } old && after.Calculations is { } now && !old.Order(StringComparer.Ordinal).SequenceEqual(now.Order(StringComparer.Ordinal)))
            change.Note("Cálculo feito no próprio visual", ChangeImpact.Numbers);
        change.Add("Tipo", before.Type, after.Type, ChangeImpact.Structure);
        change.Add("Título", before.Title, after.Title);
        change.Add("Oculto", before.IsHidden, after.IsHidden);
        if (!SameFields(before.SortFields, after.SortFields) || (_comparesLooks && before.Sort != after.Sort)) change.Note("Ordenação dos dados", ChangeImpact.Organization);
        change.Close();
    }

    private static string Labels(VisualSnapshot visual) => string.Join(", ", visual.Fields.Select(f => f.Label ?? f.Field.Name));

    private string Key(VisualField field, bool isBefore) => $"{field.Role}|{field.Aggregation}|{all.Renames.Key(field.Field, isBefore)}";

    /// <summary>The values chosen are never told: they may be names of customers.</summary>
    private void CompareFilters(Changes.ObjectChange change, IReadOnlyList<FilterSnapshot> before, IReadOnlyList<FilterSnapshot> after)
    {
        var old = before.ToLookup(f => FieldsKey(f, true), StringComparer.OrdinalIgnoreCase);
        var now = after.ToLookup(f => FieldsKey(f, false), StringComparer.OrdinalIgnoreCase);
        foreach (var key in old.Select(g => g.Key).Union(now.Select(g => g.Key), StringComparer.OrdinalIgnoreCase))
        {
            var (b, a) = (old[key].ToList(), now[key].ToList());
            // Two filters of the same field may change places.
            foreach (var same in b.Where(x => a.Any(y => y.Type == x.Type && y.Values == x.Values)).ToList())
            {
                if (a.FirstOrDefault(y => y.Type == same.Type && y.Values == same.Values) is not { } twin) continue;
                b.Remove(same);
                a.Remove(twin);
            }
            for (var i = 0; i < Math.Max(b.Count, a.Count); i++)
            {
                if (i >= b.Count) change.Note($"Filtro novo: {Describe(a[i])}", ChangeImpact.Numbers);
                else if (i >= a.Count) change.Note($"Filtro removido: {Describe(b[i])}", ChangeImpact.Numbers);
                else if (b[i].Type != a[i].Type || (_comparesLooks && b[i].Values != a[i].Values)) change.Note($"Filtro alterado: {Describe(a[i])}", ChangeImpact.Numbers);
            }
        }
    }

    private string FieldsKey(FilterSnapshot filter, bool isBefore) => string.Join('|', filter.Fields.Select(f => all.Renames.Key(f, isBefore)));

    private static string Describe(FilterSnapshot filter) => filter.Fields.Count == 0 ? filter.Type : $"{string.Join(", ", filter.Fields.Select(Describe))} ({filter.Type})";

    private static string Describe(IReadOnlyList<VisualField> fields) =>
        string.Join("; ", fields.GroupBy(f => f.Role).Select(g => $"{g.Key}: {string.Join(", ", g.Select(f => f.Aggregation is null ? Describe(f.Field) : $"{f.Aggregation} de {Describe(f.Field)}"))}"));

    private static string Describe(FieldRef field) => field.Kind switch
    {
        FieldKind.Measure => $"[{field.Name}]",
        FieldKind.HierarchyLevel => $"{field.Table}[{field.Name} › {field.Level}]",
        _ when field.IsUnresolved => $"[{field.Name}]",
        _ => $"{field.Table}[{field.Name}]",
    };

    private void CompareBookmarks(ReportSnapshot before, ReportSnapshot after)
    {
        var pairs = Pairing<BookmarkSnapshot>.Of(before.Bookmarks, after.Bookmarks, b => b.Id, b => b.Name);
        foreach (var b in pairs.Removed) all.Found.Add(new Difference(ChangeImpact.Structure, ChangeKind.Removed, ComparedObject.Bookmark, b.Name));
        foreach (var b in pairs.New) all.Found.Add(new Difference(ChangeImpact.Structure, ChangeKind.New, ComparedObject.Bookmark, b.Name));
        foreach (var (b, a) in pairs.Both)
        {
            var change = all.Open(ComparedObject.Bookmark, a.Name, null, b.Name);
            if (_comparesLooks && b.State != a.State) change.Note("O que o indicador guarda", ChangeImpact.Organization);
            change.Close();
        }
    }

    private void CompareMeasures(ReportSnapshot before, ReportSnapshot after)
    {
        var pairs = Pairing<ReportMeasure>.Of(before.Measures, after.Measures, _ => null, m => m.Name);
        foreach (var m in pairs.Removed)
        {
            // Only the other measures of the report can use it; the visuals are told one by one.
            var users = all.FieldsAfter.Has(new FieldRef(m.Table, m.Name, FieldKind.Measure)) ? []
                : after.Measures.Where(o => DaxReferences.Extract(o.Expression).Any(r => r.Kind != DaxReferenceKind.Table && m.Name.Equals(r.Name, StringComparison.OrdinalIgnoreCase)
                    && !all.FieldsAfter.Has(new FieldRef(r.Table ?? o.Table, m.Name, FieldKind.Column)))).Select(o => $"medida {o.Name}, do relatório").ToList();
            all.Found.Add(new Difference(users.Count > 0 ? ChangeImpact.Numbers : ChangeImpact.Structure, ChangeKind.Removed, ComparedObject.ReportMeasure, m.Name, m.Table)
                { BrokenFormulas = users, Properties = [new("Expressão", m.Expression, null, true)] });
        }
        foreach (var m in pairs.New) all.Found.Add(new Difference(ChangeImpact.Structure, ChangeKind.New, ComparedObject.ReportMeasure, m.Name, m.Table) { Properties = [new("Expressão", null, m.Expression, true)] });
        foreach (var (b, a) in pairs.Both)
        {
            var change = all.Open(ComparedObject.ReportMeasure, a.Name, a.Table, b.Name);
            change.AddDax("Expressão", b.Expression, a.Expression, a.Table);
            change.Close();
        }
    }
}
