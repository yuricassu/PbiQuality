using System.IO;
using System.Text.Json.Nodes;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Tom;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tests.Tom;

/// <summary>The exception of CLAUDE.md rule 2: which calculated columns may go, and how they come back.</summary>
public class ColumnWriterTests
{
    private const string Secret = "SEGREDO-NA-CONSULTA";

    private static Model NewModel()
    {
        var model = new Model { Name = "Model", Culture = "pt-BR" };
        _ = new Database { Name = "db", ID = "db", CompatibilityLevel = 1606, CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI, Model = model };
        var sales = AddTable(model, "Vendas");
        sales.Columns.Add(new DataColumn { Name = "Valor", DataType = DataType.Double, SourceColumn = "Valor" });
        sales.Columns.Add(new DataColumn { Name = "Mes", DataType = DataType.Int64, SourceColumn = "Mes" });
        sales.Columns.Add(new CalculatedColumn
        {
            Name = "Dobro", Expression = "Vendas[Valor]\n* 2", DataType = DataType.Double, IsDataTypeInferred = true, FormatString = "#,0.00", Description = "O dobro", DisplayFolder = "Extra",
            SummarizeBy = AggregateFunction.None, IsHidden = true, LineageTag = "tag-dobro", DataCategory = "Uncategorized", SortByColumn = sales.Columns["Mes"],
            Annotations = { new Annotation { Name = "Minha", Value = "nota" } },
        });
        var other = AddTable(model, "Outra");
        other.Columns.Add(new DataColumn { Name = "Dobro", DataType = DataType.Double, SourceColumn = "Dobro" });
        sales.Measures.Add(new Measure { Name = "Total", Expression = "SUM ( Vendas[Valor] ) -- Vendas[Dobro] ficou de fora" });
        other.Measures.Add(new Measure { Name = "Outro total", Expression = "SUM ( Outra[Dobro] )" });
        return model;
    }

    private static Table AddTable(Model model, string name)
    {
        var table = new Table { Name = name, LineageTag = "tag-" + name };
        // The query names the column and has a secret: neither blocks nor leaves this project.
        table.Partitions.Add(new Partition { Name = name, Source = new MPartitionSource { Expression = $"let a = \"{Secret}\", b = [Dobro], c = \"Dobro\" in b" } });
        model.Tables.Add(table);
        return table;
    }

    private static CalculatedColumn Dobro(Model model) => (CalculatedColumn)model.Tables["Vendas"].Columns["Dobro"];
    private static readonly ColumnToRemove Wanted = new("Vendas", "Dobro", "Vendas[Valor]\n* 2");
    private static ColumnCheck CheckOne(Model model, ColumnToRemove? wanted = null) => Assert.Single(ColumnStager.Check(model, [wanted ?? Wanted]));
    private static string Text(Model model) => TomJson.SerializeDatabase((Database)model.Database, new SerializeOptions { IgnoreTimestamps = true });

    [Fact]
    public void A_calculated_column_that_nothing_uses_is_free()
    {
        var check = CheckOne(NewModel());
        Assert.Empty(check.Blocks);
        Assert.True(check.IsFree);
        Assert.Equal(("Vendas", "Dobro", "Vendas[Valor]\n* 2"), (check.Definition!.Table, check.Definition.Name, check.Definition.Expression));
        Assert.DoesNotContain(Secret, check.Definition.Definition);
        Assert.DoesNotContain("modifiedTime", check.Definition.Definition);
        Assert.DoesNotContain("\"state\"", check.Definition.Definition);
    }

