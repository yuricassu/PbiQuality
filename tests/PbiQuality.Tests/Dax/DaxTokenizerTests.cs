using PbiQuality.Dax;

namespace PbiQuality.Tests.Dax;

public class DaxTokenizerTests
{
    [Theory]
    [InlineData("CALCULATE ( [Total], 'Data Venda'[Ano] = 2024 )")]
    [InlineData("VAR x = 1 -- comentário\nRETURN x /* bloco */ + 2")]
    [InlineData("\"texto com \"\"aspas\"\"\" & 'O''Brien'[c]")]
    [InlineData("[unterminated")]
    [InlineData("1 // a\rb\r\r\n+ 2 -- c\r")]
    [InlineData("1 /* a /* b */ c */ + 2 /* d /* e */")]
    [InlineData("")]
    public void Concatenated_tokens_give_back_the_input(string dax) =>
        Assert.Equal(dax, string.Concat(DaxTokenizer.Tokenize(dax).Select(t => t.Text)));

    [Fact]
    public void Escapes_are_unescaped_in_value()
    {
        var tokens = DaxTokenizer.Tokenize("'O''Brien'[Col ]]x] \"a\"\"b\"").Where(t => !t.IsTrivia).ToList();

        Assert.Equal(("O'Brien", DaxTokenKind.QuotedName), (tokens[0].Value, tokens[0].Kind));
        Assert.Equal(("Col ]x", DaxTokenKind.BracketName), (tokens[1].Value, tokens[1].Kind));
        Assert.Equal(("a\"b", DaxTokenKind.String), (tokens[2].Value, tokens[2].Kind));
    }

    [Fact]
    public void Comments_and_two_char_operators()
    {
        var kinds = DaxTokenizer.Tokenize("a <> b // x\n&& c").Where(t => t.Kind != DaxTokenKind.Whitespace).Select(t => t.Kind);

        Assert.Equal(
            [DaxTokenKind.Identifier, DaxTokenKind.Symbol, DaxTokenKind.Identifier, DaxTokenKind.LineComment, DaxTokenKind.Symbol, DaxTokenKind.Identifier],
            kinds);
    }

    [Theory] // each one was seen on a test copy
    [InlineData("1 // a\r + 2", "1")]
    [InlineData("1 // a\r\n + 2", "1 + 2")]
    [InlineData("1 // a\u2028 + 2", "1")]
    [InlineData("1 /* a /* b */ + 2 */ + 3", "1 + 3")]
    [InlineData("1 /*/ + 5 */ + 2", "1 + 2")]
    [InlineData("1 /* a /*/ b */ */ + 2", "1 + 2")]
    [InlineData("1 /**/ + 2", "1 + 2")]
    [InlineData("1 /* // */ + 2", "1 + 2")]
    [InlineData("1 // /* a\n + 2", "1 + 2")]
    public void A_comment_ends_where_it_ends_for_power_bi(string dax, string code) =>
        Assert.Equal(code, string.Join(' ', DaxTokenizer.Tokenize(dax).Where(t => !t.IsTrivia).Select(t => t.Text)));
}

public class DaxReferencesTests
{
    [Fact]
    public void Finds_qualified_unqualified_and_table_references()
    {
        var refs = DaxReferences.Extract("CALCULATE ( [Total], FILTER ( 'Data Venda', 'Data Venda'[Ano] = 2024 ), vendas[pais] = \"BR\" ) + COUNTROWS ( produto )");

        Assert.Contains(new DaxReference(DaxReferenceKind.Unqualified, null, "Total"), refs);
        Assert.Contains(new DaxReference(DaxReferenceKind.Qualified, "Data Venda", "Ano"), refs);
        Assert.Contains(new DaxReference(DaxReferenceKind.Qualified, "vendas", "pais"), refs);
        Assert.Contains(new DaxReference(DaxReferenceKind.Table, "Data Venda", null, IsQuotedTable: true), refs);
        Assert.Contains(new DaxReference(DaxReferenceKind.Table, "produto", null), refs);
    }

    [Fact]
    public void Ignores_comments_strings_functions_and_variables()
    {
        var refs = DaxReferences.Extract("VAR base = [Venda] -- usa [Antiga]\nRETURN DIVIDE ( base, 2 ) & \"[NaoE]\" /* 'T'[c] */");

        Assert.Equal([new DaxReference(DaxReferenceKind.Unqualified, null, "Venda")], refs);
    }

    [Fact]
    public void Field_parameter_nameof_references()
    {
        var refs = DaxReferences.Extract("{ (\"Vendas\", NAMEOF ( 'medidas'[soma_venda] ), 0), (\"País\", NAMEOF ( local[pais] ), 1) }");

        Assert.Contains(new DaxReference(DaxReferenceKind.Qualified, "medidas", "soma_venda"), refs);
        Assert.Contains(new DaxReference(DaxReferenceKind.Qualified, "local", "pais"), refs);
    }
}
