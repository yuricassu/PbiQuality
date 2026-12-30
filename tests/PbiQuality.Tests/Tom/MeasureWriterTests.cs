using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;
using TomJson = Microsoft.AnalysisServices.Tabular.JsonSerializer;

namespace PbiQuality.Tests.Tom;

/// <summary>The exception of CLAUDE.md rule 2 for what Claude proposes: a new measure, another DAX, and the way back of both.</summary>
public class MeasureWriterTests
{
    private const string Secret = "SEGREDO-NA-CONSULTA";

    private static Model NewModel(int level = 1606)
    {
        var model = new Model { Name = "Model", Culture = "pt-BR" };
        _ = new Database { Name = "db", ID = "db", CompatibilityLevel = level, CompatibilityMode = Microsoft.AnalysisServices.CompatibilityMode.PowerBI, Model = model };
        var sales = AddTable(model, "Vendas");
        sales.Columns.Add(new DataColumn { Name = "Valor", DataType = DataType.Double, SourceColumn = "Valor" });
        var other = AddTable(model, "Outra");
        other.Columns.Add(new DataColumn { Name = "Custo", DataType = DataType.Double, SourceColumn = "Custo" });
        sales.Measures.Add(new Measure { Name = "Total", Expression = "SUM ( Vendas[Valor] )", FormatString = "#,0" });
        if (level >= MeasureStager.FirstLevelWithTags) sales.Measures["Total"].LineageTag = "tag-total";
        return model;
    }

    private static Table AddTable(Model model, string name)
    {
        var table = new Table { Name = name };
        // The query has the name of the measure and a secret: neither blocks nor leaves this project.
        table.Partitions.Add(new Partition { Name = name, Source = new MPartitionSource { Expression = $"let a = \"{Secret}\", b = [Margem], c = \"Margem\" in b" } });
        model.Tables.Add(table);
        return table;
    }

    private static readonly NewMeasure Margin = new("Vendas", "Margem", "[Total]\n- SUM ( Outra[Custo] )", "tag-margem") { FormatString = "0.00", DisplayFolder = @"Vendas\Margem", Description = "O que sobra" };
    private static readonly MeasureWrite Create = new() { Created = Margin };
    private static readonly MeasureWrite Delete = new() { Deleted = Margin };
    private static readonly DaxEdit Edit = new("Vendas", "Total", "tag-total", "SUM ( Vendas[Valor] )", "SUMX ( Vendas, Vendas[Valor] * 2 )");

    private static string Text(Model model) => TomJson.SerializeDatabase((Database)model.Database, new SerializeOptions { IgnoreTimestamps = true });

    private static Model WithMargin()
    {
        var model = NewModel();
        Assert.Empty(MeasureStager.Stage(model, Create));
        return model;
    }

    /// <summary>Refused by the look and by the write, and the model stays as it was.</summary>
    private static string Refused(Model model, MeasureWrite write)
    {
        var before = Text(model);
        var blocks = MeasureStager.Check(model, write);
        Assert.Equal(blocks, MeasureStager.Stage(model, write));
        Assert.Equal(before, Text(model));
        Assert.DoesNotContain(blocks, b => b.Contains(Secret));
        Assert.NotEmpty(blocks);
        return string.Join("|", blocks);
    }

    // ---- Create ----

    [Fact]
    public void A_new_measure_has_what_was_shown_and_nothing_more()
    {
        var model = NewModel();
        Assert.Empty(MeasureStager.Check(model, Create));
        Assert.Null(model.Tables["Vendas"].Measures.Find("Margem")); // looking writes nothing
        Assert.Empty(MeasureStager.Stage(model, Create));

        var made = model.Tables["Vendas"].Measures["Margem"];
        Assert.Equal((Margin.Expression, Margin.FormatString, Margin.DisplayFolder, Margin.Description, Margin.LineageTag), (made.Expression, made.FormatString, made.DisplayFolder, made.Description, made.LineageTag));
        Assert.Equal((false, 0), (made.IsHidden, made.Annotations.Count));
    }

    [Fact]
    public void A_new_measure_may_have_only_the_DAX()
    {
        var model = NewModel();
        Assert.Empty(MeasureStager.Stage(model, new() { Created = new("vendas", "Margem", "1", "tag") }));
        Assert.Equal("Margem", Assert.Single(model.Tables["Vendas"].Measures, m => m.LineageTag == "tag").Name);
    }