    public static TheoryData<string, string> Uses => new()
    {
        { "measure", "Usada no DAX da medida [Usa]." },
        { "measure without table", "Usada no DAX da medida [Usa]." },
        { "measure on other lines", "Usada no DAX da medida [Usa]." },
        { "dynamic format", "Usada no DAX da medida [Usa]." },
        { "detail rows", "Usada no DAX da medida [Usa]." },
        { "kpi", "Usada no DAX da medida [Usa]." },
        { "calculated column", "Usada no DAX da coluna calculada Vendas[Usa]." },
        { "calculated table", "Usada no DAX da tabela calculada Calculada." },
        { "copied by a calculated table", "Usada pela tabela calculada Calculada." },
        { "field parameter", "Usada no DAX da tabela calculada Calculada." },
        { "calculation item", "Usada no DAX do item de cálculo Item." },
        { "newer model", "O modelo usa o nível de compatibilidade 1702" },
        { "rls", "Usada no filtro de segurança (RLS) da função Leitor." },
        { "rls without table", "Usada no filtro de segurança (RLS) da função Leitor." },
        { "ols", "Tem uma permissão própria na função de segurança Leitor." },
        { "relationship", "Faz parte do relacionamento com a tabela Outra." },
        { "inactive relationship", "Faz parte do relacionamento com a tabela Outra (inativo)." },
        { "sort", "Ordena a coluna Vendas[Mes]." },
        { "hierarchy", "Faz parte da hierarquia H." },
        { "perspective", "Faz parte da perspectiva P." },
        { "translation", "Tem tradução para en-US." },
        { "aggregation", "É a origem da agregação Outra[Dobro]." },
        { "own aggregation", "Faz parte de uma tabela de agregação." },
        { "group by", "Agrupa a coluna Vendas[Mes]." },
        { "own group by", "É agrupada por outra coluna." },
        { "variation", "Faz parte de uma variação de Vendas[Mes]." },
        { "own variation", "Tem uma variação, como a hierarquia de data automática." },
        { "key", "É a chave da tabela." },
        { "incremental refresh", "A tabela usa atualização incremental." },
        { "kept by Power BI", "É de uma tabela que o próprio Power BI mantém." },
        { "unknown: annotation", "Há uma referência que a ferramenta não reconhece, em model.tables[Outra].annotations[Ferramenta].value." },
        { "unknown: detail rows of the table", "Há uma referência que a ferramenta não reconhece, em model.tables[Outra].defaultDetailRowsDefinition.expression." },
        { "unknown: groups", "Há uma referência que a ferramenta não reconhece, em model.tables[Outra].columns[Dobro].extendedProperties[GroupingMetadata].value" },
    };

    [Theory]
    [MemberData(nameof(Uses))]
    public void Every_kind_of_use_blocks(string use, string reason)
    {
        var model = NewModel();
        Use(model, use);
        var check = CheckOne(model);
        Assert.False(check.IsFree);
        Assert.Null(check.Definition);
        Assert.Contains(check.Blocks, b => b.StartsWith(reason, StringComparison.Ordinal));
        Assert.DoesNotContain(check.Blocks, b => b.Contains(Secret));

        var before = Text(model);
        var saved = ColumnDefinition.Of(Dobro(model));
        Assert.NotEmpty(ColumnStager.StageRemoval(model, [saved])); // the last look, right before writing
        Assert.Equal(before, Text(model));
    }

