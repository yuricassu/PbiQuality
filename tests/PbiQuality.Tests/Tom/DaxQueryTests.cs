using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

/// <summary>The codes and the places are the ones that Power BI Desktop gave for a test copy. The engine itself is not here.</summary>
public class DaxQueryTests
{
    private const uint Syntax = 0xC10E0002, Circular = 0xC13A0002, NoTable = 0xC13A0003, NoColumn = 0xC13A0004, NoRowColumn = 0xC13A0005,
        NoValue = 0xC13A002C, NoName = 0xC13A002D, EndOfInput = 0xC10E0001, InvalidToken = 0xC10E002F, ManyValues = 0xC13A000D, WrongOperator = 0xC10A0186, TimedOut = 0xC10C0031;

    internal static Model Sample()
    {
        var database = new Database { CompatibilityLevel = 1606, Model = new Model() };
        var vendas = new Table { Name = "Vendas" };
        vendas.Columns.Add(new DataColumn { Name = "Valor", DataType = DataType.Double, SourceColumn = "v" });
        vendas.Columns.Add(new DataColumn { Name = "Data", DataType = DataType.DateTime, SourceColumn = "d", FormatString = "dd/MM/yyyy" });
        vendas.Columns.Add(new DataColumn { Name = "Mês", DataType = DataType.String, SourceColumn = "m", FormatString = "0" });
        vendas.Columns.Add(new DataColumn { Name = "Número do mês", DataType = DataType.Int64, SourceColumn = "n" });
        vendas.Columns["Mês"].SortByColumn = vendas.Columns["Número do mês"];
        vendas.Measures.Add(new Measure { Name = "Total", Expression = "SUM ( Vendas[Valor] )", FormatString = "#,0.00" });
        vendas.Measures.Add(new Measure { Name = "Dobro", Expression = "[total] * 2" });
        vendas.Measures.Add(new Measure { Name = "Quádruplo", Expression = "Vendas[Dobro] * 2" });
        vendas.Measures.Add(new Measure { Name = "Outra", Expression = "1" });
        vendas.Measures.Add(new Measure { Name = "Quebrada", Expression = "( [Total]" });
        database.Model.Tables.Add(vendas);
        return database.Model;
    }

    private static DaxProblem Problem(string dax, uint code, int? line, int? column) =>
        DaxChecker.ProblemOf(() => new ModelNames(Sample()), dax, new(code, "o valor 'segredo'", line, column));

    [Fact]
    public void The_dax_goes_between_parentheses_with_the_last_one_in_its_own_line() => Assert.Equal(
        "DEFINE\nMEASURE 'D''Or'[a]]b] = (\n1 // fim\n)\nEVALUATE ROW ( \"v\", 1 )", DaxChecker.QueryFor("D'Or", "a]b", "1 // fim"));

    [Fact]
    public void Nothing_asks_for_the_value_in_a_check() // it would go to the source of a DirectQuery table
        => Assert.DoesNotContain("[x]", DaxChecker.QueryFor("t", "x", "1").Split("EVALUATE")[1]);

    [Fact]
    public void The_command_carries_the_dax_as_it_is() => Assert.Equal(
        "<Statement xmlns=\"urn:schemas-microsoft-com:xml-analysis\">1 &lt; 2 &amp;&amp; &quot;&lt;/Statement&gt;&quot;&#xD;\n</Statement>",
        DaxQuery.Statement("1 < 2 && \"</Statement>\"\r\n"));

    [Theory]
    [InlineData(3, 7, 1, 7)]
    [InlineData(4, 2, 2, 2)]
    [InlineData(2, 25, null, null)] // around the DAX
    [InlineData(5, 1, null, null)]
    [InlineData(null, null, null, null)]
    public void A_place_is_counted_in_the_dax(int? line, int? column, int? expectedLine, int? expectedColumn) =>
        Assert.Equal(new DaxProblem(DaxProblemKind.Syntax, expectedLine, expectedColumn), Problem("1 +\r\n\t2 2", Syntax, line, column));

    [Theory]
    [InlineData("1 1", Syntax, 3, DaxProblemKind.Syntax)]
    [InlineData("1 # 2", InvalidToken, 3, DaxProblemKind.Syntax)]
    [InlineData("1 +", EndOfInput, 3, DaxProblemKind.Syntax)]
    [InlineData("SUM ( Nada[x] )", NoTable, 7, DaxProblemKind.UnknownName)]
    [InlineData("SUM ( Vendas[x] )", NoColumn, 7, DaxProblemKind.UnknownName)]
    [InlineData("SUM ( Vendas[Valor] )", NoColumn, 7, DaxProblemKind.Other)] // there is one, and it cannot be used there
    [InlineData("SUMX ( Vendas, [x] )", NoRowColumn, 16, DaxProblemKind.UnknownName)]
    [InlineData("[x]", NoValue, 1, DaxProblemKind.UnknownName)]
    [InlineData("[valor]", NoValue, 1, DaxProblemKind.Other)] // without a SUM
    [InlineData("FOO ( 1 )", NoName, 1, DaxProblemKind.UnknownName)]
    [InlineData("Vendas[Valor]", ManyValues, 1, DaxProblemKind.Other)]
    [InlineData("1, 2", WrongOperator, 1, DaxProblemKind.Other)]
    public void The_code_says_the_kind(string dax, uint code, int column, DaxProblemKind expected) =>
        Assert.Equal(new DaxProblem(expected, 1, column), Problem(dax, code, 3, column));