    [Theory]
    [InlineData("Vendas", "TOTAL", "Já existe uma medida com o nome [Total], na tabela Vendas.")]
    [InlineData("Outra", "total", "Já existe uma medida com o nome [Total], na tabela Vendas.")] // one in the whole model
    [InlineData("Vendas", "valor", "Já existe uma coluna com o nome valor na tabela Vendas.")]
    [InlineData("Sumiu", "Margem", "A tabela Sumiu não existe mais no modelo.")]
    [InlineData("Vendas", " Margem", "O nome da medida tem espaços nas pontas")]
    [InlineData("Vendas", "Mar\ngem", "O nome da medida tem espaços nas pontas")]
    public void A_name_that_is_taken_or_a_table_that_is_gone_refuses_a_new_measure(string table, string name, string reason) =>
        Assert.StartsWith(reason, Refused(NewModel(), new() { Created = Margin with { Table = table, Name = name } }));

    [Fact]
    public void A_column_of_another_table_does_not_take_the_name()
    {
        var model = NewModel();
        model.Tables["Outra"].Measures.Add(new Measure { Name = "Usa", Expression = "SUM ( Outra[Custo] )" });
        Assert.Empty(MeasureStager.Stage(model, new() { Created = Margin with { Name = "Custo" } }));
        Assert.Empty(MeasureStager.Check(model, new() { Deleted = Margin with { Name = "Custo" } }));
    }

    [Theory]
    [InlineData("SUMX ( Outra, [Custo] )", "Custo", "Usada no DAX da medida [Usa].")] // the column today, the new measure tomorrow
    [InlineData("[margem] * 2", "Margem", "Usada no DAX da medida [Usa].")]
    [InlineData("COUNTROWS ( ADDCOLUMNS ( Outra, \"Margem\", 1 ) )", "Margem", "O nome dela aparece como texto no DAX da medida [Usa].")]
    public void A_measure_that_could_not_be_taken_back_is_not_created(string dax, string name, string reason)
    {
        var model = NewModel();
        model.Tables["Outra"].Measures.Add(new Measure { Name = "Usa", Expression = dax });
        var refused = Refused(model, new() { Created = Margin with { Name = name } });
        Assert.StartsWith($"O nome [{name}] já aparece no modelo.", refused);
        Assert.Contains("\n" + reason, refused);
        Assert.Empty(MeasureStager.Stage(model, new() { Created = Margin with { Name = "Outro nome" } }));
    }

    [Fact]
    public void A_model_with_functions_of_its_own_gets_another_DAX_but_no_new_measure()
    {
        var model = NewModel(ColumnReferenceScanner.FirstUnreadLevel);
        Assert.StartsWith("Depois não daria para desfazer a criação de [Margem] pela ferramenta. Crie a medida no Power BI Desktop.\nO modelo usa o nível de compatibilidade 1702", Refused(model, Create));
        Assert.Empty(MeasureStager.Stage(model, new() { Edit = Edit }));
        Assert.Empty(MeasureStager.Stage(model, new() { Edit = Edit.Reverse() }));
    }

    [Fact]
    public void A_measure_is_not_created_twice_nor_in_a_table_of_Power_BI_nor_in_a_model_without_tags()
    {
        Assert.StartsWith("A medida já existe com o nome [Margem].", Refused(WithMargin(), new() { Created = Margin with { Name = "Margem 2" } }));
        Assert.StartsWith("O modelo é de uma versão antiga do Power BI (nível de compatibilidade 1500).", Refused(NewModel(1500), Create));
        var model = NewModel();
        var groups = new Table { Name = "Grupo", CalculationGroup = new CalculationGroup() };
        groups.Columns.Add(new DataColumn { Name = "Nome", DataType = DataType.String, SourceColumn = "Name" });
        groups.Partitions.Add(new Partition { Name = "g", Source = new CalculationGroupSource() });
        model.Tables.Add(groups);
        Assert.StartsWith("O próprio Power BI mantém a tabela Grupo.", Refused(model, new() { Created = Margin with { Table = "Grupo" } }));
        model.Tables["Outra"].Columns["Custo"].ExtendedProperties.Add(new JsonExtendedProperty { Name = "ParameterMetadata", Value = "{}" }); // a field parameter
        Assert.StartsWith("O próprio Power BI mantém a tabela Outra.", Refused(model, new() { Created = Margin with { Table = "Outra" } }));
    }

    // ---- Another DAX ----

