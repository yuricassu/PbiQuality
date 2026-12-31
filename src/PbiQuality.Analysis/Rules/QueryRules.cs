using PbiQuality.Analysis.Usage;
using PbiQuality.Core;
using PbiQuality.Core.Model;

namespace PbiQuality.Analysis.Rules;

/// <summary>
/// Base of the Power Query rules. They read <see cref="QueryFacts"/>, which has no text of the queries: a detail says the step
/// and never the password, the server or the path.
/// </summary>
public abstract class QueryRule(QueryHitKind kind) : Rule
{
    public override IEnumerable<Finding> Evaluate(RuleContext ctx) =>
        from q in ctx.Queries
        let hits = q.Hits.Where(h => h.Kind == kind).Distinct().ToList()
        where hits.Count > 0
        select Hit(Query(q), NameList(hits.Select(Say).Distinct().ToList()));

    /// <returns>Null for a rule that does not come from a hit.</returns>
    internal static QueryHitKind? KindOf(string ruleId) => ruleId switch
    {
        "PQ001" => QueryHitKind.Secret,
        "PQ002" => QueryHitKind.DynamicAddress,
        "PQ003" => QueryHitKind.LocalFile,
        "PQ004" => QueryHitKind.LocalPathParameter,
        _ => null,
    };

    /// <summary>Where the problem is, in a few words.</summary>
    protected abstract string Say(QueryHit hit);

    internal static ObjectRef Query(QueryFacts q) => new(ObjectTypes.Query, null, q.Name);

    protected static string At(QueryStep? step) => step switch
    {
        null => "",
        { Name: { } name } => $"na etapa \"{name}\"",
        _ => $"na etapa {step.Number}",
    };
}

/// <summary>PQ001: a password, key or token written in a query.</summary>
public sealed class SecretInQuery() : QueryRule(QueryHitKind.Secret)
{
    public override RuleInfo Info { get; } = new(
        "PQ001", Categories.Model, Severity.Warning,
        "consulta com senha ou chave escrita", "consultas com senha ou chave escrita",
        "Nenhuma senha ou chave encontrada nas consultas",
        "Quem recebe o arquivo, ou vê o repositório do projeto, consegue ler a senha. A ferramenta procura as formas mais comuns: não encontrar outra não garante que não haja.",
        "Troque a senha no sistema de origem: ela continua nas cópias do arquivo e no histórico do git, mesmo depois de apagada. Depois, tire-a da consulta e use as credenciais em Arquivo › Opções e configurações › Configurações da fonte de dados.",
        Population: RulePopulation.Queries, ReadsQueries: true,
        Revision: 3); // 2: up to 3.0.0, a password that starts with one of @ $ : ? < [ was taken for a placeholder. 1: up to 2.2.2, not in the options and description of a query, in less of a comment, nor in all of an incremental refresh

    protected override string Say(QueryHit hit) => string.Join(" ", new[]
    {
        hit.Place switch
        {
            SecretPlace.ConnectionText => "num texto de conexão",
            SecretPlace.Address => "num endereço",
            SecretPlace.ParameterValue => "no valor do parâmetro",
            SecretPlace.Comment => "num comentário",
            SecretPlace.ParameterOptions => "na lista de valores ou no valor padrão do parâmetro",
            SecretPlace.Description => "na descrição da tabela ou da consulta",
            SecretPlace.ChangeDetection => "na detecção de alterações da atualização incremental",
            _ => "num campo com valor fixo",
        },
        At(hit.Step),
    }.Where(s => s.Length > 0));
}

/// <summary>PQ002: an address of Web.Contents that is only known when the query runs.</summary>
public sealed class DynamicWebAddress() : QueryRule(QueryHitKind.DynamicAddress)
{
    public override RuleInfo Info { get; } = new(
        "PQ002", Categories.Model, Severity.Warning,
        "consulta com endereço web montado", "consultas com endereço web montado",
        "Os endereços web das consultas são fixos ou vêm de parâmetros",
        "Depois de publicado, o serviço do Power BI precisa saber o endereço antes de rodar a consulta. Quando ele é montado com valores de outra etapa ou de uma coluna, a atualização agendada costuma ser recusada (\"fonte de dados dinâmica\").",
        "Deixe fixo o começo do endereço e passe a parte que muda em RelativePath e Query.",
        "Web.Contents ( \"https://api.exemplo.com\", [ RelativePath = \"vendas/\" & Id, Query = [ pagina = \"1\" ] ] )",
        Population: RulePopulation.WebQueries, ReadsQueries: true);

