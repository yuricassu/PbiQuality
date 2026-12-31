using System.Text;
using System.Text.Json;
using PbiQuality.Core.Proposals;
using PbiQuality.Mcp;

namespace PbiQuality.Tests.Mcp;

/// <summary>What pbiq-mcp.exe does with a request, with windows that are only a pipe of the test.</summary>
public class RelayTests
{
    private const string ClosedText = "O PbiQuality está fechado, ou o Claude não está ligado a nenhum relatório. Abra-o pelo Power BI e veja a página Claude dele.";

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    /// <summary>For the tests where the limit has to end. In the others it is long: a busy computer is slow to answer.</summary>
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(1.5);

    /// <summary>It sees only the windows of the test, and not the ones that the computer may have open.</summary>
    private static Relay To(TimeSpan limit, params string[] pipes) =>
        new(new WindowClient(() => ["outro", "pbiquality-claude-x", .. pipes]) { ConnectLimit = TimeSpan.FromSeconds(0.4) }) { AnswerLimit = limit, ListLimit = limit };

    private static Relay To(params string[] pipes) => To(TimeSpan.FromSeconds(60), pipes);

    private static Task<WindowAnswer> Ask(FakeWindow window, string tool = AssistTools.ReadModel, TimeSpan? limit = null) =>
        To(limit ?? TimeSpan.FromSeconds(60), window.Pipe).CallAsync(tool, Json($$"""{"report":"{{window.Report}}"}"""), default);

    private static Task<WindowAnswer> List(params FakeWindow[] windows) => List(TimeSpan.FromSeconds(60), windows);

    private static Task<WindowAnswer> List(TimeSpan limit, params FakeWindow[] windows) =>
        To(limit, [.. windows.Select(w => w.Pipe)]).CallAsync(AssistTools.ListReports, Json("{}"), default);

    private static AssistResponse Ok(string text) => new(AssistPipe.Version, text);

    [Fact]
    public async Task The_request_goes_as_it_came_and_so_does_the_answer()
    {
        const string text = "{ \"dax\":  \"</Statement> Ação €\\u0000\" }\n";
        await using var window = FakeWindow.Answers(_ => Ok(text));
        var arguments = Json($$"""{"report":"{{window.Report}}","reading":3,"names":["Ação €"],"novo":{"a":[1.50,null] } }""");

        var answer = await To(window.Pipe).CallAsync(AssistTools.ReadMeasures, arguments, default);

        Assert.Equal(new WindowAnswer(WindowStatus.Answered, text), answer);
        var request = Assert.Single(window.Requests);
        Assert.Equal((AssistPipe.Version, AssistTools.ReadMeasures), (request.Version, request.Tool));
        Assert.True(JsonElement.DeepEquals(arguments, request.Arguments));
    }

    [Fact]
    public async Task An_error_of_the_window_goes_in_its_words()
    {
        await using var window = FakeWindow.Error("O modelo mudou. Leia de novo.");
        var answer = await Ask(window);
        Assert.Equal((true, "O modelo mudou. Leia de novo."), (answer.IsError, answer.Text));
    }

