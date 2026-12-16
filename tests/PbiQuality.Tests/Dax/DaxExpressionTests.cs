using PbiQuality.Dax;

namespace PbiQuality.Tests.Dax;

public class DaxExpressionTests
{
    [Fact]
    public void Calls_know_their_parent_and_arguments()
    {
        var dax = DaxExpression.Parse("CALCULATE ( [Total], FILTER ( Vendas, Vendas[Qtd] > 1 ) )");

        var filter = Assert.Single(dax.CallsTo("filter"));
        Assert.True(filter.Parent!.Is("CALCULATE"));
        Assert.Equal(2, filter.Args.Count);
        Assert.Equal("Vendas", Assert.Single(dax.Arg(filter, 0)).Value);
        Assert.Equal(2, filter.Parent.Args.Count);
    }

    [Fact]
    public void Commas_in_strings_and_comments_do_not_split_arguments()
    {
        var dax = DaxExpression.Parse("CONCATENATE ( \"a, b\", /* x, y */ \"c\" )");

        Assert.Equal(2, Assert.Single(dax.Calls).Args.Count);
    }

    [Fact]
    public void Grouping_parentheses_are_not_calls()
    {
        var dax = DaxExpression.Parse("( [a] + [b] ) * SUM ( T[c] )");

        Assert.Equal("SUM", Assert.Single(dax.Calls).Name);
        Assert.True(dax.IsWellFormed);
    }

    [Fact]
    public void Unbalanced_parentheses_are_not_well_formed()
    {
        Assert.False(DaxExpression.Parse("SUM ( T[c]").IsWellFormed);
        Assert.False(DaxExpression.Parse("SUM ( T[c] ) )").IsWellFormed);
    }

    [Fact]
    public void Call_without_arguments_has_none()
    {
        Assert.Empty(Assert.Single(DaxExpression.Parse("TODAY ( )").Calls).Args);
    }

    [Fact]
    public void Ancestors_go_through_every_enclosing_call()
    {
        var dax = DaxExpression.Parse("CALCULATE ( SUMX ( FILTER ( T, T[a] = 1 ), T[b] ) )");

        var filter = Assert.Single(dax.CallsTo("FILTER"));
        Assert.True(filter.HasAncestor("CALCULATE"));
        Assert.Equal(["SUMX", "CALCULATE"], filter.Ancestors().Select(a => a.Name));
    }
}
