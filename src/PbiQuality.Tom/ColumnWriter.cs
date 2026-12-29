using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;
using Column = Microsoft.AnalysisServices.Tabular.Column;
using Model = Microsoft.AnalysisServices.Tabular.Model;

namespace PbiQuality.Tom;

/// <summary>
/// The only place that deletes from a model, the only one that adds to it and the only one that changes a query: columns, and the step that
/// takes them out of their query, by the exceptions of CLAUDE.md rule 2. Callers must check, get the user's confirmation and save the backup first.
/// </summary>
public static class ColumnWriter
{
    /// <summary>Looks for uses in the open model. Writes nothing.</summary>
    public static IReadOnlyList<ColumnCheck> Check(string serverAddress, string databaseId, IReadOnlyList<ColumnToRemove> columns)
    {
        using var server = new Server();
        return ColumnStager.Check(ModelWriter.Open(server, serverAddress, databaseId), columns);
    }

    /// <summary>The steps that the queries of these columns would get, for the backup. Writes nothing, and no text of a query comes out.</summary>
    /// <exception cref="ModelWriteException">One of the queries cannot get a step.</exception>
    public static IReadOnlyList<AddedStep> PlanSteps(string serverAddress, string databaseId, IReadOnlyList<RemovedColumn> columns, Fingerprint print)
    {
        using var server = new Server();
        return ColumnStager.PlanSteps(ModelWriter.Open(server, serverAddress, databaseId), columns, print);
    }

    /// <summary>Whether the queries have the steps, over a new connection: what Power BI has now, not what was sent.</summary>
    public static bool HasSteps(string serverAddress, string databaseId, IReadOnlyList<AddedStep> steps, Fingerprint print)
    {
        using var server = new Server();
        return ColumnStager.HasSteps(ModelWriter.Open(server, serverAddress, databaseId), steps, print);
    }

