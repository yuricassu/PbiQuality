using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Dax;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tom;

/// <summary>
/// One write of one measure, by the exception of CLAUDE.md rule 2 for what Claude proposes: exactly one of the three. There is no other, and there is
/// no list: two of them never go together.
/// </summary>
/// <remarks>Saved as it is in the backups: a field that a version does not know refuses the file.</remarks>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MeasureWrite
{
    /// <summary>Another DAX for a measure, or the one it had.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DaxEdit? Edit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public NewMeasure? Created { get; init; }

    /// <summary>A measure that this tool created, as it created it. Only Desfazer and Restaurar delete one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public NewMeasure? Deleted { get; init; }

    /// <summary>A backup edited by hand may bring anything.</summary>
    [JsonIgnore]
    public bool IsValid => (Edit, Created, Deleted) switch
    {
        ({ } edit, null, null) => edit.IsValid,
        (null, { } created, null) => created.IsValid,
        (null, null, { } deleted) => deleted.IsValid,
        _ => false,
    };

    [JsonIgnore] public string Table => Edit?.Table ?? (Created ?? Deleted)?.Table ?? "";
    [JsonIgnore] public string Name => Edit?.Name ?? (Created ?? Deleted)?.Name ?? "";
}

/// <param name="Blocks">Why nothing was written (pt-BR); empty when it was.</param>
/// <param name="NewErrors">What had no error before and has one now, such as a measure that depends on this one.</param>
public sealed record MeasureWriteResult(IReadOnlyList<string> Blocks, IReadOnlyList<ModelError> NewErrors);

/// <summary>
/// The only place that adds a measure to a model, deletes one or gives one a DAX with another meaning. Callers must show it, get the user's
/// confirmation and save the backup first.
/// </summary>
public static class MeasureWriter
{
    /// <summary>Looks at the open model. Writes nothing.</summary>
    /// <returns>Why it cannot be written (pt-BR); empty when it can.</returns>
    public static IReadOnlyList<string> Check(string serverAddress, string databaseId, MeasureWrite write)
    {
        using var server = new Server();
        return MeasureStager.Check(ModelWriter.Open(server, serverAddress, databaseId), write);
    }

    /// <summary>Which texts <see cref="ModelWriter.Apply"/> would leave out now. Writes nothing: what is staged goes away with the connection.</summary>
    public static IReadOnlyList<SkippedChange> CheckTexts(string serverAddress, string databaseId, IReadOnlyList<ModelChange> changes)
    {
        using var server = new Server();
        return ModelChangeApplier.Stage(ModelWriter.Open(server, serverAddress, databaseId), changes).Skipped;
    }

    /// <summary>Everything is looked at again, over the same connection, right before.</summary>
    public static MeasureWriteResult Write(string serverAddress, string databaseId, MeasureWrite write)
    {
        using var server = new Server();
        var model = ModelWriter.Open(server, serverAddress, databaseId);
        var before = ColumnStager.ErrorsOf(model);
        var blocks = MeasureStager.Stage(model, write);
        if (blocks.Count > 0) return new(blocks, []);
        ModelWriter.Save(model);
        return new([], NewErrors(model, before));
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
}

/// <summary>The pure part, on a model in memory.</summary>
internal static class MeasureStager
{
    /// <summary>From here on an object can have the tag that tells, later, which measure is the one the tool created.</summary>
    internal const int FirstLevelWithTags = 1540;

    /// <returns>What is in the way: then nothing was staged.</returns>
    public static IReadOnlyList<string> Stage(Model model, MeasureWrite write)
    {
        var blocks = Check(model, write);
        if (blocks.Count > 0) return blocks;
        if (write.Edit is { } edit)
        {
            var measure = Find(model, edit.Table, edit.Name)!;
            measure.Expression = edit.After;
        }
        else if (write.Created is { } created) Add(model.Tables.Find(created.Table), created);
        else
        {
            var measure = FindByTag(model, write.Deleted!.LineageTag)!;
            measure.Table.Measures.Remove(measure);
        }
        return [];
    }

    private static void Add(Table table, NewMeasure created)
    {
        var measure = new Measure { Name = created.Name, Expression = created.Expression, LineageTag = created.LineageTag };
        if (created.FormatString.Length > 0) measure.FormatString = created.FormatString;
        if (created.DisplayFolder.Length > 0) measure.DisplayFolder = created.DisplayFolder;
        if (created.Description.Length > 0) measure.Description = created.Description;
        table.Measures.Add(measure);
    }

    /// <returns>Why it cannot be written (pt-BR); empty when it can.</returns>
    /// <exception cref="ArgumentException">It is not one whole write.</exception>
    public static IReadOnlyList<string> Check(Model model, MeasureWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        if (!write.IsValid) throw new ArgumentException("Not one whole write of a measure.", nameof(write));
        return write.Edit is { } edit ? OrNone(ProblemOf(model, edit))
            : write.Created is { } created ? OrNone(ProblemOf(model, created))
            : BlocksOf(model, write.Deleted!);
    }

    private static IReadOnlyList<string> OrNone(string? problem) => problem is null ? [] : [problem];

    private static string? ProblemOf(Model model, DaxEdit edit)
    {
        if (Find(model, edit.Table, edit.Name) is not { } measure) return $"A medida [{edit.Name}] não existe mais na tabela {edit.Table}.";
        if (!string.IsNullOrEmpty(edit.LineageTag) && measure.LineageTag != edit.LineageTag) return $"Agora há outra medida com o nome [{edit.Name}].";
        return (measure.Expression ?? "") == edit.Before ? null : $"O DAX de [{edit.Name}] mudou no Power BI desde a leitura.";
    }

