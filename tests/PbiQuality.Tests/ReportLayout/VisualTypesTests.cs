using PbiQuality.ReportLayout;

namespace PbiQuality.Tests.ReportLayout;

public class VisualTypesTests
{
    [Theory]
    [InlineData("tableEx", "Tabela")]
    [InlineData("cardVisual", "Cartão")]
    [InlineData("gauge", "Indicador")]
    [InlineData("ChicletSlicer1448559807354", "Visual personalizado ChicletSlicer")]
    [InlineData("htmlContent443BE3AD55E043BF878BED274D3A6855", "Visual personalizado htmlContent")]
    [InlineData("PBI_CV_9894B302_1DFF_4A96_ABFE_BF8588197166", "Visual personalizado")]
    [InlineData("novoVisual2027", "Visual novoVisual2027")] // a year is no id
    [InlineData("12345678901234", "Visual 12345678901234")]
    [InlineData(null, "Visual")]
    [InlineData(" ", "Visual")]
    public void Types_have_the_name_power_bi_shows(string? type, string expected) => Assert.Equal(expected, VisualTypes.NameOf(type));

    [Fact]
    public void Both_formats_use_the_name()
    {
        var pbir = PbirParser.Parse(
        [
            ("pages/p/page.json", """{"displayName":"Home"}"""),
            ("pages/p/visuals/a/visual.json", """{"visual":{"visualType":"tableEx","query":{"field":{"Column":{"Expression":{"SourceRef":{"Entity":"T"}},"Property":"c"}}}}}"""),
        ]);
        var legacy = LegacyLayoutParser.Parse("""
            {"sections":[{"displayName":"Home","visualContainers":[{"config":"{\"singleVisual\":{\"visualType\":\"tableEx\",\"f\":{\"Column\":{\"Expression\":{\"SourceRef\":{\"Entity\":\"T\"}},\"Property\":\"c\"}}}}"}]}]}
            """);

        Assert.Equal("Home › Tabela", Assert.Single(pbir.Uses).Location.Describe());
        Assert.Equal("Home › Tabela", Assert.Single(legacy.Uses).Location.Describe());
    }
}
