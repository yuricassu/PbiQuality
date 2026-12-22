using PbiQuality.Analysis.Suggestions;

namespace PbiQuality.Tests.Analysis;

public class CustomFormatTests
{
    /// <summary>What a table of the report showed in Power BI Desktop 2.161 (docs/fases/fase-11b.md) for 1234567.891 and -1234.5.</summary>
    [Theory]
    [InlineData("#,0.00", "1.234.567,89", "-1.234,50")]
    [InlineData("#,0.0", "1.234.567,9", "-1.234,5")]
    [InlineData("#,0.##", "1.234.567,89", "-1.234,5")]
    [InlineData("#,##0.00#", "1.234.567,891", "-1.234,50")]
    [InlineData("#,000", "1.234.568", "-1.235")]
    [InlineData("000", "1234568", "-1235")]
    [InlineData("0.", "1234568", "-1235")]
    [InlineData("#,0,", "1.235", "-1")]
    [InlineData("#,0,,", "1", "0")]
    [InlineData("#,0,.\\ \"mil\"", "1.235 mil", "-1 mil")]
    [InlineData("#,0,.0\" mil\"", "1.234,6 mil", "-1,2 mil")]
    [InlineData("#,0,.#\" mil\"", "1.234,6 mil", "-1,2 mil")]
    [InlineData("#,##0,.0\" mil\"", "1.234,6 mil", "-1,2 mil")]
    [InlineData("0,.0\" mil\"", "1234,6 mil", "-1,2 mil")]
    [InlineData("#,0,,.00\" Mi\"", "1,23 Mi", "0,00 Mi")]
    [InlineData("#,0,;-#,0,", "1.235", "-1")]
    [InlineData("\"R$\"\\ #,0,.0\" mil\"", "R$ 1.234,6 mil", "-R$ 1,2 mil")]
    [InlineData("+#,0,.0\" mil\";-#,0,.0\" mil\";0", "+1.234,6 mil", "-1,2 mil")]
    [InlineData("#,0,.0;(#,0,.0);\"-\"", "1.234,6", "(1,2)")]
    [InlineData("#,0,.0%", "123.456,8%", "-123,5%")]
    [InlineData("0.0%", "123456789,1%", "-123450,0%")]
    [InlineData("0.0 %", "123456789,1 %", "-123450,0 %")]
    [InlineData("%0", "%123456789", "-%123450")]
    [InlineData("0.0\\%", "1234567,9%", "-1234,5%")]
    [InlineData("0.0\"%\"", "1234567,9%", "-1234,5%")]
    [InlineData("▲ 0.0%;▼ 0.0%;0.0%", "▲ 123456789,1%", "▼ 123450,0%")]
    [InlineData("\"R$\"\\ #,0.00;(\"R$\"\\ #,0.00);-", "R$ 1.234.567,89", "(R$ 1.234,50)")]
    [InlineData("\"R$ \"#,0.00", "R$ 1.234.567,89", "-R$ 1.234,50")]
    [InlineData("€ #,0", "€ 1.234.568", "-€ 1.235")]
    [InlineData("#,0.0°", "1.234.567,9°", "-1.234,5°")]
    [InlineData("#,0\" a;b\"", "1.234.568 a;b", "-1.235 a;b")]
    [InlineData("#,0\" 0,0.#\"", "1.234.568 0,0.#", "-1.235 0,0.#")]
    [InlineData("#,0\\;", "1.234.568;", "-1.235;")]
    [InlineData("\"a\"0\" b\"", "a1234568 b", "-a1235 b")]
    [InlineData("(#,0)", "(1.234.568)", "-(1.235)")]
    [InlineData("- #,0", "- 1.234.568", "-- 1.235")]
    [InlineData("#,0;", "1.234.568", "")]
    [InlineData("#,0.00\\ m²", null, null)]
    [InlineData("#,0.00\" m²\"", "1.234.567,89 m²", "-1.234,50 m²")]
    public void Shows_what_the_visual_showed(string text, string? positive, string? negative)
    {
        Assert.Equal(positive, CustomFormat.Show(text, 1234567.891m));
        Assert.Equal(negative, CustomFormat.Show(text, -1234.5m));
        Assert.Equal(positive is not null, CustomFormat.Check(text).IsValid);
    }