    private static void Use(Model model, string use)
    {
        var (sales, other, column) = (model.Tables["Vendas"], model.Tables["Outra"], Dobro(model));
        var month = sales.Columns["Mes"];
        Measure Add(string dax) { var m = new Measure { Name = "Usa", Expression = dax }; other.Measures.Add(m); return m; }
        void Calculated(string dax, string source, Action<CalculatedTableColumn>? more = null)
        {
            var table = new Table { Name = "Calculada" };
            table.Partitions.Add(new Partition { Name = "p", Source = new CalculatedPartitionSource { Expression = dax } });
            var c = new CalculatedTableColumn { Name = "Copia", DataType = DataType.Double, SourceColumn = source };
            more?.Invoke(c);
            table.Columns.Add(c);
            model.Tables.Add(table);
        }
        ModelRole Role(string? filter)
        {
            var role = new ModelRole { Name = "Leitor", ModelPermission = ModelPermission.Read };
            role.TablePermissions.Add(new TablePermission { Table = sales, FilterExpression = filter });
            model.Roles.Add(role);
            return role;
        }
        void Relate(bool active) => model.Relationships.Add(new SingleColumnRelationship { Name = "r", FromColumn = column, ToColumn = other.Columns["Dobro"], IsActive = active });

        switch (use)
        {
            case "measure": Add("SUMX ( Vendas, 'vendas'[DOBRO] )"); break;
            case "measure without table": Add("SUMX ( Vendas, [Dobro] )"); break;
            case "measure on other lines": Add("VAR a = 1\nRETURN\n    SUM (\n        Vendas[Dobro]\n    )"); break;
            case "dynamic format": Add("1").FormatStringDefinition = new FormatStringDefinition { Expression = "IF ( MAX ( Vendas[Dobro] ) > 1, \"0\", \"0.0\" )" }; break;
            case "detail rows": Add("1").DetailRowsDefinition = new DetailRowsDefinition { Expression = "SELECTCOLUMNS ( Vendas, \"x\", Vendas[Dobro] )" }; break;
            case "kpi": Add("1").KPI = new KPI { TargetExpression = "MAX ( Vendas[Dobro] )" }; break;
            case "calculated column": sales.Columns.Add(new CalculatedColumn { Name = "Usa", Expression = "[Dobro] + 1" }); break;
            case "calculated table": Calculated("DISTINCT ( Vendas[Dobro] )", "[x]"); break;
            case "copied by a calculated table": Calculated("Vendas", "Vendas[Dobro]"); break;
            case "field parameter": Calculated("{ ( \"x\", NAMEOF ( 'Vendas'[Dobro] ), 0 ) }", "[Value1]", c => c.ExtendedProperties.Add(new JsonExtendedProperty { Name = "ParameterMetadata", Value = "{\"version\":3,\"kind\":2}" })); break;
            case "calculation item":
                var group = new Table { Name = "Grupo", CalculationGroup = new CalculationGroup() };
                group.CalculationGroup.CalculationItems.Add(new CalculationItem { Name = "Item", Expression = "CALCULATE ( SELECTEDMEASURE (), Vendas[Dobro] = 1 )" });
                group.Columns.Add(new DataColumn { Name = "Nome", DataType = DataType.String, SourceColumn = "Name" });
                group.Partitions.Add(new Partition { Name = "g", Source = new CalculationGroupSource() });
                model.Tables.Add(group);
                break;
            case "newer model": model.Database.CompatibilityLevel = 1702; break;
            case "rls": Role("Vendas[Dobro] = 1"); break;
            case "rls without table": Role("[Dobro] = 1"); break;
            case "ols": Role(null).TablePermissions["Vendas"].ColumnPermissions.Add(new ColumnPermission { Column = column, MetadataPermission = MetadataPermission.None }); break;
            case "relationship": Relate(true); break;
            case "inactive relationship": Relate(false); break;
            case "sort": column.SortByColumn = null; month.SortByColumn = column; break;
            case "hierarchy":
                var h = new Hierarchy { Name = "H" };
                h.Levels.Add(new Level { Name = "Nível", Ordinal = 0, Column = column });
                sales.Hierarchies.Add(h);
                break;
            case "perspective":
                var p = new Perspective { Name = "P" };
                var pt = new PerspectiveTable { Table = sales };
                pt.PerspectiveColumns.Add(new PerspectiveColumn { Column = column });
                p.PerspectiveTables.Add(pt);
                model.Perspectives.Add(p);
                break;
            case "translation":
                var culture = new Culture { Name = "en-US" };
                model.Cultures.Add(culture);
                culture.ObjectTranslations.SetTranslation(column, TranslatedProperty.Caption, "Double");
                break;
            case "aggregation": other.Columns["Dobro"].AlternateOf = new AlternateOf { BaseColumn = column, Summarization = SummarizationType.Sum }; break;
            case "own aggregation": column.AlternateOf = new AlternateOf { BaseColumn = other.Columns["Dobro"], Summarization = SummarizationType.Sum }; break;
            case "group by": GroupBy(month, column); break;
            case "own group by": GroupBy(column, month); break;
            case "variation": month.Variations.Add(new Variation { Name = "v", IsDefault = true, DefaultColumn = column }); break;
            case "own variation": column.Variations.Add(new Variation { Name = "v", IsDefault = true, DefaultColumn = month }); break;
            case "key": column.IsKey = true; break;
            case "incremental refresh": sales.RefreshPolicy = new BasicRefreshPolicy { IncrementalPeriods = 1, IncrementalGranularity = RefreshGranularityType.Day, RollingWindowPeriods = 1, RollingWindowGranularity = RefreshGranularityType.Year }; break;
            case "kept by Power BI": month.ExtendedProperties.Add(new JsonExtendedProperty { Name = "ParameterMetadata", Value = "{\"version\":3,\"kind\":2}" }); break;
            case "unknown: annotation": other.Annotations.Add(new Annotation { Name = "Ferramenta", Value = "usa Vendas[Dobro] aqui" }); break;
            case "unknown: detail rows of the table": other.DefaultDetailRowsDefinition = new DetailRowsDefinition { Expression = "SELECTCOLUMNS ( Vendas, \"x\", Vendas[Dobro] )" }; break;
            case "unknown: groups": other.Columns["Dobro"].ExtendedProperties.Add(new JsonExtendedProperty { Name = "GroupingMetadata", Value = "{\"version\":0,\"groupedColumns\":[{\"Column\":{\"Property\":\"Dobro\"}}]}" }); break;
            default: throw new ArgumentOutOfRangeException(nameof(use), use, null);
        }

        static void GroupBy(Column grouped, Column by)
        {
            grouped.RelatedColumnDetails = new RelatedColumnDetails();
            grouped.RelatedColumnDetails.GroupByColumns.Add(new GroupByColumn { GroupingColumn = by });
        }
    }

