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
    private static readonly DaxError Slow = new(DaxError.TimedOut, "expirou", null, null);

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
        Assert.DoesNotContain("[@b] = [@a]", _asked[1]); // an error of types when one is a text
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
    public void The_part_that_changes_is_never_the_one_left_out()
    {
        var many = Enumerable.Range(0, MeasureValues.MaxRows + 1).Select(i => new object?[] { (long)i, "", 1L, "1,00", i == MeasureValues.MaxRows ? 2L : 1L, "x", (long)i }).ToArray();
        var rows = Compare(Dax("1"), "Número do mês", Rows([1.0, "1,00", 1L, "1,00"]), Rows(many)).Rows;

        Assert.Equal(MeasureValues.MaxRows, rows.Count);
        Assert.Equal(("50", false), (rows[^1].Label, rows[^1].IsSame));
        Assert.Equal(["0", "1"], rows.Take(2).Select(r => r.Label));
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
    public void A_dax_of_the_model_that_only_cannot_be_sent_is_not_said_to_fail() // Power BI takes a "\r" alone in a comment
    {
        const string now = "1 // a\r b";
        var model = DaxQueryTests.Sample();
        model.Tables["Vendas"].Measures["Total"].Expression = now;
        var result = MeasureValues.Compare(model, dax => { _asked.Add(dax); return Rows([null, "", 1L, "1"]); }, Dax("1", now), null, null);

        Assert.Equal((MeasureValues.NotKnown, false), (result.Total!.Before, result.Total.IsCompared));
        Assert.DoesNotContain("// a", Assert.Single(_asked));
    }

    [Fact]
    public void When_the_new_dax_fails_the_person_reads_why()
    {
        var result = Compare(Dax("VALUE ( \"x\" )"), null, Failed(CannotCalculate), Failed(CannotCalculate));

        Assert.Null(result.Total);
        Assert.Equal("O Power BI não conseguiu calcular: Não é possível converter o valor 'x'.", result.NotCalculated);
    }

    [Fact]
    public void A_message_loses_what_is_of_the_engine_and_is_not_cut_inside_a_character()
    {
        var error = new DaxError(0, "MdxScript(Model) (1, 5) Erro na medida ''vendas''[a]: " + new string('x', 270) + string.Concat(Enumerable.Repeat("😀", 20)), null, null);
        var said = Compare(DaxQueryTests.New("1"), null, Failed(error)).NotCalculated!;

        Assert.StartsWith("O Power BI não conseguiu calcular: Erro na medida 'vendas'[a]: x", said);
        Assert.EndsWith("😀…", said);
        Assert.DoesNotContain('\uFFFD', System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(said)));
    }

    [Fact]
    public void When_only_the_dax_of_the_model_is_slow_the_new_one_is_shown()
    {
        var result = Compare(Dax("1"), null, Failed(Slow), Rows([null, "", 1L, "1,00"]));

        Assert.Equal(new ComparedValue("", MeasureValues.TooSlow, "1,00", IsSame: false) { IsCompared = false }, result.Total);
        Assert.DoesNotContain("antes", _asked[1]);
    }

    [Fact]
    public void When_the_new_one_is_slow_too_nothing_more_is_asked()
    {
        Assert.Equal("O DAX novo passou de 15 segundos e foi interrompido.", Compare(Dax("1"), "Mês", Failed(Slow), Failed(Slow)).NotCalculated);
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public void A_new_measure_that_is_slow_is_asked_for_once()
    {
        Assert.NotNull(Compare(DaxQueryTests.New("1"), null, Failed(Slow)).NotCalculated);
        Assert.Single(_asked);
    }

    [Fact]
    public void The_total_stays_when_the_parts_fail()
    {
        var result = Compare(Dax("1"), "Mês", Rows([1.0, "1,00", 1L, "1,00"]), Failed(Slow), Failed(Slow));

        Assert.Equal("1,00", result.Total!.Before);
        Assert.Empty(result.Rows);
        Assert.NotNull(result.NotCalculated);
    }

    [Fact]
    public void When_some_part_of_the_dax_of_the_model_fails_it_is_not_said_that_all_do()
    {
        var result = Compare(Dax("1"), "Mês", Rows([1.0, "1,00", 1L, "1,00"]), Failed(CannotCalculate), Rows(["jan", "", null, "", 1L, "1,00", 1L]));

        Assert.Equal(("1,00", true), (result.Total!.Before, result.Total.IsCompared));
        Assert.Equal(new ComparedValue("jan", MeasureValues.NotKnown, "1,00", IsSame: false) { IsCompared = false }, Assert.Single(result.Rows));
    }

    [Fact]
    public void An_answer_of_another_shape_is_not_a_value() =>
        Assert.Contains("não devolveu", Compare(Dax("1"), null, Rows()).NotCalculated);

    [Fact]
    public void A_dynamic_format_is_left_out() // it only works inside a visual
    {
        var model = DaxQueryTests.Sample();
        model.Tables["Vendas"].Measures["Total"].FormatStringDefinition = new() { Expression = "SELECTEDVALUE ( Vendas[Mês] )" };
        var result = MeasureValues.Compare(model, dax => { _asked.Add(dax); return Rows([10.0, "", 1L, ""]); }, Dax("1"), null, null);

        Assert.Equal(new ComparedValue("", "10", "1", IsSame: false), result.Total);
        Assert.DoesNotContain("FORMAT", Assert.Single(_asked));
    }

    [Fact]
    public void Without_its_table_nothing_is_calculated() => Assert.Contains("não existe mais", MeasureValues.Compare(DaxQueryTests.Sample(),
        _ => throw new InvalidOperationException(), new ProposedChange.Measure(new NewMeasure("Sumiu", "Nova", "1", "marca")), null, null).NotCalculated);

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
        { 0L, 5.55e-17, true }, { 0.0, 0.0001, false },
        { "a", "a", true }, { "a", "A", false }, { "1", 1L, false }, { true, true, true }, { true, 1L, false },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Values_are_compared_before_the_format(object? before, object? after, bool expected) => Assert.Equal(expected, MeasureValues.IsSame(before, after));

    public static TheoryData<object?, string?, string> Shown => new()
    {
        { null, "", "(vazio)" }, { "muito", "", "muito" }, { "", "", "(texto vazio)" }, { true, "-1,00", "Verdadeiro" }, { 1234.5, "1.234,50", "1.234,50" },
        { 1234.5, "", "1.234,5" }, { 1234567L, null, "1.234.567" }, { new DateTime(2026, 3, 1), "", "01/03/2026" }, { double.PositiveInfinity, "x", "infinito" },
        { -1e-12, "", "-1E-12" }, { 0.0, "", "0" },
    };

    [Theory]
    [MemberData(nameof(Shown))]
    public void A_value_is_shown_in_portuguese(object? value, string? formatted, string expected) => Assert.Equal(expected, MeasureValues.Show(value, formatted));
}
