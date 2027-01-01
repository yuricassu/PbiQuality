using System.Reflection;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;

namespace PbiQuality.Tests.PowerQuery;

public class QuerySetReaderTests
{
    private const string Meta = " meta [IsParameterQuery=true, Type=\"Text\", IsParameterQueryRequired=true]";

    private static QueryFacts One(string m, params QueryText[] others) => QuerySetReader.Read([new QueryText("q", m), .. others])[0];
    private static string Let(string value) => $"let Fonte = {value}\n in Fonte";
    private static IEnumerable<QueryHitKind> Kinds(string m, params QueryText[] others) => One(m, others).Hits.Select(h => h.Kind);

    [Fact]
    public void Steps_are_the_ones_of_the_outer_let()
    {
        var q = One("""
            // começo
            let
                Fonte = Table.FromRecords({[Valor com espaço = 1, in = 2, let = 3]}),
                #"Colunas Removidas" = let a = 1, b = {2, 3} in Table.RemoveColumns(Fonte, {"x"}),
                Fim = Table.SelectRows(#"Colunas Removidas", each if [Valor com espaço] > 1 then true else [in] <> null)
            in
                Fim
            """);

        Assert.True(q.IsReadable);
        Assert.Equal([(1, "Fonte"), (2, "Colunas Removidas"), (3, "Fim")], q.Steps.Select(s => (s.Number, s.Name!)));
        Assert.Empty(q.Hits);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("// só comentário")]
    [InlineData("let a = \"x in a")]
    [InlineData("let a = (1 in a")]
    [InlineData("let a = 1")]
    [InlineData("a)")]
    [InlineData("{1]")]
    [InlineData("#!\"erro\"")]
    public void What_does_not_close_or_is_empty_is_not_readable(string? m)
    {
        var q = QuerySetReader.Read([new QueryText("q", m)])[0];
        Assert.False(q.IsReadable);
        Assert.Empty(q.Hits);
    }

    [Theory]
    [InlineData(QueryKind.Parameter, "\"x\"" + Meta)]
    [InlineData(QueryKind.Function, "(x as text, optional y as nullable number) as nullable text => x")]
    [InlineData(QueryKind.Function, "let Fonte = (p) => let a = p in a in Fonte")]
    [InlineData(QueryKind.Function, "each _ + 1")]
    [InlineData(QueryKind.Unloaded, "let a = 1 in a")]
    [InlineData(QueryKind.Unloaded, "(1 + 2)")]
    public void Kind(QueryKind kind, string m) => Assert.Equal(kind, One(m).Kind);

    [Theory]
    [InlineData("Excel.Workbook(File.Contents(p))", QuerySourceKind.Excel)]
    [InlineData("Csv.Document(Web.Contents(\"https://a\"))", QuerySourceKind.Csv, QuerySourceKind.Web)]
    [InlineData("Sql.Database(\"s\", \"b\")", QuerySourceKind.SqlServer)]
    [InlineData("Table.FromRows(Json.Document(Binary.Decompress(Binary.FromText(\"i45W\", BinaryEncoding.Base64), Compression.Deflate)))", QuerySourceKind.Typed)]
    [InlineData("#table({\"a\"}, {{1}})", QuerySourceKind.Typed)]
    [InlineData("File.Contents(p)", QuerySourceKind.File)]
    [InlineData("Table.Combine({a, b})")]
    public void Sources(string value, params QuerySourceKind[] expected) => Assert.Equal(expected, One(Let(value)).Sources);

    [Fact]
    public void Uses_other_queries_but_not_its_own_steps_nor_fields()
    {
        var others = new[] { "Vendas", "Base limpa", "Fonte", "Campo", "SoTexto" }.Select(n => new QueryText(n, "1")).ToArray();
        var q = One("let Fonte = Table.Combine({Vendas, #\"Base limpa\"}), x = Fonte[Campo], y = \"SoTexto\" in x", others);
        Assert.Equal(["Vendas", "Base limpa"], q.Uses);
        Assert.False(q.MayUseAny);
        Assert.True(One("Record.Field(#shared, \"Vendas\")").MayUseAny);
    }

    [Fact]
    public void The_function_of_combine_files_uses_the_query_it_came_from()
    {
        var all = QuerySetReader.Read([
            new QueryText("Transformar Arquivo", "let Fonte = (Parâmetro1) => Csv.Document(Parâmetro1) in Fonte")
            { Attributes = "[ FunctionQueryBinding = \"{\"\"exemplarFormulaName\"\":\"\"Transformar Arquivo de Amostra\"\"}\" ]" },
            new QueryText("Transformar Arquivo de Amostra", "let Fonte = Csv.Document(Parâmetro1) in Fonte"),
        ]);
        Assert.Equal(["Transformar Arquivo de Amostra"], all[0].Uses);
    }