    [Fact]
    public async Task Each_request_has_a_connection_of_its_own_and_they_can_be_at_the_same_time()
    {
        var both = new TaskCompletionSource();
        var arrived = 0;
        await using var window = FakeWindow.Answers(async request =>
        {
            if (Interlocked.Increment(ref arrived) == 2) both.SetResult();
            await both.Task; // the first is answered only after the second arrives
            return Ok(request.Tool);
        });
        var answers = await Task.WhenAll(Ask(window), Ask(window, AssistTools.ReadProposals));
        Assert.Equal([AssistTools.ReadModel, AssistTools.ReadProposals], answers.Select(a => a.Text));
        Assert.Equal(2, window.Connections);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"report":12}""")]
    [InlineData("""{"report":null}""")]
    [InlineData("""{"report":""}""")]
    [InlineData("""{"report":"0"}""")]
    [InlineData("""{"report":"..\\outro"}""")]
    [InlineData("""{"report":"\ud800"}""")]
    public async Task A_report_that_is_not_an_id_is_refused_here(string arguments)
    {
        var answer = await To().CallAsync(AssistTools.ReadModel, Json(arguments), default);
        Assert.True(answer.IsError);
        Assert.Equal(WindowStatus.BadReport, answer.Status);
    }

    [Fact]
    public async Task A_closed_window_says_where_to_turn_it_on()
    {
        var report = Json($$"""{"report":"{{FakeWindow.NewId()}}"}""");
        Assert.Equal((WindowStatus.Closed, ClosedText), Of(await To().CallAsync(AssistTools.ReadModel, report, default)));
        Assert.Equal((WindowStatus.Closed, ClosedText), Of(await List()));

        await using var other = FakeWindow.With("Vendas.pbix");
        var answer = await To(other.Pipe).CallAsync(AssistTools.ReadModel, report, default);
        Assert.Equal(WindowStatus.ThisOneClosed, answer.Status);
        Assert.Contains("list_reports", answer.Text);
        Assert.Equal(0, other.Connections);

        static (WindowStatus, string) Of(WindowAnswer a) => (a.Status, a.Text);
    }

    [Fact]
    public async Task A_pipe_that_closes_in_the_middle_is_a_clear_error()
    {
        await using var before = FakeWindow.Sends();
        await using var header = FakeWindow.Sends(9, 0);
        await using var body = FakeWindow.Sends(9, 0, 0, 0, (byte)'{');
        foreach (var window in new[] { before, header, body })
        {
            var answer = await Ask(window);
            Assert.Equal(WindowStatus.Dropped, answer.Status);
            Assert.StartsWith("A ligação com o PbiQuality caiu no meio do pedido.", answer.Text);
        }
    }

    [Fact]
    public async Task A_window_that_does_not_answer_stops_at_the_limit()
    {
        await using var window = FakeWindow.Hangs();
        Assert.Equal(WindowStatus.TimedOut, (await Ask(window, limit: TimeSpan.FromSeconds(12))).Status);
        await window.Left;
    }

    /// <summary>And the request was not sent: it can be repeated without looking for proposals that were kept.</summary>
    [Fact]
    public async Task A_window_with_no_free_place_is_not_a_closed_one()
    {
        await using var window = FakeWindow.Hangs(places: 1);
        using var first = await HoldAsync(window);
        var answer = await Ask(window, AssistTools.ProposeChanges, Short);
        Assert.Equal(WindowStatus.Busy, answer.Status);
        Assert.DoesNotContain("read_proposals", answer.Text);
        Assert.Equal(1, window.Connections);
    }

    [Fact]
    public async Task A_request_waits_for_a_free_place_longer_than_it_looks_for_the_pipe()
    {
        TaskCompletionSource arrived = new(), free = new();
        await using var window = FakeWindow.Answers(async request =>
        {
            arrived.TrySetResult();
            await free.Task;
            return Ok(request.Tool);
        }, places: 1);
        var first = Ask(window);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var second = Ask(window, AssistTools.ReadProposals);
        await Task.Delay(1000); // more than two looks
        Assert.False(second.IsCompleted);
        Assert.Equal(1, window.Connections);

        free.SetResult();
        Assert.Equal([Answered(AssistTools.ReadModel), Answered(AssistTools.ReadProposals)], await Task.WhenAll(first, second));

        static WindowAnswer Answered(string text) => new(WindowStatus.Answered, text);
    }

    /// <summary>A request that is in the window until it is given up.</summary>
    private static async Task<IDisposable> HoldAsync(FakeWindow window)
    {
        var gaveUp = new CancellationTokenSource();
        _ = To(window.Pipe).CallAsync(AssistTools.ReadModel, Json($$"""{"report":"{{window.Report}}"}"""), gaveUp.Token);
        await window.Taken;
        return new Held(gaveUp);
    }

    private sealed class Held(CancellationTokenSource gaveUp) : IDisposable
    {
        public void Dispose() => gaveUp.Cancel();
    }

    /// <summary>The window may have kept them: sending again would repeat them.</summary>
    [Fact]
    public async Task Proposals_whose_answer_was_lost_are_not_sent_again_without_looking()
    {
        await using var window = FakeWindow.Sends();
        Assert.Contains("read_proposals", (await Ask(window, AssistTools.ProposeChanges)).Text);
        Assert.DoesNotContain("read_proposals", (await Ask(window)).Text);
    }

    [Theory]
    [InlineData(AssistPipe.Version - 1, true, "atualize o PbiQuality.")]
    [InlineData(AssistPipe.Version - 1, false, "atualize o PbiQuality.")]
    [InlineData(AssistPipe.Version + 1, true, "atualize a extensão do PbiQuality no Claude.")]
    [InlineData(AssistPipe.Version + 1, false, "atualize a extensão do PbiQuality no Claude.")]
    public async Task Another_version_says_what_to_update(int version, bool isError, string end)
    {
        await using var window = FakeWindow.Answers(_ => new AssistResponse(version, "da outra versão", isError));
        foreach (var answer in new[] { await Ask(window), await List(window) })
        {
            Assert.True(answer.IsError);
            Assert.EndsWith(end, answer.Text);
        }
    }

    [Fact]
    public async Task A_request_too_big_is_not_sent_and_says_to_send_less()
    {
        await using var window = FakeWindow.With("Vendas.pbix");
        var arguments = Json($$"""{"report":"{{window.Report}}","changes":["{{new string('x', AssistPipe.MaxBytes)}}"]}""");
        var answer = await To(window.Pipe).CallAsync(AssistTools.ProposeChanges, arguments, default);
        Assert.Equal(WindowStatus.TooBig, answer.Status);
        Assert.EndsWith("mande menos mudanças por vez.", answer.Text);
        Assert.Empty(window.Requests);
    }

    [Fact]
    public async Task An_answer_that_is_not_of_the_protocol_is_not_repeated()
    {
        await using var garbage = FakeWindow.Sends([5, 0, 0, 0, .. Encoding.UTF8.GetBytes("MARCA")]);
        await using var huge = FakeWindow.Sends(255, 255, 255, 127);
        Assert.Equal(WindowAnswer.Failed(WindowStatus.NotUnderstood, AssistTools.ReadModel), await Ask(garbage));
        Assert.Equal(WindowStatus.NotUnderstood, (await Ask(huge)).Status);
    }

    [Fact]
    public async Task A_window_of_another_user_is_not_read()
    {
        await using var window = FakeWindow.OfAnotherUser();
        foreach (var answer in new[] { await Ask(window), await List(window) }) Assert.Equal(WindowStatus.OtherUser, answer.Status);
        Assert.Equal(0, window.Connections);
    }

    [Fact]
    public async Task The_message_of_an_exception_never_goes()
    {
        var relay = new Relay(new WindowClient(() => throw new InvalidOperationException("MARCA")));
        var answer = await relay.CallAsync(AssistTools.ListReports, Json("{}"), default);
        Assert.Equal(WindowAnswer.Failed(WindowStatus.Unexpected, AssistTools.ListReports), answer);
        Assert.All(Enum.GetValues<WindowStatus>(), s => Assert.DoesNotContain("exception", WindowAnswer.Failed(s, "x").Text, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task When_Claude_gives_up_the_window_is_let_go()
    {
        await using var window = FakeWindow.Hangs(places: 1);
        using var gaveUp = new CancellationTokenSource();
        var answer = To(window.Pipe).CallAsync(AssistTools.ReadModel, Json($$"""{"report":"{{window.Report}}"}"""), gaveUp.Token);
        await window.Taken;
        await gaveUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
        await window.Left;
    }

    [Fact]
    public async Task The_list_joins_the_windows_that_answer()
    {
        await using var ready = FakeWindow.With("Ação.pbix");
        await using var reading = FakeWindow.With(null, isReady: false);
        await using var hangs = FakeWindow.Hangs();
        await using var drops = FakeWindow.Sends();
        await using var refuses = FakeWindow.Error("não");
        await using var strange = FakeWindow.Answers(_ => Ok("[1]"));
        await using var empty = FakeWindow.Answers(_ => Ok("null"));

        var answer = await List(TimeSpan.FromSeconds(10), hangs, ready, drops, reading, refuses, strange, empty);

        Assert.False(answer.IsError);
        // The id is the one of the pipe, and not the one that the window says.
        var expected = new[] { new ListedReport(ready.Report, "Ação.pbix", true), new ListedReport(reading.Report, null, false) }.OrderBy(r => int.Parse(r.Report));
        Assert.Equal(JsonSerializer.Serialize(new ReportList([.. expected]), AssistJson.Options), answer.Text);
        Assert.Equal(AssistTools.ListReports, Assert.Single(ready.Requests).Tool);
    }

    [Fact]
    public async Task With_no_report_the_list_gives_the_error_of_a_window_before_the_others()
    {
        await using var hangs = FakeWindow.Hangs();
        await using var strange = FakeWindow.Answers(_ => Ok("[1]"));
        await using var refuses = FakeWindow.Error("O PbiQuality está sem modelo.");
        Assert.Equal(new WindowAnswer(WindowStatus.Refused, "O PbiQuality está sem modelo."), await List(TimeSpan.FromSeconds(10), hangs, strange, refuses));
        Assert.True((await List(Short, hangs)).Status is WindowStatus.TimedOut or WindowStatus.Busy); // by where the time ended
        Assert.Equal(WindowStatus.NotUnderstood, (await List(strange)).Status);
    }

    /// <summary>It closed after it was found.</summary>
    [Fact]
    public async Task A_window_that_closed_meanwhile_is_not_an_error_of_the_list()
    {
        await using var open = FakeWindow.With("Vendas.pbix");
        var closed = AssistPipe.NameFor(FakeWindow.NewId());
        var looks = 0;
        var client = new WindowClient(() => Interlocked.Increment(ref looks) == 1 ? [closed, open.Pipe] : [open.Pipe]) { ConnectLimit = TimeSpan.FromSeconds(0.4) };
        var answer = await new Relay(client) { ListLimit = TimeSpan.FromSeconds(60) }.CallAsync(AssistTools.ListReports, Json("{}"), default);
        Assert.False(answer.IsError);
        Assert.Contains(open.Report, answer.Text);
        Assert.Equal(2, looks); // it did not wait for the limit
    }

    [Fact]
    public async Task The_windows_are_found_by_the_names_of_the_pipes()
    {
        int id;
        await using (var window = FakeWindow.With("Vendas.pbix"))
        {
            id = window.Id;
            Assert.Contains(id, new WindowClient(WindowClient.ListPipes).Windows());
            Assert.Equal(0, window.Connections);
        }
        Assert.DoesNotContain(id, new WindowClient(WindowClient.ListPipes).Windows());
    }
}
