using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Assist;
using PbiQuality.Core.Model;
using PbiQuality.Core.Proposals;
using PbiQuality.Tests.Rules;
using static PbiQuality.Tests.Assist.AssistWindow;

namespace PbiQuality.Tests.Assist;

/// <summary>The arguments, which are not trusted, the parts of a long answer, and what the page says was read.</summary>
public class ReadingTests
{
    private static readonly ModelSnapshot Small = M.Model([M.Measure("a", "SUM ( vendas[valor] )"), M.Measure("b", "[a] * 2") with { DisplayFolder = "Pasta" }]);

    [Theory]
    [InlineData("read_model", "[]", "objeto")]
    [InlineData("read_model", "\"x\"", "objeto")]
    [InlineData("read_model", "{}", "report")]
    [InlineData("read_model", """{"report":4321}""", "texto")]
    [InlineData("read_model", """{"report":null}""", "texto")]
    [InlineData("read_model", """{"report":"4322"}""", "list_reports")]
    [InlineData("read_model", """{"report":"4321","reading":1}""", "reading")]
    [InlineData("read_model", """{"report":"4321","report":"4321"}""", "duas vezes")]
    [InlineData("read_model", """{"report":"\ud800"}""", "inválido")]
    [InlineData("read_model", """{"\ud800":"4321"}""", "inválido")]
    [InlineData("read_model", """{"report":"4321","cursor":7}""", "texto")]
    [InlineData("list_reports", """{"report":"4321"}""", "não recebe argumentos")]
    [InlineData("read_measures", """{"report":"4321"}""", "reading")]
    [InlineData("read_measures", """{"report":"4321","reading":"1"}""", "inteiro")]
    [InlineData("read_measures", """{"report":"4321","reading":1.5}""", "inteiro")]
    [InlineData("read_measures", """{"report":"4321","reading":99999999999}""", "inteiro")]
    [InlineData("read_measures", """{"report":"4321","reading":2}""", "read_model")]
    [InlineData("read_measures", """{"report":"4321","reading":1,"names":"a"}""", "lista")]
    [InlineData("read_measures", """{"report":"4321","reading":1,"names":[]}""", "vazia")]
    [InlineData("read_measures", """{"report":"4321","reading":1,"names":[1]}""", "textos")]
    [InlineData("read_measures", """{"report":"4321","reading":1,"table":"nada"}""", "nada")]
    [InlineData("read_findings", """{"report":"4321","reading":1}""", "regras")]
    [InlineData("propose_changes", """{"report":"4321","reading":1}""", "changes")]
    [InlineData("propose_changes", """{"report":"4321","reading":1,"changes":[]}""", "vazia")]
    [InlineData("propose_changes", """{"report":"4321","reading":1,"changes":{}}""", "lista")]
    [InlineData("read_proposals", """{"report":"4321","reading":1}""", "reading")]
    [InlineData("save_changes", "{}", "não existe")]
    [InlineData("READ_MODEL", "{}", "não existe")]
    public async Task What_is_not_right_is_refused_with_the_reason(string tool, string arguments, string says)
    {
        var window = new AssistWindow(Read(Small));
        var answer = await window.SendAsync(tool, arguments);
        Assert.True(answer.IsError);
        Assert.Contains(says, answer.Text);
        Assert.Empty(window.Log.Readings); // nothing was read
    }

    [Fact]
    public async Task A_request_without_arguments_or_with_too_many_changes_is_refused()
    {
        var window = new AssistWindow(Read(Small));
        Assert.True((await window.Answers.AnswerAsync(new(AssistPipe.Version, AssistTools.ReadModel, default), default)).IsError);
        var many = new JsonArray([.. Enumerable.Range(0, AssistTools.MaxChanges + 1).Select(_ => NewDax("a", "1"))]);
        Assert.Contains("50", (await window.AskAsync(AssistTools.ProposeChanges, new() { ["changes"] = many })).Text);
    }

    /// <summary>The name of an argument comes back in the message: cut, and in one line.</summary>
    [Fact]
    public async Task A_giant_argument_does_not_make_a_giant_message()
    {
        var window = new AssistWindow(Read(Small));
        foreach (var arguments in new JsonObject[] { new() { [new string('x', 100_000)] = 1 }, new() { ["cursor"] = new string('9', 100_000) } })
            Assert.InRange((await window.AskAsync(AssistTools.ReadModel, arguments)).Text.Length, 10, 400);
        Assert.InRange((await window.AskAsync(AssistTools.ReadMeasures, new() { ["table"] = new string('\n', 100_000) })).Text.Length, 10, 400);
    }

