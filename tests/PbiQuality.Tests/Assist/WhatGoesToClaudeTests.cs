using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Analysis.Rules;
using PbiQuality.Analysis.Usage;
using PbiQuality.Assist;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Tests.Rules;
using static PbiQuality.Tests.Assist.AssistWindow;

namespace PbiQuality.Tests.Assist;

/// <summary>CLAUDE.md rule 1 and CA3: with a mark in each thing that never goes, no answer has one.</summary>
public class WhatGoesToClaudeTests
{
    private static void HasNoMark(string answer) =>
        Assert.DoesNotContain(MarkedReport.Marks.All, mark => answer.Contains(mark, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void The_marked_report_makes_every_rule_find_something()
    {
        var found = MarkedReport.AllFindings(MarkedReport.Facts(false).Usage!).Select(f => f.RuleId).ToHashSet();
        Assert.Empty(RuleCatalog.All.Select(r => r.Info.Id).Except(found));
    }

    /// <summary>The marks are where the plan says that they are: without this, the next tests could pass for nothing.</summary>
    [Fact]
    public void The_findings_of_the_window_do_have_marks()
    {
        var details = string.Join('\n', MarkedReport.AllFindings(MarkedReport.Facts(false).Usage!).Select(f => $"{f.RuleId} {f.Target?.Name} {f.Detail}"));
        foreach (var mark in new[] { MarkedReport.Marks.Engine, MarkedReport.Marks.TypedVariable, MarkedReport.Marks.Step, MarkedReport.Marks.QueryName, MarkedReport.Marks.Rows,
            MarkedReport.Marks.VisualTitle, MarkedReport.Marks.ReportPath, MarkedReport.Marks.Bookmark })
            Assert.Contains(mark, details);
    }

    /// <summary>A new rule says nothing to Claude in its own words until someone looks at what its detail has.</summary>
    [Fact]
    public void Every_rule_was_looked_at()
    {
        Assert.Empty(SharedFindings.AsTheyAre.Intersect(SharedFindings.InOtherWords));
        Assert.Equal(RuleCatalog.All.Select(r => r.Info.Id).Order(), SharedFindings.AsTheyAre.Concat(SharedFindings.InOtherWords).Order());
        const string mark = MarkedReport.Marks.Engine;
        var unknown = new Finding("NEW001", "DAX", FindingKind.Problem, Severity.Info, "t", mark, new(ObjectTypes.Table, mark, mark)) { Members = [mark], Breakdown = [mark], Dax = mark };
        var shared = new SharedFindings(MarkedReport.Model, null);
        Assert.Equal(new SharedFinding("NEW001", null, null, null, null, null, null, null), shared.Share(unknown));
        // Nor do the lists of a rule that was looked at when it had none.
        var other = shared.Share(unknown with { RuleId = "MOD001", Detail = "", Target = null });
        Assert.Equal((null, null, null), (other.Members, other.VisualTypes, other.Dax));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_answer_has_a_mark(bool withFailure)
    {
        var window = new AssistWindow(MarkedReport.Facts(withFailure));
        var all = new List<string>();
        async Task Ask(string tool, JsonObject? more = null) => all.Add((await window.AskAsync(tool, more)).Text);

        await Ask(AssistTools.ListReports);
        foreach (var tool in new[] { AssistTools.ReadModel, AssistTools.ReadMeasures, AssistTools.ReadFindings }) all.AddRange((await window.ReadAllAsync(tool)).Select(p => p.ToJsonString(AssistJson.Options)));
        foreach (var table in MarkedReport.Model.Tables) await Ask(AssistTools.ReadMeasures, new() { ["table"] = table.Name });
        await Ask(AssistTools.ReadMeasures, new() { ["names"] = new JsonArray("Quebrada", "Nenhuma") });

        // Accepted, refused by us, and with every warning that a DAX can bring.
        foreach (var measure in MarkedReport.Model.AllMeasures)
        {
            all.Add((await window.ProposeAsync(NewDax(measure.Name, "SUM ( Vendas[Valor] ) / IFERROR ( SUMX ( Vendas, Vendas[Qtd] ), 1 )", "Medidas"), NewDax(measure.Name, "[Nenhuma]", "Medidas"),
                NewDax(measure.Name, measure.Expression, "Medidas"), Change("measure_description", "Medidas", measure.Name, measure.Name), Change("measure_format", "Medidas", measure.Name, "abc"),
                Change("measure_folder", "Medidas", measure.Name, "a;b"))).ToJsonString(AssistJson.Options));
        }
        foreach (var table in MarkedReport.Model.Tables)
        {
            all.Add((await window.ProposeAsync(Change("table_description", table.Name, null, "Outra descrição"), NewMeasure("Nova " + table.Name.Trim(), "IFERROR ( SUM ( Vendas[Valor] ), 1 )", table.Name),
                Change("column_description", table.Name, table.Columns.FirstOrDefault()?.Name ?? "x", "Outra descrição"))).ToJsonString(AssistJson.Options));
        }
        all.AddRange((await window.ReadAllAsync(AssistTools.ReadProposals)).Select(p => p.ToJsonString(AssistJson.Options)));
        await Ask(AssistTools.ReadMeasures, new() { ["table"] = "Nenhuma" });
        await Ask(AssistTools.ReadModel, new() { ["cursor"] = "1.ABC" });
        await Ask(AssistTools.ReadModel, new() { ["outro"] = 1 });
        await Ask("outra");
        all.AddRange(window.Inbox.List().SelectMany(p => p.Warnings.Concat(p.Impact?.Pages ?? []).Concat(p.Impact?.Measures ?? []))); // the page shows them too

        Assert.All(all, HasNoMark);
        var together = string.Join('\n', all);
        Assert.Contains(MarkedReport.TextInDax, together);
        Assert.Contains(MarkedReport.TextInDescription, together);
        Assert.Contains("SELECTEDMEASURE ()", together);
        Assert.Contains("Diretoria.pbix #2", together);
        Assert.Equal(withFailure, together.Contains("Fechado.pbix"));
    }

    /// <summary>Whatever fails, and wherever, the message of the failure stays here.</summary>
    [Fact]
    public async Task No_exception_becomes_an_answer()
    {
        static Exception Boom() => new InvalidOperationException(MarkedReport.Marks.Exception, new IOException(MarkedReport.Marks.Exception));
        var facts = MarkedReport.Facts(false);
        var broken = new AssistWindow(facts);
        broken.Facts.Read = () => throw Boom();
        foreach (var tool in AssistTools.All)
        {
            var answer = await broken.AskAsync(tool.Name, tool.Name == AssistTools.ProposeChanges ? new() { ["changes"] = new JsonArray(NewDax("Total", "1", "Medidas")) } : null);
            Assert.True(answer.IsError);
            HasNoMark(answer.Text);
        }

        foreach (var checker in new[] { new FakeChecker((_, _) => throw Boom()), new FakeChecker((_, _) => Task.FromException<DaxProblem?>(Boom())),
            new FakeChecker((_, _) => Task.FromException<DaxProblem?>(new OperationCanceledException(MarkedReport.Marks.Exception))) })
        {
            var window = new AssistWindow(facts, checker);
            var problem = await window.WhyNotAsync(NewDax("Total", "1", "Medidas"));
            Assert.Contains("não foi conferido", problem);
            HasNoMark(problem!);
        }

        var full = new AssistWindow(facts);
        full.Inbox.BeforeAdd = () => throw Boom();
        HasNoMark((await full.ProposeAsync(NewDax("Total", "1", "Medidas"))).ToJsonString());
        full.Inbox.Listed = () => throw Boom();
        HasNoMark((await full.AskAsync(AssistTools.ReadProposals)).Text);
    }

    [Fact]
    public async Task Of_what_does_not_go_only_that_it_exists_is_said()
    {
        var window = new AssistWindow(MarkedReport.Facts(false));
        var model = await window.ReadAllAsync(AssistTools.ReadModel);
        Assert.Equal("Vendas.pbix", (string?)model[0]["file_name"]);
        var tables = Items(model, "tables");
        Assert.Equal(["Produto"], tables.Where(t => (bool?)t["has_security_filter"] == true).Select(t => (string)t["name"]!));
        Assert.Contains("senha", (string?)tables.Single(t => (string?)t["name"] == "Vendas")["description"]);
        Assert.All(tables, t => Assert.False(t.ContainsKey("dax")));

        var broken = Items(await window.ReadAllAsync(AssistTools.ReadMeasures), "measures").Single(m => (string?)m["name"] == "Quebrada");
        Assert.True((bool?)broken["has_error"]);

        var findings = Items(await window.ReadAllAsync(AssistTools.ReadFindings), "findings");
        string? Detail(string rule, string? name, string? table = null) =>
            (string?)findings.First(f => (string?)f["rule"] == rule && (string?)f["name"] == name && (table is null || (string?)f["table"] == table))["detail"];
        Assert.Contains("erro", Detail("DAX008", "Quebrada"));
        Assert.Contains("não é enviado", Detail("DAX004", "Opcoes"));
        Assert.Contains("não é enviado", Detail("PQ001", null));
        Assert.Equal("Usado nas páginas Diretoria.pbix #1: Resumo, Diretoria.pbix #2: Resumo.", Detail("USO005", "Renomeada", "Medidas"));
        Assert.Equal("Usado no relatório, fora das páginas.", Detail("USO005", "Renomeada", "Vendas")); // a bookmark, whose name is free text
        Assert.DoesNotContain(findings, f => (string?)f["name"] == "Itera" && (string?)f["rule"] == "DAX007"); // ignored
    }

    /// <summary>A query that loads nothing may differ from the table only by the case: the finding is not about the table.</summary>
    [Fact]
    public void A_query_is_not_taken_for_a_table_with_almost_the_same_name()
    {
        var shared = new SharedFindings(MarkedReport.Model, null);
        Assert.Equal("Vendas", shared.NameOf(new(ObjectTypes.Query, null, "Vendas")));
        Assert.Null(shared.NameOf(new(ObjectTypes.Query, null, "VENDAS")));
    }

    /// <summary>PQ001 only looks at the tables of queries that were read: when they were not, and in the other descriptions, nobody would have said it.</summary>
    [Theory]
    [InlineData("senha=QzS3gredo")]
    [InlineData("Server=srv;User Id=sa;Password=Qz9!x")]
    [InlineData("A senha do banco é QzS3gredo")]
    [InlineData("A senha: Qz1")]
    [InlineData("Senha do banco: QzAbc")]
    [InlineData("Senha de acesso = Qz9!abc")]
    [InlineData("senha do usuário sa é Qz9!abc")]
    [InlineData("Password for sa: Qz9!abc")]
    [InlineData("Senha (sa): Qz9!abc")]
    [InlineData("**Senha**: Qz9!abc")]
    [InlineData("senha -> Qz9!abc")]
    [InlineData("senha Qz9!abc")]
    [InlineData("Senha - Qz9!abc")]
    [InlineData("Senha do banco – Qz9!abc")]
    [InlineData("senha | Qz9!abc")]
    [InlineData("Token de acesso: Qz123")]
    [InlineData("Token\tQz9abc12")]
    [InlineData("API key: Qz123")]
    [InlineData("Chave de API = Qz123")]
    [InlineData("AccountKey=Qz123==")]
    [InlineData("https://ana:Qz123@exemplo.com/a")]
    [InlineData("https://exemplo.com/a?sig=Qz123")]
    [InlineData("Authorization: Bearer Qz1234567890abc")]
    public async Task A_description_with_a_password_does_not_go(string text)
    {
        var model = M.Model([M.Measure("a", "1") with { Description = text }], extraVendas: [M.Col("vendas", "nova") with { Description = text }]);
        model = model with { Queries = null, Tables = [.. model.Tables.Select(t => t with { Description = text })] };
        var window = new AssistWindow(Read(model));
        foreach (var part in (await window.ReadAllAsync(AssistTools.ReadModel)).Concat(await window.ReadAllAsync(AssistTools.ReadMeasures)))
        {
            Assert.DoesNotContain("Qz", part.ToJsonString(AssistJson.Options));
            Assert.Contains("parece ter uma senha", part.ToJsonString(AssistJson.Options));
        }
    }

    /// <summary>A text made to be slow: every description is looked at, for each part of the answer.</summary>
    [Theory]
    [InlineData("token")]
    [InlineData("://")]
    [InlineData("://:")]
    [InlineData("senha ")]
    [InlineData("bearer 1 ")]
    public void Looking_for_a_password_does_not_take_long(string piece)
    {
        var text = string.Concat(Enumerable.Repeat(piece, 200_000 / piece.Length));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        PlainText.MayHaveSecret(text);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
    }

    [Theory]
    [InlineData("Uma linha por venda. Fonte: ERP")]
    [InlineData("Quantidade de senhas de atendimento")]
    [InlineData("Secretaria: órgão responsável pelo gasto")]
    [InlineData("A Secretaria é a unidade que executa, e Secretário = nome do titular")]
    [InlineData("Quantidade de tokens usados em 2026")]
    [InlineData("Senhas de atendimento - por dia")]
    [InlineData("Endereço: https://exemplo.com/a?id=3 (ver contato@exemplo.com)")]
    [InlineData("Taxa = custo / receita")]
    public async Task Any_other_description_goes(string text) =>
        Assert.Equal(text, (string?)Items(await new AssistWindow(Read(M.Model([M.Measure("a", "1") with { Description = text }]))).ReadAllAsync(AssistTools.ReadMeasures), "measures")[0]["description"]);

    /// <summary>
    /// A limit that the user accepted on 30/12/2026: a measure that only a filter of security uses has no use and is not said to be unused, so it can be told which
    /// one it is. Saying that it is unused would be false, and someone could delete it. The window says so before the reading is allowed.
    /// </summary>
    [Fact]
    public async Task Which_measure_a_filter_uses_can_be_told_and_the_window_says_so()
    {
        var model = M.Model([M.Measure("Acesso", "1"), M.Measure("Solta", "2")]) with
        { Roles = [new() { Name = MarkedReport.Marks.Role, TablePermissions = [new("vendas", $"[Acesso] = \"{MarkedReport.Marks.Security}\"")] }] };
        var usage = UsageAnalyzer.Analyze(model, [new("Vendas.pbix", PbiQuality.ReportLayout.ReportFormat.PbixLegacy, DateTime.UnixEpoch, []) { PageCount = 1 }], []);
        var window = new AssistWindow(new("Vendas.pbix", 1, model, usage, RuleEngine.Run(new RuleContext(model, usage)).Findings, null));

        var (measures, findings) = (await window.ReadAllAsync(AssistTools.ReadMeasures), await window.ReadAllAsync(AssistTools.ReadFindings));
        Assert.All(Items(measures, "measures"), m => Assert.Null(m["used_by"]));
        Assert.Equal(["Solta"], Items(findings, "findings").Where(f => (string?)f["rule"] == "USO002").Select(f => (string)f["name"]!));
        Assert.All(measures.Concat(findings), part => HasNoMark(part.ToJsonString(AssistJson.Options)));
        Assert.Contains(SharedWithClaude.NeverGoes, line => line.Contains("filtros de segurança") && line.Contains("deduzir"));
    }

    /// <summary>The names of the fields are a closed list: another one needs a line in <see cref="SharedWithClaude"/>, and the screen to say it.</summary>
    [Fact]
    public async Task The_fields_of_the_answers_are_the_ones_that_were_decided()
    {
        string[] decided =
        [
            "report", "reading", "usage", "file_name", "is_ready", "total", "totals", "next_cursor", "part", "note", "is_last_part", // of the answer itself
            "reports", "tables", "columns", "relationships", "measures", "calculation_items", "pages", "not_found", "score", "points_lost", "rules", "findings", "proposals", // lists
            "table", "name", "type", "kind", "is_hidden", "object_type", "from", "to", "cardinality", "filters_both_ways", "is_inactive", "was_read", "has_unread_parts", "visual_types",
            "dax", "format_dax", "detail_rows_dax", "kpi_target_dax", "kpi_status_dax", "kpi_trend_dax", "format", "folder", "description",
            "has_security_filter", "has_error", "used_by", "visuals", "band", "points",
            "rule", "severity", "title", "why", "how_to_fix", "example", "reference", "detail", "members",
            "id", "revision", "status", "warnings", "dependent_measures", "usage_is_complete",
        ];
        var window = new AssistWindow(MarkedReport.Facts(true));
        await window.ProposeAsync(NewDax("Total", "1 / [Divide 2]", "Medidas"), NewDax("Total", "1", "Medidas"), Change("table_description", "Produto", null, "Produtos vendidos"));
        var seen = new HashSet<string>();
        void See(JsonNode? node)
        {
            if (node is JsonArray array) foreach (var item in array) See(item);
            if (node is JsonObject one) foreach (var (name, value) in one) { seen.Add(name); See(value); }
        }
        foreach (var tool in new[] { AssistTools.ReadModel, AssistTools.ReadMeasures, AssistTools.ReadFindings, AssistTools.ReadProposals }) foreach (var part in await window.ReadAllAsync(tool)) See(part);
        See(JsonNode.Parse((await window.AskAsync(AssistTools.ListReports)).Text));
        Assert.Empty(seen.Except(decided));

        var types = new[] { typeof(SharedTable), typeof(SharedColumn), typeof(SharedCalculationItem), typeof(SharedRelationship), typeof(SharedMeasureName), typeof(SharedReport), typeof(SharedPage),
            typeof(SharedMeasure), typeof(SharedNotFound), typeof(SharedScore), typeof(SharedDeduction), typeof(SharedRule), typeof(SharedFinding), typeof(SharedProposal) };
        Assert.Empty(types.SelectMany(t => t.GetProperties()).Select(p => JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name)).Where(n => n != "equality_contract").Except(decided));
    }
}

/// <summary>What the user allowed is a list with a number: another list has to be a decision.</summary>
public class TheListOfClaudeTests
{
    [Fact]
    public void A_list_that_changed_needs_a_decision_about_its_number()
    {
        var text = string.Join("\n", SharedWithClaude.Goes.Append("--").Concat(SharedWithClaude.NeverGoes));
        var print = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
        Assert.True((SharedWithClaude.List, print) == (1, "BC1B6A674774F682"), $"A lista do que vai para o Claude mudou ({print}). Se algo entrou ou se ampliou em Goes, ou saiu de NeverGoes: "
            + "suba SharedWithClaude.List e diga as linhas novas em Added, porque o usuário precisa autorizar de novo (regra 1). Se só o texto foi corrigido, troque a impressão aqui.");
    }

    [Fact]
    public void What_is_new_is_a_line_that_goes() => Assert.All(SharedWithClaude.NewSince(0), line => Assert.Contains(line, SharedWithClaude.Goes));

    /// <summary>A new number without what is new would ask again without saying why.</summary>
    [Fact]
    public void Each_new_list_says_what_it_brought()
    {
        for (var list = 1; list < SharedWithClaude.List; list++) Assert.NotEmpty(SharedWithClaude.NewSince(list));
    }
}
