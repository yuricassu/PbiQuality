using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;

namespace PbiQuality.Tom;

/// <summary>
/// The only place that deletes from a model, and the only one that adds to it: calculated columns, by the exception of CLAUDE.md rule 2.
/// Callers must check, get the user's confirmation and save the backup first.
/// </summary>
public static class ColumnWriter
{
    /// <summary>Looks for uses in the open model. Writes nothing.</summary>
    public static IReadOnlyList<ColumnCheck> Check(string serverAddress, string databaseId, IReadOnlyList<ColumnToRemove> columns)
    {
        using var server = new Server();
        return ColumnStager.Check(ModelWriter.Open(server, serverAddress, databaseId), columns);
    }

    /// <summary>Deletes all of them or none: each one is looked at again, over the same connection, right before.</summary>
    /// <param name="columns">As the backup has them.</param>
    public static RemovalResult Remove(string serverAddress, string databaseId, IReadOnlyList<RemovedColumn> columns)
    {
        using var server = new Server();
        var model = ModelWriter.Open(server, serverAddress, databaseId);
        var before = ColumnStager.ErrorsOf(model);
        var blocked = ColumnStager.StageRemoval(model, columns);
        if (blocked.Count > 0) return new([], blocked, []);
        ModelWriter.Save(model);

        return new(columns, [], NewErrors(model, before));
    }

    /// <summary>Written: from here on nothing may look like a failure of the write.</summary>
    private static IReadOnlyList<ModelError> NewErrors(Model model, IReadOnlyList<ModelError> before)
    {
        try
        {
            model.Sync();
            return ColumnStager.ErrorsOf(model).Where(e => before.All(b => b.Where != e.Where)).ToList();
        }
        catch (Exception)
        {
            return [new("modelo", "Não foi possível conferir o modelo depois da gravação.")];
        }
    }

    /// <summary>Brings back columns that this tool deleted. What is in the way stays as it is, and the column is skipped.</summary>
    public static RecreationResult Recreate(string serverAddress, string databaseId, IReadOnlyList<RemovedColumn> columns)
    {
        using var server = new Server();
        var model = ModelWriter.Open(server, serverAddress, databaseId);
        var before = ColumnStager.ErrorsOf(model);
        var result = ColumnStager.StageRecreation(model, columns);
        if (result.Recreated.Count == 0) return result;
        ModelWriter.Save(model);
        return result with { NewErrors = NewErrors(model, before) };
    }
}

/// <summary>The pure part, on a model in memory.</summary>
internal static class ColumnStager
{
    public static IReadOnlyList<ColumnCheck> Check(Model model, IReadOnlyList<ColumnToRemove> columns)
    {
        var scanner = new ColumnReferenceScanner(model);
        return columns.Select(wanted =>
        {
            if (Find(model, wanted.Table, wanted.Name) is not { } column) return new ColumnCheck(wanted, null, ["Não existe mais no modelo com esse nome."]);
            var blocks = scanner.BlocksOf(column);
            if (blocks.Count > 0 || column is not CalculatedColumn calculated) return new ColumnCheck(wanted, null, blocks);
            return (calculated.Expression ?? "") != wanted.Expression ? new ColumnCheck(wanted, null, ["O DAX da coluna mudou no Power BI desde a leitura. Leia de novo."])
                : new ColumnCheck(wanted, ColumnDefinition.Of(calculated), []);
        }).ToList();
    }

    /// <returns>What is in the way: then nothing was staged.</returns>
    public static IReadOnlyList<ColumnCheck> StageRemoval(Model model, IReadOnlyList<RemovedColumn> columns)
    {
        var checks = Check(model, columns.Select(c => new ColumnToRemove(c.Table, c.Name, c.Expression)).ToList());
        var blocked = checks.Zip(columns, (now, saved) => now.IsFree && now.Definition! != saved
            ? now with { Definition = null, Blocks = ["A coluna mudou no Power BI desde a conferência."] } : now).Where(c => !c.IsFree).ToList();
        if (blocked.Count > 0) return blocked;
        foreach (var saved in columns)
        {
            var column = Find(model, saved.Table, saved.Name)!;
            column.Table.Columns.Remove(column);
        }
        return [];
    }

    public static RecreationResult StageRecreation(Model model, IReadOnlyList<RemovedColumn> columns)
    {
        var (done, skipped, notes) = (new List<RemovedColumn>(), new List<SkippedColumn>(), new List<string>());
        // One that is sorted by another of the same backup goes after it.
        foreach (var saved in columns.OrderBy(c => ColumnDefinition.SortOf(c) is { } sort && columns.Any(o => o.Table == c.Table && string.Equals(o.Name, sort, StringComparison.OrdinalIgnoreCase)) ? 1 : 0))
        {
            void Skip(string problem) => skipped.Add(new(saved, problem));
            if (model.Tables.Find(saved.Table) is not { } table) { Skip("A tabela não existe mais no modelo."); continue; }
            if (TomSnapshotMapper.IsKeptByPowerBi(table)) { Skip("O próprio Power BI mantém a tabela."); continue; }
            if (table.Columns.Find(saved.Name) is not null) { Skip("Já existe uma coluna com esse nome. Ela não é substituída."); continue; }
            if (table.Measures.Find(saved.Name) is not null) { Skip("Já existe uma medida com esse nome na tabela. Ela não é substituída."); continue; }
            CalculatedColumn column;
            string? lostSort;
            try { (column, lostSort) = ColumnDefinition.Read(saved, model.Database.CompatibilityLevel, name => table.Columns.Find(name) is not null); }
            catch (FormatException) { Skip("A definição guardada no backup está danificada."); continue; }
            if (column.LineageTag is { Length: > 0 } tag && table.Columns.Any(c => c.LineageTag == tag)) { Skip("A coluna já existe com outro nome."); continue; }
            table.Columns.Add(column);
            done.Add(saved);
            if (lostSort is not null) notes.Add($"{saved.Reference} voltou sem a ordenação por {lostSort}, que não existe mais.");
        }
        return new(done, skipped, notes);
    }

    private static Column? Find(Model model, string table, string name) =>
        model.Tables.Find(table)?.Columns.Find(name) is { Type: not ColumnType.RowNumber } column ? column : null;

    /// <summary>What the engine cannot calculate now.</summary>
    public static IReadOnlyList<ModelError> ErrorsOf(Model model)
    {
        var errors = new List<ModelError>();
        void Add(string where, string? message) { if (!string.IsNullOrWhiteSpace(message)) errors.Add(new(where, message)); }
        foreach (var table in model.Tables)
        {
            foreach (var m in table.Measures)
            {
                Add($"medida [{m.Name}]", m.ErrorMessage);
                Add($"formato dinâmico da medida [{m.Name}]", m.FormatStringDefinition?.ErrorMessage);
                Add($"linhas de detalhe da medida [{m.Name}]", m.DetailRowsDefinition?.ErrorMessage);
            }
            foreach (var c in table.Columns.OfType<CalculatedColumn>()) Add($"coluna calculada {table.Name}[{c.Name}]", c.ErrorMessage);
            foreach (var p in table.Partitions.Where(p => p.Source is CalculatedPartitionSource)) Add($"tabela calculada {table.Name}", p.ErrorMessage);
            foreach (var i in table.CalculationGroup?.CalculationItems.ToList() ?? []) Add($"item de cálculo {i.Name}", i.ErrorMessage);
        }
        foreach (var role in model.Roles)
            foreach (var p in role.TablePermissions) Add($"filtro de segurança de {p.Table.Name} na função {role.Name}", p.ErrorMessage);
        return errors;
    }
}
