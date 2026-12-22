using PbiQuality.Core;

namespace PbiQuality.Tests;

public class DisplayFolderTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    [InlineData(@" Pontas \ Meio ", @"Pontas\Meio")] // what the model itself does
    [InlineData(@"\Vendas\\YTD\", @"Vendas\YTD")]
    [InlineData("Margem ; Vendas;", "Margem;Vendas")]
    [InlineData("Vendas/YTD", "Vendas/YTD")] // only a character
    public void Clean_leaves_the_text_the_model_keeps(string? value, string expected)
    {
        Assert.Equal(expected, DisplayFolder.Clean(value));
        Assert.Equal(expected, DisplayFolder.Clean(expected));
    }

    [Theory]
    [InlineData("Vendas", "Receita")]
    [InlineData(@"vendas\YTD", @"Receita\YTD")]
    [InlineData("Vendas Online", "Vendas Online")]
    [InlineData(@"Outra\Vendas", @"Outra\Vendas")]
    [InlineData("Margem;Vendas", "Margem;Receita")]
    [InlineData(@"Receita;Vendas", "Receita")] // the two became one
    [InlineData("", "")]
    public void Rename_changes_the_folder_and_what_is_inside_it(string value, string expected) =>
        Assert.Equal(expected, DisplayFolder.Rename(value, "Vendas", "Receita"));

    [Theory]
    [InlineData("", @"Vendas\YTD", true)]
    [InlineData("Vendas", "", true)] // out of the folder
    [InlineData("", " Vendas ", false)] // would come back as another text, and Desfazer would not know it
    [InlineData("", "A;B", false)]
    [InlineData("A;B", "A;C", true)]
    [InlineData("", "A\u0001", false)]
    public void Only_folders_the_model_keeps_as_they_are_can_be_written(string before, string after, bool offered) =>
        Assert.Equal(offered, new ModelChange("medidas", "Total", before, after, ModelProperty.MeasureDisplayFolder).IsOffered);
}