    private static string? ProblemOf(Model model, NewMeasure created)
    {
        if (model.Database.CompatibilityLevel < FirstLevelWithTags)
            return $"O modelo é de uma versão antiga do Power BI (nível de compatibilidade {model.Database.CompatibilityLevel}). Nela a ferramenta não saberia reconhecer depois a medida que criou, para desfazer.";
        if (model.Tables.Find(created.Table) is not { } table) return $"A tabela {created.Table} não existe mais no modelo.";
        if (TomSnapshotMapper.IsKeptByPowerBi(table)) return $"O próprio Power BI mantém a tabela {table.Name}. Escolha outra.";
        if (created.Name != created.Name.Trim() || created.Name.Any(char.IsControl)) return "O nome da medida tem espaços nas pontas ou caracteres que o Power BI não aceita.";
        // The name of a measure is one in the whole model, and in its table no column has it either.
        if (model.Tables.SelectMany(t => t.Measures).FirstOrDefault(m => ColumnReferenceScanner.Same(m.Name, created.Name)) is { } other)
            return $"Já existe uma medida com o nome [{other.Name}], na tabela {other.Table.Name}.";
        if (table.Columns.Any(c => ColumnReferenceScanner.Same(c.Name, created.Name))) return $"Já existe uma coluna com o nome {created.Name} na tabela {table.Name}.";
        if (FindByTag(model, created.LineageTag) is { } known) return $"A medida já existe com o nome [{known.Name}].";
        // [Custo] without its table may be a column in the DAX of another object: a measure with that name could change its numbers. And wherever the
        // name already is, the tool could not take the measure back: it is not created without a way back.
        var uses = new ColumnReferenceScanner(model).UsesOf(table.Name, created.Name);
        if (uses.Count == 0) return null;
        return model.Database.CompatibilityLevel >= ColumnReferenceScanner.FirstUnreadLevel
            ? $"Depois não daria para desfazer a criação de [{created.Name}] pela ferramenta. Crie a medida no Power BI Desktop.\n{string.Join("\n", uses)}"
            : $"O nome [{created.Name}] já aparece no modelo. Criar a medida poderia mudar outras contas, e depois não daria para desfazer. Use outro nome ou crie a medida no Power BI Desktop.\n{string.Join("\n", uses)}";
    }

    /// <summary>Only the one that this tool created, as it created it, and that nothing in the model uses.</summary>
    private static IReadOnlyList<string> BlocksOf(Model model, NewMeasure created)
    {
        if (FindByTag(model, created.LineageTag) is not { } measure) return [$"A medida [{created.Name}] não existe mais no modelo."];
        var changed = ChangesOf(measure, created).ToList();
        return changed.Count > 0
            ? [$"A medida [{created.Name}] mudou no Power BI depois de criada: {string.Join(", ", changed)}. A ferramenta só exclui o que criou e ninguém mudou."]
            : new ColumnReferenceScanner(model).BlocksOf(measure);
    }

    /// <summary>What is not as the tool left it (pt-BR).</summary>
    private static IEnumerable<string> ChangesOf(Measure now, NewMeasure created)
    {
        if (now.Name != created.Name) yield return $"o nome agora é [{now.Name}]";
        if (!string.Equals(now.Table.Name, created.Table, StringComparison.OrdinalIgnoreCase)) yield return $"está na tabela {now.Table.Name}";
        if (!SameText(now.Expression, created.Expression)) yield return "o DAX";
        if (!SameValue(now.FormatString, created.FormatString)) yield return "o formato";
        if (!SameValue(now.DisplayFolder, created.DisplayFolder)) yield return "a pasta";
        if (!SameText(now.Description, created.Description)) yield return "a descrição";

        // Whatever else a measure may have, known to this version or not: the tool gives it nothing more than the above.
        var json = JsonNode.Parse(TomJson.SerializeObject(now, new SerializeOptions { IgnoreTimestamps = true }))!.AsObject();
        foreach (var (key, value) in json)
            if (!Given.Contains(key) && !Generated.Contains(key) && !(key == "annotations" && value is JsonArray notes && notes.All(IsOfPowerBi)))
                yield return $"outra propriedade ({key})";
    }

    private static readonly HashSet<string> Given = new(StringComparer.Ordinal) { "name", "expression", "lineageTag", "formatString", "displayFolder", "description" };

    /// <summary>What says how the measure is now, not what it is.</summary>
    private static readonly HashSet<string> Generated = new(StringComparer.Ordinal) { "state", "errorMessage", "modifiedTime", "structureModifiedTime", "dataType" };

    /// <summary>What Power BI writes by itself, such as PBI_FormatHint.</summary>
    private static bool IsOfPowerBi(JsonNode? annotation) => (string?)annotation?["name"] is { } name && ColumnReferenceScanner.IsOfPowerBi(name);

    /// <summary>Power BI may keep a text with other line endings.</summary>
    private static bool SameText(string? a, string b) => DaxFormatter.Normalize(a ?? "") == DaxFormatter.Normalize(b);

    private static bool SameValue(string? a, string b) => (a ?? "") == b || string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b);

    private static Measure? Find(Model model, string table, string name) => model.Tables.Find(table)?.Measures.Find(name);

    private static Measure? FindByTag(Model model, string tag) => model.Tables.SelectMany(t => t.Measures).FirstOrDefault(m => m.LineageTag == tag);
}