    [Fact]
    public void What_only_has_the_same_name_does_not_block()
    {
        var model = NewModel();
        var other = model.Tables["Outra"];
        other.Columns["Dobro"].DataCategory = "Dobro";
        other.Columns["Dobro"].Description = "Vendas[Dobro]";
        other.Measures.Add(new Measure { Name = "m", Expression = "\"Vendas[Dobro]\"", DisplayFolder = "Dobro" });
        model.Expressions.Add(new NamedExpression { Name = "Dobro", Kind = ExpressionKind.M, Expression = "[Dobro]" });
        model.Annotations.Add(new Annotation { Name = "PBI_QueryOrder", Value = "[\"Dobro\"]" });
        Assert.Empty(CheckOne(model).Blocks);
    }

    [Fact]
    public void A_column_that_changed_is_refused()
    {
        var model = NewModel();
        Assert.Contains("Não existe mais no modelo com esse nome.", CheckOne(model, new("Vendas", "Sumiu", "1")).Blocks);
        Assert.Contains(CheckOne(model, Wanted with { Expression = "1" }).Blocks, b => b.StartsWith("O DAX da coluna mudou"));
        var saved = CheckOne(model).Definition!;
        Dobro(model).Description = "Outra coisa";
        Assert.Equal(["A coluna mudou no Power BI desde a conferência."], Assert.Single(ColumnStager.StageRemoval(model, [saved])).Blocks);
    }

    [Fact]
    public void One_that_is_blocked_keeps_all_of_them()
    {
        var model = NewModel();
        model.Tables["Vendas"].Columns.Add(new CalculatedColumn { Name = "Triplo", Expression = "Vendas[Valor] * 3" });
        var saved = ColumnStager.Check(model, [Wanted, new("Vendas", "Triplo", "Vendas[Valor] * 3")]).Select(c => c.Definition!).ToList();
        model.Tables["Outra"].Measures.Add(new Measure { Name = "Usa", Expression = "SUM ( Vendas[Triplo] )" });
        var before = Text(model);
        Assert.Equal("Triplo", Assert.Single(ColumnStager.StageRemoval(model, saved)).Column.Name);
        Assert.Equal(before, Text(model));
    }