    [Theory]
    [InlineData(AssistPipe.Version + 1, "atualize o PbiQuality")]
    [InlineData(AssistPipe.Version - 1, "aplicativo do Claude")]
    public async Task Another_version_says_what_to_update(int version, string says)
    {
        var answer = await new AssistWindow(Read(Small)).Answers.AnswerAsync(new(version, AssistTools.ReadModel, JsonDocument.Parse("{}").RootElement), default);
        Assert.Equal((AssistPipe.Version, true), (answer.Version, answer.IsError));
        Assert.Contains(says, answer.Text);
    }

    [Fact]
    public async Task While_there_is_no_model_only_the_list_and_the_proposals_answer()
    {
        var window = new AssistWindow(null);
        Assert.Equal("""{"report":"4321","is_ready":false}""", (await window.AskAsync(AssistTools.ListReports)).Text);
        Assert.False((await window.AskAsync(AssistTools.ReadProposals)).IsError);
        foreach (var tool in new[] { AssistTools.ReadModel, AssistTools.ReadMeasures, AssistTools.ReadFindings }) Assert.Contains("lendo o modelo", (await window.AskAsync(tool)).Text);
        window.Facts.Read = () => Read(Small);
        Assert.Equal("""{"report":"4321","file_name":"Vendas.pbix","is_ready":true}""", (await window.AskAsync(AssistTools.ListReports)).Text);
    }

    [Fact]
    public async Task The_measures_come_with_who_uses_them_and_can_be_chosen()
    {
        var window = new AssistWindow(Read(Small));
        var all = await window.ReadAllAsync(AssistTools.ReadMeasures);
        Assert.Contains("Nenhum relatório", (string?)all[0]["usage"]);
        Assert.Equal("""{"table":"medidas","name":"a","type":"Double","format":"#,0","description":"d","dax":"SUM ( vendas[valor] )","used_by":["medidas[b]"]}""",
            all[0]["measures"]![0]!.ToJsonString(AssistJson.Options));

        var chosen = await window.ReadAllAsync(AssistTools.ReadMeasures, new() { ["names"] = new JsonArray("B", "zz") });
        Assert.Equal(["b"], Items(chosen, "measures").Select(m => (string)m["name"]!));
        Assert.Equal(["zz"], Items(chosen, "not_found").Select(m => (string)m["name"]!));
        Assert.Empty(Items(await window.ReadAllAsync(AssistTools.ReadMeasures, new() { ["table"] = "VENDAS" }), "measures"));
    }

    /// <summary>"Não usados" only says that a calculation group uses it: without this, it would look like nobody does.</summary>
    [Fact]
    public async Task A_measure_that_a_calculation_item_uses_says_so()
    {
        var model = M.Model([M.Measure("Meta", "1"), M.Measure("b", "2")], extraTables: [new() { Name = "Tempo", Kind = TableKind.CalculationGroup, Columns = [M.Col("Tempo", "Calculo", "String")],
            CalculationItems = [new() { Table = "Tempo", Name = "Vs meta", Expression = "SELECTEDMEASURE () - [meta]" }] }]);
        var measures = Items(await new AssistWindow(Read(model)).ReadAllAsync(AssistTools.ReadMeasures), "measures");
        Assert.Equal("""["Tempo[Vs meta]"]""", measures[0]["used_by"]!.ToJsonString());
        Assert.Null(measures[1]["used_by"]);
    }

    /// <summary>A model that takes many parts, one measure bigger than a whole answer, and characters that take more space when written as JSON.</summary>
    [Fact]
    public async Task A_long_answer_comes_in_parts_that_put_together_are_the_whole()
    {
        var giant = string.Concat(Enumerable.Range(0, 9000).Select(i => $"-- linha {i} \"ação\" \\ \u0001 😀\n")) + "1";
        var long_ = string.Concat(Enumerable.Repeat("😀", 30_000));
        var model = M.Model([.. Enumerable.Range(0, 1500).Select(i => M.Measure($"m{i}", $"{i} + [gigante]")), M.Measure("gigante", giant) with { Description = long_, DisplayFolder = "Pasta" },
            M.Measure("última", "[m1]")]);
        var window = new AssistWindow(Read(model));

        var parts = await window.ReadAllAsync(AssistTools.ReadMeasures);
        Assert.InRange(parts.Count, 10, 100);
        var measures = Items(parts, "measures");
        Assert.Equal(model.AllMeasures.Select(m => (m.Name, m.Expression)), measures.Select(m => ((string)m["name"]!, (string)m["dax"]!)));
        var one = measures.Single(m => (string?)m["name"] == "gigante");
        Assert.Equal((long_, "Pasta", true), ((string?)one["description"], (string?)one["folder"], (bool?)one["is_last_part"]));
        Assert.Equal(1500, one["used_by"]!.AsArray().Count);
        Assert.Equal(1502, Items(await window.ReadAllAsync(AssistTools.ReadModel), "measures").Count);
    }

