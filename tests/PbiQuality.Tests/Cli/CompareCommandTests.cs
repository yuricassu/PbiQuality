using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PbiQuality.Analysis.Versions;
using PbiQuality.Cli;
using PbiQuality.Core;

namespace PbiQuality.Tests.Cli;

/// <summary>"pbiq comparar" from the arguments to the exit code, on two small projects in a temporary folder.</summary>
public sealed class CompareCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pbiq comparar & ção ").FullName;
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();

    public CompareCommandTests()
    {
        Project("a");
        Project("b");
    }

    private const string Total = "SUM ( Vendas[Valor] )";

    public void Dispose() => Directory.Delete(_root, true);

    private string At(string path) => Path.Combine(_root, path);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllText(At(path), text);
    }

    private void Project(string at, string name = "Vendas")
    {
        Write($@"{at}\{name}.pbip", $$"""{ "artifacts": [ { "report": { "path": "{{name}}.Report" } } ] }""");
        Write($@"{at}\{name}.Report\definition.pbir", $$"""{ "version": "4.0", "datasetReference": { "byPath": { "path": "../{{name}}.SemanticModel" } } }""");
        Write($@"{at}\{name}.Report\definition\pages\p1\page.json", """{ "name": "p1", "displayName": "Início" }""");
        Visual(at, "v1", "Total", name);
        Write($@"{at}\{name}.SemanticModel\definition\database.tmdl", "database\n\tcompatibilityLevel: 1606\n");
        Write($@"{at}\{name}.SemanticModel\definition\model.tmdl", "model Model\n\tculture: pt-BR\n\nref table Vendas\n");
        Table(at, name: name);
    }

    private void Visual(string at, string id, string measure, string name = "Vendas", string filter = "") =>
        Write($@"{at}\{name}.Report\definition\pages\p1\visuals\{id}\visual.json",
            $$"""{ "name": "{{id}}", {{filter}} "visual": { "visualType": "card", "query": { "queryState": { "Values": { "projections": [ { "field": { "Measure": { "Expression": { "SourceRef": { "Entity": "Vendas" } }, "Property": "{{measure}}" } } } ] } } } } }""");

    /// <summary>One year chosen in a filter of the card.</summary>
    private static string Filter(string year) => $$"""
        "filterConfig": { "filters": [ { "name": "f1", "field": { "Column": { "Expression": { "SourceRef": { "Entity": "Vendas" } }, "Property": "Ano" } }, "type": "Categorical",
          "filter": { "Version": 2, "From": [ { "Name": "v", "Entity": "Vendas", "Type": 0 } ], "Where": [ { "Condition": { "In": { "Expressions": [ { "Column": { "Expression": { "SourceRef": { "Source": "v" } }, "Property": "Ano" } } ], "Values": [ [ { "Literal": { "Value": "'{{year}}'" } } ] ] } } } ] } } ] },
        """;

    private void Table(string at, string total = Total, string extra = "", string query = "let Fonte = 1 in Fonte", string totalName = "Total", string name = "Vendas") =>
        Write($@"{at}\{name}.SemanticModel\definition\tables\Vendas.tmdl",
            "table Vendas\n\tlineageTag: t1\n\n" + (total.Length == 0 ? "" : $"\tmeasure {totalName} = {total}\n\t\tformatString: #,0\n\t\tlineageTag: m1\n\n") + extra
            + "\tcolumn Valor\n\t\tdataType: double\n\t\tlineageTag: c1\n\t\tsummarizeBy: none\n\t\tsourceColumn: Valor\n\n\tcolumn Ano\n\t\tdataType: string\n\t\tlineageTag: c2\n\t\tsummarizeBy: none\n\t\tsourceColumn: Ano\n\n"
            + $"\tpartition Vendas = m\n\t\tmode: import\n\t\tsource = {query}\n");

    private const string Twice = "\tmeasure Dobro = [Total] * 2\n\t\tlineageTag: m2\n\n";

    private Task<int> Run(params string[] args) => new Command(_out, _error, new IgnoreStore(At("dados")), new ReportListStore(At("dados")),
        new ReportService(), () => new DateTime(2026, 12, 29), "9.9.9").RunAsync(args);

    private async Task<string[]> Compare(int code, params string[] options)
    {
        _out.GetStringBuilder().Clear();
        _error.GetStringBuilder().Clear();
        Assert.Equal((code, _error.ToString()), (await Run(["comparar", At("a"), At("b"), .. options]), ""));
        return _out.ToString().TrimEnd().Split(Environment.NewLine);
    }

    private Dictionary<string, string> Tree() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
        .ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f).Ticks + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

    [Fact]
    public async Task Tells_what_changed_worst_first_and_shows_no_value()
    {
        Table("b", total: Total + " + 1", extra: "\tmeasure Novo = 1\n\t\tlineageTag: m9\n\n");
        Visual("b", "v2", "Total");
        Visual("b", "v3", "Total");
        var before = Tree();

        var lines = await Compare(ExitCodes.Ok);
        Assert.Equal(
        [
            "PbiQuality 9.9.9, comparação lida dos arquivos dos projetos",
            "Antes:  " + At(@"a\Vendas.pbip"),
            "Depois: " + At(@"b\Vendas.pbip"),
            "",
            "NÃO COMPARADO",
            "  Erros das medidas e tipo de dados das colunas calculadas: só o Power BI Desktop mostra.",
            "",
            "4 mudanças: 1 pode mudar números",
            "",
            "PODE MUDAR NÚMEROS (1)",
            "  Medida alterada: Total, em Vendas",
            "    Expressão",
            "",
            "ESTRUTURA (3)",
            "  Medida nova: Novo, em Vendas",
            "  Visual novo: Cartão, em Início (2 vezes)",
            "",
            "Veja os valores de antes e depois com --detalhes.",
        ], lines);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task The_details_have_the_whole_dax_one_side_under_the_other()
    {
        Table("b", total: "\n\t\t\tCALCULATE (\n\t\t\t\tSUM ( Vendas[Valor] ),\n\t\t\t\tVendas[Ano] = \"→ 2026\"\n\t\t\t)", extra: "\tmeasure Novo = 1\n\t\tlineageTag: m9\n\n");
        var text = string.Join('\n', await Compare(ExitCodes.Ok, "--detalhes"));
        Assert.Contains("    Expressão, antes:\n      SUM ( Vendas[Valor] )\n    Expressão, depois:\n      CALCULATE (\n          SUM ( Vendas[Valor] ),\n          Vendas[Ano] = \"→ 2026\"\n      )\n", text);
        Assert.Contains("  Medida nova: Novo, em Vendas\n    Expressão:\n      1", text);
        Assert.DoesNotContain("--detalhes", text);
    }

    [Fact]
    public async Task A_plain_value_stays_on_its_line_and_an_empty_one_is_said()
    {
        var file = @"b\Vendas.SemanticModel\definition\tables\Vendas.tmdl";
        Write(file, File.ReadAllText(At(file)).Replace("\t\tformatString: #,0\n", "").Replace("\tmeasure Total", "\t/// Uma linha\n\t/// e outra\n\tmeasure Total"));
        var text = string.Join('\n', await Compare(ExitCodes.Ok, "--detalhes"));
        Assert.Contains("    Formato, antes: #,0\n    Formato, depois: (vazio)\n    Descrição, antes: (vazio)\n    Descrição, depois:\n      Uma linha\n      e outra", text);
    }

    [Fact]
    public async Task The_same_project_elsewhere_with_other_line_endings_and_another_name_is_the_same()
    {
        // Texts of several lines are where a line ending could pass for a change.
        const string lines3 = "\n\t\t\tVAR a = \"um\n\t\t\tdois\"\n\t\t\tRETURN a", query = "\n\t\t\tlet\n\t\t\t    Fonte = Sql.Database(\"s\", \"b\", [Query=\"select 1\n\t\t\tfrom t\"])\n\t\t\tin\n\t\t\t    Fonte";
        const string described = "\t/// Uma linha\n\t/// e outra\n\tmeasure Texto = 1\n\t\tlineageTag: m7\n\n";
        Table("a", total: lines3, extra: described, query: query);
        Directory.Delete(At("b"), true);
        Project("b", "Outro nome");
        Table("b", total: lines3, extra: described, query: query, name: "Outro nome");
        foreach (var file in Directory.GetFiles(At("b"), "*", SearchOption.AllDirectories)) File.WriteAllText(file, File.ReadAllText(file).ReplaceLineEndings("\r\n"));

        var lines = await Compare(ExitCodes.Ok, "--falhar-se-mudar-numeros", "--falhar-se-quebrar-visuais");
        Assert.Contains("Nada mudou entre os dois projetos.", lines);
        Assert.Contains("Nenhuma mudança encontrada está em \"Pode mudar números\".", lines);
        Assert.Contains("Nenhum visual passou a pedir um campo que não existe.", lines);
    }

    [Fact]
    public async Task The_other_way_round_new_is_removed()
    {
        Table("b", extra: Twice);
        Assert.Contains("  Medida nova: Dobro, em Vendas", await Compare(ExitCodes.Ok));
        _out.GetStringBuilder().Clear();
        await Run("comparar", At("b"), At("a"));
        Assert.Contains("  Medida removida: Dobro, em Vendas", _out.ToString());
    }

    [Theory]
    [InlineData("sum(Vendas[Valor])", "Total", "    Só a formatação do DAX")]
    [InlineData(Total, "Receita", "    Antes se chamava Total")]
    public async Task What_changes_no_number_passes(string dax, string name, string expected)
    {
        Table("b", total: dax, totalName: name);
        Visual("b", "v1", name);
        Assert.Contains(expected, await Compare(ExitCodes.Ok, "--falhar-se-mudar-numeros", "--falhar-se-quebrar-visuais"));
    }

    [Fact]
    public async Task The_limits_asked_for_decide_the_exit_code()
    {
        Table("b", total: "1");
        Assert.Equal(ExitCodes.Ok, await Run("comparar", At("a"), At("b"), "--falhar-se-quebrar-visuais"));
        Assert.Equal("", _error.ToString());
        Assert.Equal(ExitCodes.Failed, await Run("comparar", At("a"), At("b"), "--falhar-se-mudar-numeros"));
        Assert.Equal("Reprovado: 1 mudança pode mudar números.", _error.ToString().Trim());
    }

    [Fact]
    public async Task A_visual_that_lost_its_measure_is_told_even_when_a_formula_lost_it_too()
    {
        Table("a", extra: Twice);
        Table("b", total: "", extra: Twice);
        Assert.Equal(ExitCodes.Failed, await Run("comparar", At("a"), At("b"), "--falhar-se-quebrar-visuais"));
        Assert.Contains("PODE MUDAR NÚMEROS (1)", _out.ToString());
        Assert.Contains("    Ainda usada em: medida Dobro.", _out.ToString());
        Assert.Contains("    Visuais que ainda pedem este campo: Início > Cartão.", _out.ToString());
        Assert.Contains("Reprovado: 1 mudança deixou visuais pedindo um campo que não existe mais.", _error.ToString());
    }

    private const string BrokenOption = "--falhar-se-quebrar-visuais";
    private const string NumbersOption = "--falhar-se-mudar-numeros";

    private async Task Fails(string option, string expected)
    {
        _out.GetStringBuilder().Clear();
        Assert.Equal(ExitCodes.Failed, await Run("comparar", At("a"), At("b"), option));
        Assert.Contains(expected, _out.ToString());
    }

    private void Extension(string at, string measures) =>
        Write($@"{at}\Vendas.Report\definition\reportExtensions.json", $$"""{ "name": "extension", "entities": [ { "name": "Vendas", "measures": [ {{measures}} ] } ] }""");

    [Fact]
    public async Task A_visual_that_asks_for_a_measure_the_report_lost_is_broken()
    {
        const string own = """{ "name": "Propria", "dataType": "Double", "expression": "1" }""";
        Extension("a", own);
        Extension("b", own);
        Visual("a", "v1", "Propria");
        Visual("b", "v1", "Propria");
        Assert.Contains("Nada mudou entre os dois projetos.", await Compare(ExitCodes.Ok, BrokenOption));
        Extension("b", "");
        await Fails(BrokenOption, "    Ainda pede um campo que não existe: [Propria]");
    }

    [Fact]
    public async Task A_visual_that_began_to_ask_for_nothing_is_broken_but_an_old_one_is_not_told_again()
    {
        Visual("b", "v2", "Nunca existiu");
        await Fails(BrokenOption, "  Visual novo: Cartão, em Início");
        Visual("a", "v2", "Total");
        await Fails(BrokenOption, "  Visual alterado: Cartão, em Início");
        Visual("a", "v2", "Nunca existiu");
        await Compare(ExitCodes.Ok, BrokenOption);

        Write(@"b\Vendas.Report\definition\pages\p2\page.json", """{ "name": "p2", "displayName": "Outra" }""");
        Write(@"b\Vendas.Report\definition\pages\p2\visuals\v9\visual.json", File.ReadAllText(At(@"b\Vendas.Report\definition\pages\p1\visuals\v2\visual.json")));
        await Fails(BrokenOption, "    O visual Cartão ainda pede um campo que não existe: [Nunca existiu]");
    }

    private void VisualOf(string at, string field, string objects = "") => Write($@"{at}\Vendas.Report\definition\pages\p1\visuals\v1\visual.json",
        $$"""{ "name": "v1", "visual": { "visualType": "card", {{objects}} "query": { "queryState": { "Values": { "projections": [ { "field": {{field}} } ] } } } } }""");

    private const string FromSales = "\"Expression\": { \"SourceRef\": { \"Entity\": \"Vendas\" } }";
    private const string TotalField = "{ \"Measure\": { " + FromSales + ", \"Property\": \"Total\" } }";

    [Fact]
    public async Task A_level_that_left_its_hierarchy_breaks_the_visual()
    {
        const string hierarchy = "\thierarchy H\n\n\t\tlevel Um\n\t\t\tcolumn: Ano\n\n", level = "\t\tlevel Dois\n\t\t\tcolumn: Valor\n\n";
        const string field = "{ \"HierarchyLevel\": { \"Expression\": { \"Hierarchy\": { " + FromSales + ", \"Hierarchy\": \"H\" } }, \"Level\": \"Dois\" } }";
        Table("a", extra: hierarchy + level);
        Table("b", extra: hierarchy + level);
        VisualOf("a", field);
        VisualOf("b", field);
        await Compare(ExitCodes.Ok, BrokenOption);
        Table("b", extra: hierarchy);
        await Fails(BrokenOption, "    Ainda pede um campo que não existe: Vendas[H > Dois]");
    }

    [Fact]
    public async Task A_color_by_the_rule_of_a_lost_measure_breaks_the_visual_and_an_old_format_does_not()
    {
        string Objects(string selector, string rule) => $$""" "objects": { "labels": [ { "properties": { "color": { "solid": { "color": { "expr": {{rule}} } } } }, "selector": {{selector}} } ] }, """;
        const string twice = "{ \"Measure\": { " + FromSales + ", \"Property\": \"Dobro\" } }", plain = "{ \"Literal\": { \"Value\": \"'#fff'\" } }";
        Table("a", extra: Twice);
        foreach (var side in new[] { "a", "b" }) VisualOf(side, TotalField, Objects("""{ "metadata": "Vendas.Dobro" }""", plain));
        await Compare(ExitCodes.Ok, BrokenOption);
        foreach (var side in new[] { "a", "b" }) VisualOf(side, TotalField, Objects("{}", twice));
        await Fails(BrokenOption, "    Visuais que ainda pedem este campo: Início > Cartão.");
    }

    [Fact]
    public async Task An_automatic_date_that_was_turned_off_never_passes()
    {
        const string date = "\tcolumn Dia\n\t\tdataType: dateTime\n\t\tlineageTag: c3\n\t\tsummarizeBy: none\n\t\tsourceColumn: Dia\n\n";
        const string automatic = "LocalDateTable_1";
        Table("a", extra: date);
        Table("b", extra: date);
        Write(@"a\Vendas.SemanticModel\definition\model.tmdl", $"model Model\n\nref table Vendas\nref table {automatic}\n");
        Write($@"a\Vendas.SemanticModel\definition\tables\{automatic}.tmdl", $"table {automatic}\n\tisHidden\n\tshowAsVariationsOnly\n\n\tcolumn Date\n\t\tdataType: dateTime\n\t\tsourceColumn: [Date]\n\n\tpartition {automatic} = calculated\n\t\tsource = Calendar(Date(2015,1,1), Date(2015,1,1))\n");
        Write(@"a\Vendas.SemanticModel\definition\relationships.tmdl", $"relationship r1\n\tjoinOnDateBehavior: datePartOnly\n\tfromColumn: Vendas.Dia\n\ttoColumn: {automatic}.Date\n");
        await Compare(ExitCodes.Ok, BrokenOption);

        foreach (var side in new[] { "a", "b" }) VisualOf(side, "{ \"Column\": { " + FromSales + ", \"Property\": \"Dia\" } }");
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b"), BrokenOption));
        Assert.Contains("  A data automática foi desligada em Vendas[Dia]:", _out.ToString());
    }

    [Theory]
    [InlineData("sourceColumn: Valor", "sourceColumn: Outro", "    Coluna de origem")]
    [InlineData("partition Vendas = m\n\t\tmode: import\n\t\tsource = let Fonte = 1 in Fonte", "partition Vendas = m\n\t\tmode: import\n\t\tsource = let Fonte = 2 in Fonte", "    Etapa alterada: Fonte")]
    public async Task What_the_model_says_of_its_data_may_change_numbers(string before, string after, string expected)
    {
        var file = At(@"b\Vendas.SemanticModel\definition\tables\Vendas.tmdl");
        Assert.Contains(before, File.ReadAllText(file));
        File.WriteAllText(file, File.ReadAllText(file).Replace(before, after));
        await Fails(NumbersOption, expected);
    }

    [Fact]
    public async Task A_query_that_left_while_another_still_uses_it_may_change_numbers()
    {
        void Queries(string side, string names) => Write($@"{side}\Vendas.SemanticModel\definition\expressions.tmdl", string.Concat(names.Split(' ').Select(n => $"expression {n} = \"x\" meta [IsParameterQuery=true, Type=\"Text\"]\n\tlineageTag: {n}\n\n")));
        foreach (var side in new[] { "a", "b" }) Table(side, query: "let Fonte = Pasta in Fonte");
        Queries("a", "Pasta Sobra");
        Queries("b", "Pasta");
        Assert.Contains("  Consulta removida: Sobra", await Compare(ExitCodes.Ok, NumbersOption));
        Queries("b", "Sobra");
        await Fails(NumbersOption, "    Ainda usada em: consulta Vendas.");
    }

    [Fact]
    public async Task A_function_of_the_user_is_not_read_yet_and_never_passes()
    {
        Write(@"b\Vendas.SemanticModel\definition\functions.tmdl", "function Somar = (x) => x + 1\n");
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b")));
        Assert.Equal("Depois: Não foi possível ler o modelo: o modelo tem funções DAX criadas pelo usuário (functions.tmdl), que o PbiQuality ainda não lê.", _error.ToString().Trim());
    }

    [Fact]
    public async Task A_query_or_table_that_others_ask_for_by_the_old_name_may_change_numbers()
    {
        void Queries(string side, string from, string cited) => Write($@"{side}\Vendas.SemanticModel\definition\expressions.tmdl", $"expression {from} = \"x\" meta [IsParameterQuery=true, Type=\"Text\"]\n\tlineageTag: q1\n\nexpression Usa = let Fonte = {cited} in Fonte\n\tlineageTag: q2\n\n");
        Queries("a", "Pasta", "Pasta");
        Queries("b", "Base", "Pasta");
        await Fails(NumbersOption, "    Ainda usada em: consulta Usa.");

        // The table goes, and a query that merges it stays.
        const string other = "table Extra\n\tlineageTag: t9\n\n\tcolumn X\n\t\tdataType: string\n\t\tlineageTag: x9\n\t\tsourceColumn: X\n\n\tpartition Extra = m\n\t\tmode: import\n\t\tsource = let Fonte = 1 in Fonte\n";
        Write(@"a\Vendas.SemanticModel\definition\tables\Extra.tmdl", other);
        foreach (var side in new[] { "a", "b" }) Queries(side, "Pasta", "Pasta");
        await Compare(ExitCodes.Ok, NumbersOption);
        foreach (var side in new[] { "a", "b" }) Queries(side, "Pasta", "Extra");
        await Fails(NumbersOption, "  Consulta removida: Extra");
    }

    [Fact]
    public async Task A_measure_of_the_report_that_lost_what_it_uses_may_change_numbers()
    {
        const string own = """{ "name": "Propria", "dataType": "Double", "expression": "[Dobro] + [Base]" }""", baseOne = """, { "name": "Base", "dataType": "Double", "expression": "1" }""";
        foreach (var side in new[] { "a", "b" })
        {
            Table(side, extra: Twice);
            Extension(side, own + baseOne);
        }
        await Compare(ExitCodes.Ok, NumbersOption);
        Table("b");
        await Fails(NumbersOption, "    Ainda usada em: medida Propria, do relatório.");
        Table("b", extra: Twice);
        Extension("b", own);
        await Fails(NumbersOption, "  Medida do relatório removida: Base, em Vendas");
    }

    [Fact]
    public async Task A_column_that_became_a_measure_of_the_same_name_breaks_the_visual()
    {
        const string calculated = "\tcolumn Margem = Vendas[Valor] * 2\n\t\tlineageTag: c7\n\n", measure = "\tmeasure Margem = 2\n\t\tlineageTag: m8\n\n";
        Table("a", extra: calculated);
        Table("b", extra: measure);
        foreach (var side in new[] { "a", "b" }) VisualOf(side, "{ \"Column\": { " + FromSales + ", \"Property\": \"Margem\" } }");
        await Fails(BrokenOption, "  Coluna removida: Margem, em Vendas");
    }

    [Fact]
    public async Task A_formula_of_the_model_does_not_see_the_measures_of_the_report()
    {
        const string user = "\tmeasure Quadruplo = [Dobro] * 2\n\t\tlineageTag: m5\n\n";
        Table("a", extra: Twice + user);
        Table("b", extra: user);
        Extension("b", """{ "name": "Dobro", "dataType": "Double", "expression": "2" }""");
        await Fails(NumbersOption, "    Ainda usada em: medida Quadruplo.");
    }

    [Fact]
    public async Task A_measure_kept_as_a_column_and_what_no_format_asks_for_break_nothing()
    {
        VisualOf("b", "{ \"Column\": { " + FromSales + ", \"Property\": \"Total\" } }", "\"expansionStates\": [ { \"Column\": { " + FromSales + ", \"Property\": \"Sumiu\" } } ], ");
        await Compare(ExitCodes.Ok, BrokenOption);
    }

    [Fact]
    public async Task The_same_field_with_another_calculation_may_change_numbers()
    {
        static string Aggregated(int function) => "{ \"Aggregation\": { \"Expression\": { \"Column\": { " + FromSales + ", \"Property\": \"Valor\" } }, \"Function\": " + function + " } }";
        VisualOf("a", Aggregated(0));
        VisualOf("b", Aggregated(1));
        await Fails(NumbersOption, "    Campos");
        // Another field beside it does not hide it, and a second calculation of the same field takes nothing away.
        VisualOf("b", Aggregated(1) + " }, { \"field\": " + TotalField);
        await Fails(NumbersOption, "    Campos");
        VisualOf("b", Aggregated(0) + " }, { \"field\": " + Aggregated(1));
        await Compare(ExitCodes.Ok, NumbersOption);

        static string Calculated(string dax) => $$"""{ "NativeVisualCalculation": { "Language": "dax", "Expression": "{{dax}}", "Name": "Acumulado" } }""";
        VisualOf("a", Calculated("RUNNINGSUM ( [Total] )"));
        VisualOf("b", Calculated("RUNNINGSUM ( [Total] )"));
        await Compare(ExitCodes.Ok, NumbersOption);
        VisualOf("b", Calculated("MOVINGAVERAGE ( [Total], 3 )"));
        await Fails(NumbersOption, "    Cálculo feito no próprio visual");
        Assert.DoesNotContain("MOVINGAVERAGE", _out.ToString());
    }

    [Fact]
    public async Task What_a_limit_could_not_look_at_never_passes()
    {
        Directory.Delete(At(@"b\Vendas.Report"), true);
        foreach (var option in new[] { "--falhar-se-mudar-numeros", "--falhar-se-quebrar-visuais" })
        {
            Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At(@"b\Vendas.SemanticModel"), option));
            Assert.Contains($"Não aprovado: parte do que {option} verifica não pôde ser comparada.", _error.ToString());
        }
        Assert.Contains("  Páginas e visuais: o lado Depois só tem o modelo.", _out.ToString());
        Assert.DoesNotContain("uma das versões", _out.ToString());

        // Without a limit it is only said.
        Assert.Equal(ExitCodes.Ok, await Run("comparar", At("a"), At(@"b\Vendas.SemanticModel")));
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At(@"b\Vendas.SemanticModel"), At("a"), "--falhar-se-quebrar-visuais"));
    }

    [Fact]
    public async Task Two_models_without_a_report_are_compared()
    {
        Table("b", total: "1");
        Assert.Equal(ExitCodes.Failed, await Run("comparar", At(@"a\Vendas.SemanticModel"), At(@"b\Vendas.SemanticModel"), "--falhar-se-mudar-numeros"));
        Assert.Contains("  Páginas e visuais: os dois lados só têm o modelo.", _out.ToString());
        Assert.DoesNotContain("Não aprovado", _error.ToString());
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At(@"a\Vendas.SemanticModel"), At(@"b\Vendas.SemanticModel"), "--falhar-se-quebrar-visuais"));
    }

    [Fact]
    public async Task A_part_of_the_report_that_cannot_be_read_never_passes()
    {
        Write(@"b\Vendas.Report\definition\pages\p1\visuals\v1\visual.json", "{ estragado");
        Assert.Contains("  Páginas e visuais: 1 arquivo ou parte do relatório Vendas.Report, do lado Depois, não pôde ser lido. O que está ali pode aparecer como novo, removido ou renomeado.", await Compare(ExitCodes.Ok));
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b"), "--falhar-se-quebrar-visuais"));
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b"), "--falhar-se-mudar-numeros"));

        Visual("b", "v1", "Total");
        File.Delete(At(@"b\Vendas.Report\definition\pages\p1\page.json"));
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b"), BrokenOption));
    }

    [Theory]
    [InlineData(@"visuals\v1\visual.json", """{ "name": "v1", "name": "v1", "visual": { "visualType": "card" } }""")]
    [InlineData("page.json", """{ "name": "p1", "displayName": "Início \ud83d" }""")]
    public async Task What_only_fails_when_opened_is_a_part_not_read(string file, string json)
    {
        Write($@"b\Vendas.Report\definition\pages\p1\{file}", json);
        Assert.Contains("  Páginas e visuais: 1 arquivo ou parte do relatório Vendas.Report, do lado Depois, não pôde ser lido. O que está ali pode aparecer como novo, removido ou renomeado.", await Compare(ExitCodes.Ok));
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b"), "--falhar-se-quebrar-visuais"));
    }

    [Fact]
    public async Task What_cannot_be_read_is_told_for_each_side()
    {
        Write("a.pbix", "");
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a.pbix"), At("nada")));
        Assert.Matches(@"^Antes \(.+a\.pbix\): a\.pbix: só o Power BI Desktop abre o modelo .+\r?\nDepois \(.+nada\): nada não existe\. Confira o caminho\.\s*$", _error.ToString());

        _error.GetStringBuilder().Clear();
        Write(@"b\Vendas.Report\definition.pbir", """{ "version": "4.0", "datasetReference": { "byConnection": { "connectionString": "x" } } }""");
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b")));
        Assert.StartsWith($"Depois ({At("b")}): O relatório Vendas.Report usa um modelo publicado", _error.ToString());

        _error.GetStringBuilder().Clear();
        Project("b");
        File.AppendAllText(At(@"a\Vendas.SemanticModel\definition\tables\Vendas.tmdl"), "\n\tcoisaerrada x\n");
        Assert.Equal(ExitCodes.NotRead, await Run("comparar", At("a"), At("b")));
        Assert.Matches(@"^Antes: Não foi possível ler o modelo: tables\\Vendas\.tmdl, linha \d+: esta linha não pôde ser entendida\.", _error.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Fact]
    public async Task Two_projects_that_share_nothing_are_told()
    {
        Assert.DoesNotContain("ATENÇÃO", await Compare(ExitCodes.Ok));
        Write(@"b\Vendas.SemanticModel\definition\model.tmdl", "model Model\n\nref table Outra\n");
        File.Delete(At(@"b\Vendas.SemanticModel\definition\tables\Vendas.tmdl"));
        Write(@"b\Vendas.SemanticModel\definition\tables\Outra.tmdl", "table Outra\n\n\tcolumn X\n\t\tsourceColumn: X\n\n\tpartition Outra = m\n\t\tsource = 1\n");
        var lines = await Compare(ExitCodes.Ok);
        Assert.Contains("ATENÇÃO", lines);
        Assert.Contains("  Nenhuma tabela está nos dois lados. Parecem projetos diferentes: confira os caminhos.", lines);
        Assert.Contains("O modelo do lado Depois não tem identificadores (lineageTag): o que mudou de nome aparece como removido e novo.", lines);
    }

    [Fact]
    public async Task The_text_of_a_query_and_the_value_of_a_filter_never_appear()
    {
        Table("b", query: "let Fonte = \"S3gredo\" in Fonte", extra: "\tmeasure Quem = \"ana@x.com\"\n\t\tlineageTag: m9\n\n");
        Visual("a", "v1", "Total", filter: Filter("C1iente A"));
        Visual("b", "v1", "Total", filter: Filter("C1iente B"));

        var all = string.Join('\n', await Compare(ExitCodes.Ok, "--detalhes"));
        Assert.Contains("    Etapa alterada: Fonte", all);
        Assert.Contains("    Filtro alterado: Vendas[Ano]", all);
        Assert.DoesNotContain("S3gredo", all);
        Assert.DoesNotContain("C1iente", all);
        Assert.Contains("ana@x.com", all);
        Assert.DoesNotContain("ana@x.com", string.Join('\n', await Compare(ExitCodes.Ok)));
    }

    [Fact]
    public async Task A_name_cannot_break_the_lines_of_the_console()
    {
        Write(@"b\Vendas.Report\definition\pages\p2\page.json", """{ "name": "p2", "displayName": "Uma\u001b[2J\ncoisa" }""");
        Assert.Contains("  Página nova: Uma [2J coisa", await Compare(ExitCodes.Ok));
    }

    [Fact]
    public async Task The_console_that_cannot_show_a_name_says_so()
    {
        Table("b", extra: "\tmeasure 'Meta 📈' = 1\n\t\tlineageTag: m9\n\n");
        Assert.DoesNotContain("não mostra todos", string.Join('\n', await Compare(ExitCodes.Ok)));

        using var bytes = new MemoryStream();
        await using (var console = new StreamWriter(bytes, Encoding.Latin1, leaveOpen: true))
            await new Command(console, _error, new IgnoreStore(At("dados")), new ReportListStore(At("dados")), new ReportService(), () => default, "1").RunAsync(["comparar", At("a"), At("b")]);
        Assert.Contains("Este console não mostra todos os caracteres", Encoding.Latin1.GetString(bytes.ToArray()));
    }

    [Theory]
    [InlineData("Falta o projeto de depois. Use: pbiq comparar <antes> <depois>.", "a")]
    [InlineData("Falta o projeto de depois.", "a", "")]
    [InlineData("São só dois projetos, e sobrou \"c\".", "a", "b", "c")]
    [InlineData("--html não serve para comparar, só para avaliar um projeto.", "a", "b", "--html", "x")]
    [InlineData("--falhar-abaixo-de=7 não serve para comparar", "a", "b", "--falhar-abaixo-de=7")]
    [InlineData("Opção desconhecida: --detalhe.", "a", "b", "--detalhe")]
    [InlineData("Faltam os dois projetos.", "--detalhes")]
    [InlineData("Faltam os dois projetos.")]
    [InlineData("Tire a barra do fim do caminho entre aspas", "a b\" --detalhes", "c")]
    public async Task A_wrong_option_is_explained(string expected, params string[] args)
    {
        Assert.Equal(ExitCodes.BadOption, await Run(["comparar", .. args]));
        Assert.Contains(expected, _error.ToString());
        Assert.Contains("Veja as opções com pbiq comparar --ajuda.", _error.ToString());
        Assert.Equal("", _out.ToString());
    }

    [Fact]
    public async Task The_same_project_twice_is_a_mistake()
    {
        foreach (var other in new[] { "a", @"a\Vendas.pbip", @"A\VENDAS.pbip", @"a\Vendas.SemanticModel", @"b\..\a\Vendas.Report" })
        {
            _error.GetStringBuilder().Clear();
            Assert.Equal(ExitCodes.BadOption, await Run("comparar", At("a"), At(other)));
            Assert.StartsWith("Os dois lados são o mesmo projeto: ", _error.ToString());
        }
    }

    [Fact]
    public async Task Has_its_own_help_and_is_in_the_general_one()
    {
        Assert.Equal(ExitCodes.Ok, await Run("comparar", "--ajuda"));
        Assert.StartsWith("Mostra o que mudou entre dois projetos", _out.ToString());
        _out.GetStringBuilder().Clear();
        Assert.Equal(ExitCodes.Ok, await Run("--ajuda"));
        Assert.StartsWith("Avalia a qualidade", _out.ToString());
        Assert.Contains("pbiq comparar <antes> <depois>", _out.ToString());
        Assert.Equal(ExitCodes.BadOption, await Run("a", "b"));
        Assert.Contains("use pbiq comparar.", _error.ToString());
    }

    [Theory]
    [InlineData("comparar")]
    [InlineData(@".\comparar", "--sem-ignorados")]
    [InlineData("comparar", "--sem-ignorados")]
    public async Task A_project_in_a_folder_called_comparar_is_still_evaluated(params string[] args)
    {
        Project("comparar");
        var (code, text) = await RunProgram(args);
        Assert.Equal(ExitCodes.Ok, code);
        Assert.Contains("Nota ", text);

        (code, text) = await RunProgram("comparar", "comparar", "b");
        Assert.Equal(ExitCodes.Ok, code);
        Assert.Contains("Nada mudou", text);
    }

    private async Task<(int Code, string Text)> RunProgram(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "pbiq.exe"), args)
            { WorkingDirectory = _root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        var text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, text);
    }

    [Fact]
    public async Task The_real_program_changes_no_project_and_gives_the_exit_code()
    {
        Table("b", total: "1");
        var before = Tree();
        var kept = Kept();
        var (code, text) = await RunProgram("comparar", "a", "b", "--detalhes", "--falhar-se-mudar-numeros");
        Assert.Equal(ExitCodes.Failed, code);
        Assert.Contains("Total, em Vendas", text);
        Assert.Equal(before, Tree());
        Assert.Equal(kept, Kept());

        // The key of the fingerprints of this computer, which the window uses: only the names, and only here.
        static string[] Kept() => Directory.Exists(Keys) ? Directory.GetFileSystemEntries(Keys).Order().ToArray() : ["no folder"];
    }

    private static readonly string Keys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PbiQuality", "keys");

    [Fact]
    public async Task The_changes_are_the_ones_of_the_window()
    {
        Table("b", total: "1", extra: Twice, query: "let Outra = 2 in Outra");
        Visual("b", "v1", "Dobro");
        var print = Fingerprint.Temporary();
        var (a, b) = (await ProjectReader.ForComparisonAsync(ProjectFiles.Locate(At("a")), print), await ProjectReader.ForComparisonAsync(ProjectFiles.Locate(At("b")), print));
        var items = VersionComparer.Compare(a.Content, b.Content).Differences.Select(d => new PbiQuality.App.ViewModels.DifferenceItem(d)).ToList();
        Assert.True(items.Count >= 4);

        var text = string.Join('\n', await Compare(ExitCodes.Ok, "--detalhes"));
        foreach (var group in items.GroupBy(i => i.Group)) Assert.Contains($"\n{group.Key.ToUpperInvariant()} ({group.Count()})\n", text);
        foreach (var item in items) Assert.Contains($"\n  {item.KindText}: {item.Name}", text);
    }
}
