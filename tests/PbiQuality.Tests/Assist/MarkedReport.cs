using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Scoring;
using PbiQuality.Analysis.Usage;
using PbiQuality.Assist;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;
using PbiQuality.ReportLayout;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Assist;

/// <summary>A model where every rule finds something, with a mark in each thing that never goes to Claude.</summary>
internal static class MarkedReport
{
    /// <summary>What is in each one: its name says it.</summary>
    public static class Marks
    {
        public const string Password = "QzSenhaQz", DescriptionPassword = "QzSenhaNaDescricaoQz", QueryText = "QzConsultaQz", QueryName = "QzNomeDeConsultaQz", Step = "QzEtapaQz",
            QueryGroup = "QzGrupoQz", Server = "QzServidorQz", Security = "QzFiltroDeSegurancaQz", Role = "QzFuncaoQz", TypedTable = "QzDadoDigitadoQz", TypedVariable = "QzVariavelQz",
            Parameter = "QzParametroDeCampoQz", VisualFilter = "QzFiltroDeVisualQz", VisualTitle = "QzTituloQz", Bookmark = "QzIndicadorQz", ReportDax = "QzDaxDoRelatorioQz",
            ModelPath = "QzPastaDoModeloQz", ReportPath = "QzPastaDoRelatorioQz", FailedPath = "QzPastaComFalhaQz", Failure = "QzMotivoDaFalhaQz", Engine = "QzMensagemDoMotorQz",
            Ignored = "QzMotivoIgnoradoQz", Exception = "QzExcecaoQz", Database = "QzBancoQz", Tag = "QzEtiquetaQz", Rows = "1.234.567";

        public static IReadOnlyList<string> All { get; } = typeof(Marks).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
    }

    /// <summary>What may go, to know that the answers did bring something.</summary>
    public const string TextInDax = "cliente inventado", TextInDescription = "Soma do valor de cada venda";

    private static ColumnSnapshot Col(string table, string name, string type = "Double", bool hidden = false, string? description = "Uma coluna") =>
        new() { Table = table, Name = name, DataType = type, IsHidden = hidden, Description = description, LineageTag = Marks.Tag + name };

    private static MeasureSnapshot Measure(string name, string dax) =>
        new() { Table = "Medidas", Name = name, Expression = dax, FormatString = "#,0", Description = "Uma medida", DataType = "Double", LineageTag = Marks.Tag + name };

    public static ModelSnapshot Model { get; } = new()
    {
        DatabaseName = Marks.Database, DatabaseId = Marks.Database, AutoDateTimeEnabled = true,
        Tables =
        [
            new()
            {
                Name = "Vendas", Description = $"senha={Marks.DescriptionPassword}", LineageTag = Marks.Tag, SourcePrint = Marks.Server, RefreshPrint = Marks.Server,
                Columns =
                [
                    Col("Vendas", "Valor"), Col("Vendas", "Id Produto", "Int64"), Col("Vendas", "Ano", "Int64"), Col("Vendas", "Qtd"), Col("Vendas", "Preco", description: $"Vem do banco, senha={Marks.DescriptionPassword}"), Col("Vendas", "Sobra", description: null),
                    Col("Vendas", "Data Venda", "DateTime"), Col("Vendas", "Nome Produto", "String"),
                    Col("Vendas", "Custo") with { Kind = ColumnKind.Calculated, Expression = "Vendas[Qtd] * Vendas[Preco]" },
                ],
            },
            new() { Name = "Produto", Columns = [Col("Produto", "Id", "Int64"), Col("Produto", "Nome", "String")] },
            new() { Name = " Solta ", Description = "Uma tabela", Columns = [Col(" Solta ", "Meta")] },
            new()
            {
                Name = "Opcoes", Kind = TableKind.Calculated, Description = $"Token: {Marks.DescriptionPassword}", Columns = [Col("Opcoes", "Opcao", "String") with { Kind = ColumnKind.CalculatedTableColumn }],
                Expression = $"VAR {Marks.TypedVariable} = IFERROR ( 1, 2 ) RETURN DATATABLE ( \"Opcao\", STRING, {{ {{ \"{Marks.TypedTable}\" }} }} )",
            },
            new()
            {
                Name = "Escolha", Kind = TableKind.FieldParameter, Expression = $"{{ ( \"{Marks.Parameter}\", NAMEOF ( Medidas[Total] ), 0 ) }}",
                Columns = [Col("Escolha", "Campo", "String") with { Kind = ColumnKind.CalculatedTableColumn }],
            },
            new()
            {
                Name = "Tempo", Kind = TableKind.CalculationGroup, Columns = [Col("Tempo", "Nome do calculo", "String")],
                CalculationItems = [new() { Table = "Tempo", Name = "Atual", Expression = "SELECTEDMEASURE ()", FormatStringExpression = "\"0\"" }],
            },
            new()
            {
                Name = "Medidas",
                Measures =
                [
                    Measure("Total", $"SUM ( Vendas[Valor] ) -- {TextInDax}") with { Description = TextInDescription, DisplayFolder = "Base" },
                    Measure("Quebrada", "SUM ( Vendas[Sumiu] )") with { ErrorMessage = $"Não é possível converter o valor '{Marks.Engine}'" },
                    Measure("Com erro", "IFERROR ( [Total], 0 )"), Measure("Variavel", "VAR sobra = 1 RETURN 2"), Measure("Ambigua", "SUM ( [Valor] )"),
                    Measure("Filtra tudo", "CALCULATE ( [Total], FILTER ( Vendas, Vendas[Qtd] > 1 ) )"), Measure("Divide", "[Total] / [Soma Custo]"),
                    Measure("Itera", "SUMX ( Vendas, Vendas[Valor] )"), Measure("Sem filtro", "CALCULATE ( [Total] )"), Measure("Copia", "SUM ( Vendas[Valor] )") with { Description = $"https://ana:{Marks.DescriptionPassword}@exemplo.com" },
                    Measure("Acumulado", "TOTALYTD ( [Total], Vendas[Data Venda] )"), Measure("Soma Custo", "SUM ( Vendas[Custo] )"),
                    Measure("Sem nada", "1") with { FormatString = null, Description = null }, Measure("Do relatorio", "2"),
                    .. Enumerable.Range(1, 10).Select(i => Measure($"Outra {i}", $"{i}")),
                ],
            },
        ],
        Relationships =
        [
            M.Rel("Vendas", "Id Produto", "Produto", "Id", filter: "BothDirections"),
            M.Rel("Vendas", "Nome Produto", "Produto", "Nome", active: false, toCard: "Many"),
        ],
        Roles = [new() { Name = Marks.Role, TablePermissions = [new("Produto", $"[Nome] = \"{Marks.Security}\"")] }],
        Queries = QuerySetReader.Read(
        [
            new("Vendas", $"let #\"{Marks.Step}\" = Odbc.DataSource(\"dsn={Marks.Server};pwd={Marks.Password}\"), Fim = \"{Marks.QueryText}\" in Fim")
                { IsLoaded = true, Description = $"senha={Marks.DescriptionPassword}", Group = Marks.QueryGroup },
            new("Produto", $"let #\"{Marks.Step}\" = Web.Contents(\"https://a/\" & x[id]) in #\"{Marks.Step}\"") { IsLoaded = true },
            new(" Solta ", $"let #\"{Marks.Step}\" = File.Contents(\"C:\\{Marks.QueryText}\\a.csv\") in #\"{Marks.Step}\"") { IsLoaded = true },
            new($"{Marks.QueryName} pasta", $"\"C:\\{Marks.QueryText}\" meta [IsParameterQuery=true]"),
            new($"{Marks.QueryName} le", $"File.Contents(#\"{Marks.QueryName} pasta\")"),
            new($"{Marks.QueryName} senha", $"\"{Marks.Password}\" meta [IsParameterQuery=true]"),
        ]),
    };