    [Theory]
    [InlineData("#,0.00", "0,00")]
    [InlineData("#,0.##", "0")]
    [InlineData("▲ 0%;▼ 0%;–", "–")]
    [InlineData("#,0.00;;", "")]
    [InlineData("#,0,.0\" mil\"", "0,0 mil")]
    [InlineData("0.0\" p.p.\"", "0,0 p.p.")]
    public void Shows_zero_as_the_visual_showed(string text, string zero) => Assert.Equal(zero, CustomFormat.Show(text, 0));

    [Theory]
    [InlineData("#.##0,00", "#,0.00")]
    [InlineData("#.##0", "#,0")]
    [InlineData("#.###.##0,0", "#,0.0")]
    [InlineData("0.000,00", "#,0.00")]
    [InlineData("0,00", "0.00")]
    [InlineData("0,0", "0.0")]
    [InlineData("#,00", "#,0.00")]
    [InlineData("#,##0,00", "#,0.00")]
    [InlineData("0,00%", "0.00%")]
    [InlineData("R$ #.##0,00", "\"R$ \"#,0.00")]
    [InlineData("#.##0,00;-#.##0,00", "#,0.00;-#,0.00")]
    [InlineData("#,0 kg", "#,0\" kg\"")]
    [InlineData("#,0 m2", "#,0\" m2\"")]
    [InlineData("#,0\\ m", "#,0\\ \"m\"")]
    [InlineData("#,0,\" mil\"", "#,0,.0\" mil\"")]
    [InlineData("#,0.0,,\" Mi\"", "#,0,,.0\" Mi\"")]
    [InlineData("0.0,,", "0,,.0")]
    [InlineData("#,0, mil", "#,0,.0\" mil\"")]
    [InlineData("[Red]#,0", "#,0")]
    public void Refuses_and_says_what_was_probably_meant(string text, string fix)
    {
        var check = CustomFormat.Check(text);

        Assert.NotNull(check.Problem);
        Assert.Null(check.Example);
        Assert.Equal(fix, check.Fix);
        Assert.True(CustomFormat.Check(fix).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("abc")]
    [InlineData("\"R$\"")]
    [InlineData("General Number")]
    [InlineData("#,0\" kg")]
    [InlineData("#,0\\")]
    [InlineData("#,0;-#,0;0;0")]
    [InlineData("0\"-\"0")]
    [InlineData("0.0.0")]
    [InlineData("0.#0")]
    [InlineData("0%%")]
    [InlineData("#")]
    [InlineData("#,#")]
    [InlineData("0#")]
    [InlineData(",0")]
    [InlineData(".00")]
    [InlineData("0.00E+00")]
    [InlineData("#,0\n0")]
    [InlineData("[$-416]#,0")]
    [InlineData("[$R$-416] #,0.00")]
    [InlineData("#,0]")]
    [InlineData("[h]:mm")]
    [InlineData("0.00000000000000000000")]
    public void Refuses_without_guessing(string? text)
    {
        var check = CustomFormat.Check(text);

        Assert.NotNull(check.Problem);
        Assert.Null(check.Fix);
    }

    [Fact]
    public void Is_checked_at_each_key_so_no_text_takes_long()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var text in new[] { new string('#', 190), new string('0', 190) + "#", string.Concat(Enumerable.Repeat("#,", 95)), string.Concat(Enumerable.Repeat("0,", 95)) + "#", string.Concat(Enumerable.Repeat("0.000", 38)) + "#,#" })
        {
            CustomFormat.Check(text);
            CustomFormat.KnownProblem(text);
        }
        Assert.True(watch.ElapsedMilliseconds < 1000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Half_an_emoji_is_refused() => Assert.False(CustomFormat.Check("#,0\" \uD83D\"").IsValid);

    [Fact]
    public void An_emoji_in_quotes_is_fine() => Assert.Equal("1.235 🙂", CustomFormat.Show("#,0\" 🙂\"", 1234.5m));

    [Fact]
    public void Ends_are_trimmed() => Assert.True(CustomFormat.Check(" #,0\n").IsValid);

    [Fact]
    public void Refuses_a_text_too_long() => Assert.False(CustomFormat.Check("0\"" + new string('x', 200) + "\"").IsValid);

    [Theory]
    [InlineData("0.0%", "Multiplica")]
    [InlineData("#,0,.0\" mil\"", "cartão")]
    [InlineData("#,0;", "negativos não")]
    [InlineData("#,0;-#,0;", "zero não")]
    [InlineData("#,0\"%\"", null)]
    [InlineData("#,0.00;(#,0.00);\"-\"", null)]
    public void Warns_about_what_can_surprise(string text, string? warning)
    {
        var check = CustomFormat.Check(text);

        Assert.True(check.IsValid);
        if (warning is null) Assert.Null(check.Warning);
        else Assert.Contains(warning, check.Warning);
    }

    [Theory]
    [InlineData("#,0", "1.234,5", "1.235")]
    [InlineData("0.0%", "0,125", "12,5%")]
    [InlineData("#,0,.0\" mil\"", "1.234.567,891", "1.234,6 mil")]
    public void The_example_uses_a_number_that_suits_the_format(string text, string value, string positive)
    {
        var example = CustomFormat.Check(text).Example!;
        Assert.Equal((value, positive), (example.Value, example.Positive));
    }

    [Theory]
    [InlineData("#.##0,00")]
    [InlineData("0,00")]
    [InlineData("#,##0,00")]
    [InlineData("\"R$\"\\ #.##0,00;-\"R$\"\\ #.##0,00")]
    [InlineData("#,0,\" mil\"")]
    [InlineData("#,0.0,,\" Mi\"")]
    [InlineData("[Red]#,0")]
    [InlineData("#,0;[Red]-#,0")]
    public void Finds_a_format_that_shows_wrong_numbers(string text) => Assert.NotNull(CustomFormat.KnownProblem(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("#,0")]
    [InlineData("0.000")]
    [InlineData("#,000")]
    [InlineData("#,0,")]
    [InlineData("#,0,.0\" mil\"")]
    [InlineData("#,0 kg")]
    [InlineData("R$ #,0.00")]
    [InlineData("0.00E+00")]
    [InlineData("General Number")]
    [InlineData("\\$#,0.00;(\\$#,0.00);\\$#,0.00")]
    [InlineData("[$-416]dd/mm/yyyy")]
    [InlineData("[$R$-416] #,0.00")]
    [InlineData("[h]:mm:ss")]
    [InlineData("dd.MM.yyyy hh:mm:ss.000")]
    [InlineData("#,0\" a,00\"")]
    [InlineData("#,0\"[Red]\"")]
    [InlineData("0,000")]
    [InlineData("\"aberta")]
    public void Leaves_alone_a_format_that_works_or_is_unknown(string? text) => Assert.Null(CustomFormat.KnownProblem(text));

    [Fact]
    public void No_format_of_the_list_has_a_problem_and_the_numbers_match_their_example()
    {
        Assert.All(MeasureFormats.All, f => Assert.Null(CustomFormat.KnownProblem(f.FormatString)));
        foreach (var f in MeasureFormats.All.Where(f => !f.IsDate && f.Name != "Inteiro sem separador (ano, código)"))
        {
            var example = CustomFormat.Check(f.FormatString).Example!;
            Assert.Contains(f.Example, new[] { example.Positive, example.Negative });
        }
    }

    [Fact]
    public void Resolve_finds_the_list_first_then_a_valid_text()
    {
        Assert.Same(MeasureFormats.WholeNumber, MeasureFormats.Resolve("#,0"));
        var own = MeasureFormats.Resolve(" #,0\" kg\" ")!;
        Assert.Equal(("#,0\" kg\"", "1.235 kg", false), (own.FormatString, own.Example, own.IsDate));
        Assert.Equal(own, MeasureFormats.Resolve("#,0\" kg\"")); // two measures with the same text share the choice
        Assert.Null(MeasureFormats.Resolve("#.##0,00"));
        Assert.Null(MeasureFormats.Resolve("dd/MM")); // dates come only from the list
        Assert.Null(MeasureFormats.Resolve(null));
    }
}