    /// <summary>Deletes all of them or none, with the steps of their queries in the same write: everything is looked at again, over the same connection, right before.</summary>
    /// <param name="columns">As the backup has them.</param>
    /// <param name="steps">From <see cref="PlanSteps"/>, as the backup has them.</param>
    /// <param name="print">The one the steps were planned with; not needed without steps.</param>
    public static RemovalResult Remove(string serverAddress, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print)
    {
        using var server = new Server();
        var model = ModelWriter.Open(server, serverAddress, databaseId);
        var before = ColumnStager.ErrorsOf(model);
        var blocked = ColumnStager.StageRemoval(model, columns, steps, print);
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
    /// <param name="steps">Those of the same backup.</param>
    public static RecreationResult Recreate(string serverAddress, string databaseId, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep> steps, Fingerprint? print)
    {
        using var server = new Server();
        var model = ModelWriter.Open(server, serverAddress, databaseId);
        var before = ColumnStager.ErrorsOf(model);
        var result = ColumnStager.StageRecreation(model, columns, steps, print);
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
        IReadOnlyList<QueryFacts>? queries = null;
        return columns.Select(wanted =>
        {
            if (Find(model, wanted.Table, wanted.Name) is not { } column) return new ColumnCheck(wanted, null, ["Não existe mais no modelo com esse nome."]);
            var blocks = scanner.BlocksOf(column);
            if (column is DataColumn && QueryBlock.Of(queries ??= TomQueryReader.Read(model) ?? [], column.Table.Name) is { } block) blocks = [.. blocks, block.Reason];
            if (column is DataColumn && StaysEmpty(column, columns)) blocks = [.. blocks, QueryBlock.LastColumn];
            if (blocks.Count > 0) return new ColumnCheck(wanted, null, blocks);
            var now = ColumnDefinition.Of(column);
            return now.SourceColumn != wanted.SourceColumn ? new ColumnCheck(wanted, null, ["A origem da coluna mudou no Power BI desde a leitura. Leia de novo."])
                : now.Expression != wanted.Expression ? new ColumnCheck(wanted, null, ["O DAX da coluna mudou no Power BI desde a leitura. Leia de novo."])
                : new ColumnCheck(wanted, now, []);
        }).ToList();
    }

    /// <summary>All the columns of the query of a table were asked for: the last of them stays, and the others may go.</summary>
    private static bool StaysEmpty(Column column, IReadOnlyList<ColumnToRemove> wanted)
    {
        var asked = wanted.Where(w => w.Table == column.Table.Name).ToList();
        return column.Table.Columns.OfType<DataColumn>().All(c => asked.Any(w => w.Name == c.Name))
            && asked.Last(w => column.Table.Columns.Find(w.Name) is DataColumn).Name == column.Name;
    }

    /// <returns>What is in the way: then nothing was staged.</returns>
    public static IReadOnlyList<ColumnCheck> StageRemoval(Model model, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep>? steps = null, Fingerprint? print = null)
    {
        var checks = Check(model, columns.Select(c => new ColumnToRemove(c.Table, c.Name, c.Expression) { SourceColumn = c.SourceColumn }).ToList());
        var blocked = checks.Zip(columns, (now, saved) => now.IsFree && now.Definition! != saved
            ? now with { Definition = null, Blocks = ["A coluna mudou no Power BI desde a conferência."] } : now).Where(c => !c.IsFree).ToList();
        if (blocked.Count > 0) return blocked;

        // The queries are written as the backup says or not at all.
        var texts = new List<(MPartitionSource Query, string Text)>();
        foreach (var table in columns.Where(c => c.IsFromQuery).GroupBy(c => c.Table))
        {
            if (print is null || steps?.SingleOrDefault(s => s.Table == table.Key) is not { } planned || Append(model, table.Key, table, print) is not { } now || !now.Step.IsSame(planned))
                return table.Select(c => new ColumnCheck(new(c.Table, c.Name, c.Expression) { SourceColumn = c.SourceColumn }, null, ["A consulta mudou no Power BI desde a conferência."])).ToList();
            texts.Add((QueryOf(model, table.Key)!, now.Text));
        }
        foreach (var (query, text) in texts) query.Expression = text;
        foreach (var saved in columns)
        {
            var column = Find(model, saved.Table, saved.Name)!;
            column.Table.Columns.Remove(column);
        }
        return [];
    }

    /// <exception cref="ModelWriteException">One of the queries cannot get a step.</exception>
    public static IReadOnlyList<AddedStep> PlanSteps(Model model, IReadOnlyList<RemovedColumn> columns, Fingerprint print) =>
        columns.Where(c => c.IsFromQuery).GroupBy(c => c.Table).Select(t => Append(model, t.Key, t, print)?.Step
            ?? throw new ModelWriteException($"Não foi possível preparar a etapa da consulta {t.Key}. Nada foi alterado.")).ToList();

    public static bool HasSteps(Model model, IReadOnlyList<AddedStep> steps, Fingerprint print) =>
        steps.All(s => QueryOf(model, s.Table) is { } query && QueryStepEditor.Has(query.Expression, s, print));

    private static (string Text, AddedStep Step)? Append(Model model, string table, IEnumerable<RemovedColumn> columns, Fingerprint print) =>
        QueryStepEditor.Append(table, QueryOf(model, table)?.Expression, columns.Select(c => c.SourceColumn!).ToList(), print);

    /// <summary>The query of a table that has only one.</summary>
    private static MPartitionSource? QueryOf(Model model, string table) =>
        model.Tables.Find(table) is { Partitions.Count: 1 } found ? found.Partitions[0].Source as MPartitionSource : null;

    /// <summary>What has to be done to the query before the columns of a step come back.</summary>
    /// <returns>The text without the step, or null when there is nothing to take out; or why they cannot come back.</returns>
    private static (string? Text, string? Problem, string? Note) WithoutStep(Model model, AddedStep? step, IReadOnlyList<RemovedColumn> coming, Fingerprint? print)
    {
        if (step is null || print is null) return (null, "O backup não diz como a consulta foi mudada.", null);
        if (QueryOf(model, step.Table) is not { } query) return (null, "A tabela não vem mais de uma consulta que a ferramenta saiba mudar.", null);
        // The step comes out whole: a column that stayed behind would appear by itself at the next refresh.
        var there = model.Tables[step.Table].Columns.OfType<DataColumn>().Select(c => c.SourceColumn).Concat(coming.Select(c => c.SourceColumn)).ToHashSet(StringComparer.Ordinal);
        if (!step.Columns.All(there.Contains)) return (null, "As colunas que saíram pela mesma etapa só voltam juntas.", null);
        var (outcome, text) = QueryStepEditor.Remove(query.Expression, step, print);
        return outcome switch
        {
            StepRemoval.Removed => (text, null, QueryStepEditor.PrintOf(text, print) == step.Before ? null : $"A consulta {step.Table} teve outras mudanças depois da exclusão. Elas ficaram como estão."),
            StepRemoval.Gone => (null, null, $"A etapa \"{step.Name}\" já não estava na consulta {step.Table}, que ficou como está. Se a consulta não tiver mais {(coming.Count == 1 ? "essa coluna" : "essas colunas")}, a atualização da tabela dará erro: nesse caso, exclua de novo."),
            StepRemoval.Covered => (null, "Outra exclusão desta tabela veio depois. Restaure primeiro a mais nova.", null),
            StepRemoval.Changed => (null, $"A etapa \"{step.Name}\" foi mudada, ou há outra depois dela, e a ferramenta não mexe nela. No Power BI, em Transformar dados, tire a coluna dessa etapa da consulta {step.Table} e use Fechar e aplicar: ela volta sozinha.", null),
            _ => (null, $"A consulta {step.Table} não pôde ser lida.", null),
        };
    }

    /// <param name="steps">Those of the same backup: the step of a column from a query comes out in the same write.</param>
    public static RecreationResult StageRecreation(Model model, IReadOnlyList<RemovedColumn> columns, IReadOnlyList<AddedStep>? steps = null, Fingerprint? print = null)
    {
        var (done, skipped, notes, removed) = (new List<RemovedColumn>(), new List<SkippedColumn>(), new List<string>(), new List<AddedStep>());

        // Everything is decided before anything is staged.
        var ready = new List<RemovedColumn>();
        foreach (var saved in columns)
        {
            if (ProblemOf(model, saved) is { } problem) skipped.Add(new(saved, problem));
            else ready.Add(saved);
        }
        var texts = new List<(MPartitionSource Query, string Text)>();
        foreach (var coming in ready.Where(c => c.IsFromQuery).GroupBy(c => c.Table).ToList())
        {
            var step = steps?.FirstOrDefault(s => s.Table == coming.Key);
            var (text, problem, note) = WithoutStep(model, step, coming.ToList(), print);
            if (problem is not null)
            {
                skipped.AddRange(coming.Select(c => new SkippedColumn(c, problem)));
                ready.RemoveAll(coming.Contains);
                continue;
            }
            if (text is not null)
            {
                texts.Add((QueryOf(model, coming.Key)!, text));
                removed.Add(step!);
            }
            if (note is not null) notes.Add(note);
        }

        foreach (var (query, text) in texts) query.Expression = text;
        // One that is sorted by another of the same backup goes after it.
        foreach (var saved in ready.OrderBy(c => ColumnDefinition.SortOf(c) is { } sort && ready.Any(o => o.Table == c.Table && string.Equals(o.Name, sort, StringComparison.OrdinalIgnoreCase)) ? 1 : 0))
        {
            var table = model.Tables[saved.Table];
            var (column, lostSort) = Read(model, table, saved);
            table.Columns.Add(column);
            done.Add(saved);
            if (lostSort is not null) notes.Add($"{saved.Reference} voltou sem a ordenação por {lostSort}, que não existe mais.");
        }
        return new(done, skipped, notes) { RemovedSteps = removed };
    }

    private static (Column Column, string? LostSort) Read(Model model, Table table, RemovedColumn saved) =>
        ColumnDefinition.Read(saved, model.Database.CompatibilityLevel, name => table.Columns.Find(name) is not null);

    /// <summary>Why a column cannot come back, whatever its query says.</summary>
    private static string? ProblemOf(Model model, RemovedColumn saved)
    {
        if (model.Tables.Find(saved.Table) is not { } table) return "A tabela não existe mais no modelo.";
        if (TomSnapshotMapper.IsKeptByPowerBi(table)) return "O próprio Power BI mantém a tabela.";
        if (table.Columns.Find(saved.Name) is not null) return "Já existe uma coluna com esse nome. Ela não é substituída.";
        if (table.Measures.Find(saved.Name) is not null) return "Já existe uma medida com esse nome na tabela. Ela não é substituída.";
        try
        {
            var tag = Read(model, table, saved).Column.LineageTag;
            return !string.IsNullOrEmpty(tag) && table.Columns.Any(c => c.LineageTag == tag) || saved.IsFromQuery && table.Columns.OfType<DataColumn>().Any(c => c.SourceColumn == saved.SourceColumn)
                ? "A coluna já existe com outro nome." : null;
        }
        catch (FormatException) { return "A definição guardada no backup está danificada."; }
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
