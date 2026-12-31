using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;

namespace PbiQuality.Tests.Tom;

/// <summary>With the answers of the engine made up. The queries themselves were run on a test copy (docs/fases/fase-18.md).</summary>
public class MeasureValuesTests
{
    private static readonly DaxError CannotCalculate = new(0, "Query (1, 19) Não é possível converter o valor 'x'.", null, null);
    private readonly List<string> _asked = [];

    private static ProposedChange Dax(string after, string before = "SUM ( Vendas[Valor] )") => new ProposedChange.Dax(new DaxEdit("Vendas", "Total", null, before, after));

    private MeasureComparison Compare(ProposedChange change, string? column, params DaxAnswer[] answers)
    {
        var left = new Queue<DaxAnswer>(answers);
        return MeasureValues.Compare(DaxQueryTests.Sample(), dax => { _asked.Add(dax); return left.Dequeue(); }, change, column is null ? null : "Vendas", column);
    }

    private static DaxAnswer Rows(params object?[][] rows) => new(rows, null);
    private static DaxAnswer Failed(DaxError error) => new([], error);

    [Fact]
    public void Both_dax_go_in_the_same_query_and_come_in_the_format_of_the_measure()
    {
        var result = Compare(Dax("1"), null, Rows([10.0, "10,00", 1L, "1,00"]));

        Assert.Equal(new ComparedValue("", "10,00", "1,00", IsSame: false), result.Total);
        Assert.Null(result.NotCalculated);
        var query = Assert.Single(_asked);
        Assert.StartsWith("DEFINE\nMEASURE 'Vendas'[Total] = (\n1\n)\nMEASURE 'Vendas'[PbiQuality antes] = (\nSUM ( Vendas[Valor] )\n)\n", query);
        Assert.Contains("\"#,0.00\"", query);
    }

    [Fact]
    public void A_new_measure_has_nothing_before()
    {
        var result = Compare(DaxQueryTests.New("1", "0\"%\""), null, Rows([null, "", 1L, "1%"]));

        Assert.Equal(new ComparedValue("", null, "1%", IsSame: false), result.Total);
        Assert.Contains("\"0\"\"%\"\"\"", _asked[0]);
        Assert.DoesNotContain("antes", _asked[0]);
    }

    [Fact]
    public void The_parts_come_in_the_order_that_the_model_gives_the_column()
    {
        var result = Compare(Dax("1"), "Mês", Rows([1.0, "1,00", 1L, "1,00"]),
            Rows(["jan", "", 2.0, "2,00", 1L, "1,00", 1L], [null, "", null, "", 1L, "1,00", 2L]));

        Assert.Equal([new("jan", "2,00", "1,00", false), new("(vazio)", "(vazio)", "1,00", false)], result.Rows);
        Assert.False(result.HasMoreRows);
        Assert.Contains("SUMMARIZECOLUMNS ( 'Vendas'[Mês], 'Vendas'[Número do mês], ", _asked[1]);
        Assert.Contains("\"s\", 'Vendas'[Número do mês]", _asked[1]);
    }

    [Fact]
    public void Only_the_first_parts_are_kept()
    {
        var many = Enumerable.Range(0, MeasureValues.MaxRows + 1).Select(i => new object?[] { (long)i, "", 1.0, "1,00", 1L, "1,00", (long)i }).ToArray();
        var result = Compare(Dax("1"), "Número do mês", Rows([1.0, "1,00", 1L, "1,00"]), Rows(many));

        Assert.Equal(MeasureValues.MaxRows, result.Rows.Count);
        Assert.True(result.HasMoreRows);
    }

    [Fact]
    public void When_only_the_dax_of_the_model_fails_the_new_one_is_shown()
    {
        var result = Compare(Dax("1"), null, Failed(CannotCalculate), Rows([null, "", 1L, "1,00"]));

        Assert.Equal(new ComparedValue("", MeasureValues.Broken, "1,00", IsSame: false), result.Total);
        Assert.DoesNotContain("antes", _asked[1]);
    }