    [Fact]
    public void A_circular_one_has_no_place() => Assert.Equal(new DaxProblem(DaxProblemKind.Circular), Problem("[Dobro]", Circular, null, null));

    [Theory]
    [InlineData(TimedOut)]
    [InlineData(0u)]
    [InlineData(0x80004005)]
    public void What_is_not_about_the_dax_does_not_refuse_it(uint code) => Assert.Equal(new DaxProblem(DaxProblemKind.NotChecked), Problem("1", code, 3, 1));

    [Theory]
    [InlineData("SUM ( Vendas[Valor] )", null)]
    [InlineData("[Outra]", null)]
    [InlineData("[TOTAL] + 1", "")]
    [InlineData("[Dobro]", "Dobro")]
    [InlineData("[Outra] + [Quádruplo]", "Dobro,Quádruplo")]
    [InlineData("\"[Dobro]\" // [Dobro]", null)]
    [InlineData("SUM ( Vendas[Valor] ) + Vendas[Total]", "")]
    [InlineData("[Total ]", null)] // another name for Power BI, and not this one written in another way
    [InlineData("[Outra] + [Dobro ]", null)]
    [InlineData("[Quebrada]", "")] // it does come back, but would break the query
    public void What_comes_back_to_the_measure_is_found(string dax, string? expected)
    {
        var chain = new ModelNames(Sample()).Between(dax, "Total");
        Assert.Equal(expected, chain is null ? null : string.Join(',', chain.Select(m => m.Name).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void A_column_with_the_name_of_the_measure_is_not_the_measure() // it would go to the source for nothing
    {
        var names = new ModelNames(Sample());
        Assert.Null(names.Between("SUM ( Vendas[Valor] )", "Valor"));
        Assert.NotNull(names.Between("SUM ( Outra[Valor] )", "Valor"));
    }

    [Fact]
    public void The_measures_in_between_go_in_the_query_after_the_dax()
    {
        var names = new ModelNames(Sample());
        var query = DaxChecker.CircularQueryFor("Vendas", "Total", "[Dobro]", names.Between("[Dobro]", "Total")!);
        Assert.StartsWith("DEFINE\nMEASURE 'Vendas'[Total] = (\n[Dobro]\n)\nMEASURE 'Vendas'[Dobro] = (\n[total] * 2\n)\nEVALUATE FILTER", query);
    }

    [Theory]
    [InlineData("1 EVALUATE Vendas")]
    [InlineData("DEFINE MEASURE Vendas[x] = 1")]
    [InlineData("SUM ( Vendas[Valor]")]
    [InlineData("1 ) EVALUATE ( Vendas")]
    public async Task What_is_not_one_formula_never_reaches_power_bi(string dax) // there is none at this address: it would be NotChecked
        => Assert.Equal(new DaxProblem(DaxProblemKind.Syntax), await new DaxChecker("localhost:1", "banco").CheckAsync(New(dax), CancellationToken.None));

    [Fact]
    public async Task Without_power_bi_nothing_is_known() =>
        Assert.Equal(new DaxProblem(DaxProblemKind.NotChecked), await new DaxChecker("localhost:1", "banco").CheckAsync(New("1"), CancellationToken.None));

    [Fact]
    public async Task A_cancellation_comes_out() => await Assert.ThrowsAnyAsync<OperationCanceledException>(
        () => new DaxChecker("localhost:1", "banco").CheckAsync(New("1"), new CancellationToken(canceled: true)));

    [Theory]
    [InlineData("servidor:1")]
    [InlineData("localhost")]
    [InlineData("localhost:")]
    [InlineData("localhost:1;Data Source=servidor")]
    [InlineData("localhost:1.servidor")]
    [InlineData("localhost:99999")]
    public void Only_this_computer(string address)
    {
        Assert.Throws<ArgumentException>(() => new DaxChecker(address, "banco"));
        Assert.Throws<ArgumentException>(() => new MeasureValues(address, "banco"));
    }

    [Fact]
    public async Task One_calculation_at_a_time_and_no_check_waits_for_it()
    {
        await DaxQuery.Calculating.WaitAsync(CancellationToken.None);
        Task<MeasureComparison> numbers;
        try
        {
            numbers = new MeasureValues("localhost:1", "banco").CompareAsync(New("1"), null, null, CancellationToken.None);
            Assert.NotNull(await new DaxChecker("localhost:1", "banco").CheckAsync(New("1"), CancellationToken.None));
            Assert.False(numbers.IsCompleted);
        }
        finally { DaxQuery.Calculating.Release(); }
        Assert.NotNull((await numbers).NotCalculated);
    }

    internal static ProposedChange New(string dax, string format = "") => new ProposedChange.Measure(new NewMeasure("Vendas", "Nova", dax, "marca") { FormatString = format });
}
