using PbiQuality.PowerQuery;

namespace PbiQuality.Tests.PowerQuery;

public class MTokenizerTests
{
    [Theory]
    [InlineData("")]
    [InlineData("let\r\n    Fonte = Excel.Workbook(File.Contents(\"C:\\a.xlsx\"), null, true)\r\nin\r\n    Fonte")]
    [InlineData("#\"nome com \"\"aspas\"\"\" /* a \"b */ // c \" d\n{1..5, 1e-3, 0x1F, .5, #infinity}")]
    [InlineData("(x as nullable text) => x ?? @y{0}?[Campo com espaço]? & \"#(lf)#(#)(\" meta [a=1, ...]")]
    [InlineData("\"sem fim")]
    [InlineData("#\"sem fim")]
    [InlineData("/* sem fim")]
    [InlineData("a $ b ~ 'c' \\")]
    [InlineData("#!\"erro\"")]
    [InlineData("ação_1.Ção.2 #date(2026,1,1)")]
    public void No_character_is_lost(string m) => Assert.Equal(m, string.Concat(MTokenizer.Tokenize(m).Select(t => t.Text)));

    [Fact]
    public void Random_pieces_are_never_lost_nor_make_it_fail()
    {
        string[] pieces = ["\"", "#\"", "#(", ")", "(", "[", "]", "{", "}", "let", " in ", ",", "=", "=>", "..", "...", "/*", "*/", "//", "\n", "a", "Table.X", "1", ".", "#", "&", "\\", "pwd=", "each"];
        var random = new Random(15);
        for (var n = 0; n < 5000; n++)
        {
            var m = string.Concat(Enumerable.Range(0, random.Next(1, 25)).Select(_ => pieces[random.Next(pieces.Length)]));
            Assert.Equal(m, string.Concat(MTokenizer.Tokenize(m).Select(t => t.Text)));
            QuerySetReader.Read([new QueryText("q", m)]);
        }
    }

    [Theory]
    [InlineData("1..5", "1", "..", "5")]
    [InlineData("1.5e-3+2", "1.5e-3", "+", "2")]
    [InlineData("0x1E+3", "0x1E", "+", "3")]
    [InlineData("a.b(c)", "a.b", "(", "c", ")")]
    [InlineData("Fonte[...]", "Fonte", "[", "...", "]")]
    public void Splits(string m, params string[] expected) => Assert.Equal(expected, MTokenizer.Tokenize(m).Select(t => t.Text));

    [Theory]
    [InlineData("a\"\"b", "a\"b")]
    [InlineData("a#(lf)b#(cr,lf)c#(tab)", "a\nb\r\nc\t")]
    [InlineData("#(#)(lf)", "#(lf)")]
    [InlineData("#(00E7)#(0001F600)", "ç😀")]
    [InlineData("#(nada) #(", "#(nada) #(")]
    public void Escapes_are_read(string text, string expected) => Assert.Equal(expected, MTokenizer.Unescape(text));
}
