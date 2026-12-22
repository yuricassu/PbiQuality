using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Suggestions;
using PbiQuality.Core.Model;
using PbiQuality.Dax;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Analysis;

public class SuggestionTests
{
    private const string Reais = "\"R$\"\\ #,0.00;-\"R$\"\\ #,0.00;\"R$\"\\ #,0.00";

    // ---- Closed list ----

    [Fact]
    public void Each_choice_writes_exactly_this_format_string()
    {
        Assert.Equal(
        [
            ("Número inteiro", "#,0"),
            ("Número com 2 casas", "#,0.00"),
            ("Número com 1 casa", "#,0.0"),
            ("Inteiro sem separador (ano, código)", "0"),
            ("Moeda (R$)", Reais),
            ("Moeda (R$), sem centavos", "\"R$\"\\ #,0;-\"R$\"\\ #,0;\"R$\"\\ #,0"),
            ("Moeda (R$), negativo entre parênteses", "\"R$\"\\ #,0.00;(\"R$\"\\ #,0.00);\"R$\"\\ #,0.00"),
            ("Moeda (US$)", "\"US$\"\\ #,0.00;-\"US$\"\\ #,0.00;\"US$\"\\ #,0.00"),
            ("Moeda (€)", "\"€\"\\ #,0.00;-\"€\"\\ #,0.00;\"€\"\\ #,0.00"),
            ("Porcentagem com 2 casas", "0.00%;-0.00%;0.00%"),
            ("Porcentagem com 1 casa", "0.0%;-0.0%;0.0%"),
            ("Porcentagem sem casas", "0%;-0%;0%"),
            ("Variação com sinal", "+0.0%;-0.0%;0.0%"),
            ("Data", "Short Date"),
            ("Data e hora", "General Date"),
            ("Data, hora e minuto", "dd/MM/yyyy HH:mm"),
            ("Mês e ano", "MMM/yyyy"),
        ], MeasureFormats.All.Select(f => (f.Name, f.FormatString)));
    }

    [Fact]
    public void Percentages_warn_about_the_factor_of_100() =>
        Assert.All(MeasureFormats.All, f => Assert.Equal(f.FormatString.Contains('%'), f.Warning is not null));

    [Fact]
    public void Date_measures_get_date_formats_and_the_others_do_not()
    {
        Assert.All(MeasureFormats.For(M.Measure("d", "1", type: "DateTime")), f => Assert.True(f.IsDate));
        Assert.All(MeasureFormats.For(M.Measure("n", "1")), f => Assert.False(f.IsDate));
        Assert.NotEmpty(MeasureFormats.For(M.Measure("v", "1", type: "Variant")));
    }

    // ---- Suggestion ----

    private static FormatSuggestion? Suggest(MeasureSnapshot measure, params MeasureSnapshot[] others)
    {
        var model = M.Model([measure, .. others], extraVendas:
        [
            M.Col("vendas", "preco") with { FormatString = Reais },
            M.Col("vendas", "pecas", "Int64") with { FormatString = "#,0" },
            M.Col("vendas", "padrao", "Int64") with { FormatString = "0" },
            M.Col("vendas", "arredondada") with { FormatString = "#,0" },
            M.Col("vendas", "receita") with { FormatString = "0" },
            M.Col("vendas", "quase") with { FormatString = "\\$#,0.00" },
            M.Col("vendas", "estranha") with { FormatString = "0.000 kg" },
            M.Col("vendas", "entrega", "DateTime") with { FormatString = "Short Date" },
        ]);
        return FormatSuggester.Suggest(measure, new RuleContext(model));
    }

    private static MeasureSnapshot Pending(string dax, string? type = "Double") => M.Measure("nova", dax, format: null, type: type);

    [Theory]
    [InlineData("SUM ( vendas[preco] )", Reais, "Mesmo formato da coluna vendas[preco].")]
    [InlineData("sum('vendas'[preco]) // total", Reais, "Mesmo formato da coluna vendas[preco].")]
    [InlineData("CALCULATE ( SUM ( vendas[preco] ), REMOVEFILTERS () )", Reais, "Mesmo formato da coluna vendas[preco].")]
    [InlineData("AVERAGE ( vendas[preco] )", Reais, "Mesmo formato da coluna vendas[preco].")]
    [InlineData("AVERAGE ( vendas[pecas] )", "#,0.00", "Média de vendas[pecas], que é um número inteiro.")]
    [InlineData("AVERAGE ( vendas[padrao] )", "#,0.00", "Média de vendas[padrao], que é um número inteiro.")]
    [InlineData("SUM ( vendas[padrao] )", "#,0", "Soma de vendas[padrao], que é um número inteiro.")]
    [InlineData("MAX ( vendas[padrao] )", "0", "Mesmo formato da coluna vendas[padrao].")] // may be a year
    [InlineData("SUM ( vendas[arredondada] )", "#,0", "Mesmo formato da coluna vendas[arredondada].")]
    [InlineData("CALCULATE ( CALCULATE ( [receita], vendas[qtd] > 1 ), ALL ( produto ) )", Reais, "Mesmo formato de [receita].")]
    [InlineData("MAX ( vendas[pecas] )", "#,0", "Mesmo formato da coluna vendas[pecas].")]
    [InlineData("COUNTROWS ( vendas )", "#,0", "A medida é uma contagem.")]
    [InlineData("CALCULATE ( DISTINCTCOUNT ( vendas[id produto] ), vendas[qtd] > 1 )", "#,0", "A medida é uma contagem.")]
    [InlineData("[receita]", Reais, "Mesmo formato de [receita].")]
    [InlineData("medidas[receita]", Reais, "Mesmo formato de [receita].")]
    [InlineData("CALCULATE ( [receita], vendas[qtd] > 1 )", Reais, "Mesmo formato de [receita].")]
    public void Strong_evidence_gives_a_format_and_its_reason(string dax, string format, string reason)
    {
        var s = Suggest(Pending(dax), M.Measure("receita", "1", format: Reais));
        Assert.Equal((format, reason), (s?.Format.FormatString, s?.Reason));
    }