    [Fact]
    public void Another_DAX_changes_only_the_DAX_and_the_way_back_leaves_the_model_as_it_was()
    {
        var model = NewModel();
        var before = Text(model);
        Assert.Empty(MeasureStager.Stage(model, new() { Edit = Edit }));
        Assert.Equal(before.Replace("SUM ( Vendas[Valor] )", "SUMX ( Vendas, Vendas[Valor] * 2 )"), Text(model));
        Assert.Empty(MeasureStager.Stage(model, new() { Edit = Edit.Reverse() }));
        Assert.Equal(before, Text(model));
    }

    [Theory]
    [InlineData("changed", "O DAX de [Total] mudou no Power BI desde a leitura.")]
    [InlineData("changed in a space", "O DAX de [Total] mudou no Power BI desde a leitura.")]
    [InlineData("renamed", "A medida [Total] não existe mais na tabela Vendas.")]
    [InlineData("moved", "A medida [Total] não existe mais na tabela Vendas.")]
    [InlineData("replaced", "Agora há outra medida com o nome [Total].")]
    public void A_measure_that_is_not_as_it_was_read_keeps_its_DAX(string what, string reason)
    {
        var model = NewModel();
        var total = model.Tables["Vendas"].Measures["Total"];
        switch (what)
        {
            case "changed": total.Expression = "1"; break;
            case "changed in a space": total.Expression += " "; break;
            case "renamed": total.Name = "Total geral"; break;
            case "moved": model.Tables["Vendas"].Measures.Remove(total); model.Tables["Outra"].Measures.Add(new Measure { Name = "Total", Expression = Edit.Before }); break;
            case "replaced": total.LineageTag = "tag-outra"; break;
        }
        Assert.Equal(reason, Refused(model, new() { Edit = Edit }));
    }

    [Fact]
    public void An_older_model_has_no_tags_and_its_measures_can_get_another_DAX() =>
        Assert.Empty(MeasureStager.Stage(NewModel(1500), new() { Edit = Edit with { LineageTag = null } }));

    // ---- Delete what the tool created ----

    [Fact]
    public void Deleting_what_was_created_leaves_the_model_as_it_was()
    {
        var before = Text(NewModel());
        var model = WithMargin();
        Assert.Empty(MeasureStager.Check(model, Delete));
        Assert.Empty(MeasureStager.Stage(model, Delete));
        Assert.Equal(before, Text(model));
    }

    [Fact]
    public void What_Power_BI_does_by_itself_is_not_a_change()
    {
        var model = WithMargin();
        var made = model.Tables["Vendas"].Measures["Margem"];
        made.Annotations.Add(new Annotation { Name = "PBI_FormatHint", Value = "{}" });
        made.Expression = Margin.Expression.Replace("\n", "\r\n");
        model.Tables["Vendas"].Name = "VENDAS";
        Assert.Empty(MeasureStager.Stage(model, Delete));
    }

