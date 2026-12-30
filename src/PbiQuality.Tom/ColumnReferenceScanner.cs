using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Dax;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tom;

/// <summary>
/// Everything in the open model that refers to a column or to a measure. The engine lets one that DAX or a security filter uses be deleted, so this
/// is what keeps the model whole. First the places that are known; then every text of the model, wherever it is, so that a place this
/// version does not know blocks the deletion instead of being missed. The text of the Power Query queries is never looked at nor kept.
/// </summary>
internal sealed class ColumnReferenceScanner
{
    /// <summary>A text of the model and where it is.</summary>
    /// <param name="Table">The table whose columns an unqualified name may be of.</param>
    /// <param name="Column">Set for what is inside a column: its own texts do not count.</param>
    /// <param name="Measure">The same, for what is inside a measure.</param>
    /// <param name="Owner">"a medida [Margem]"; null when it is not of a known kind.</param>
    private sealed record Text(string Path, string Property, string? Table, string? Column, string? Measure, string? Owner, string Value)
    {
        /// <summary>Read once: every marked column asks for it.</summary>
        public IReadOnlyList<DaxReference> References { get; } = Value.Contains('[', StringComparison.Ordinal) ? DaxReferences.Extract(Value).ToList() : [];
    }

    private sealed record Place(string Path, string? Table = null, string? Column = null, string? Measure = null, string? Owner = null);

    private readonly Model _model;
    private readonly List<Text> _texts = [];

    /// <summary>From here on a model may have DAX functions of its own, which the library of this version does not read: a use there would be missed.</summary>
    internal const int FirstUnreadLevel = 1702;

    /// <summary>Queries and sources (M), what is looked at one by one below, and the words of Q&amp;A, which Power BI makes by itself.</summary>
    private static readonly HashSet<string> SkippedParts = new(StringComparer.Ordinal)
        { "expressions", "dataSources", "queryGroups", "relationships", "hierarchies", "perspectives", "cultures", "refreshPolicy", "columnPermissions" };

    /// <summary>Names, words for people and fixed options: equal to the name of a column only by chance.</summary>
    private static readonly HashSet<string> NotReferences = new(StringComparer.Ordinal)
    {
        "name", "description", "displayFolder", "caption", "lineageTag", "sourceLineageTag", "formatString", "culture", "collation", "sourceQueryCulture",
        "dataType", "summarizeBy", "type", "mode", "state", "alignment", "encodingHint", "modelPermission", "metadataPermission", "dataCategory",
        "sourceProviderType", "defaultMode", "defaultDataView", "dataView", "defaultPowerBIDataSourceVersion", "errorMessage", "kind", "compatibilityMode", "id",
        "sortByColumn", // looked at below, with its table
    };

    public ColumnReferenceScanner(Model model)
    {
        _model = model;
        using var json = JsonDocument.Parse(TomJson.SerializeDatabase((Database)model.Database, new SerializeOptions { IgnoreTimestamps = true }));
        if (json.RootElement.TryGetProperty("model", out var root)) Collect(root, new("model"));
    }