    [Theory]
    [InlineData("DIVIDE ( [receita], COUNTROWS ( vendas ) )")] // may be an average ticket or a percentage
    [InlineData("SUM ( vendas[preco] ) / COUNTROWS ( vendas )")]
    [InlineData("SUM ( vendas[valor] )")]     // the column has no format: the real model of the user
    [InlineData("SUM ( vendas[estranha] )")]  // a format outside the list
    [InlineData("SUM ( vendas[quase] )")]
    [InlineData("AVERAGE ( vendas[arredondada] )")] // rounded on purpose, but the average may need decimals
    [InlineData("SUM ( vendas[receita] )")]         // not whole: "0" hides the decimals
    [InlineData("VAR x = [receita] RETURN x")]
    [InlineData("( [receita] )")]
    [InlineData("[sem formato]")]
    [InlineData("[dinamica]")]
    [InlineData("[nao existe]")]
    [InlineData("vendas[preco]")]             // a column alone is not a measure
    [InlineData("1")]
    [InlineData("")]
    [InlineData("SUM ( vendas[preco]")]
    [InlineData("SUMX ( vendas, vendas[preco] * vendas[qtd] )")]
    public void Weak_evidence_gives_nothing(string dax) =>
        Assert.Null(Suggest(Pending(dax),
            M.Measure("receita", "1", format: Reais),
            M.Measure("sem formato", "1", format: null),
            M.Measure("dinamica", "1", format: "#,0") with { FormatStringExpression = "\"0%\"" }));

    [Theory]
    [InlineData("String")]
    [InlineData("Boolean")]
    [InlineData("Variant")]
    [InlineData("Unknown")]
    [InlineData(null)]
    public void An_unsuitable_type_gives_nothing(string? type) => Assert.Null(Suggest(Pending("COUNTROWS ( vendas )", type)));

    [Fact]
    public void Nothing_for_a_measure_that_is_not_pending_or_has_an_error()
    {
        const string dax = "COUNTROWS ( vendas )";
        Assert.Null(Suggest(M.Measure("com formato", dax)));
        Assert.Null(Suggest(Pending(dax) with { IsHidden = true }));
        Assert.Null(Suggest(Pending(dax) with { FormatStringExpression = "\"0\"" }));
        Assert.Null(Suggest(Pending(dax) with { ErrorMessage = "x" }));
    }

    [Fact]
    public void Dates_and_numbers_never_mix()
    {
        Assert.Equal("Short Date", Suggest(Pending("MAX ( vendas[entrega] )", "DateTime"))?.Format.FormatString);
        Assert.Null(Suggest(Pending("MAX ( vendas[entrega] )", "Double")));
        Assert.Null(Suggest(Pending("MAX ( vendas[preco] )", "DateTime")));
    }

    [Theory]
    [InlineData("DIVIDE ( [a], [b] ) * 100", true)]
    [InlineData("100 * [a]", true)]
    [InlineData("[a] * 100.00", true)]
    [InlineData("[a] / 0.01", true)]
    [InlineData("[a] / 100 * [b]", false)]
    [InlineData("[a] * 1000", false)]
    [InlineData("[a] + 100", false)]
    [InlineData("[a] // * 100", false)]
    public void Detects_a_measure_already_multiplied_by_100(string dax, bool expected) =>
        Assert.Equal(expected, FormatSuggester.MultipliesBy100(DaxExpression.Parse(dax)));

    // ---- Description ----

    [Theory]
    [InlineData(null, "Sem descrição.")]
    [InlineData("  ", "Sem descrição.")]
    [InlineData("---", "A descrição não tem texto.")]
    [InlineData("\U0001F600", "A descrição não tem texto.")]
    [InlineData("12,5", null)]
    [InlineData("media_brasil", "A descrição só repete o nome da medida.")]
    [InlineData("Média Brasil.", "A descrição só repete o nome da medida.")]
    [InlineData("average(vendas[valor])", "A descrição só repete o DAX da medida.")]
    [InlineData("Média das vendas no Brasil, sem devoluções.", null)]
    [InlineData("Em reais", null)]
    public void A_description_must_say_more_than_the_name_or_the_dax(string? description, string? problem) =>
        Assert.Equal(problem, DescriptionText.Problem(M.Measure("media_brasil", "AVERAGE ( vendas[valor] )"), description));

    [Fact]
    public void Broken_unicode_does_not_stop_the_check()
    {
        var m = M.Measure("m", "1");
        Assert.Null(DescriptionText.Problem(m, "boa \uD83D descrição \uFFFF"));
        Assert.NotNull(DescriptionText.Problem(m, "m \uD83D"));
    }

    [Fact]
    public void DOC001_points_at_a_description_that_only_repeats_the_name()
    {
        var model = M.Model(
        [
            M.Measure("media_brasil", "1", description: "Media Brasil"),
            M.Measure("oculta", "1", description: "oculta", hidden: true),
            M.Measure("boa", "1", description: "Ticket médio em reais"),
        ]);
        var f = Assert.Single(M.Run(new MeasureWithoutDescription(), model));
        Assert.Equal(("media_brasil", "A descrição só repete o nome da medida."), (f.Target!.Name, f.Detail));
    }
}