    public static TheoryData<string, string> Changes => new()
    {
        { "gone", "A medida [Margem] não existe mais no modelo." },
        { "same name, not the one", "A medida [Margem] não existe mais no modelo." },
        { "name", "o nome agora é [Sobra]" },
        { "table", "está na tabela Outra" },
        { "dax", "o DAX" },
        { "format", "o formato" },
        { "folder", "a pasta" },
        { "description", "a descrição" },
        { "hidden", "outra propriedade (isHidden)" },
        { "dynamic format", "outra propriedade (formatStringDefinition)" },
        { "detail rows", "outra propriedade (detailRowsDefinition)" },
        { "kpi", "outra propriedade (kpi)" },
        { "category", "outra propriedade (dataCategory)" },
        { "annotation", "outra propriedade (annotations)" },
        { "extended property", "outra propriedade (extendedProperties)" },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void A_measure_that_someone_changed_is_not_deleted(string what, string reason)
    {
        var model = WithMargin();
        var (sales, other) = (model.Tables["Vendas"], model.Tables["Outra"]);
        var made = sales.Measures["Margem"];
        Measure Again(string tag) => new() { Name = "Margem", Expression = Margin.Expression, FormatString = Margin.FormatString, DisplayFolder = Margin.DisplayFolder, Description = Margin.Description, LineageTag = tag };
        switch (what)
        {
            case "gone": sales.Measures.Remove(made); break;
            case "same name, not the one": sales.Measures.Remove(made); sales.Measures.Add(Again("tag-outra")); break;
            case "name": made.Name = "Sobra"; break;
            case "table": sales.Measures.Remove(made); other.Measures.Add(Again("tag-margem")); break;
            case "dax": made.Expression = "[Total]"; break;
            case "format": made.FormatString = "0"; break;
            case "folder": made.DisplayFolder = ""; break;
            case "description": made.Description = "Outra"; break;
            case "hidden": made.IsHidden = true; break;
            case "dynamic format": made.FormatStringDefinition = new FormatStringDefinition { Expression = "\"0\"" }; break;
            case "detail rows": made.DetailRowsDefinition = new DetailRowsDefinition { Expression = "Vendas" }; break;
            case "kpi": made.KPI = new KPI { TargetExpression = "1" }; break;
            case "category": made.DataCategory = "WebUrl"; break;
            case "annotation": made.Annotations.Add(new Annotation { Name = "Minha", Value = "nota" }); break;
            case "extended property": made.ExtendedProperties.Add(new StringExtendedProperty { Name = "e", Value = "v" }); break;
        }
        Assert.Contains(reason, Refused(model, Delete));
    }

    public static TheoryData<string, string> Uses => new()
    {
        { "measure", "Usada no DAX da medida [Usa]." },
        { "measure with table", "Usada no DAX da medida [Usa]." },
        { "measure with another table", "Usada no DAX da medida [Usa]." },
        { "measure in other case", "Usada no DAX da medida [Usa]." },
        { "dynamic format", "Usada no DAX da medida [Usa]." },
        { "detail rows", "Usada no DAX da medida [Usa]." },
        { "kpi", "Usada no DAX da medida [Usa]." },
        { "kpi status", "Usada no DAX da medida [Usa]." },
        { "kpi trend", "Usada no DAX da medida [Usa]." },
        { "calculated column", "Usada no DAX da coluna calculada Outra[Usa]." },
        { "calculated table", "Usada no DAX da tabela calculada Calculada." },
        { "calculation item", "Usada no DAX do item de cálculo Item." },
        { "selected measure name", "O nome dela aparece como texto no DAX do item de cálculo Item." },
        { "rls", "Usada no filtro de segurança (RLS) da função Leitor." },
        { "perspective", "Faz parte da perspectiva P." },
        { "translation", "Tem tradução para en-US." },
        { "default measure", "É a medida padrão do modelo." },
        { "newer model", "O modelo usa o nível de compatibilidade 1702" },
        { "unknown: annotation", "Há uma referência que a ferramenta não reconhece, em model.tables[Outra].annotations[Ferramenta].value." },
        { "unknown: detail rows of the table", "Há uma referência que a ferramenta não reconhece, em model.tables[Outra].defaultDetailRowsDefinition.expression." },
    };

    [Theory]
    [MemberData(nameof(Uses))]
    public void A_measure_that_something_uses_is_not_deleted(string use, string reason)
    {
        var model = WithMargin();
        var other = model.Tables["Outra"];
        var made = model.Tables["Vendas"].Measures["Margem"];
        Measure Add(string dax) { var m = new Measure { Name = "Usa", Expression = dax }; other.Measures.Add(m); return m; }
        void Item(string dax)
        {
            var groups = new Table { Name = "Grupo", CalculationGroup = new CalculationGroup() };
            groups.CalculationGroup.CalculationItems.Add(new CalculationItem { Name = "Item", Expression = dax });
            groups.Columns.Add(new DataColumn { Name = "Nome", DataType = DataType.String, SourceColumn = "Name" });
            groups.Partitions.Add(new Partition { Name = "g", Source = new CalculationGroupSource() });
            model.Tables.Add(groups);
        }
        switch (use)
        {
            case "measure": Add("[Margem] * 2"); break;
            case "measure with table": Add("Vendas[Margem] * 2"); break;
            case "measure with another table": Add("Outra[Margem] * 2"); break;
            case "measure in other case": Add("1 +\n[MARGEM]"); break;
            case "dynamic format": Add("1").FormatStringDefinition = new FormatStringDefinition { Expression = "IF ( [Margem] > 1, \"0\", \"0.0\" )" }; break;
            case "detail rows": Add("1").DetailRowsDefinition = new DetailRowsDefinition { Expression = "ROW ( \"x\", [Margem] )" }; break;
            case "kpi": Add("1").KPI = new KPI { TargetExpression = "[Margem]" }; break;
            case "kpi status": Add("1").KPI = new KPI { StatusExpression = "[Margem]" }; break;
            case "kpi trend": Add("1").KPI = new KPI { TrendExpression = "[Margem]" }; break;
            case "calculated column": other.Columns.Add(new CalculatedColumn { Name = "Usa", Expression = "[Margem]", DataType = DataType.Double }); break;
            case "calculated table":
                var table = new Table { Name = "Calculada" };
                table.Partitions.Add(new Partition { Name = "p", Source = new CalculatedPartitionSource { Expression = "{ (\"Margem\", NAMEOF ( 'Vendas'[Margem] ), 0) }" } });
                model.Tables.Add(table);
                break;
            case "calculation item": Item("IF ( ISSELECTEDMEASURE ( [Margem] ), 1, SELECTEDMEASURE () )"); break;
            case "selected measure name": Item("IF ( SELECTEDMEASURENAME () = \"margem\", 1, SELECTEDMEASURE () )"); break;
            case "rls":
                var role = new ModelRole { Name = "Leitor", ModelPermission = ModelPermission.Read };
                role.TablePermissions.Add(new TablePermission { Table = other, FilterExpression = "[Margem] > 0" });
                model.Roles.Add(role);
                break;
            case "perspective":
                var perspective = new Perspective { Name = "P" };
                var part = new PerspectiveTable { Table = made.Table };
                part.PerspectiveMeasures.Add(new PerspectiveMeasure { Measure = made });
                perspective.PerspectiveTables.Add(part);
                model.Perspectives.Add(perspective);
                break;
            case "translation":
                var culture = new Culture { Name = "en-US" };
                culture.ObjectTranslations.Add(new ObjectTranslation { Object = made, Property = TranslatedProperty.Caption, Value = "Margin" });
                model.Cultures.Add(culture);
                break;
            case "default measure": model.DefaultMeasure = made; break;
            case "newer model": model.Database.CompatibilityLevel = 1702; break;
            case "unknown: annotation": other.Annotations.Add(new Annotation { Name = "Ferramenta", Value = "Vendas[Margem]" }); break;
            case "unknown: detail rows of the table": other.DefaultDetailRowsDefinition = new DetailRowsDefinition { Expression = "ROW ( \"x\", [Margem] )" }; break;
            default: throw new ArgumentOutOfRangeException(nameof(use), use, null);
        }
        Assert.Contains(reason, Refused(model, Delete));
    }

    [Theory]
    [InlineData("[Margem bruta] + [Total] -- [Margem] ficou de fora")]
    [InlineData("SUM ( Outra[Custo] ) /* Vendas[Margem] */")]
    public void A_name_that_only_looks_alike_does_not_block(string dax)
    {
        var model = WithMargin();
        model.Tables["Outra"].Measures.Add(new Measure { Name = "Usa", Expression = dax });
        Assert.Empty(MeasureStager.Check(model, Delete));
    }

    [Fact]
    public void A_column_of_another_table_with_the_same_name_does_not_block_when_it_says_its_table()
    {
        var model = WithMargin();
        model.Tables["Outra"].Columns.Add(new DataColumn { Name = "Margem", DataType = DataType.Double, SourceColumn = "m" });
        model.Tables["Outra"].Measures.Add(new Measure { Name = "Usa", Expression = "SUM ( Outra[Margem] )" });
        Assert.Empty(MeasureStager.Check(model, Delete));
        model.Tables["Outra"].Measures["Usa"].Expression = "SUMX ( Outra, [Margem] )"; // nobody can tell
        Assert.Contains("Usada no DAX da medida [Usa].", Refused(model, Delete));
    }

    // ---- What a write is ----

    [Fact]
    public void A_write_is_one_whole_thing()
    {
        foreach (var write in new MeasureWrite[]
                 {
                     new(), new() { Edit = Edit, Created = Margin }, new() { Created = Margin, Deleted = Margin }, new() { Edit = Edit with { After = "" } },
                     new() { Created = Margin with { Expression = " " } }, new() { Deleted = Margin with { LineageTag = "" } },
                 })
        {
            Assert.False(write.IsValid);
            var model = NewModel();
            var before = Text(model);
            Assert.Throws<ArgumentException>(() => MeasureStager.Stage(model, write));
            Assert.Equal(before, Text(model));
        }
        Assert.All(new MeasureWrite[] { new() { Edit = Edit }, Create, Delete }, w => Assert.True(w.IsValid));
        Assert.Equal(("Vendas", "Total"), (new MeasureWrite { Edit = Edit }.Table, new MeasureWrite { Edit = Edit }.Name));
        Assert.Equal(("Vendas", "Margem"), (Delete.Table, Delete.Name));
    }

    [Fact]
    public void Only_this_computer_is_reached()
    {
        Assert.Throws<ArgumentException>(() => MeasureWriter.Check("servidor:1", "db", Create));
        Assert.Throws<ArgumentException>(() => MeasureWriter.Write("servidor:1", "db", Create));
        Assert.Throws<ArgumentException>(() => MeasureWriter.CheckTexts("servidor:1", "db", []));
    }
}
