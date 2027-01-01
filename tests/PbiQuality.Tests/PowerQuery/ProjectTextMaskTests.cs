using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.AnalysisServices.Tabular;
using PbiQuality.Core.Model;
using PbiQuality.PowerQuery;

namespace PbiQuality.Tests.PowerQuery;

/// <summary>The models are written by the library of Microsoft, from invented queries. No password here is real.</summary>
public class ProjectTextMaskTests
{
    private const string Dots = "••••";
    private const string Unread = "Esta consulta não pôde ser lida e pode ter uma senha. O texto não é mostrado.";
    private const string OldSource = "Fonte de dados antiga, que pode ter uma senha. O conteúdo não é mostrado.";
    private const string Meta = " meta [IsParameterQuery=true, Type=\"Text\", IsParameterQueryRequired=true]";

    public static TheoryData<string> Formats => new() { "tmdl", "bim" };

    private static MaskedProject Hide(params ProjectText[] files) => Hide(CancellationToken.None, files);
    private static MaskedProject Hide(CancellationToken ct, params ProjectText[] files)
    {
        var (before, after) = ProjectTextMask.Hide(files, [], ct);
        Assert.Empty(after.Files);
        Assert.Equal(files.Select(f => f.Path), before.Files.Select(f => f.Path));
        foreach (var (file, masked) in files.Zip(before.Files))
            if (masked.HiddenReason is null) Assert.Equal(file.Text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n').Length, masked.Lines.Count);
            else Assert.Empty(masked.Lines);
        return before;
    }

    private static string TextOf(MaskedFile file) => string.Join('\n', file.Lines.Select(l => l.Text));
    private static string TextOf(MaskedProject project) => string.Join('\n', project.Files.Select(TextOf));
    private static string One(string path, string text) => TextOf(Assert.Single(Hide(new ProjectText(path, text)).Files));

    private static Database Model(params (string Name, string M)[] queries)
    {
        var model = new Model { Name = "Model" };
        foreach (var (name, m) in queries) model.Expressions.Add(new NamedExpression { Name = name, Kind = ExpressionKind.M, Expression = m });
        return new Database("Teste") { CompatibilityLevel = 1600, Model = model };
    }

    private static Table TableOf(string name, string m)
    {
        var table = new Table { Name = name };
        table.Columns.Add(new DataColumn { Name = "A", DataType = DataType.String, SourceColumn = "A" });
        table.Partitions.Add(new Partition { Name = "p", Mode = ModeType.Import, Source = new MPartitionSource { Expression = m } });
        return table;
    }

    private static ProjectText[] Write(Database database, string format)
    {
        const string folder = "Vendas.SemanticModel/";
        if (format == "bim") return [new(folder + "model.bim", JsonSerializer.SerializeDatabase(database, new SerializeOptions { SplitMultilineStrings = true, IgnoreTimestamps = true }))];
        var target = Path.Combine(Path.GetTempPath(), "PbiQuality.Tests", Path.GetRandomFileName());
        try
        {
            TmdlSerializer.SerializeDatabaseToFolder(database, target);
            return [.. Directory.GetFiles(target, "*.tmdl", SearchOption.AllDirectories).Order().Select(f => new ProjectText(folder + "definition/" + Path.GetRelativePath(target, f).Replace('\\', '/'), File.ReadAllText(f)))];
        }
        finally { if (Directory.Exists(target)) Directory.Delete(target, true); }
    }

    private static MaskedProject HideModel(Database database, string format)
    {
        var project = Hide(Write(database, format));
        Assert.All(project.Files, f => Assert.Null(f.HiddenReason));
        return project;
    }

    /// <summary>A password in each place of the criterion, all different. The words are not looked for in the other files: each has to be found where it is.</summary>
    private static Database Planted(Func<int, string> secret)
    {
        string S(int i) => secret(i);
        var database = Model(
            ("SenhaApi", $"\"{S(0)}\" meta [IsParameterQuery=true, List={{\"{S(1)}\", \"{S(2)}\"}}, DefaultValue=\"{S(3)}\", Type=\"Text\", IsParameterQueryRequired=true]"),
            ("fn 'x'", $"""
                let
                    // Password="{S(4)}"
                    /* antes era
                       pwd={S(5)}
                    */
                    Fonte = Web.Contents("https://x.example/a?api_key={S(6)}&sig={S(7)}", [Headers=[Authorization="Bearer {S(8)}"]]),
                    #"https://ana:{S(9)}@x.example" = "a""b#(lf);pwd={S(10)};server=b",
                    Duas = Odbc.DataSource("Uid=a;Pwd={S(11)};Pwd = {S(12)} ;x=1"),
                    Basic = "Basic " & Binary.ToText(Text.ToBinary("ana:{S(13)}"), 0)
                in
                    #"https://ana:{S(9)}@x.example"
                """));
        var table = TableOf("T 1", $"let\r\n\tFonte = \"```\",\r\n\tB = \"linha1\r\n   linha2;pwd={S(14)}\r\n \"  \r\nin\r\n\tB\r\n");
        table.Description = $"O que foi vendido\nPassword={S(15)} e api_key={S(16)}\nFim";
        table.Annotations.Add(new Annotation { Name = "Nota", Value = $"x\npwd={S(17)}" });
        table.Annotations.Add(new Annotation { Name = "Password", Value = S(18) });
        table.Annotations.Add(new Annotation { Name = "Json", Value = $"{{\"a\":[1,{{\"password\":\"{S(19)}\"}}],\"b\":\"Server=a;Pwd = {S(20)}\"}}" });
        table.Measures.Add(new Measure { Name = "M 'a'", Expression = $"VAR a = \"Server=x;Pwd={S(21)};\"\nRETURN\n    a // pwd={S(22)}", Description = $"token usado: https://ana:{S(23)}@a/b" });
        table.RefreshPolicy = new BasicRefreshPolicy
        {
            SourceExpression = $"let\n    A = Odbc.DataSource(\"dsn=x;pwd={S(24)}\")\nin\n    A", PollingExpression = $"let A = \"dsn=x;pwd={S(25)}\" in A",
            IncrementalGranularity = RefreshGranularityType.Day, IncrementalPeriods = 1, RollingWindowGranularity = RefreshGranularityType.Year, RollingWindowPeriods = 1,
        };
        database.Model.Tables.Add(table);
        database.Model.Expressions["fn 'x'"].MAttributes = $"[ Description = \"usar pwd={S(26)}\" ]";
        database.Model.Expressions["SenhaApi"].Description = $"Usa api_key={S(27)}";
        database.Model.DataSources.Add(new ProviderDataSource
        {
            Name = $"antiga {S(28)}", Description = $"do servidor {S(29)}", ConnectionString = $"Data Source=s;Password={S(30)}", Provider = "System.Data.SqlClient", Password = S(31),
        });
        return database;
    }

    private const int Places = 32;

    [Theory]
    [MemberData(nameof(Formats))]
    public void No_planted_password_is_shown(string format)
    {
        static string Word(int i) => "zq" + (char)('a' + i / 26) + (char)('a' + i % 26) + "qz"; // plain: hidden only where it is recognized
        var words = Enumerable.Range(0, Places).Select(Word).ToList();
        var source = string.Concat(Write(Planted(Word), format).Select(f => f.Text));
        Assert.All(words.Where(w => !source.Contains(w)), w => Assert.Contains(w, words[30..])); // the library does not write the passwords of an old source

        var shown = TextOf(HideModel(Planted(Word), format));
        Assert.Empty(words.Where(shown.Contains));
        Assert.Contains(OldSource, shown);
        Assert.Contains("IsParameterQueryRequired=true", shown);
        Assert.Contains("https://x.example/a?api_key=••••&sig=••••", shown);
        Assert.Contains("O que foi vendido", shown);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Passwords_with_signs_are_hidden_to_the_end(string format)
    {
        var shown = TextOf(HideModel(Planted(i => $"S3gr{i}!zz,cv)z{i}z"), format));
        Assert.DoesNotContain("S3gr", shown);
        Assert.DoesNotContain("zz", shown);
        Assert.DoesNotContain("cv)", shown);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Only_the_password_changed(string format)
    {
        var (before, after) = ProjectTextMask.Hide(Write(Planted(i => $"Antes{i:00}"), format), Write(Planted(i => $"Depois{i:00}x"), format), CancellationToken.None);
        Assert.Equal(TextOf(before), TextOf(after));
        var lines = before.Files.SelectMany(f => f.Lines).Zip(after.Files.SelectMany(f => f.Lines)).ToList();
        Assert.True(lines.Count(l => l.First.SecretMark is not null) > 20);
        Assert.All(lines.Where(l => l.First.SecretMark is null), l => Assert.Null(l.Second.SecretMark));
        Assert.All(lines.Where(l => l.First.SecretMark is not null && l.First.Text.Contains("pwd=••••")), l => Assert.NotEqual(l.First.SecretMark, l.Second.SecretMark));

        var same = ProjectTextMask.Hide(Write(Planted(i => $"Antes{i:00}"), format), Write(Planted(i => $"Antes{i:00}"), format), CancellationToken.None);
        Assert.Equal(same.Before.Files.SelectMany(f => f.Lines), same.After.Files.SelectMany(f => f.Lines));
        Assert.DoesNotContain("Antes", string.Concat(before.Files.SelectMany(f => f.Lines).Select(l => l.SecretMark)));
    }

    /// <summary>The same list of the tests of the rules, and forms that need more than the place that a rule recognized.</summary>
    [Theory]
    [InlineData("Odbc.DataSource(\"driver={x};server=s;uid=u;pwd=girassol;\")")]
    [InlineData("OleDb.DataSource(\"Provider=x; Password = girassol\")")]
    [InlineData("OleDb.DataSource(\"Provider=x; Password = girassol amarelo ; x=1\")")]
    [InlineData("OleDb.DataSource(\"Provider=x;Jet OLEDB:Database Password=girassol\")")]
    [InlineData("OleDb.DataSource(\"Provider=x;Password='girassol;amarelo'\")")]
    [InlineData("OleDb.DataSource(\"Provider=x;Password=\"\"girassol;amarelo\"\";y=1\")")]
    [InlineData("OleDb.DataSource(\"Provider=x;Password=a&girassol\")")]
    [InlineData("Web.Contents(\"https://a/b?x=1&api_key=girassol\")")]
    [InlineData("Web.Contents(\"https://a/b?sig=girassol\" & \"&x=1\")")]
    [InlineData("Web.Contents(\"https://ana:girassol@a/b\")")]
    [InlineData("Web.Contents(\"https://ana:gira@girassol@a/b\")")]
    [InlineData("Web.Contents(\"ftp://ana:girassol@a/b\")")]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Authorization=\"Bearer girassol\"]])")]
    [InlineData("Web.Contents(\"https://a\", [Query=[api_key=\"girassol\"]])")]
    [InlineData("Web.Contents(\"https://a\", [Headers=[#\"x-api-key\"=\"gira\"\"girassol\"]])")]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Client Secret=\"girassol\"]])")]
    [InlineData("Web.Contents(\"https://a\", [Content=Text.ToBinary(\"{\"\"user\"\":\"\"a\"\",\"\"password\"\":\"\"girassol\"\"}\")])")]
    [InlineData("Web.Contents(\"https://a\", [Content=Text.ToBinary(\"grant_type=x&client_secret=girassol\")])")]
    [InlineData("Record.FromList({\"Bearer girassolgirassol12\"}, {\"Authorization\"})")]
    [InlineData("Odbc.DataSource(\"Driver={SQL Server};Uid=ana;Pwd={S3;girassol};\")")]
    [InlineData("Odbc.DataSource(\"Driver={SQL Server};Uid=ana;Pwd={S3}};girassol};\")")]
    [InlineData("Web.Contents(\"https://a/b?key=girassol-S3gredo-S3gredo-S3gredo-S3gredo\")")]
    [InlineData("Web.Contents(\"https://a/b?code=S3gredo-S3gredo-S3gredo-S3gredo~girassol\")")]
    [InlineData("Web.Contents(\"https://a\", [Headers=[Authorization=\"Basic \" & Binary.ToText(Text.ToBinary(\"ana:girassol\"), 0)]])")]
    [InlineData("Web.Contents(\"https://a\", [Query=[key=\"girassol-S3gredo-S3gredo-S3gredo-S3gredo\"]])")]
    [InlineData("1 // Password=girassol")]
    [InlineData("1 // Password=girassol;x")]
    [InlineData("1 // Password=a,girassol)b")]
    [InlineData("1 // Password=\"a\"\"girassol\"")]
    [InlineData("1 // Odbc.DataSource(\"dsn=x;Pwd = girassol amarelo\")")]
    [InlineData("1 /* api_key = \"girassol\" */")]
    [InlineData("1 // era https://ana:girassol@a/b")]
    [InlineData("1 // Authorization: Bearer girassolgirassol12")]
    [InlineData("1 // Authorization: Basic girassolgirassol12=")]
    [InlineData("1 // {\"password\": \"girassol\"}")]
    [InlineData("1, girassol2 = \"pwd=girassol2\"")] // recognized in one place, hidden in the other
    [InlineData("1, Password = \"girassol\"")]
    public void What_the_rules_recognize_is_hidden(string value)
    {
        foreach (var format in new[] { "tmdl", "bim" })
        {
            var shown = TextOf(HideModel(Model(("q", $"let\n    Fonte = {value}\nin\n    Fonte")), format));
            Assert.DoesNotContain("girassol", shown);
            Assert.DoesNotContain("amarelo", shown);
            Assert.Contains("Fonte = ", shown);
            Assert.Contains(Dots, shown);
        }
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
    [InlineData("Web.Contents(\"https://a/?pageToken=abc123&key_count=2\")")]
    [InlineData("1 // trocar a senha = combinar com a TI")]
    [InlineData("1 // Authorization = \"Bearer \" & token")]
    [InlineData("1 // Odbc.DataSource(\"dsn=x;pwd=\" & Senha, [Timeout=\"1\"])")]
    [InlineData("1 // api_key=Outra")]
    [InlineData("1 // abre https://a:8080/b e usa basic information-2024")]
    public void What_only_looks_like_a_secret_stays(string value)
    {
        var database = Model(("q", $"let\n    Fonte = {value}\nin\n    Fonte"), ("Outra", "1"), ("Servidor", "\"homologacao\"" + Meta), ("Senha", "\"\"" + Meta));
        foreach (var format in new[] { "tmdl", "bim" })
        {
            var files = Write(database, format);
            var project = HideModel(database, format);
            Assert.Equal(string.Join('\n', files.Select(f => f.Text.ReplaceLineEndings("\n"))), TextOf(project));
            Assert.All(project.Files.SelectMany(f => f.Lines), l => Assert.Null(l.SecretMark));
        }
    }

    [Theory]
    [InlineData("let\n    Fonte = \"aberta pwd=girassol\nin\n    Fonte")]
    [InlineData("let Fonte = (\"girassol\"")]
    [InlineData("let\n    a = 1\n```\n    b = \"girassol\nin b")]
    [InlineData("// só comentário girassol")]
    public void A_query_that_cannot_be_read_is_a_notice(string m)
    {
        foreach (var format in new[] { "tmdl", "bim" })
        {
            var database = Model(("quebrada", m), ("boa", "let a = 1 in a"));
            database.Model.Tables.Add(TableOf("Tabela", m));
            var shown = TextOf(HideModel(database, format));
            Assert.DoesNotContain("girassol", shown);
            Assert.Equal(2, shown.Split(Unread).Length - 1);
            Assert.Contains("let a = 1 in a", shown);
            Assert.Contains("sourceColumn", shown);
        }
    }

    [Fact]
    public void A_block_ends_where_it_is_less_deep_and_a_fence_inside_a_text_does_not_close()
    {
        const string text = "table T\n\tpartition p = m\n\t\tmode: import\n\t\tsource =\n\t\t\t\tlet\n\n\t\t\t\t  a = \"```\",\n\t\t\t\t  b = \"dsn=x;pwd=girassol\"\n\t\t\t\tin a\n\n\tannotation X = 1\n"
            + "\nexpression E = ```\n\t\tlet a = \"```\", b = \"dsn=x;pwd=girassol\" in a  \n\t\t```\n\tlineageTag: 1\n\nexpression F = let a = \"dsn=x;pwd=girassol\" in a\n\tlineageTag: 2\n";
        Assert.Equal(text.Replace("girassol", Dots), One("a.tmdl", text));
        Assert.Equal(text.Replace("girassol", Dots), One("a.tmdl", text.Replace("\n", "\r\n")));
    }

    [Theory]
    [InlineData("table T\n\tpartition p = m\n\t\tsource = let\n\t\t\t\ta = \"girassol\"\n\t\t\tin (\n\tannotation X = 1\n", "\tannotation X = 1")] // went on below the line
    [InlineData("table T\n\tpartition p = m\n\t\tsource = ```\n\t\t\t\tlet a = \"\n\t\t\t\t```\n\t\t\t\tgirassol\" in a\n\t\t\t\t```\n\tannotation X = 1\n", "\tannotation X = 1")]
    public void What_may_be_part_of_an_unread_query_goes_with_it(string text, string stays)
    {
        var shown = One("a.tmdl", text);
        Assert.DoesNotContain("girassol", shown);
        Assert.Contains($"source = {Unread}", shown);
        Assert.Contains(stays, shown);
    }

    [Fact]
    public void An_old_source_is_hidden_with_all_that_is_in_it_and_its_password_in_the_rest()
    {
        const string source = "/// do servidor girassol\ndataSource 'girassol 1' = structured\n\tconnectionString: Data Source=girassol;Password=Gir4ssol99\n\n\tcredential = {\n\t\t\"a\": 1\n\t\t}\n\n";
        const string rest = "table T\n\tpartition p = query\n\t\tdataSource: 'x'\n\t/// usa Gir4ssol99\n\tcolumn A\n";
        Assert.Equal($"{OldSource}\n{Dots}\n\t{Dots}\n\n\t{Dots}\n\t\t{Dots}\n\t\t{Dots}\n\n{rest.Replace("Gir4ssol99", Dots)}", One("a.tmdl", source + rest));

        const string bim = """
            { "model": { "dataSources": [
              { "name": "girassol", "connectionString": "a=1;Password=Gir4ssol99" }
            ], "x": "Gir4ssol99", "tables": [] } }
            """;
        Assert.Equal($$"""
            { "model": { "dataSources": "{{OldSource}}"
              {{Dots}}
            {{Dots}}, "x": "{{Dots}}", "tables": [] } }
            """.ReplaceLineEndings("\n"), One("model.bim", bim));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_model_without_passwords_is_shown_as_it_is(string format)
    {
        var database = Model(("Pasta: a=b", "\"C:\\dados\"" + Meta), ("f", "(x as text) =>\n    let\n        a = x\n    in\n        a"));
        var model = database.Model;
        var group = new QueryGroup { Folder = "Origem\\Vendas" };
        model.QueryGroups.Add(group);
        model.Expressions[0].QueryGroup = group;
        var sales = TableOf("Vendas = 'a: b'", "let\n    Fonte = Sql.Database(\"s\", \"b\", [Query=\"select *#(lf)from t\"]),\n\n    Fim = Fonte\nin\n    Fim");
        sales.Columns.Add(new DataColumn { Name = "K", DataType = DataType.Int64, SourceColumn = "K", FormatString = "#,0", IsHidden = true });
        sales.Columns.Add(new CalculatedColumn { Name = "Dobro", DataType = DataType.Double, Expression = "\nVAR a = [K]\nRETURN\n    a * 2" });
        sales.Measures.Add(new Measure { Name = "Total: x = y", Expression = "SUM ( [K] )", FormatString = "\"R$\"\\ #,0.00", DisplayFolder = "Pasta\\Outra", Description = "Uma linha\n\nOutra = linha" });
        sales.Measures.Add(new Measure { Name = "Senha", Expression = "COUNTROWS ( 'Tempo' )" });
        sales.Measures[0].ExtendedProperties.Add(new JsonExtendedProperty { Name = "ParameterMetadata", Value = "{\"version\":3,\"kind\":2}" });
        var levels = new Hierarchy { Name = "H" };
        levels.Levels.Add(new Level { Name = "N 1", Ordinal = 0, Column = sales.Columns["A"] });
        sales.Hierarchies.Add(levels);
        var calendar = new Table { Name = "Calendário" };
        calendar.Columns.Add(new CalculatedTableColumn { Name = "Id", DataType = DataType.Int64, SourceColumn = "[Id]", IsNameInferred = true });
        calendar.Partitions.Add(new Partition { Name = "c", Source = new CalculatedPartitionSource { Expression = "SELECTCOLUMNS (\n    { 1 },\n    \"Id\", [Value]\n)" } });
        var items = new Table { Name = "Tempo", CalculationGroup = new CalculationGroup { Precedence = 1 } };
        items.Columns.Add(new DataColumn { Name = "Nome", DataType = DataType.String, SourceColumn = "Name" });
        items.Partitions.Add(new Partition { Name = "t", Source = new CalculationGroupSource() });
        items.CalculationGroup.CalculationItems.Add(new CalculationItem { Name = "Atual", Expression = "SELECTEDMEASURE ()", FormatStringDefinition = new FormatStringDefinition { Expression = "\"0\"" } });
        foreach (var table in new[] { sales, calendar, items }) model.Tables.Add(table);
        model.DiscourageImplicitMeasures = true;
        model.Relationships.Add(new SingleColumnRelationship { Name = "r-1", FromColumn = sales.Columns["K"], ToColumn = calendar.Columns["Id"], CrossFilteringBehavior = CrossFilteringBehavior.BothDirections });
        var role = new ModelRole { Name = "Leitor geral", ModelPermission = ModelPermission.Read };
        role.TablePermissions.Add(new TablePermission { Table = sales, FilterExpression = "[A] = USERNAME ()\n|| TRUE ()" });
        model.Roles.Add(role);
        model.Perspectives.Add(new Perspective { Name = "P" });
        model.Cultures.Add(new Culture { Name = "pt-BR", LinguisticMetadata = new LinguisticMetadata { ContentType = ContentType.Json, Content = "{\"Version\":\"1.0.0\",\"Language\":\"pt-BR\"}" } });
        model.Annotations.Add(new Annotation { Name = "PBI_QueryOrder", Value = "[\"a\",\"b\"]" });

        var files = Write(database, format);
        Assert.Equal(string.Join('\n', files.Select(f => f.Text.ReplaceLineEndings("\n"))), TextOf(HideModel(database, format)));
    }

    [Fact]
    public void A_calculated_table_is_not_a_query()
    {
        const string text = "table T\n\tpartition T = calculated\n\t\tmode: import\n\t\tsource = ADDCOLUMNS('x y', \"a\", {1}, \"b\", [c] || TRUE())\n";
        Assert.Equal(text, One("a.tmdl", text));
        const string bim = """{"model":{"tables":[{"name":"T","partitions":[{"name":"p","source":{"type":"calculated","expression":"'x y'[a] || 1"}}]}]}}""";
        Assert.Equal(bim, One("model.bim", bim));
    }

    [Theory]
    [InlineData("a.tmdl", "table T\n\t} girassol\n")]
    [InlineData("a.tmdl", "expression E = ```\n\t\tgirassol\n")]
    [InlineData("model.bim", "{ \"a\": \"girassol\" ")]
    [InlineData("x.Report/report.json", "{ \"a\": girassol! }")]
    [InlineData("x.Report/report.json", "{ \"a\": \"gira\\q\", \"b\": \"girassol\" }")]
    [InlineData("a.svg", "<svg>girassol</svg>")]
    [InlineData("a", "girassol")]
    public void What_cannot_be_split_or_is_not_known_is_not_shown(string path, string text)
    {
        var file = Assert.Single(Hide(new ProjectText(path, text)).Files);
        Assert.Empty(file.Lines);
        Assert.EndsWith("O texto não é mostrado.", file.HiddenReason);
        Assert.DoesNotContain("girassol", file.ToString());
    }

    [Fact]
    public void Deep_json_is_not_shown_and_does_not_stop_the_program()
    {
        var file = Assert.Single(Hide(new ProjectText("a.json", new string('[', 200_000) + new string(']', 200_000))).Files);
        Assert.NotNull(file.HiddenReason);
    }

    [Theory]
    [InlineData("""{ "a": "Server=x;Pwd=girassol;b=1" }""", """{ "a": "Server=x;Pwd=••••;b=1" }""")]
    [InlineData("""{ "a": "x?p=1\u0026api_key=gira\"ssol&b=2" }""", """{ "a": "x?p=1\u0026api_key=••••&b=2" }""")]
    [InlineData("""{ "password": "girassol", "n": 1 }""", """{ "password": "••••", "n": 1 }""")]
    [InlineData("""{ "password": 12345678, "n": [1, true, null] }""", """{ "password": ••••, "n": [1, true, null] }""")]
    [InlineData("""{ "name": "senha", "value": "girassol" }""", """{ "name": "senha", "value": "••••" }""")]
    [InlineData("""{ "config": "{\"a\":\"{\\\"pwd\\\":\\\"girassol\\\"}\",\"b\":\"dsn=x;pwd=girassol\"}" }""", """{ "config": "{\"a\":\"{\\\"pwd\\\":\\\"••••\\\"}\",\"b\":\"dsn=x;pwd=••••\"}" }""")]
    [InlineData("""{ "url": "https://ana:girassol@a/b", "token": "" }""", """{ "url": "https://ana:••••@a/b", "token": "" }""")]
    public void Texts_of_a_report(string json, string expected) => Assert.Equal(expected, One("x.Report/definition/report.json", json));

    [Fact]
    public void A_password_recognized_in_one_file_is_hidden_in_all_and_on_both_sides()
    {
        ProjectText[] before = [new("m/expressions.tmdl", "expression E = Odbc.DataSource(\"dsn=x;pwd=Gir4\"\"ss%40l\")\n"), new("r/a.json", "{ \"a\": \"Gir4\\\"ss@l\", \"b\": \"girassol\" }")];
        ProjectText[] after = [new("m/expressions.tmdl", "expression E = Odbc.DataSource(\"dsn=x;pwd=girassol\")\n/// a de antes: Gir4\"ss%40l\nexpression F = 1\n"), before[1]];
        var (old, now) = ProjectTextMask.Hide(before, after, CancellationToken.None);

        Assert.DoesNotContain("Gir4", TextOf(old) + TextOf(now));
        Assert.Contains("/// a de antes: ••••", TextOf(now));
        Assert.Equal("{ \"a\": \"••••\", \"b\": \"girassol\" }", TextOf(old.Files[1])); // a plain word stays where nothing says that it is a password
        Assert.Equal(old.Files[1].Lines, now.Files[1].Lines);
    }

    [Fact]
    public void Line_ends_and_the_mark_of_the_start_are_told_apart_from_the_lines()
    {
        const string text = "table T\n\tisHidden\n";
        MaskedFile Read(string t) => Hide(new ProjectText("a.tmdl", t)).Files[0];
        var (plain, windows) = (Read(text), Read('\uFEFF' + text.Replace("\n", "\r\n")));
        Assert.Equal(["table T", "\tisHidden", ""], plain.Lines.Select(l => l.Text));
        Assert.Equal(plain.Lines, windows.Lines);
        Assert.Equal((LineEnds.Lf, false, LineEnds.CrLf, true), (plain.Ends, plain.HasByteOrderMark, windows.Ends, windows.HasByteOrderMark));
        Assert.Equal((LineEnds.Mixed, LineEnds.None), (Read("table T\r\n\tisHidden\n").Ends, Read("table T").Ends));
        Assert.Equal((1, null), (Read("").Lines.Count, Read("").HiddenReason));
    }

    [Fact]
    public void Queries_of_a_model_bim_may_end_each_line_with_a_return()
    {
        const string text = """
            { "model": { "tables": [ { "name": "T", "partitions": [ { "source": { "type": "m", "expression": [
              "let\r",
              "  a = \"dsn=x;\r",
              "  pwd=girassol\", b = \"\u0070wd=girassol\"\r",
              "in a"
            ] } } ] } ] } }
            """;
        Assert.Equal(text.Replace("girassol", Dots), One("x.SemanticModel/model.bim", text).ReplaceLineEndings("\n").Replace("\n", text.Contains('\r') ? "\r\n" : "\n"));
    }

    [Fact]
    public void Random_projects_never_show_the_password_nor_fail_the_last_check()
    {
        string[] pieces = ["\"", "\"\"", "#\"", "#(lf)", ")", "(", "[", "]", "{", "}", "let ", " in ", ",", "=", " = ", "/*", "*/", "// ", "\n", "a", "Text.ToBinary(", ";", "&", "?", "'", "\\",
            "pwd=", "Password = ", "token=", "Bearer ", "https://ana:", "@a/b", "Gir4ssol99", "Gir4ssol99", " meta ", "[DefaultValue=", "•", ", b = "];
        var refused = new List<string>();
        var random = new Random(19);
        for (var n = 0; n < 4000; n++)
        {
            var body = string.Concat(Enumerable.Range(0, random.Next(1, 25)).Select(_ => pieces[random.Next(pieces.Length)]));
            var m = random.Next(3) == 0 ? body : $"let x = \"dsn=x;pwd=Gir4ssol99\", y = {body} in x";
            foreach (var format in new[] { "tmdl", "bim" })
            {
                var text = format == "bim" ? System.Text.Json.JsonSerializer.Serialize(new { model = new { expressions = new[] { new { name = "SenhaApi", expression = m.Split('\n') } } } })
                    : "expression SenhaApi =\n" + string.Concat(m.Split('\n').Select(l => $"\t\t{l}\n")) + "\tlineageTag: 1\n";
                var file = Hide(new ProjectText("a." + format, text)).Files[0];
                if (m.StartsWith("let x = \"dsn", StringComparison.Ordinal)) Assert.DoesNotContain("Gir4ssol99", TextOf(file));
                if (file.HiddenReason is not null) refused.Add(text);
                else if (format == "bim")
                {
                    // The checks of the rules, which know nothing about the mask, read what is shown.
                    using var shown = System.Text.Json.JsonDocument.Parse(TextOf(file));
                    var lines = shown.RootElement.GetProperty("model").GetProperty("expressions")[0].GetProperty("expression").EnumerateArray().Select(l => l.GetString());
                    var hits = QuerySetReader.Read([new QueryText("SenhaApi", string.Join('\n', lines))])[0].Hits;
                    Assert.DoesNotContain(hits, h => h.Kind == QueryHitKind.Secret);
                }
            }
        }
        // Something hidden may leave a new form beside it ("Gir4ssol99token=a"): then nothing is shown. It must stay rare.
        Assert.True(refused.Count < 8, string.Join("\n---\n", refused));
    }

    [Fact]
    public void A_text_given_to_be_masked_cannot_come_out_of_it()
    {
        var text = new ProjectText("a.tmdl", "girassol");
        Assert.DoesNotContain("girassol", $"{text}{System.Text.Json.JsonSerializer.Serialize(text)}");
        Assert.Equal(["Path"], typeof(ProjectText).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void It_can_be_cancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => Hide(source.Token, new ProjectText("a.json", "{}")));
    }

    [Fact]
    public void A_large_project_does_not_take_long()
    {
        var page = "{\n" + string.Concat(Enumerable.Range(0, 200).Select(i => $"  \"p{i}\": \"api valor {i}\",\n")) + "  \"z\": \"dsn=x;pwd=Gir4ssol99\"\n}";
        var big = new StringBuilder("expression Grande =\n\t\tlet\n");
        for (var i = 0; big.Length < 5_000_000; i++) big.Append($"\t\t    P{i} = Table.AddColumn(P{i - 1}, \"c{i}\", each [a] + {i}),\n");
        big.Append("\t\t    Z = \"dsn=x;pwd=Gir4ssol99\"\n\t\tin\n\t\t    Z\n");
        var pages = Enumerable.Range(0, 2000).Select(i => new ProjectText($"r/{i}.json", page)).ToArray();

        var watch = Stopwatch.StartNew();
        Assert.All(Hide(pages).Files, f => Assert.Null(f.HiddenReason));
        var ofPages = watch.ElapsedMilliseconds;
        watch.Restart();
        Assert.DoesNotContain("Gir4", One("m/expressions.tmdl", big.ToString()));
        var ofQuery = watch.ElapsedMilliseconds;
        Assert.True(ofPages < 20_000 && ofQuery < 20_000, $"{ofPages} ms, {ofQuery} ms"); // a loose limit: the computer of the checks is slower
    }

    /// <summary>Texts made to be slow for the searches: none may grow with the square of the size.</summary>
    [Theory]
    [InlineData("password=\"")]
    [InlineData("; ")]
    [InlineData("a")]
    [InlineData("://a:b")]
    [InlineData("bearer ")]
    [InlineData("pwd=a ")]
    [InlineData("pwd={")]
    [InlineData("?key=")]
    [InlineData("password = ")]
    [InlineData("authorization ")]
    public void No_text_takes_forever(string piece)
    {
        var text = "pwd=" + string.Concat(Enumerable.Repeat(piece, 400_000 / piece.Length));
        var watch = Stopwatch.StartNew();
        Hide(new ProjectText("a.json", System.Text.Json.JsonSerializer.Serialize(new { a = text })), new ProjectText("b.tmdl", "expression E = \"" + text.Replace("\"", "\"\"") + "\"\n/// " + text + "\n"));
        Assert.True(watch.ElapsedMilliseconds < 20_000, $"{watch.ElapsedMilliseconds} ms");
    }

    // ---- Found by the attack of phase 19 ----

    private const string Planted9 = "Zq7-Lamb9";

    [Theory]
    [InlineData("table T\n\tannotation Password =\n\t\t\tZq7-Lamb9\n")] // the block is only the secret
    [InlineData("table T\n\tmeasure Senha =\n\t\t\t\"Zq7-Lamb9\"\n")]
    [InlineData("expression E = \"dsn=x;pwd=Zq7-Lamb9\"\n\ntable T\n\tannotation Notas =\n\t\t\tZq7-Lamb9\n")]
    [InlineData("table T\n\tannotation SenhaBanco = Zq7-Lamb9\n")]
    [InlineData("table T\n\textendedProperty Password = Zq7-Lamb9\n")]
    [InlineData("/// senha: Zq7-Lamb9\ntable T\n")]
    [InlineData("/// senha = Zq7-Lamb9\ntable T\n")]
    [InlineData("expression SenhaApi = (\"Zq7-Lamb9\") meta [IsParameterQuery=true]\n")]
    [InlineData("table A\n\tpartition a = calculated\n\t\tsource = 1\n\ntable B\n\tpartition b\n\t\tsource = let a = [Password = (\"Zq7-Lamb9\")] in a\n")]
    public void Hidden_in_a_tmdl_that_is_still_shown(string text)
    {
        var file = Assert.Single(Hide(new ProjectText("a.tmdl", text)).Files);
        Assert.Null(file.HiddenReason);
        Assert.Contains("••••", TextOf(file));
        Assert.DoesNotContain(Planted9, TextOf(file));
    }

    [Theory]
    [InlineData("X(\"dsn=x;pwd=$Zq7-Lamb9\")")]
    [InlineData("X(\"dsn=x;pwd=@Zq7-Lamb9\")")]
    [InlineData("X(\"Endpoint=sb://a/;SharedAccessKey=Zq7-Lamb9\")")]
    [InlineData("X(\"a=1&refresh_token=Zq7-Lamb9\")")]
    [InlineData("X([#\"PRIVATE-TOKEN\"=\"Zq7-Lamb9\", Passphrase=\"Zq7-Lamb9\"])")]
    [InlineData("X([DbPassword=\"Zq7-Lamb9\"])")]
    [InlineData("X([Password=(\"Zq7-Lamb9\")])")]
    [InlineData("X([Password=\"Zq7-\" & \"Lamb9\"])")]
    [InlineData("X([Authorization=\"Basic \" & \"Zq7-Lamb9\"])")]
    [InlineData("X(\"dsn=x;pwd=\" & \"Zq7-Lamb9\")")]
    [InlineData("X(\"https://ana@emp.com:Zq7-Lamb9@h/b\")")]
    [InlineData("X(\"select * from openrowset('p', 'Server=x;Pwd=Zq7-Lamb9', 'select 1')\")")]
    [InlineData("Record.AddField([], \"Password\", \"Zq7-Lamb9\")")]
    [InlineData("1 /* senha: Zq7-Lamb9 */")]
    [InlineData("X(\"select 1 -- d'agua\n\t\t\tfrom openrowset('p', 'Server=x;Pwd=Zq7-Lamb9', 'q')\")")]
    [InlineData("Record.FromList({{\"Password\", \"Zq7-Lamb9\"}})")]
    [InlineData("Table.RenameColumns(X({{\"Password\", \"Zq7-Lamb9\"}}), {{\"a\", \"b\"}})")]
    [InlineData("Table.RenameColumns(b, F(Web.Contents(\"h\", [Headers=Record.FromList({{\"Password\", \"Zq7-Lamb9\"}})])))")]
    [InlineData("X(\"select * from openrowset('p', 'srv';'ana';'Zq7-Lamb9', 'q')\")")]
    [InlineData("1 // r[Password] = \"Zq7-Lamb9\"")]
    [InlineData("F(\"Zq7-Lamb9\") // var password = \"Zq7-Lamb9\"")]
    [InlineData("X(\"OPEN SYMMETRIC KEY k DECRYPTION BY PASSWORD = 'Zq7-Lamb9'; SELECT 1\")")]
    [InlineData("X(\"DECLARE @a int; OPEN SYMMETRIC KEY k DECRYPTION BY PASSWORD='Zq7-Lamb9'\")")]
    [InlineData("X(\"CREATE USER a IDENTIFIED BY 'Zq7-Lamb9'\")")]
    [InlineData("X(\"ALTER USER a IDENTIFIED BY 'Zq7-Lamb9' ACCOUNT UNLOCK\")")]
    [InlineData("X(\"CREATE LOGIN a WITH PASSWORD = N'Zq7-Lamb9'\")")]
    [InlineData("X(\"{'user': 'ana', 'password': 'Zq7-Lamb9'}\")")]
    [InlineData("1 // senha: •Zq7-Lamb9")]
    [InlineData("X(\"pwd={a\n\t\t\tZq7-Lamb9};b=1\")")]
    public void Hidden_in_a_query(string value)
    {
        var file = Assert.Single(Hide(new ProjectText("a.tmdl", $"expression q =\n\t\tlet a = {value} in a\n")).Files);
        Assert.Null(file.HiddenReason);
        Assert.DoesNotContain("Zq7-", TextOf(file));
        Assert.DoesNotContain("Lamb9", TextOf(file));
    }

    [Theory]
    [InlineData("select * from t where senha = @p")]
    [InlineData("select * from c where pwd=c.pwd")]
    public void Sql_that_only_compares_stays(string sql) => Assert.Contains(sql, One("a.tmdl", $"expression q = X(\"{sql}\")\n"));

    [Theory]
    [InlineData("""{"accessToken":{"expr":{"Literal":{"Value":"'Zq7-Lamb9'"}}}}""")]
    [InlineData("""{"password":{"value":"Zq7-Lamb9"}}""")]
    [InlineData("""{"dbPassword":"Zq7-Lamb9"}""")]
    [InlineData("""{"name":"Password","value":["Zq7-Lamb9"]}""")]
    public void Hidden_in_a_json(string json) => Assert.DoesNotContain(Planted9, One("a.json", json));

    [Theory]
    [InlineData("""{"token":{"expr":{"Column":{"Property":"Codigo1"}}},"pageToken":"abc1","a":"token=identificador"}""")]
    public void Not_hidden_in_a_json(string json) => Assert.Equal(json, One("a.json", json));

    [Theory]
    [InlineData("$senha")]
    [InlineData("#[Senha]")]
    [InlineData("<<senha>>")]
    [InlineData("@Admin12")]
    [InlineData("@dmin")]
    [InlineData(":Verao9")]
    public void In_doubt_the_mask_hides(string value) => Assert.DoesNotContain(value, One("a.tmdl", $"expression q = X(\"dsn=x;pwd={value};a=1\")\n"));

    [Theory]
    [InlineData("dsn=x;pwd=@p1;a=1")]
    [InlineData("dsn=x;pwd=:senha;a=1")]
    [InlineData("select 1 from t where senha = 'x' and token = @token")]
    public void A_parameter_and_a_column_stay(string value) => Assert.Contains(value, One("a.tmdl", $"expression q = X(\"{value}\")\n"));

    [Fact]
    public void Of_a_folder_nothing_is_an_extension() =>
        Assert.Equal("d/••••/a.json", Assert.Single(Hide(new ProjectText("d/pwd=Zq7.Lamb9/a.json", "{}")).Files).ShownPath);

    [Fact]
    public void The_key_of_an_invoice_is_hidden_by_the_mask() =>
        Assert.DoesNotContain("352401", One("a.tmdl", "expression ChaveAcesso = \"35240112345678000199550010000012341000012349\" meta [IsParameterQuery=true]\n"));

    [Theory]
    [InlineData("cultureInfo pt-BR\n\tlinguisticMetadata = $\n\t\tcontentType: json\n", "a.tmdl")]
    [InlineData("{\"model\":{\"cultures\":[{\"name\":\"pt-BR\",\"linguisticMetadata\":{\"content\":$,\"contentType\":\"json\"}}]}}", "model.bim")]
    public void The_language_of_the_questions_names_columns_and_not_secrets(string text, string path)
    {
        const string language = """{"Version":"3.2.0","Language":"pt-BR","Entities":{"dim_usuario.senha_usuario":{"Definition":{"Binding":{"ConceptualEntity":"dim_Usuario","ConceptualProperty":"Senha_Usuario"}},"State":"Generated","Terms":[{"senha usuario":{"Type":"Noun","Weight":0.99}}]}}}""";
        const string table = "table dim_Usuario\n\tcolumn Senha_Usuario\n\t\tsourceColumn: Senha_Usuario\n";
        var files = Hide(new ProjectText(path, text.Replace("$", language)), new ProjectText("t.tmdl", table)).Files;
        Assert.Equal(text.Replace("$", language), TextOf(files[0]));
        Assert.Equal(table, TextOf(files[1]));
    }

    [Fact]
    public void A_password_inside_the_language_of_the_questions_is_hidden() =>
        Assert.DoesNotContain(Planted9, One("a.json", """{"Language":"pt-BR","Entities":{"a":{"password":"Zq7-Lamb9","b":"dsn=x;pwd=Zq7-Lamb9"}}}"""));

    [Theory]
    [InlineData("""{"Language":"x","Entities":{},"password":{"value":"Zq7-Lamb9"}}""")]
    [InlineData("""{"Language":"x","Entities":{},"name":"Password","value":"Zq7-Lamb9"}""")]
    [InlineData("""{"password":{"Language":"x","Entities":{},"value":"Zq7-Lamb9"}}""")]
    [InlineData("""{"Language":"x","Entities":{"password":{"value":"Zq7-Lamb9"}}}""")]
    public void Only_a_model_has_the_language_of_the_questions(string json) => Assert.DoesNotContain(Planted9, One("a.json", json));

    [Theory]
    [InlineData("T[Senha] = \"ATD-2024\"")]
    [InlineData("T[Status Senha] = \"Chamada\"")]
    public void A_column_compared_in_dax_stays(string filter)
    {
        var text = $"table T\n\tmeasure B = CALCULATE([x], {filter})\n\tmeasure C = \"ATD-2024 atendidas\"\n";
        Assert.Equal(text, One("a.tmdl", text));
    }

    [Fact]
    public void A_variable_of_dax_is_hidden_only_there()
    {
        var text = One("a.tmdl", "table T\n\tcolumn Regiao2024\n\tmeasure M =\n\t\t\tVAR Token = \"Regiao2024\"\n\t\t\tRETURN Token\n");
        Assert.Contains("column Regiao2024", text);
        Assert.Contains("VAR Token = \"••••\"", text);
        Assert.DoesNotContain(Planted9, One("a.tmdl", "table T\n\tmeasure M =\n\t\t\tVAR X = \"dsn=x;pwd=Zq7-Lamb9\"\n\t\t\tRETURN X\n\tmeasure N = \"Zq7-Lamb9\"\n"));
    }

    [Fact]
    public void New_names_of_columns_stay()
    {
        const string text = "expression q =\n\t\tlet a = Table.RenameColumns(b,{{\"Senha\",\"Senha 2024\"},{\"Token\",\"Token2\"}}) in a\n";
        Assert.Equal(text, One("a.tmdl", text));
    }

    [Fact]
    public void Dax_with_the_name_of_a_secret_stays() =>
        Assert.Contains("\"A\" & [x] & \"B\"", One("a.tmdl", "table T\n\tmeasure Token = \"A\" & [x] & \"B\"\n"));

    [Theory]
    [InlineData("""{"password":"Zq7-Lamb9"}""")]
    [InlineData("""["let", {"password":"Zq7-Lamb9"}]""")]
    [InlineData("12345678")]
    public void A_query_in_another_form_becomes_the_notice(string expression)
    {
        var text = TextOf(Hide(new ProjectText("model.bim", "{\"model\":{\"expressions\":[{\"name\":\"SenhaApi\",\"expression\":" + expression + "}]}}"), new ProjectText("a.json", """{"a":"Zq7-Lamb9"}""")));
        Assert.Contains("não pôde ser lida", text);
        Assert.DoesNotContain("12345678", text);
        if (expression.Contains(Planted9)) Assert.DoesNotContain(Planted9, text); // and is looked for in the others
    }

    [Fact]
    public void A_line_without_its_spaces_after_a_query_hides_the_file() =>
        Assert.NotNull(Hide(new ProjectText("a.tmdl", "table T\n\tpartition p = m\n\t\tsource =\n\t\t\t\tlet a = \"dsn=x;Pwd=\nZq7-Lamb9;b=1\" in a\n")).Files[0].HiddenReason);

    [Fact]
    public void A_password_with_quotes_is_found_in_dax()
    {
        var text = TextOf(Hide(new ProjectText("a.json", """{"password":"gi\"ra-9"}"""), new ProjectText("a.tmdl", "table T\n\tmeasure M = \"gi\"\"ra-9\"\n")));
        Assert.DoesNotContain("ra-9", text);
    }

    [Fact]
    public void The_path_to_show_has_no_secret()
    {
        var files = Hide(new ProjectText("d/tables/pwd=Zq7-Lamb9.tmdl", "table A\n"), new ProjectText("d/tables/Vendas.tmdl", "table Vendas\n")).Files;
        Assert.Equal(["d/tables/••••.tmdl", "d/tables/Vendas.tmdl"], files.Select(f => f.ShownPath));
        Assert.Equal("d/tables/pwd=Zq7-Lamb9.tmdl", files[0].Path);
    }

    [Fact]
    public void A_hidden_file_says_whether_it_changed()
    {
        var (before, after) = ProjectTextMask.Hide([new ProjectText("a.x", "1"), new ProjectText("b.x", "1")], [new ProjectText("a.x", "1"), new ProjectText("b.x", "2")], CancellationToken.None);
        Assert.All(before.Files, f => Assert.NotNull(f.HiddenReason));
        Assert.Equal(before.Files[0].ContentMark, after.Files[0].ContentMark);
        Assert.NotEqual(before.Files[1].ContentMark, after.Files[1].ContentMark);
    }

    [Fact]
    public void Any_mix_of_pieces_gives_an_answer()
    {
        string[] pieces = ["table T", "measure Senha =", "annotation Password =", "source =", "partition p = m", "```", "Zq7-Lamb9", "\"Zq7-Lamb9\"", "let a = \"pwd=Zq7-Lamb9\" in a", "", "/// senha: Zq7-Lamb9", "dataSource x", "lineageTag: 1", "{", "\"", "'"];
        var random = new Random(19);
        for (var n = 0; n < 5000; n++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 9)).Select(_ => new string('\t', random.Next(4)) + pieces[random.Next(pieces.Length)] + "\n"));
            Hide(new ProjectText("a.tmdl", text));
        }
    }

    [Theory]
    [InlineData("large")]
    [InlineData("many")]
    [InlineData("keys")]
    public async Task Stops_soon_when_asked_to(string kind)
    {
        var text = "expression q =\n\t\tlet a = {" + kind switch
        {
            "large" => string.Join(",", Enumerable.Repeat("\"abc=1\" /* senha: a1 */", 300_000)),
            "many" => string.Join(",", Enumerable.Range(0, 5000).Select(i => $"\"dsn=x;pwd=Zq7-L{i}b\"")),
            _ => "\"" + string.Concat(Enumerable.Repeat("?key=" + new string('a', 30), 30_000)) + "\"",
        } + "} in a\n";
        using var source = new CancellationTokenSource();
        var file = new ProjectText("a.tmdl", text);
        var work = Task.Run(() => ProjectTextMask.Hide([file, file], [file, file, file, file], source.Token));
        await Task.Delay(100);
        var watch = Stopwatch.StartNew();
        await source.CancelAsync();
        try { await work; } catch (OperationCanceledException) { }
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}"); // alone, less than 1 s: the other tests run at the same time
    }
}
