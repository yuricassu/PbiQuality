using System.Diagnostics;
using PbiQuality.Analysis.Rules;
using PbiQuality.App.ViewModels;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.App;

public class QueriesViewModelTests
{
    private const string Meta = " meta [IsParameterQuery=true]";

    private static readonly QueryText[] Texts =
    [
        new("vendas", "let Fonte = Excel.Workbook(File.Contents(\"C:\\dados\\a.xlsx\")), Junção = base in Junção") { IsLoaded = true, Mode = "Import", Group = "Fatos" },
        new("produto", "let #\"C:\\dados\\p\" = base in 1") { IsLoaded = true, Group = "Dimensões\\Loja" },
        new("base", "Odbc.DataSource(\"server=srv01;pwd=S3gredo\")"),
        new("Pasta", "\"C:\\dados\"" + Meta),
        new("limpar", "(t) => t"),
    ];

    private static ModelSnapshot Model(params QueryText[] queries) => M.Model() with { Queries = QuerySetReader.Read(queries) };

    private static QueriesViewModel Page(ModelSnapshot model)
    {
        var page = new QueriesViewModel(model);
        page.ApplyFindings(RuleSummary.From(RuleEngine.Run(new RuleContext(model))));
        return page;
    }

    private static IEnumerable<string> Names(QueriesViewModel page) => page.Queries.Select(q => q.Name);

    [Fact]
    public void Queries_come_by_folder_and_the_ones_without_a_folder_last()
    {
        var page = Page(Model(Texts));
        Assert.Equal(["produto", "vendas", "base", "limpar", "Pasta"], Names(page));
        Assert.Equal(["Dimensões › Loja", "Fatos", "Outras consultas"], page.Queries.Select(q => q.Group).Distinct());
        Assert.Equal("produto", page.SelectedQuery!.Name);
    }

    [Fact]
    public void A_query_says_what_it_reads_what_it_uses_and_what_is_wrong()
    {
        var page = Page(Model(Texts));
        page.Show("vendas");
        var q = page.SelectedQuery!;
        Assert.Equal("Tabela · Excel · 1 aviso", q.Summary);
        Assert.Equal("vendas, Tabela, Excel, 1 aviso, pasta Fatos", q.AccessibleName);
        Assert.Equal("Carrega a tabela de mesmo nome · Importação", q.Subtitle);
        Assert.Equal(["1. Fonte", "2. Junção"], q.Steps.Select(s => s.Text));
        Assert.Equal(["base"], q.Uses.Select(u => u.Text));
        Assert.Equal(("PQ003", "Caminho escrito na etapa \"Fonte\""), (Assert.Single(q.Findings).RuleId, q.Findings[0].Detail));

        page.ShowCommand.Execute("base");
        Assert.Equal(["vendas", "produto"], page.SelectedQuery!.UsedBy.Select(u => u.Text));
        Assert.Equal("PQ001", Assert.Single(page.SelectedQuery.Findings).RuleId);
    }

    /// <summary>WPF finds what a screen reader sees by equal item: an equal line of another query would leave this one without its button.</summary>
    [Fact]
    public void Lines_of_two_queries_are_never_equal()
    {
        var page = Page(Model(new("a", "let Fonte = p in Fonte"), new("b", "let Fonte = p in Fonte"), new("p", "1" + Meta)));
        var (a, b) = (page.Queries.Single(q => q.Name == "a"), page.Queries.Single(q => q.Name == "b"));
        Assert.NotEqual(a.Findings.Single(), b.Findings.Single());
        Assert.NotEqual(a.Uses.Single(), b.Uses.Single());
        Assert.NotEqual(a.Steps.Single(), b.Steps.Single());
    }