    private static ReportUsage Report(string folder) => new($@"C:\{Marks.ReportPath}\{folder}{Marks.ReportPath}\Diretoria.pbix", ReportFormat.PbixLegacy, DateTime.UnixEpoch,
    [
        Use(new("Medidas", "Total", FieldKind.Measure), UsageSource.Visual), Use(new("Medidas", "Total", FieldKind.Measure), UsageSource.VisualFilter),
        Use(new("Produto", "Nome", FieldKind.Column), UsageSource.PageFilter, visual: null), Use(new("Vendas", "Ano", FieldKind.Column), UsageSource.ReportFilter, null, null),
        Use(new("Vendas", "Qtd", FieldKind.Column), UsageSource.Bookmark, null, Marks.Bookmark), Use(new("Escolha", "Campo", FieldKind.Column), UsageSource.Visual, "Escolhas"),
        Use(new("Medidas", "Renomeada", FieldKind.Measure), UsageSource.Visual), Use(new("Vendas", "Renomeada", FieldKind.Column), UsageSource.Bookmark, null, Marks.Bookmark),
        Use(new("Medidas", "So deste", FieldKind.Measure), UsageSource.Visual, "Do relatório"),
    ])
    {
        PageCount = 3, VisualCount = 20,
        Pages = [new("Resumo", false, false, [.. Enumerable.Repeat("Cartão", 16)]), new("Escolhas", true, false, ["Tabela"])],
        Measures = [new("Medidas", "So deste", $"[Do relatorio] & \"{Marks.ReportDax}\"")],
        Snapshot = new() { Format = ReportFormat.PbixLegacy, Filters = [new("seleção", [], Marks.VisualFilter)], Look = Marks.VisualFilter },
    };

    private static FieldUse Use(FieldRef field, UsageSource source, string? page = "Resumo", string? visual = Marks.VisualTitle + " (Cartão)") => new(field, new(source, page, visual));

    /// <summary>Two reports with the same name, which the window tells apart by the folder.</summary>
    /// <param name="withFailure">And one that could not be read: some rules do not run.</param>
    /// Password and QueryText never get to what the window has (QueryFacts has no place for them), nor does Ignored (the findings come without the reasons): the types
    /// keep them out, and the marks only see that it stays so.
    public static ReportFacts Facts(bool withFailure)
    {
        var usage = UsageAnalyzer.Analyze(Model, [Report("a"), Report("b")],
            withFailure ? [new($@"C:\{Marks.FailedPath}\Fechado.pbix", $"Sem acesso a {Marks.Failure}")] : []);
        var context = new RuleContext(Model, usage).WithStorage(new StorageSnapshot([new("Vendas", 1_234_567, 1000)], []));
        var run = RuleEngine.Run(context);
        Assert.Empty(run.Failures);
        // One of the variables is accepted by the user, with a reason.
        var ignored = IgnoreFilter.Create(run.Findings.Where(f => f.Target?.Name == "Itera"), context, Marks.Ignored, DateTime.UnixEpoch);
        Assert.NotEmpty(ignored);
        var kept = IgnoreFilter.Apply(run, context, ignored);
        return new($@"C:\{Marks.ModelPath}\Vendas.pbix", 1, Model, usage, kept.Findings, ScoreCalculator.Calculate(kept, Model, usage));
    }

    /// <summary>Every rule, for the other tests: also the one that was ignored.</summary>
    public static IReadOnlyList<Finding> AllFindings(UsageAnalysis usage) => RuleEngine.Run(
        new RuleContext(Model, usage).WithStorage(new StorageSnapshot([new("Vendas", 1_234_567, 1000)], []))).Findings;
}