    /// <returns>Why the column cannot be deleted (pt-BR); empty when no use was found.</returns>
    public IReadOnlyList<string> BlocksOf(Column column)
    {
        var table = column.Table;
        var blocks = new List<string>();
        void Add(bool isUsed, string reason) { if (isUsed && !blocks.Contains(reason)) blocks.Add(reason); }

        Add(_model.Database.CompatibilityLevel >= FirstUnreadLevel, UnreadLevel);
        Add(column is not (CalculatedColumn or DataColumn), "Vem do DAX de uma tabela calculada.");
        Add(column is DataColumn { SourceColumn: null or "" }, "Não dá para saber o nome dela na consulta.");
        Add(column is DataColumn own && table.Columns.OfType<DataColumn>().Any(c => c != own && c.SourceColumn == own.SourceColumn), "Outra coluna da tabela vem da mesma coluna da consulta.");
        Add(TomSnapshotMapper.IsKeptByPowerBi(table), "É de uma tabela que o próprio Power BI mantém.");
        Add(table.RefreshPolicy is not null, "A tabela usa atualização incremental.");
        Add(column.IsKey, "É a chave da tabela.");
        foreach (var r in _model.Relationships.OfType<SingleColumnRelationship>().Where(r => r.FromColumn == column || r.ToColumn == column))
            Add(true, $"Faz parte do relacionamento com a tabela {(r.FromColumn == column ? r.ToTable : r.FromTable).Name}{(r.IsActive ? "" : " (inativo)")}.");
        foreach (var h in _model.Tables.SelectMany(t => t.Hierarchies).Where(h => h.Levels.Any(l => l.Column == column)))
            Add(true, $"Faz parte da hierarquia {h.Name}.");
        foreach (var c in _model.Tables.SelectMany(t => t.Columns))
        {
            var isOwn = c == column;
            Add(!isOwn && c.SortByColumn == column, $"Ordena a coluna {Reference(c)}.");
            Add(c.AlternateOf is { } alternate && (isOwn || alternate.BaseColumn == column), isOwn ? "Faz parte de uma tabela de agregação." : $"É a origem da agregação {Reference(c)}.");
            Add(c.Variations.Any(v => isOwn || v.DefaultColumn == column), isOwn ? "Tem uma variação, como a hierarquia de data automática." : $"Faz parte de uma variação de {Reference(c)}.");
            Add(c.RelatedColumnDetails is { } related && (isOwn ? related.GroupByColumns.Count > 0 : related.GroupByColumns.Any(g => g.GroupingColumn == column)),
                isOwn ? "É agrupada por outra coluna." : $"Agrupa a coluna {Reference(c)}.");
        }
        foreach (var p in _model.Perspectives.Where(p => p.PerspectiveTables.Any(t => t.PerspectiveColumns.Any(c => c.Column == column))))
            Add(true, $"Faz parte da perspectiva {p.Name}.");
        foreach (var culture in _model.Cultures.Where(c => c.ObjectTranslations.Any(t => t.Object == column)))
            Add(true, $"Tem tradução para {culture.Name}.");
        foreach (var role in _model.Roles.Where(r => r.TablePermissions.Any(p => p.ColumnPermissions.Any(c => c.Column == column))))
            Add(true, $"Tem uma permissão própria na função de segurança {role.Name}.");

        foreach (var text in _texts.Where(t => !(Same(t.Table, table.Name) && Same(t.Column, column.Name))))
            if (RefersTo(text, table.Name, column.Name)) Add(true, Describe(text, RefersInDax(text, table.Name, column.Name)));
        return blocks;
    }

    /// <returns>Why the measure cannot be deleted (pt-BR); empty when no use was found.</returns>
    public IReadOnlyList<string> BlocksOf(Measure measure)
    {
        var blocks = new List<string>();
        void Add(bool isUsed, string reason) { if (isUsed && !blocks.Contains(reason)) blocks.Add(reason); }

        Add(_model.DefaultMeasure == measure, "É a medida padrão do modelo.");
        foreach (var p in _model.Perspectives.Where(p => p.PerspectiveTables.Any(t => t.PerspectiveMeasures.Any(m => m.Measure == measure))))
            Add(true, $"Faz parte da perspectiva {p.Name}.");
        foreach (var culture in _model.Cultures.Where(c => c.ObjectTranslations.Any(t => t.Object == measure)))
            Add(true, $"Tem tradução para {culture.Name}.");
        return [.. blocks, .. UsesOf(measure.Table.Name, measure.Name)];
    }

    /// <summary>Where the DAX and the other texts have the name of a measure, which may not be in the model yet. Its own texts do not count.</summary>
    /// <returns>In pt-BR; empty when it is nowhere.</returns>
    public IReadOnlyList<string> UsesOf(string table, string name)
    {
        var blocks = new List<string>();
        void Add(bool isUsed, string reason) { if (isUsed && !blocks.Contains(reason)) blocks.Add(reason); }

        Add(_model.Database.CompatibilityLevel >= FirstUnreadLevel, UnreadLevel);
        foreach (var text in _texts.Where(t => !(Same(t.Table, table) && Same(t.Measure, name)) && !t.Path.StartsWith("model.defaultMeasure.", StringComparison.Ordinal)))
        {
            // Without its table, a column with the same name cannot be told apart, and also counts.
            var isReference = text.References.Any(r => Same(r.Name, name) && r.Kind switch
            {
                DaxReferenceKind.Qualified => Same(r.Table, table) || _model.Tables.Find(r.Table!)?.Columns.Find(r.Name!) is null,
                DaxReferenceKind.Unqualified => true,
                _ => false,
            });
            if (isReference || HasName(text, name)) Add(true, Describe(text, isReference));
        }
        return blocks;
    }

    private string UnreadLevel => $"O modelo usa o nível de compatibilidade {_model.Database.CompatibilityLevel}, que pode ter funções DAX próprias, e esta versão da ferramenta não as lê.";

    private bool RefersTo(Text text, string table, string column) => RefersInDax(text, table, column) || HasName(text, column);

    private bool RefersInDax(Text text, string table, string column) =>
        text.References.Any(r => Same(r.Name, column) && r.Kind switch
            {
                // A table that is not in the model: nobody knows, so it counts.
                DaxReferenceKind.Qualified => Same(r.Table, table) || _model.Tables.Find(r.Table!) is null,
                // Of the row being read, whatever its table, unless the column that has the DAX has a neighbour with that name.
                // A measure with the same name cannot be told apart, and also counts.
                DaxReferenceKind.Unqualified => Same(text.Table, table) || text.Column is null || _model.Tables.Find(text.Table!)?.Columns.Find(column) is null,
                _ => false,
            });

