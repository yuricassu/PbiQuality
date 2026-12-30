using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using PbiQuality.Core.Proposals;

namespace PbiQuality.Tests.Proposals;

/// <summary>What pbiq-mcp.exe and the window agree on.</summary>
public class AssistProtocolTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static MemoryStream Raw(int length, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var bytes = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, length);
        body.CopyTo(bytes, 4);
        return new(bytes);
    }

    [Fact]
    public async Task A_message_arrives_as_it_was_sent()
    {
        var stream = new MemoryStream();
        await AssistPipe.WriteAsync(stream, new AssistRequest(AssistPipe.Version, AssistTools.ReadMeasures, Json("""{"report":"12","names":["Ação €"]}""")), default);
        await AssistPipe.WriteAsync(stream, new AssistResponse(AssistPipe.Version, "\"</Statement>\n\0", true), default);
        stream.Position = 0;

        var request = await AssistPipe.ReadAsync<AssistRequest>(stream, default);
        Assert.Equal((AssistPipe.Version, AssistTools.ReadMeasures), (request.Version, request.Tool));
        Assert.Equal("Ação €", request.Arguments.GetProperty("names")[0].GetString());
        Assert.Equal(new AssistResponse(AssistPipe.Version, "\"</Statement>\n\0", true), await AssistPipe.ReadAsync<AssistResponse>(stream, default));
    }

    [Theory]
    [InlineData(0, "{}")]
    [InlineData(-1, "{}")]
    [InlineData(int.MaxValue, "{}")]
    [InlineData(2, "{}")] // nothing of what is needed
    [InlineData(4, "null")]
    [InlineData(3, "abc")]
    public async Task What_is_not_a_message_is_refused(int length, string json) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => AssistPipe.ReadAsync<AssistRequest>(Raw(length, json), default));

    [Fact]
    public async Task A_null_tool_is_refused()
    {
        const string json = """{"Version":1,"Tool":null,"Arguments":{}}""";
        await Assert.ThrowsAsync<InvalidDataException>(() => AssistPipe.ReadAsync<AssistRequest>(Raw(json.Length, json), default));
    }

    [Fact]
    public async Task A_message_cut_in_the_middle_and_one_too_big_are_errors()
    {
        await Assert.ThrowsAsync<EndOfStreamException>(() => AssistPipe.ReadAsync<AssistResponse>(Raw(500, "{}"), default));
        var stream = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => AssistPipe.WriteAsync(stream, new AssistResponse(1, new string('x', AssistPipe.MaxBytes)), default));
        Assert.Equal(0, stream.Length);
    }

    /// <summary>It fails where it is sent, with a reason, and not as a connection that closes.</summary>
    [Fact]
    public async Task What_the_other_side_would_not_read_is_not_sent()
    {
        var stream = new MemoryStream();
        var deep = Json(string.Concat(Enumerable.Repeat("[", 40)) + string.Concat(Enumerable.Repeat("]", 40)));
        await Assert.ThrowsAsync<InvalidDataException>(() => AssistPipe.WriteAsync(stream, new AssistRequest(1, "x", deep), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => AssistPipe.WriteAsync(stream, new AssistRequest(1, "x", default), default));
        Assert.Equal(0, stream.Length);
    }

    /// <summary>pbiq-mcp.exe and the window may be of different versions after an update: they still understand each other enough to say so.</summary>
    [Fact]
    public async Task The_message_of_a_newer_version_can_be_read()
    {
        const string json = """{"Version":7,"Tool":"outra","Arguments":{},"Novo":{"a":1}}""";
        Assert.Equal(7, (await AssistPipe.ReadAsync<AssistRequest>(Raw(json.Length, json), default)).Version);
        Assert.Equal(["Arguments", "Tool", "Version"], typeof(AssistRequest).GetProperties().Select(p => p.Name).Where(n => n != "EqualityContract").Order());
        Assert.Equal(["IsError", "Text", "Version"], typeof(AssistResponse).GetProperties().Select(p => p.Name).Where(n => n != "EqualityContract").Order());
    }

    [Theory]
    [InlineData("1234", "pbiquality-claude-1234")]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("012", null)]
    [InlineData("12\\..\\outro", null)]
    [InlineData("99999999999", null)]
    public void The_id_of_a_report_only_gives_a_pipe_of_ours(string report, string? pipe) => Assert.Equal(pipe, ListedReport.PipeOf(report));

    [Fact]
    public void The_list_of_reports_is_written_for_Claude() => Assert.Equal(
        """{"reports":[{"report":"12","file_name":"Ação.pbix","is_ready":true},{"report":"15","is_ready":false}]}""",
        JsonSerializer.Serialize(new ReportList([new(ListedReport.IdOf(12), "Ação.pbix", true), new("15", null, false)]), AssistJson.Options));

    [Fact]
    public void A_status_is_written_as_a_word() => Assert.Equal("\"outdated\"", JsonSerializer.Serialize(ProposalStatus.Outdated, AssistJson.Options));

    [Fact]
    public async Task The_longest_answer_fits_even_when_every_character_is_escaped()
    {
        var stream = new MemoryStream();
        await AssistPipe.WriteAsync(stream, new AssistResponse(1, new string('\u20AC', AssistTools.MaxAnswerLength)), default);
        Assert.InRange(stream.Length, AssistTools.MaxAnswerLength, AssistPipe.MaxBytes);
    }

    [Theory]
    [InlineData("pbiquality-claude-1234", 1234)]
    [InlineData("pbiquality-claude-", null)]
    [InlineData("pbiquality-claude-0", null)]
    [InlineData("pbiquality-claude-+12", null)]
    [InlineData("pbiquality-claude-012", null)]
    [InlineData("pbiquality-prova-12", null)]
    [InlineData("outro", null)]
    public void Only_a_pipe_of_this_protocol_has_a_window(string name, int? process)
    {
        Assert.Equal(process, AssistPipe.ProcessOf(name));
        if (process is { } id) Assert.Equal(name, AssistPipe.NameFor(id));
    }

    /// <summary>CLAUDE.md rules 1 and 2: another tool needs the user's approval, and none may write, approve or refuse.</summary>
    [Fact]
    public void The_list_of_tools_is_closed()
    {
        Assert.Equal(["list_reports", "read_model", "read_measures", "read_findings", "propose_changes", "read_proposals"], AssistTools.All.Select(t => t.Name));
        Assert.Equal(["propose_changes"], AssistTools.All.Where(t => !t.IsReadOnly).Select(t => t.Name));
    }

    [Fact]
    public void Every_schema_is_closed_and_asks_for_the_report_and_the_reading()
    {
        foreach (var tool in AssistTools.All)
        {
            var schema = Json(tool.InputSchema);
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            var required = schema.TryGetProperty("required", out var r) ? r.EnumerateArray().Select(e => e.GetString()!).ToList() : [];
            Assert.Equal(tool.Name != AssistTools.ListReports, required.Contains(AssistTools.Report));
            Assert.Equal(tool.Name is AssistTools.ReadMeasures or AssistTools.ReadFindings or AssistTools.ProposeChanges, required.Contains(AssistTools.Reading));
            Assert.All(required, name => Assert.True(schema.GetProperty("properties").TryGetProperty(name, out _), $"{tool.Name}: {name}"));
        }
    }

    [Fact]
    public void The_kinds_of_change_are_the_ones_that_can_be_proposed()
    {
        var change = Json(AssistTools.All.Single(t => t.Name == AssistTools.ProposeChanges).InputSchema).GetProperty("properties").GetProperty("changes");
        Assert.Equal(AssistTools.MaxChanges, change.GetProperty("maxItems").GetInt32());
        Assert.False(change.GetProperty("items").GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(new[] { AssistTools.NewMeasureKind, AssistTools.MeasureDaxKind }.Concat(AssistTools.TextKinds.Keys),
            change.GetProperty("items").GetProperty("properties").GetProperty("kind").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal(ProposedChange.Text.Properties.Order(), AssistTools.TextKinds.Values.Order());
    }

    /// <summary>The checker is the only way from Claude to the engine: it cannot bring a value or a message back.</summary>
    [Fact]
    public void A_problem_of_the_DAX_has_no_place_for_a_text() =>
        Assert.All(typeof(DaxProblem).GetProperties().Where(p => p.Name != "EqualityContract"), p =>
            Assert.True(p.PropertyType == typeof(DaxProblemKind) || p.PropertyType == typeof(int?), p.Name));
}
