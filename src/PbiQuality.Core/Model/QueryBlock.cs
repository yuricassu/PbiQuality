namespace PbiQuality.Core.Model;

/// <summary>
/// Why columns cannot be taken out of the query of a table by the tool. The same answer for the model as it was read and for the open
/// one, right before writing: both only have facts.
/// </summary>
/// <param name="Reason">pt-BR, whole sentences.</param>
/// <param name="CanBeDoneByHand">Nothing else breaks when the user takes them out in Power BI.</param>
public sealed record QueryBlock(string Reason, bool CanBeDoneByHand)
{
    /// <summary>Without any column, Power BI says that it stops loading the table.</summary>
    public const string LastColumn = "É a última coluna da consulta desta tabela. Sem nenhuma, o Power BI deixa de carregar a tabela.";

    /// <returns>Null when a step can go at the end of the query.</returns>
    public static QueryBlock? Of(IReadOnlyList<QueryFacts>? queries, string table)
    {
        if (queries?.FirstOrDefault(q => q.Kind == QueryKind.Table && q.Name == table) is not { } own) return new("A consulta desta tabela não pôde ser lida.", false);

        // Without a column that another query expects, the refresh of the whole report fails, or a query that goes by position gets another column.
        var others = queries.Where(q => q != own).ToList();
        if (others.Where(q => q.Uses.Contains(table, StringComparer.Ordinal)).Select(q => q.Name).ToList() is { Count: > 0 } users)
            return new($"{Names(users, "usa", "usam")} esta consulta. Se precisar da coluna, a atualização do relatório inteiro falha sem ela.", false);
        if (queries.Where(q => q.MayUseAny).Select(q => q.Name).ToList() is { Count: > 0 } any)
            return new($"{Names(any, "escolhe", "escolhem")} outras por um nome montado na hora (#shared ou Expression.Evaluate), e não dá para saber se usa esta.", false);
        if (others.Where(q => !q.IsReadable).Select(q => q.Name).ToList() is { Count: > 0 } unread)
            return new($"{Names(unread, "não pôde ser lida e pode", "não puderam ser lidas e podem")} usar esta.", false);

        if (!own.IsReadable) return new("O texto da consulta desta tabela não pôde ser entendido.", true);
        if (own.IsIncremental) return new("A tabela usa atualização incremental.", true);
        if (own.Mode is not "Import") return new("Só dá para tirar pela ferramenta de tabelas importadas. Esta usa outro modo de armazenamento.", true);
        if (own.Partitions != 1) return new("A tabela tem mais de uma partição.", true);
        return own.End == QueryEnd.Step ? null : new("A consulta não termina em uma etapa, e a ferramenta só acrescenta uma no fim.", true);
    }

    /// <summary>"A consulta X usa", "As consultas X, Y usam".</summary>
    private static string Names(List<string> names, string one, string many)
    {
        var (word, verb) = names.Count == 1 ? ("A consulta", one) : ("As consultas", many);
        return $"{word} {string.Join(", ", names.Take(3))}{(names.Count > 3 ? $" e mais {names.Count - 3}" : "")} {verb}";
    }
}