    [Fact]
    public void A_dax_of_the_model_that_is_not_a_formula_is_never_sent()
    {
        var change = new ProposedChange.Dax(new DaxEdit("Vendas", "Quebrada", null, "( [Total]", "1"));
        var result = Compare(change, null, Rows([null, "", 1L, "1"]));

        Assert.Equal(MeasureValues.Broken, result.Total!.Before);
        Assert.DoesNotContain("( [Total]", Assert.Single(_asked));
    }

    [Fact]
    public void When_the_new_dax_fails_the_person_reads_why()
    {
        var result = Compare(Dax("VALUE ( \"x\" )"), null, Failed(CannotCalculate), Failed(CannotCalculate));

        Assert.Null(result.Total);
        Assert.Equal("O Power BI não conseguiu calcular: Não é possível converter o valor 'x'.", result.NotCalculated);
    }

    [Fact]
    public void After_the_time_limit_nothing_is_asked_again()
    {
        var result = Compare(Dax("1"), null, Failed(new(0xC10C0031, "expirou", null, null)));

        Assert.Equal("A conta passou de 15 segundos e foi interrompida.", result.NotCalculated);
        Assert.Single(_asked);
    }

    [Fact]
    public void The_total_stays_when_the_parts_fail()
    {
        var result = Compare(Dax("1"), "Mês", Rows([1.0, "1,00", 1L, "1,00"]), Failed(new(0xC10C0031, "expirou", null, null)));

        Assert.NotNull(result.Total);
        Assert.Empty(result.Rows);
        Assert.NotNull(result.NotCalculated);
    }

    [Theory]
    [InlineData("outro DAX", null, "mudou no Power BI")]
    [InlineData("SUM ( Vendas[Valor] )", "Sumiu", "não existe mais")]
    public void What_is_not_as_it_was_is_not_calculated(string before, string? column, string expected)
    {
        Assert.Contains(expected, Compare(Dax("1", before), column).NotCalculated);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task A_text_has_no_numbers()
    {
        var text = new ProposedChange.Text(new ModelChange("Vendas", "Total", "", "Soma", ModelProperty.Description));
        await Assert.ThrowsAsync<ArgumentException>(() => new MeasureValues("localhost:1", "banco").CompareAsync(text, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task Without_power_bi_the_result_says_so() => Assert.Contains("Power BI Desktop",
        (await new MeasureValues("localhost:1", "banco").CompareAsync(Dax("1"), null, null, CancellationToken.None)).NotCalculated);

    public static TheoryData<object?, object?, bool> Pairs => new()
    {
        { null, null, true }, { null, 0L, false }, { 0.0, null, false },
        { 1L, 1.0, true }, { 1.5m, 1.5, true }, { 1.50m, 1.5m, true }, { 2L, 1.5m, false },
        { 0.1 + 0.2, 0.3, true }, { 1000000.001, 1000000.002, false }, { double.NaN, double.NaN, true }, { double.PositiveInfinity, 1.0, false },
        { "a", "a", true }, { "a", "A", false }, { "1", 1L, false }, { true, true, true }, { true, 1L, false },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Values_are_compared_before_the_format(object? before, object? after, bool expected) => Assert.Equal(expected, MeasureValues.IsSame(before, after));

    public static TheoryData<object?, string?, string> Shown => new()
    {
        { null, "", "(vazio)" }, { "muito", "", "muito" }, { "", "", "(texto vazio)" }, { true, "-1,00", "Verdadeiro" }, { 1234.5, "1.234,50", "1.234,50" },
        { 1234.5, "", "1.234,5" }, { 1234567L, null, "1.234.567" }, { new DateTime(2026, 3, 1), "", "01/03/2026" }, { double.PositiveInfinity, "x", "infinito" },
    };

    [Theory]
    [MemberData(nameof(Shown))]
    public void A_value_is_shown_in_portuguese(object? value, string? formatted, string expected) => Assert.Equal(expected, MeasureValues.Show(value, formatted));
}