    [Theory]
    [InlineData("Odbc.DataSource(\"driver={x};server=s;uid=u;pwd=S3gredo;\")", SecretPlace.ConnectionText)]
    [InlineData("OleDb.DataSource(\"Provider=x; Password = S3gredo\")", SecretPlace.ConnectionText)]
    [InlineData("Web.Contents(\"https://a/b?x=1&api_key=S3gredo\")", SecretPlace.Address)]
    [InlineData("Web.Contents(\"https://a/b?sig=S3gredo\" & \"&x=1\")", SecretPlace.Address)]
    [InlineData("Web.Contents(\"https://ana:S3gredo@a/b\")", SecretPlace.Address)]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Authorization=\"Bearer S3gredo\"]])", SecretPlace.Field)]
    [InlineData("Web.Contents(\"https://a\", [Query=[api_key=\"S3gredo\"]])", SecretPlace.Field)]
    [InlineData("Web.Contents(\"https://a\", [Headers=[#\"x-api-key\"=\"S3gredo\"]])", SecretPlace.Field)]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Client Secret=\"S3gredo\"]])", SecretPlace.Field)]
    [InlineData("Record.FromList({\"Bearer eyJhbGciOi12\"}, {\"Authorization\"})", SecretPlace.Field)]
    [InlineData("Odbc.DataSource(\"Driver={SQL Server};Uid=ana;Pwd={S3;gredo};\")", SecretPlace.ConnectionText)]
    [InlineData("Web.Contents(\"https://a/b?key=S3gredo-S3gredo-S3gredo-S3gredo-S3gredo\")", SecretPlace.Address)]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Authorization=\"Basic \" & Binary.ToText(Text.ToBinary(\"ana:S3gredo\"), 0)]])", SecretPlace.Field)]
    [InlineData("Web.Contents(\"https://a\", [Query=[key=\"S3gredo-S3gredo-S3gredo-S3gredo-S3gredo\"]])", SecretPlace.Field)]
    [InlineData("1 // Password=S3gredo", SecretPlace.Comment)]
    [InlineData("1 /* api_key = \"S3gredo\" */", SecretPlace.Comment)]
    [InlineData("1 // era https://ana:S3gredo@a/b", SecretPlace.Comment)]
    [InlineData("1 // Authorization: Bearer eyJhbGciOi12", SecretPlace.Comment)]
    [InlineData("1 // Authorization: Basic YW5hOlMzZ3JlZG8=", SecretPlace.Comment)]
    public void Secrets_are_found(string value, SecretPlace place)
    {
        var hit = Assert.Single(One(Let(value)).Hits);
        Assert.Equal((QueryHitKind.Secret, place), (hit.Kind, hit.Place));
        if (place != SecretPlace.Comment) Assert.Equal("Fonte", hit.Step!.Name);
    }

    [Theory]
    [InlineData("Value.NativeQuery(b, \"select * from u where senha = @p#(lf)and token = 'x'\")")]
    [InlineData("Odbc.Query(\"dsn=x\", \"select a from b where a=1;pwd=c.pwd\")")]
    [InlineData("Odbc.DataSource(\"server=s;pwd=\" & Senha)")]
    [InlineData("Odbc.DataSource(\"server=s;pwd=;uid=a\")")]
    [InlineData("Odbc.DataSource(\"server=s;pwd={0};password=****;senha=<senha>;token=?\")")]
    [InlineData("Web.Contents(\"https://a\", [Query=[api_key=Chave, pageToken=\"abc123\", token=\"\"]])")]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Authorization=\"Bearer \" & Chave]])")]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Authorization=\"SUA_SENHA\", token=\"xxx\"]])")]
    [InlineData("Table.SelectRows(a, each [senha] = \"abc123\" and [b] <> \"token=\")")]
    [InlineData("Table.AddColumn(a, \"senha\", each \"Basic information\")")]
    [InlineData("if senha = \"abc123\" then 1 else 2")]
    [InlineData("Web.Contents(\"https://a/?pageToken=abc123&key_count=2\")")]
    [InlineData("1 // trocar a senha = combinar com a TI")]
    [InlineData("1 // Authorization = \"Bearer \" & token")]
    [InlineData("1 // Odbc.DataSource(\"dsn=x;pwd=\" & Senha, [Timeout=\"1\"])")]
    [InlineData("1 // api_key=Outra")]
    [InlineData("1 // abre https://a:8080/b e usa basic information-2024")]
    [InlineData("1 // https://ana:<senha>@a/b")]
    public void What_only_looks_like_a_secret_is_not(string value) =>
        Assert.DoesNotContain(QueryHitKind.Secret, QuerySetReader.Read([new QueryText("a", Let(value)), new QueryText("Outra", "1")])[0].Hits.Select(h => h.Kind));

    [Theory]
    [InlineData("$3nh4Forte!", true)]
    [InlineData("@Dm1n2024", true)]
    [InlineData("<abc", true)]
    [InlineData("[a1b2", true)]
    [InlineData(":x9!y", true)]
    [InlineData("?a1", true)]
    [InlineData("minha_senha2024", true)]
    [InlineData("?", false)]
    [InlineData("@p", false)]
    [InlineData(":p1", false)]
    [InlineData("{0}", false)]
    [InlineData("{senha}", false)]
    [InlineData("<sua senha>", false)]
    [InlineData("[senha]", false)]
    [InlineData("${senha}", false)]
    [InlineData("%SENHA%", false)]
    [InlineData("****", false)]
    [InlineData("xxx", false)]
    [InlineData("null", false)]
    [InlineData("SUA_SENHA", false)]
    [InlineData("$senha", false)]
    [InlineData("$password", false)]
    [InlineData("$(senha)", false)]
    [InlineData("$env:SENHA", false)]
    [InlineData("$1", false)]
    [InlineData(":1", false)]
    [InlineData("<<senha>>", false)]
    [InlineData("@senha2_prod", false)]
    [InlineData("#{0}", false)]
    [InlineData("#[Senha]", false)]
    [InlineData("$enha#2024", true)]
    [InlineData("$senha2024", true)]
    [InlineData("$enha", true)]
    [InlineData("$(senha)9x", true)]
    [InlineData("<<senha>>9x", true)]
    [InlineData("#Senha!9", true)]
    public void Only_a_whole_placeholder_is_not_a_password(string value, bool isSecret)
    {
        foreach (var m in new[] { Let($"Odbc.DataSource(\"dsn=x;pwd={value};uid=a\")"), Let($"[Password=\"{value}\"]") })
            Assert.Equal(isSecret, QuerySetReader.Read([new QueryText("a", m)])[0].Hits.Any(h => h.Kind == QueryHitKind.Secret));
    }

    [Theory]
    [InlineData("select * from t where obs like '%;senha=%'", false)]
    [InlineData("-- d'agua;token=t.token\nselect 1 where a = 'b'", false)]
    [InlineData("/* it's;token=t.token */ select 1 where a = 'b'", false)]
    [InlineData("select 1 -- d'agua\nfrom openrowset('p', 'Server=x;Pwd=Zq7-Lamb9', 'q')", true)]
    [InlineData("-- dsn=x;pwd=Zq7-Lamb9\nselect 1", true)]
    [InlineData("-- d'agua\nselect * from openrowset('p', 'Server=x;Pwd=Zq7-Lamb9', 'q')", true)]
    [InlineData("OPEN SYMMETRIC KEY k DECRYPTION BY PASSWORD = 'Zq7-Lamb9'; SELECT 1", true)]
    [InlineData("CREATE USER a IDENTIFIED BY 'Zq7-Lamb9'", true)]
    [InlineData("CREATE LOGIN a WITH PASSWORD = 'Zq7-Lamb9'", true)]
    [InlineData("OPEN SYMMETRIC KEY k DECRYPTION BY PASSWORD = '<senha>'", false)]
    [InlineData("select 1 from t where senha = 'x1' and password = 'y2'", false)]
    [InlineData("{'user': 'ana', 'password': 'Zq7-Lamb9'}", true)]
    [InlineData("{'user': 'ana', 'password': '@p'}", false)]
    public void In_sql_only_a_connection_is_a_secret(string sql, bool isSecret) =>
        Assert.Equal(isSecret, QuerySetReader.Read([new QueryText("a", Let($"Sql.Database(\"s\", \"b\", [Query=\"{sql}\"])"))])[0].Hits.Any(h => h.Kind == QueryHitKind.Secret));

    [Theory]
    [InlineData("dsn=x;pwd=$", "senha", "9")]
    [InlineData("", "/* ", "")]
    [InlineData("-- a", ";pwd=t.token", "\nselect 1")]
    public void No_text_takes_forever(string start, string piece, string end)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        QuerySetReader.Read([new QueryText("a", Let($"F(\"{start}{string.Concat(Enumerable.Repeat(piece, 800_000 / piece.Length))}{end}\")"))]);
        Assert.True(watch.ElapsedMilliseconds < 5_000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("ChaveAcesso", "35240112345678000199550010000012341000012349", false)]
    [InlineData("ChaveAcessoNFe", "chNFe", false)]
    [InlineData("Coluna Chave Acesso", "infNFe", false)]
    [InlineData("ChaveApi", "Zq7-Lamb9", true)]
    [InlineData("AccessKey", "Zq7-Lamb9", true)]
    public void The_key_of_an_invoice_is_not_a_password(string name, string value, bool isSecret) =>
        Assert.Equal(isSecret, QuerySetReader.Read([new QueryText(name, $"\"{value}\" meta [IsParameterQuery=true]")])[0].Hits.Any(h => h.Kind == QueryHitKind.Secret));

    [Theory]
    [InlineData("10.0.0.5")]
    [InlineData("srv01.empresa.local")]
    [InlineData("ana@empresa")]
    public void A_step_named_after_a_computer_has_no_name(string step)
    {
        Assert.Null(QuerySetReader.Read([new QueryText("a", $"let #\"{step}\" = 1 in 1")])[0].Steps[0].Name);
        Assert.Equal("Tipo Alterado 1.2", QuerySetReader.Read([new QueryText("a", "let #\"Tipo Alterado 1.2\" = 1 in 1")])[0].Steps[0].Name);
    }

    [Theory]
    [InlineData("type table [a = text, optional b = number]")]
    [InlineData("Fonte{[Name=\"x\",Kind=\"Sheet\"]}[Data]")]
    [InlineData("try x catch (e) => 1")]
    [InlineData("@Fonte")]
    [InlineData("x{0}?")]
    [InlineData("each [Valor in loco]")]
    public void Hard_forms_are_read_without_inventing_a_use(string value)
    {
        var facts = QuerySetReader.Read([new QueryText("a", $"let Fonte = {value} in Fonte"), new QueryText("Name", "1"), new QueryText("Data", "1"), new QueryText("b", "1")])[0];
        Assert.True(facts.IsReadable);
        Assert.Empty(facts.Uses);
    }

    [Fact]
    public void Steps_cited_many_times_are_followed_once()
    {
        var steps = Enumerable.Range(1, 5).Select(i => $"p{i} = {string.Join("&", Enumerable.Repeat($"p{i - 1}", 40))}");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        QuerySetReader.Read([new QueryText("a", $"let p0 = \"x\", {string.Join(", ", steps)}, Fonte = File.Contents(p5), W = Web.Contents(p5) in Fonte")]);
        Assert.True(watch.ElapsedMilliseconds < 5000);
    }

    [Fact]
    public void A_query_without_text_is_not_readable() => Assert.False(QuerySetReader.Read([new QueryText("a", null)])[0].IsReadable);

    [Theory]
    [InlineData("SenhaApi", "S3gredo", true)]
    [InlineData("api_token", "S3gredo", true)]
    [InlineData("API KEY", "S3gredo", true)]
    [InlineData("ChaveApi", "S3gredo", true)]
    [InlineData("SenhaApi", "", false)]
    [InlineData("SenhaApi", "<senha>", false)]
    [InlineData("TokenUrl", "https://a/token", false)]
    [InlineData("UsaSenha", "true", false)]
    [InlineData("Chave", "id_cliente", false)]
    [InlineData("MaxTokens", "4096", false)]
    [InlineData("PageToken", "25", false)]
    [InlineData("Token", "123456789012", true)]
    [InlineData("SenhaApi", "4096", true)]
    [InlineData("Servidor", "S3gredo", false)]
    public void A_parameter_with_the_name_of_a_secret(string name, string value, bool expected)
    {
        var hits = QuerySetReader.Read([new QueryText(name, $"\"{value}\"{Meta}")])[0].Hits;
        Assert.Equal(expected, hits.Any(h => h == new QueryHit(QueryHitKind.Secret, null, SecretPlace.ParameterValue)));
    }

    [Theory]
    [InlineData("SenhaApi", "List={\"\", \"S3gredo\"}, DefaultValue=\"\"", true)]
    [InlineData("SenhaApi", "DefaultValue=\"S3gredo\"", true)]
    [InlineData("SenhaApi", "List={\"\", \"<senha>\"}", false)]
    [InlineData("Servidor", "List={\"homologacao\", \"producao\"}", false)]
    public void What_a_parameter_offers_may_be_a_password_too(string name, string options, bool expected)
    {
        var hits = QuerySetReader.Read([new QueryText(name, $"\"\" meta [IsParameterQuery=true, {options}, Type=\"Text\"]")])[0].Hits;
        Assert.Equal(expected ? [new QueryHit(QueryHitKind.Secret, null, SecretPlace.ParameterOptions)] : [], hits);
    }

    [Theory]
    [InlineData("Usa api_key=S3gredo", null, true)]
    [InlineData(null, "[ Description = \"usar pwd=S3gredo\" ]", true)]
    [InlineData("Usa api_key=<chave>, a senha: peça para a Ana", null, false)]
    [InlineData("Vendas do SIG (SIG=Sistema de Informação Gerencial)", null, false)]
    [InlineData("token=identificador do cliente", null, false)]
    [InlineData("token=a1b2c3d4", null, true)]
    [InlineData("Lê https://a/b?sig=S3gredo", null, true)]
    [InlineData("Lê https://ana:S3gredo@a/b", null, true)]
    [InlineData("Usa api_key=ChaveApi", "[ FunctionQueryBinding = \"{\"\"exemplarFormulaName\"\":\"\"a\"\"}\" ]", false)]
    public void The_description_of_a_query_may_have_a_password(string? description, string? attributes, bool expected)
    {
        var hits = QuerySetReader.Read([new QueryText("a", "1") { Description = description, Attributes = attributes }, new QueryText("ChaveApi", "1")])[0].Hits;
        Assert.Equal(expected ? [new QueryHit(QueryHitKind.Secret, null, SecretPlace.Description)] : [], hits);
    }

    [Fact]
    public void What_an_incremental_refresh_asks_has_a_place_of_its_own_and_must_be_readable()
    {
        QueryFacts With(string polling) => QuerySetReader.Read([new QueryText("a", "1") { Polling = polling }])[0];
        Assert.Equal([new QueryHit(QueryHitKind.Secret, null, SecretPlace.ChangeDetection)], With("let a = Odbc.DataSource(\"dsn=x;pwd=S3gredo\") in a").Hits);
        Assert.Equal((0, true), (With("let a = File.Contents(\"C:\\a\") in a").Hits.Count, With("1").IsReadable));
        Assert.False(With("let a = (").IsReadable);
    }

    [Theory]
    [InlineData("Excel.Workbook(File.Contents(\"C:\\Users\\ana\\a.xlsx\"))", true)]
    [InlineData("Folder.Files(\"z:/dados\")", true)]
    [InlineData("File.Contents(\"C:\\dados\\\" & Nome)", true)]
    [InlineData("File.Contents(\"\\\\servidor\\pasta\\a.csv\")", false)]
    [InlineData("Table.SelectRows(a, each [Folder Path] = \"C:\\dados\\\")", false)]
    [InlineData("Text.Replace(a, \"C:\\dados\", \"\")", false)]
    [InlineData("1 // File.Contents(\"C:\\a.xlsx\")", false)]
    [InlineData("File.Contents(\"C:\")", false)]
    public void Local_files(string value, bool expected) => Assert.Equal(expected, Kinds(Let(value)).Contains(QueryHitKind.LocalFile));

    [Fact]
    public void A_path_kept_in_a_step_counts_and_says_the_step_that_reads_it()
    {
        var hit = Assert.Single(One("let Pasta = \"C:\\dados\\\", Arq = Pasta & \"a.csv\", Fonte = Csv.Document(File.Contents(Arq)) in Fonte").Hits);
        Assert.Equal((QueryHitKind.LocalFile, "Fonte"), (hit.Kind, hit.Step!.Name));
    }

    [Fact]
    public void A_parameter_with_a_path_is_told_once_and_only_when_a_file_is_read_from_it()
    {
        var all = QuerySetReader.Read([
            new QueryText("Pasta", "\"C:\\dados\"" + Meta),
            new QueryText("Outra", "\"D:\\nada\"" + Meta),
            new QueryText("a", Let("File.Contents(Pasta & \"\\a.csv\")")),
            new QueryText("b", "let Arq = Pasta & \"\\b.csv\", Fonte = File.Contents(Arq) in Fonte"),
            new QueryText("c", Let("Text.Length(Outra)")),
        ]);
        Assert.Equal([QueryHitKind.LocalPathParameter], all[0].Hits.Select(h => h.Kind));
        Assert.All(all.Skip(1), q => Assert.Empty(q.Hits));
    }

    [Theory]
    [InlineData("Web.Contents(\"https://a/\" & Text.From([id]))", true)]
    [InlineData("Web.Contents(\"https://a/\" & Outra)", true)]
    [InlineData("Web.Contents([Url])", true)]
    [InlineData("Web.Contents(\"https://a/\" & Date.ToText(DateTime.LocalNow()))", true)]
    [InlineData("Web.Contents(\"https://a\", [RelativePath=\"v1/\" & Text.From([id]), Query=[p=Outra]])", false)]
    [InlineData("Web.Contents(Servidor & \"/v1\")", false)]
    [InlineData("Web.Contents(Text.Combine({\"https://a\", Servidor}, \"/\"))", false)]
    public void Addresses(string value, bool expected)
    {
        var others = new[] { new QueryText("Servidor", "\"https://a\"" + Meta), new QueryText("Outra", "let a = 1 in a") };
        Assert.Equal(expected, Kinds(Let(value), others).Contains(QueryHitKind.DynamicAddress));
    }

    [Theory]
    [InlineData("let base = \"https://a\", Fonte = Web.Contents(base & \"/v1\") in Fonte", false)]
    [InlineData("let id = Outra{0}[id], Fonte = Web.Contents(\"https://a/\" & id) in Fonte", true)]
    [InlineData("(pagina) => Web.Contents(\"https://a?p=\" & pagina)", true)]
    [InlineData("(url) => Web.Contents(url)", false)]
    public void Addresses_through_steps_and_arguments(string m, bool expected) => Assert.Equal(expected, Kinds(m).Contains(QueryHitKind.DynamicAddress));

    [Fact]
    public void A_step_named_after_a_folder_has_no_name()
    {
        var q = One("let Fonte = Folder.Files(p), #\"C:\\Users\\ana\\_a xlsx\" = Fonte{0}[Content], #\"https://a/b\" = 1, Fim = 1 in Fim");
        Assert.Equal(["Fonte", null, null, "Fim"], q.Steps.Select(s => s.Name));
    }

    [Fact]
    public void The_partitions_of_a_table_are_one_query()
    {
        var q = Assert.Single(QuerySetReader.Read([new QueryText("Vendas", Let("Sql.Database(\"a\",\"b\")"), Let("File.Contents(\"C:\\a.csv\")")) { IsLoaded = true, Mode = "Import" }]));
        Assert.Equal((QueryKind.Table, "Import", true), (q.Kind, q.Mode, q.IsReadable));
        Assert.Equal([QueryHitKind.LocalFile], q.Hits.Select(h => h.Kind));
    }

    [Fact]
    public void Nothing_written_in_a_query_can_come_out()
    {
        const string canary = "CANARIO7";
        string[] queries =
        [
            $"let #\"C:\\{canary}\\a\" = File.Contents(\"C:\\{canary}\\a.xlsx\"), b = Sql.Database(\"{canary}\", \"{canary}\") in b // pwd={canary}",
            $"\"{canary}\"{Meta}", $"Odbc.DataSource(\"pwd={canary};server={canary}\")", $"Web.Contents(\"https://{canary}/\" & x, [Headers=[Authorization=\"Bearer {canary}\"]])",
            $"let a = \"{canary}", $"{canary} $ {canary}",
        ];
        var inputs = queries.Select((m, i) => new QueryText($"senha{i}", m) { Attributes = canary }).ToList();
        var facts = QuerySetReader.Read(inputs);

        Assert.Contains(facts, f => f.Hits.Count > 0);
        Assert.DoesNotContain(canary, System.Text.Json.JsonSerializer.Serialize(facts) + System.Text.Json.JsonSerializer.Serialize(inputs) + string.Concat(facts) + string.Concat(inputs));
        var exposed = typeof(QueryText).Assembly.GetExportedTypes().Where(t => t.Namespace == "PbiQuality.PowerQuery");
        Assert.Equal(["LineEnds", "MaskedFile", "MaskedLine", "MaskedProject", "ProjectText", "ProjectTextMask", "QuerySetReader", "QueryText"], exposed.Select(t => t.Name).Order());
        Assert.Equal(["Group", "IsIncremental", "IsKnownFunction", "IsLoaded", "IsUsedByTables", "LineageTag", "Mode", "Name", "Partitions"],
            typeof(QueryText).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetMethod?.IsPublic == true).Select(p => p.Name).Order());
    }
}
