using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Versions;

internal sealed class QueryChanges(Changes all)
{
    public void Compare()
    {
        if (all.Before.Queries is not { } before || all.After.Queries is not { } after)
        {
            all.NotCompared.Add("As consultas do Power Query não puderam ser lidas em uma das versões.");
            return;
        }
        if (!all.CanComparePrints && before.Count + after.Count > 0)
            all.NotCompared.Add("As etapas das consultas não podem ser comparadas: uma das versões foi guardada em outro computador ou em outra conta do Windows.");

        // The query of a table has the id and the name of the table: when one comes or goes, the table already tells.
        var tables = all.Tables.Both.ToDictionary(t => t.Before.Name, t => t.After.Name, StringComparer.OrdinalIgnoreCase);
        var old = before.ToHashSet<QuerySnapshot>(ReferenceEqualityComparer.Instance);
        var pairs = Pairing<QuerySnapshot>.Of(before, after, q => q.LineageTag, q => q.Kind == QueryKind.Table && old.Contains(q) ? all.Renames.Table(q.Name) : q.Name);
        foreach (var q in pairs.Removed.Where(q => q.Kind != QueryKind.Table || tables.ContainsKey(q.Name)))
            all.Found.Add(new Difference(ChangeImpact.Structure, ChangeKind.Removed, ComparedObject.Query, q.Name));
        foreach (var q in pairs.New.Where(q => q.Kind != QueryKind.Table || tables.ContainsValue(q.Name)))
            all.Found.Add(new Difference(ChangeImpact.Structure, ChangeKind.New, ComparedObject.Query, q.Name));

        foreach (var (b, a) in pairs.Both)
        {
            // Renamed with its table: said once, there.
            var isTable = b.Kind == QueryKind.Table && a.Kind == QueryKind.Table;
            var change = all.Open(ComparedObject.Query, a.Name, null, isTable ? a.Name : b.Name);
            if (all.CanComparePrints && b.Print is not null && a.Print is not null && b.Print != a.Print)
                foreach (var step in Steps(b, a)) change.Note(step, ChangeImpact.Numbers);
            change.Add("Carregamento", Loading(b.Kind), Loading(a.Kind), ChangeImpact.Structure);
            change.Add("Pasta no Power Query", b.Group, a.Group);
            change.Close();
        }
    }

    private static string Loading(QueryKind kind) => kind switch
    {
        QueryKind.Table => "Carrega uma tabela",
        QueryKind.Parameter => "Parâmetro",
        QueryKind.Function => "Função",
        _ => "Sem carga",
    };

    private static List<string> Steps(QuerySnapshot before, QuerySnapshot after)
    {
        var found = new List<string>();
        var pairs = Pairing<QueryStep>.Of(before.Steps, after.Steps, _ => null, s => s.Name ?? $"#{s.Number}");
        found.AddRange(pairs.Both.Where(p => p.Before.Print != p.After.Print).Select(p => $"Etapa alterada: {NameOf(p.After)}"));
        // The same content under another name.
        var renamed = Pairing<QueryStep>.Of(pairs.Removed, pairs.New, s => s.Print, _ => "");
        found.AddRange(renamed.Both.Select(p => $"Etapa renomeada: {NameOf(p.Before)} → {NameOf(p.After)}"));
        found.AddRange(renamed.New.Select(s => $"Etapa nova: {NameOf(s)}"));
        found.AddRange(renamed.Removed.Select(s => $"Etapa removida: {NameOf(s)}"));
        if (found.Count == 0) found.Add(after.Kind == QueryKind.Parameter ? "Valor do parâmetro alterado" : "Conteúdo da consulta alterado");
        return found;
    }

    private static string NameOf(QueryStep step) => step.Name ?? $"etapa {step.Number}";
}
