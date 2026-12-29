using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Usage;

public enum RemovalStatus
{
    /// <summary>Nothing in the reports that were read nor in the model as it was read uses it: the open model is asked next.</summary>
    Candidate,

    /// <summary>Power BI would bring it back at the next refresh: it has to leave the query.</summary>
    FromQuery,

    Blocked,
}

/// <param name="Reason">Why it cannot be marked (pt-BR); null for a candidate.</param>
public sealed record RemovalCandidate(ColumnSnapshot Column, RemovalStatus Status, string? Reason);

/// <summary>
/// Which unused columns may be deleted by the tool (CLAUDE.md rule 2): only calculated ones, only when every report of the list was
/// read whole. In doubt, a column is blocked. The last word is of the open model, right before writing.
/// </summary>
public static class RemovalCandidates
{
    /// <summary>Why nothing can be deleted with these reports (pt-BR), or null.</summary>
    public static string? ProblemOf(UsageAnalysis? usage)
    {
        if (usage is null || usage.Reports.Count == 0) return "Nenhum relatório foi lido. Sem os visuais, não dá para conferir o uso.";
        if (usage.Failed is [var failed, ..])
            return $"O relatório {usage.NameOf(failed.Path)} não pôde ser lido. Sem ele, não dá para conferir o uso. Tente de novo ou tire-o da lista em Não usados.";
        if (usage.Reports.FirstOrDefault(r => r.UnreadableParts > 0 || r.MeasuresUnreadable) is { } partial)
            return $"Uma parte do relatório {usage.NameOf(partial.Path)} não pôde ser lida. Uma coluna usada nela pareceria sem uso.";
        // Too few fields to tell for a hint are enough here when none of them is in the model.
        var fields = usage.Reports.SelectMany(r => r.Uses).Select(u => u.Field).Distinct().Count();
        if (usage.Reports.All(usage.LooksForeign) || fields > 0 && usage.MissingFields.Select(m => m.Field).Distinct().Count() == fields)
            return "Menos da metade dos campos dos relatórios da lista existe neste modelo. Eles podem ser de outro modelo.";
        return null;
    }

    /// <param name="ignored">Why the user accepted the finding of a column, by table and name.</param>
    public static IReadOnlyList<RemovalCandidate> Of(ModelSnapshot model, UsageAnalysis usage, Func<ColumnSnapshot, string?>? ignored = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(usage);
        var tables = model.Tables.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var result = new List<RemovalCandidate>();
        foreach (var use in usage.Unused.Where(u => u.Object is { ObjectType: ObjectTypes.Column, Table: not null }))
        {
            if (tables.GetValueOrDefault(use.Object.Table!) is not { } table
                || table.Columns.FirstOrDefault(c => string.Equals(c.Name, use.Object.Name, StringComparison.OrdinalIgnoreCase)) is not { } column) continue;
            var (status, reason) = Judge(use, table, column, ignored?.Invoke(column));
            result.Add(new(column, status, reason));
        }
        return result;
    }

    private static (RemovalStatus, string?) Judge(ObjectUsage use, TableSnapshot table, ColumnSnapshot column, string? ignored)
    {
        if (table.Kind is TableKind.AutoDate or TableKind.CalculationGroup or TableKind.FieldParameter) return Blocked("É de uma tabela que o próprio Power BI mantém.");
        if (column.Kind == ColumnKind.CalculatedTableColumn) return Blocked("Vem do DAX da tabela calculada: para tirar, mude o DAX da tabela no Power BI.");
        if (ignored is not null) return Blocked($"Você ignorou este achado: {ignored}");
        if (table.Hierarchies.FirstOrDefault(h => h.LevelColumns.Contains(column.Name, StringComparer.OrdinalIgnoreCase)) is { } hierarchy)
            return Blocked($"Faz parte da hierarquia {hierarchy.Name}.");
        if (use.Status != UsageStatus.Unused)
            return Blocked($"É usada por {string.Join(", ", use.ReferencedBy.Take(3).Select(r => UsageAnalyzer.Describe(r)))}, que também não {(use.ReferencedBy.Count == 1 ? "é usado" : "são usados")}. "
                + "Tire primeiro quem usa e leia de novo.");
        // After the uses: a step that takes away what a hierarchy or a measure has would break the refresh.
        if (column.Kind == ColumnKind.Data) return (RemovalStatus.FromQuery, "Vem do Power Query: se sair só do modelo, volta na próxima atualização.");
        return string.IsNullOrWhiteSpace(column.Expression) ? Blocked("O DAX dela não pôde ser lido.") : (RemovalStatus.Candidate, null);
    }

    private static (RemovalStatus, string?) Blocked(string reason) => (RemovalStatus.Blocked, reason);

    /// <summary>The step that takes these columns out of a query, to be pasted by the user in Power BI. Only names: the query is not read here.</summary>
    public static string QueryStep(IEnumerable<string> columns) =>
        $"= Table.RemoveColumns(#\"Etapa anterior\", {{{string.Join(", ", columns.Select(c => $"\"{c.Replace("\"", "\"\"")}\""))}}})";
}
