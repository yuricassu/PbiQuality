using System.Text.Json;
using PbiQuality.Core;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;

namespace PbiQuality.Tests.PowerQuery;

public class QueryPrintTests
{
    private static readonly Fingerprint Print = Fingerprint.Temporary();

    private static QueryFacts Read(string m, Fingerprint? print = null) => QuerySetReader.Read([new QueryText("q", m)], print ?? Print).Single();

    [Fact]
    public void Spaces_line_breaks_and_comments_do_not_change_it()
    {
        var a = Read("let\n    Fonte = Csv.Document(\"x\"),\n    Filtro = Table.SelectRows(Fonte, each [ano] = 2026)\nin\n    Filtro");
        var b = Read("let Fonte=Csv.Document(\"x\"), // de onde vem\r\n\tFiltro = Table.SelectRows( Fonte, each [ano]=2026 ) in Filtro");
        Assert.Equal(a.Print, b.Print);
        Assert.Equal(a.Steps.Select(s => s.Print), b.Steps.Select(s => s.Print));
    }

    [Fact]
    public void Another_value_changes_only_its_step_and_the_query()
    {
        var a = Read("let Fonte = Csv.Document(\"x\"), Filtro = Table.SelectRows(Fonte, each [ano] = 2026) in Filtro");
        var b = Read("let Fonte = Csv.Document(\"x\"), Filtro = Table.SelectRows(Fonte, each [ano] = 2027) in Filtro");
        Assert.NotEqual(a.Print, b.Print);
        Assert.Equal(a.Steps[0].Print, b.Steps[0].Print);
        Assert.NotEqual(a.Steps[1].Print, b.Steps[1].Print);
    }

    [Fact]
    public void Which_step_is_the_result_counts() =>
        Assert.NotEqual(Read("let a = 1, b = 2 in a").Print, Read("let a = 1, b = 2 in b").Print);

    [Fact]
    public void A_text_that_cannot_be_understood_is_still_compared()
    {
        Assert.Equal(Read("let a = (1").Print, Read("let  a =\n (1").Print);
        Assert.NotEqual(Read("let a = (1").Print, Read("let a = (2").Print);
        Assert.False(Read("let a = (1").IsReadable);
    }

    /// <summary>A short password could be found by trying them all, if everyone made the same fingerprint.</summary>
    [Fact]
    public void Another_key_gives_another_fingerprint_and_says_so()
    {
        var other = Fingerprint.Temporary();
        Assert.NotEqual(Read("\"1234\"").Print, Read("\"1234\"", other).Print);
        Assert.NotEqual(Print.KeyId, other.KeyId);
        Assert.NotEqual(Print.KeyId, Print.Of("1234"));
    }

    [Fact]
    public void Has_nothing_of_the_text()
    {
        var facts = Read("let Fonte = Sql.Database(\"CANARIO7\", \"db\", [Password=\"CANARIO7\"]) in Fonte");
        Assert.DoesNotContain("CANARIO7", JsonSerializer.Serialize(facts));
        Assert.Matches("^[0-9A-F]{32}$", facts.Print);
    }

    [Fact]
    public void Is_made_only_when_asked()
    {
        var facts = QuerySetReader.Read([new QueryText("q", "let a = 1 in a")]).Single();
        Assert.Null(facts.Print);
        Assert.All(facts.Steps, s => Assert.Null(s.Print));
    }
}