    [Fact]
    public void Nothing_written_in_a_query_is_on_the_page()
    {
        var page = Page(Model(Texts));
        var shown = string.Join("\n", page.Queries.SelectMany(q => new[] { q.AccessibleName, q.Subtitle, q.SourcesText, q.UsesNote, q.UsedByNote, q.NoFindingsText }
            .Concat(q.Steps.Select(s => s.Text)).Concat(q.Findings.Select(f => f.Heading + f.Detail))));
        foreach (var secret in new[] { "S3gredo", "srv01", "dados\\", "C:" }) Assert.DoesNotContain(secret, shown);
        Assert.Contains("1. etapa com caminho ou endereço no nome", shown);
    }

    [Theory]
    [InlineData("juncao", new[] { "vendas" })] // a step, without the accents
    [InlineData("excel", new[] { "vendas" })]
    [InlineData("LOJA", new[] { "produto" })]
    [InlineData("srv01", new string[0])] // what is written in the query is not searched
    public void Search_looks_at_name_step_source_and_folder(string term, string[] expected)
    {
        var page = Page(Model(Texts));
        page.SearchText = term;
        Assert.Equal(expected, Names(page));
        Assert.Equal(expected.Length == 0, page.IsEmpty);
    }

    [Fact]
    public void Filters_count_and_exclude_each_other()
    {
        var page = Page(Model(Texts));
        Assert.Equal(("Com aviso 2", "Tabelas 2", "Sem carga 1", "Parâmetros 1", "Funções 1", "Todas 5"),
            (page.WarningChip, page.TablesChip, page.UnloadedChip, page.ParametersChip, page.FunctionsChip, page.AllChip));
        page.IsFunctionsFilter = true;
        Assert.Equal(["limpar"], Names(page));
        Assert.False(page.IsAllFilter);
        page.Show("vendas"); // a link to one the filter hides turns the filter off
        Assert.Equal((QueryFilter.All, "vendas"), (page.Filter, page.SelectedQuery!.Name));
    }

    [Fact]
    public void Ignoring_the_last_warning_does_not_leave_an_empty_list()
    {
        var page = Page(Model(Texts));
        page.IsWarningFilter = true;
        Assert.Equal(2, page.Queries.Count);
        page.ApplyFindings([]);
        Assert.True(page.IsAllFilter);
        Assert.Equal(5, page.Queries.Count);
    }

    [Fact]
    public void Each_reason_for_an_empty_page_has_its_text()
    {
        Assert.Equal("Não foi possível ler as consultas", new QueriesViewModel(M.Model() with { Queries = null }).EmptyTitle);
        var none = new QueriesViewModel(Model());
        Assert.False(none.HasQueries);
        Assert.Equal("Nenhuma consulta do Power Query", none.EmptyTitle);
        Assert.False(none.IsEmpty); // that text is for a search
    }

    [Fact]
    public void A_query_that_was_not_read_says_so_instead_of_looking_clean()
    {
        var page = Page(Model(new QueryText("quebrada", "let a = (") { IsLoaded = true }));
        var q = page.SelectedQuery!;
        Assert.True(q.IsUnreadable);
        Assert.Contains("não foram verificados", q.NoFindingsText);
        Assert.Contains("não pôde ser lida", q.UsesNote);
        Assert.StartsWith("1 consulta do Power Query não pôde ser lida", page.UnreadableText);
    }

    [Fact]
    public void Two_hundred_queries_are_read_quickly()
    {
        var steps = string.Join(", ", Enumerable.Range(0, 30).Select(i => $"#\"Etapa {i}\" = Table.SelectRows(x, each [a] = \"valor {i}\" and [b] <> null)"));
        var texts = Enumerable.Range(0, 200).Select(i => new QueryText($"q{i}", $"let Fonte = q{(i + 1) % 200}, {steps} in Fonte") { IsLoaded = true, Group = $"g{i % 10}" }).ToArray();
        var watch = Stopwatch.StartNew(); // about 100 ms; the limit is only for something that grows with the square
        var page = Page(Model(texts));
        Assert.Equal(200, page.Queries.Count);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms");
    }
}