    [Fact]
    public void Deleting_changes_nothing_but_the_column_and_bringing_it_back_leaves_the_model_as_it_was()
    {
        var model = NewModel();
        var before = Text(model);
        var saved = CheckOne(model).Definition!;
        Assert.Empty(ColumnStager.StageRemoval(model, [saved]));

        var expected = JsonNode.Parse(before)!;
        var columns = expected["model"]!["tables"]![0]!["columns"]!.AsArray();
        columns.Remove(columns.Single(c => (string?)c!["name"] == "Dobro"));
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(Text(model))));

        var result = ColumnStager.StageRecreation(model, [saved]);
        Assert.Equal([saved], result.Recreated);
        Assert.Empty(result.Notes);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(Text(model))), Text(model));
        Assert.Equal(saved, ColumnDefinition.Of(Dobro(model)));
    }

    [Fact]
    public void What_is_in_the_way_is_never_replaced()
    {
        var model = NewModel();
        var saved = CheckOne(model).Definition!;
        string Problem(RemovedColumn column)
        {
            var before = Text(model);
            var result = ColumnStager.StageRecreation(model, [column]);
            Assert.Empty(result.Recreated);
            Assert.Equal(before, Text(model));
            return Assert.Single(result.Skipped).Problem;
        }
        Assert.StartsWith("Já existe uma coluna com esse nome", Problem(saved));
        Dobro(model).Name = "Renomeada";
        Assert.Equal("A coluna já existe com outro nome.", Problem(saved));
        model.Tables["Vendas"].Columns.Remove("Renomeada");
        model.Tables["Vendas"].Measures.Add(new Measure { Name = "Dobro", Expression = "1" });
        Assert.StartsWith("Já existe uma medida com esse nome", Problem(saved));
        Assert.Equal("A tabela não existe mais no modelo.", Problem(saved with { Table = "Sumiu" }));
        model.Tables["Vendas"].Measures.Remove("Dobro");
        foreach (var wrong in new[]
                 {
                     saved with { Definition = "{" }, saved with { Definition = "[]" }, saved with { Expression = "1" }, saved with { Name = "Outro" },
                     saved with { SourceColumn = "Dobro", Expression = "" }, saved with { Definition = saved.Definition.Replace("calculated", "data") }, saved with { Definition = """{"name":"Dobro","dataType":"double","sourceColumn":"x"}""" },
                 })
            Assert.Equal("A definição guardada no backup está danificada.", Problem(wrong));
    }

    [Fact]
    public void A_column_comes_back_without_the_order_that_is_gone()
    {
        var model = NewModel();
        var saved = CheckOne(model).Definition!;
        ColumnStager.StageRemoval(model, [saved]);
        model.Tables["Vendas"].Columns.Remove("Mes");
        var result = ColumnStager.StageRecreation(model, [saved]);
        Assert.Single(result.Recreated);
        Assert.Equal(["Vendas[Dobro] voltou sem a ordenação por Mes, que não existe mais."], result.Notes);
        Assert.Null(Dobro(model).SortByColumn);
    }

    [Fact]
    public void Two_that_come_back_together_keep_their_order()
    {
        var model = NewModel();
        var sales = model.Tables["Vendas"];
        sales.Columns.Add(new CalculatedColumn { Name = "Ordem", Expression = "1" });
        Dobro(model).SortByColumn = sales.Columns["Ordem"];
        var (first, second) = (ColumnDefinition.Of(Dobro(model)), ColumnDefinition.Of((CalculatedColumn)sales.Columns["Ordem"]));
        sales.Columns.Remove("Dobro");
        sales.Columns.Remove("Ordem");
        var result = ColumnStager.StageRecreation(model, [first, second]);
        Assert.Equal((2, 0), (result.Recreated.Count, result.Notes.Count));
        Assert.Equal("Ordem", Dobro(model).SortByColumn?.Name);
    }

    [Theory]
    [InlineData("Valor [bruto]", "SUM ( Vendas[Valor [bruto]]] )")]
    [InlineData("D'água", "SUM ( 'Vendas'[D'água] )")]
    [InlineData("Livre", "SUM ( Vendas[ Livre ] )")]
    [InlineData("Pre\u00e7o", "SUM ( Vendas[Prec\u0327o] )")]
    [InlineData("Valor \"bruto\"", "SUM ( Vendas[Valor \"bruto\"] )")]
    [InlineData("Valor \"bruto\"", null)]
    [InlineData("Região", null)]
    public void Strange_names_are_found_in_DAX_and_in_what_other_tools_write(string name, string? dax)
    {
        var model = NewModel();
        Dobro(model).Name = name;
        var wanted = Wanted with { Name = name };
        Assert.Empty(CheckOne(model, wanted).Blocks);
        if (dax is not null) model.Tables["Outra"].Measures.Add(new Measure { Name = "Usa", Expression = dax });
        else model.Tables["Outra"].Annotations.Add(new Annotation { Name = "X", Value = System.Text.Json.JsonSerializer.Serialize(new { campo = name }) });
        Assert.NotEmpty(CheckOne(model, wanted).Blocks);
    }

    [Fact]
    public void A_name_without_table_is_of_its_own_neighbour_only_inside_a_column()
    {
        var model = NewModel();
        var other = model.Tables["Outra"];
        other.Columns.Add(new CalculatedColumn { Name = "c", Expression = "[Dobro] + 1" });
        Assert.Empty(CheckOne(model).Blocks); // Outra[Dobro]
        other.Measures.Add(new Measure { Name = "m", Expression = "SUMX ( Vendas, [Dobro] )" });
        Assert.NotEmpty(CheckOne(model).Blocks);
    }

    [Fact]
    public void Only_a_local_server_is_accepted()
    {
        Assert.Throws<ArgumentException>(() => ColumnWriter.Check("powerbi://api", "db", [Wanted]));
        Assert.Throws<ArgumentException>(() => ColumnWriter.Remove("servidor:1", "db", [], [], null));
        Assert.Throws<ArgumentException>(() => ColumnWriter.Recreate("servidor:1", "db", [], [], null));
        Assert.Throws<ArgumentException>(() => ColumnWriter.PlanSteps("servidor:1", "db", [], Fingerprint.Temporary()));
        Assert.Throws<ArgumentException>(() => ColumnWriter.HasSteps("servidor:1", "db", [], Fingerprint.Temporary()));
    }

    /// <summary>Rule 2: one place deletes and one place adds, for columns and for measures, and nothing else is.</summary>
    [Fact]
    public void Only_the_two_stagers_delete_or_add()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "PbiQuality.sln")) && Directory.GetParent(root) is { } parent) root = parent.FullName;
        var hits = Directory.EnumerateFiles(Path.Combine(root, "src", "PbiQuality.Tom"), "*.cs")
            .SelectMany(f => File.ReadLines(f).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"\b(Tables|Columns|Measures|Relationships|Roles|Partitions|Hierarchies|Annotations|Expressions|Levels)\.(Add|Remove|Clear|Insert)\w*\(|RequestRefresh|\.Expression\s*=[^=>]"))
                .Select(l => Path.GetFileName(f) + ": " + l.Trim())).ToList();
        Assert.Equal([
            "ColumnWriter.cs: foreach (var (query, text) in texts) query.Expression = text;", "ColumnWriter.cs: column.Table.Columns.Remove(column);",
            "ColumnWriter.cs: foreach (var (query, text) in texts) query.Expression = text;", "ColumnWriter.cs: table.Columns.Add(column);",
            "MeasureWriter.cs: measure.Expression = edit.After;", "MeasureWriter.cs: measure.Table.Measures.Remove(measure);", "MeasureWriter.cs: table.Measures.Add(measure);",
            "ModelWriter.cs: case (ModelProperty.Expression, Measure m): m.Expression = change.After; break;",
        ], hits);
    }
}