    /// <summary>The name by itself, or inside a text with its own format (the groups of a column, for example).</summary>
    private static bool HasName(Text text, string column) =>
        text.Property != "sourceColumn" && (Same(text.Value, column) || text.Value.Contains($"\"{column}\"", StringComparison.OrdinalIgnoreCase)
            || text.Value.Contains($"\"{column.Replace("\"", "\"\"")}\"", StringComparison.OrdinalIgnoreCase) // as DAX writes it
            || text.Value.Contains($"\"{JsonEncodedText.Encode(column)}\"", StringComparison.OrdinalIgnoreCase)
            || text.Value.Contains($"\"{JsonEncodedText.Encode(column, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"", StringComparison.OrdinalIgnoreCase));

    private static string Describe(Text text, bool isReference) => text.Owner is { } owner
        ? isReference ? $"Usada {owner}." : $"O nome dela aparece como texto {owner}. Pode ser coincidência, mas a ferramenta não arrisca."
        : $"Há uma referência que a ferramenta não reconhece, em {text.Path}.";

    /// <summary>Spaces around and the two ways of writing an accent count as the same: rather a block too many than a use missed.</summary>
    internal static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
        || a is not null && b is not null && string.Equals(a.Trim().Normalize(), b.Trim().Normalize(), StringComparison.OrdinalIgnoreCase);
    private static string Reference(Column column) => $"{column.Table.Name}[{column.Name}]";

    // ---- Every text of the model ----

    private void Collect(JsonElement node, Place at)
    {
        foreach (var property in node.EnumerateObject())
        {
            var name = property.Name;
            if (SkippedParts.Contains(name)) continue;
            var value = property.Value;
            var path = $"{at.Path}.{name}";
            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    Keep(value.GetString()!, name, at with { Path = path });
                    break;
                // A text of several lines.
                case JsonValueKind.Array when value.GetArrayLength() > 0 && value.EnumerateArray().All(i => i.ValueKind == JsonValueKind.String):
                    Keep(string.Join('\n', value.EnumerateArray().Select(i => i.GetString())), name, at with { Path = path });
                    foreach (var item in value.EnumerateArray()) Keep(item.GetString()!, name, at with { Path = path }); // or a list of names
                    break;
                case JsonValueKind.Array:
                    foreach (var item in value.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object))
                        if (Enter(name, item, at) is { } place) Collect(item, place);
                    break;
                case JsonValueKind.Object:
                    // The source of a partition is M or a query of the source, except in a calculated table.
                    if (name == "source" && Name(value, "type") != "calculated") break;
                    Collect(value, at with { Path = path, Owner = name == "source" ? $"no DAX da tabela calculada {at.Table}" : at.Owner });
                    break;
            }
        }
    }

    /// <summary>An annotation that Power BI makes and keeps.</summary>
    internal static bool IsOfPowerBi(string annotation) => annotation.StartsWith("PBI_", StringComparison.Ordinal) || annotation.StartsWith("__PBI_", StringComparison.Ordinal);

    /// <summary>Where an item of a list is; null to leave it out.</summary>
    private static Place? Enter(string list, JsonElement item, Place at)
    {
        var name = Name(item, "name") ?? "?";
        // What Power BI writes about its own window and queries.
        if (list == "annotations" && (IsOfPowerBi(name) || name is "SummarizationSetBy" or "UnderlyingDateTimeDataType")) return null;
        var path = $"{at.Path}.{list}[{name}]";
        return list switch
        {
            "tables" => new(path, name),
            "columns" => at with { Path = path, Column = name, Owner = $"no DAX da coluna calculada {at.Table}[{name}]" },
            "measures" => at with { Path = path, Measure = name, Owner = $"no DAX da medida [{name}]" },
            "calculationItems" => at with { Path = path, Owner = $"no DAX do item de cálculo {name}" },
            "roles" => at with { Path = path, Owner = $"no filtro de segurança (RLS) da função {name}" },
            "tablePermissions" => at with { Path = path, Table = name },
            "annotations" or "extendedProperties" => at with { Path = path, Owner = null }, // nobody knows what another tool means by it
            _ => at with { Path = path },
        };
    }

    private static string? Name(JsonElement node, string property) =>
        node.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private void Keep(string value, string property, Place at)
    {
        if (value.Length == 0 || NotReferences.Contains(property)) return;
        var owner = property == "sourceColumn" ? $"pela tabela calculada {at.Table}" : at.Owner;
        _texts.Add(new(at.Path, property, at.Table, at.Column, at.Measure, owner, value));
    }
}