    protected override string Say(QueryHit hit) => hit.Step is null ? "no Web.Contents" : At(hit.Step);
}

/// <summary>PQ003: a file or folder of this computer.</summary>
public sealed class LocalFileInQuery() : QueryRule(QueryHitKind.LocalFile)
{
    public override RuleInfo Info { get; } = new(
        "PQ003", Categories.Model, Severity.Warning,
        "consulta que lê arquivo deste computador", "consultas que leem arquivos deste computador",
        "Nenhuma consulta lê de um caminho escrito deste computador",
        "Em outro computador o caminho não existe, e a consulta falha. Depois de publicado, o serviço do Power BI só alcança o arquivo por um gateway que veja essa pasta.",
        "Leve o arquivo para o SharePoint ou o OneDrive e use o conector da nuvem, ou para uma pasta de rede que o gateway veja. Unidade mapeada (Z:) não funciona no gateway. Se o relatório só é usado neste computador, ignore com esse motivo.",
        Population: RulePopulation.FileQueries, ReadsQueries: true);

    protected override string Say(QueryHit hit) => hit.Step is null ? "caminho escrito na consulta" : $"caminho escrito {At(hit.Step)}";
}

/// <summary>PQ004: the path of this computer is in a parameter. One finding, not one for each query that uses it.</summary>
public sealed class LocalPathParameter() : QueryRule(QueryHitKind.LocalPathParameter)
{
    public override RuleInfo Info { get; } = new(
        "PQ004", Categories.Model, Severity.Info,
        "parâmetro com pasta deste computador", "parâmetros com pasta deste computador",
        "Nenhum parâmetro aponta para uma pasta deste computador",
        "O parâmetro ajuda, porque o caminho muda num lugar só. Mas ele ainda aponta para este computador: outra pessoa precisa trocar o valor, e a atualização publicada depende de um gateway que veja a pasta.",
        "Troque o valor por uma pasta de rede que o gateway veja, ou leve os arquivos para o SharePoint ou o OneDrive.",
        Population: RulePopulation.QueryParameters, ReadsQueries: true);

    protected override string Say(QueryHit hit) => "usado para ler arquivos";
}

/// <summary>PQ005: a query that loads nothing and that no other query uses.</summary>
public sealed class UnusedQuery : Rule
{
    public override RuleInfo Info { get; } = new(
        "PQ005", Categories.Model, Severity.Info,
        "consulta sem carga que ninguém usa", "consultas sem carga que ninguém usa",
        "Toda consulta sem carga é usada por outra",
        "A consulta não carrega uma tabela e nenhuma outra depende dela. Quem abrir o Editor do Power Query vai gastar tempo tentando entender para que serve.",
        "Confira no Editor do Power Query, em Exibir › Dependências da Consulta. Se for sobra, exclua.",
        Kind: FindingKind.Improvement, Population: RulePopulation.UnloadedQueries, ReadsQueries: true);

    public override IEnumerable<Finding> Evaluate(RuleContext ctx)
    {
        var candidates = Candidates(ctx).ToList();
        var used = ctx.Queries.SelectMany(q => q.Uses).ToHashSet(StringComparer.Ordinal);
        return candidates.Where(q => !used.Contains(q.Name)).Select(q => Hit(Query(q), "nenhuma consulta usa"));
    }

    /// <summary>None when some query could use any other without the tool seeing it.</summary>
    internal static IEnumerable<QueryFacts> Candidates(RuleContext ctx) =>
        ctx.Queries.Any(q => !q.IsReadable || q.MayUseAny) ? [] : ctx.Queries.Where(q => q is { Kind: QueryKind.Unloaded, IsUsedByTables: false });

    private static ObjectRef Query(QueryFacts q) => QueryRule.Query(q);
}
