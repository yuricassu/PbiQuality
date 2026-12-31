using PbiQuality.Dax;

namespace PbiQuality.Tests.Proposals;

/// <summary>A DAX from outside is one formula and cannot leave the query it is put into.</summary>
public class DaxFragmentTests
{
    [Theory]
    [InlineData("[Total] * 2")]
    [InlineData("VAR x = SUM ( Vendas[Valor] ) RETURN IF ( x > 0, x )")]
    [InlineData("SUMX ( FILTER ( Vendas, Vendas[Uf] IN { \"SP\", \"RJ\" } ), 1 )")]
    [InlineData("\"EVALUATE </Statement> (\"")] // inside a text
    [InlineData("1 // EVALUATE (")]
    [InlineData("1 /* DEFINE */")]
    [InlineData("[EVALUATE] + 'DEFINE'[MEASURE]")]
    [InlineData("SUM ( Table[Valor] )")]
    [InlineData("VAR t = Table RETURN COUNTROWS ( t )")]
    [InlineData("IF ( Column IN { 1, 2.5, .5, 1E+3, 2e-4 }, 1. )")]
    [InlineData("\"😀 €\"")]
    [InlineData("1 // a\r\n+ 2\r\n")]
    [InlineData("1 /* a /* b */ EVALUATE ( */ + 2")] // one comment inside another, as in Power BI
    public void A_formula_passes(string dax) => Assert.Null(DaxFragment.ProblemOf(dax));

    [Theory]
    [InlineData(null, DaxFragmentProblem.Empty)]
    [InlineData(" \n", DaxFragmentProblem.Empty)]
    [InlineData("// nada", DaxFragmentProblem.Empty)]
    [InlineData("1 EVALUATE Vendas", DaxFragmentProblem.Statement)]
    [InlineData("1\nevaluate ROW ( \"x\", 1 )", DaxFragmentProblem.Statement)]
    [InlineData("1 /* */ DEFINE MEASURE Vendas[x] = 2", DaxFragmentProblem.Statement)]
    [InlineData("1 MEASURE Vendas[x] = 2", DaxFragmentProblem.Statement)]
    [InlineData("1 MEASURE 'Vendas'[x] = 2", DaxFragmentProblem.Statement)]
    [InlineData("1 TABLE t = Vendas", DaxFragmentProblem.Statement)]
    [InlineData("1 FUNCTION f = () => 2", DaxFragmentProblem.Statement)]
    [InlineData("1 MPARAMETER 'p' = \"x\"", DaxFragmentProblem.Statement)]
    [InlineData("1EVALUATE Vendas", DaxFragmentProblem.Statement)]
    [InlineData("SUM ( Vendas[Valor]", DaxFragmentProblem.Unclosed)]
    [InlineData("1 )", DaxFragmentProblem.Unclosed)]
    [InlineData("( 1 }", DaxFragmentProblem.Unclosed)]
    [InlineData("{ 1", DaxFragmentProblem.Unclosed)]
    [InlineData("\"sem fim", DaxFragmentProblem.Unclosed)]
    [InlineData("[sem fim", DaxFragmentProblem.Unclosed)]
    [InlineData("'sem fim", DaxFragmentProblem.Unclosed)]
    [InlineData("1 /* sem fim", DaxFragmentProblem.Unclosed)]
    [InlineData("\"a\0b\"", DaxFragmentProblem.Character)]
    // Both returned a table on a test copy: what looks like code to one is a comment to the other.
    [InlineData("1 // a\r\"\n) EVALUATE ( Vendas //\"", DaxFragmentProblem.Character)]
    [InlineData("1 /* /* */ \" */ ) EVALUATE ( Vendas //\"", DaxFragmentProblem.Unclosed)]
    [InlineData("1 // a\r\r\n+ 2", DaxFragmentProblem.Character)]
    [InlineData("1\r", DaxFragmentProblem.Character)]
    [InlineData("1 /* a /* b */ + 2", DaxFragmentProblem.Unclosed)]
    public void What_is_not_one_formula_is_refused(string? dax, DaxFragmentProblem problem) => Assert.Equal(problem, DaxFragment.ProblemOf(dax));

    [Fact]
    public void Half_of_a_character_and_a_giant_are_refused()
    {
        Assert.Equal(DaxFragmentProblem.Character, DaxFragment.ProblemOf("\"" + '\uD83D' + "\""));
        Assert.Equal(DaxFragmentProblem.TooLong, DaxFragment.ProblemOf(new string('1', DaxFragment.MaxLength + 1)));
        Assert.Null(DaxFragment.ProblemOf(new string('1', DaxFragment.MaxLength)));
    }
}