    /// <summary>However the items fall, no part goes over the limit nor loses one.</summary>
    [Fact]
    public async Task No_size_of_a_measure_goes_over_the_limit()
    {
        for (var length = 38_500; length < 40_300; length += 37)
        {
            var model = M.Model([M.Measure("x", new string('"', length / 2)) with { DetailRowsExpression = new string('y', length % 700), IsHidden = true, ErrorMessage = "e" }, M.Measure("y", "2")]);
            var measures = Items(await new AssistWindow(Read(model)).ReadAllAsync(AssistTools.ReadMeasures), "measures");
            Assert.Equal([length / 2, 1], measures.Select(m => ((string)m["dax"]!).Length));
            Assert.True((bool?)measures[0]["has_error"]);
        }
    }

    [Fact]
    public async Task A_cursor_is_only_good_for_the_answer_it_came_with()
    {
        var model = M.Model([.. Enumerable.Range(0, 2000).Select(i => M.Measure($"medida {i}", $"SUM ( vendas[valor] ) + {i}"))]);
        var window = new AssistWindow(Read(model));
        var first = JsonNode.Parse((await window.AskAsync(AssistTools.ReadMeasures)).Text)!;
        var cursor = (string)first["next_cursor"]!;
        Assert.False((await window.AskAsync(AssistTools.ReadMeasures, new() { ["cursor"] = cursor })).IsError);

        async Task IsRefused(AssistWindow to, string tool, string text, JsonObject? more = null)
        {
            var arguments = more ?? [];
            arguments["cursor"] = text;
            Assert.Contains("sem cursor", (await to.AskAsync(tool, arguments)).Text);
        }
        foreach (var made in new[] { "", "1", "2", "1.", ".", "-1." + cursor[2..], "2." + cursor[2..], "0." + cursor[2..], cursor + "0", cursor[..^1], " " + cursor }) await IsRefused(window, AssistTools.ReadMeasures, made);
        await IsRefused(window, AssistTools.ReadModel, cursor);
        await IsRefused(window, AssistTools.ReadMeasures, cursor, new() { ["table"] = "vendas" });
        await IsRefused(new AssistWindow(Read(model)), AssistTools.ReadMeasures, cursor); // another window

        window.Facts.Read = () => Read(M.Model([.. model.AllMeasures.Skip(1)])); // something changed in the middle
        await IsRefused(window, AssistTools.ReadMeasures, cursor);
    }

    [Fact]
    public async Task What_was_read_is_kept_for_the_page_without_what_it_said()
    {
        var window = new AssistWindow(Read(Small));
        var told = 0;
        window.Log.Added += () => told++;
        await window.AskAsync(AssistTools.ListReports);
        await window.AskAsync(AssistTools.ReadModel);
        await window.AskAsync(AssistTools.ReadMeasures, reading: 9);
        Assert.Equal(["Ler o resumo do modelo", "Listar relatórios"], window.Log.Readings.Select(r => r.What));
        Assert.Equal(2, told);
        window.Log.Added += () => throw new InvalidOperationException(); // a page that is closing
        Assert.False((await window.AskAsync(AssistTools.ReadModel)).IsError);
        Assert.Equal(["At", "What"], typeof(AssistReading).GetProperties().Select(p => p.Name).Where(n => n != "EqualityContract").Order());

        for (var i = 0; i < AssistLog.Limit + 5; i++) await window.AskAsync(AssistTools.ListReports);
        Assert.Equal(AssistLog.Limit, window.Log.Readings.Count);
    }

    [Fact]
    public async Task A_cancelled_request_is_neither_answered_nor_kept()
    {
        var window = new AssistWindow(Read(Small));
        var request = new AssistRequest(AssistPipe.Version, AssistTools.ReadModel, JsonDocument.Parse("""{"report":"4321"}""").RootElement);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => window.Answers.AnswerAsync(request, new CancellationToken(true)));
        Assert.Empty(window.Log.Readings);
    }
}
