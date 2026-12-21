using PbiQuality.App.ViewModels;

namespace PbiQuality.Tests.App;

public class TextSearchTests
{
    [Theory]
    [InlineData("Média de vendas", "media", true)]
    [InlineData("Media de vendas", "MÉDIA", true)]
    [InlineData("preço", "PRECO", true)]
    [InlineData("me\u0301dia", "méd", true)] // the accent typed as a separate character
    [InlineData("Média", "mediana", false)]
    [InlineData("SUM ( Vendas[Ação] )", "acao", true)]
    [InlineData("Vendas", "vendás", true)]
    [InlineData("Vendas", "compras", false)]
    [InlineData("Média", "\u0301", false)]
    [InlineData("quebrado \ud83d", "média", false)] // half of an emoji must not throw
    public void Ignores_case_and_accents(string text, string term, bool found) => Assert.Equal(found, text.ContainsText(term));
}
